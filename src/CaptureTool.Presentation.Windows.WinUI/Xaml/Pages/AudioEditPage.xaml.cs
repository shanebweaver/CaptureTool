using CaptureTool.Application.Abstractions.Logging;
using CaptureTool.Presentation.Features.Audio;
using CaptureTool.Presentation.Features.AudioEdit;
using CaptureTool.Presentation.Features.Media;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Navigation;
using System.ComponentModel;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Storage;

namespace CaptureTool.Presentation.Windows.WinUI.Xaml.Pages;

public sealed partial class AudioEditPage : AudioEditPageBase
{
    private static readonly TimeSpan WaveformUpdateInterval = TimeSpan.FromMilliseconds(50);

    private readonly ILogService _logService;
    private MediaPlayer? _mediaPlayer;
    private string? _currentAudioPath;
    private TimeSpan _audioDuration;
    private Guid _mediaSourceId;
    private long _mediaRequestVersion;
    private MediaSource? _mediaSource;
    private DispatcherQueueTimer? _waveformTimer;
    private TimeSpan? _resumePosition;
    private bool _isMediaPlaybackSuspended;
    private bool _mediaAtEnd;

    public AudioEditPage()
    {
        InitializeComponent();
        DetailsHost.ToggleControl = DetailsToggle;
        DetailsHost.FileRenamed = ViewModel.ApplyCaptureRename;
        DetailsHost.Navigate = passage =>
        {
            if (!ViewModel.IsMediaReady || _mediaPlayer == null || passage.SelectedLocation?.Time is not { } time || time > _audioDuration) return false;
            Waveform.AbandonInteraction();
            _mediaAtEnd = false;
            _mediaPlayer.Pause();
            _mediaPlayer.PlaybackSession.Position = time;
            ReportPosition(_mediaPlayer.PlaybackSession.Position);
            return true;
        };
        _logService = App.Current.ServiceProvider.GetService<ILogService>();
        _mediaPlayer = CreateMediaPlayer();
        AudioPlayer.SetMediaPlayer(_mediaPlayer);
        AudioPlayer.Loaded += AudioPlayer_Loaded;
        AudioPlayer.Unloaded += AudioPlayer_Unloaded;
    }

    private MediaPlayer CreateMediaPlayer()
    {
        var mediaPlayer = new MediaPlayer();
        mediaPlayer.MediaOpened += MediaPlayer_MediaOpened;
        mediaPlayer.MediaEnded += MediaPlayer_MediaEnded;
        mediaPlayer.MediaFailed += MediaPlayer_MediaFailed;
        mediaPlayer.PlaybackSession.PositionChanged += PlaybackSession_PositionChanged;
        mediaPlayer.PlaybackSession.PlaybackStateChanged += PlaybackSession_PlaybackStateChanged;
        mediaPlayer.PlaybackSession.SeekCompleted += PlaybackSession_SeekCompleted;
        return mediaPlayer;
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        ViewModel.CancelSave();
        _isMediaPlaybackSuspended = false;
        _resumePosition = null;
        PauseMediaPlayer();
        base.OnNavigatedFrom(e);
    }

    public void SuspendMediaPlayback()
    {
        if (_mediaPlayer is null)
        {
            return;
        }

        _resumePosition = _mediaPlayer.PlaybackSession.Position;
        _isMediaPlaybackSuspended = true;
        StopAndClearMediaPlayer();
    }

    public void ResumeMediaPlayback()
    {
        if (!_isMediaPlaybackSuspended)
        {
            return;
        }

        _isMediaPlaybackSuspended = false;
        ViewModel.ReloadMedia();
        TryInitializeAudio();
    }

    private void AudioPlayer_Unloaded(object sender, RoutedEventArgs e)
    {
        ViewModel.PropertyChanged -= ViewModel_PropertyChanged;
        ViewModel.Waveform.PropertyChanged -= Waveform_PropertyChanged;
        AudioPlayer.SetMediaPlayer(null);
        StopAndClearMediaPlayer();
        DisposeWaveformTimer();
        DisposeMediaPlayer();
        _mediaPlayer = null;
    }

    private void PauseMediaPlayer()
    {
        Waveform.AbandonInteraction();
        _mediaRequestVersion++;
        ViewModel.Waveform.CancelPreparation();
        StopWaveformTimer();
        _currentAudioPath = null;
        _mediaPlayer?.Pause();
    }

    private void StopAndClearMediaPlayer()
    {
        PauseMediaPlayer();

        if (_mediaPlayer is null)
        {
            return;
        }

        _mediaPlayer.Source = null;
        _mediaSource?.Dispose();
        _mediaSource = null;
    }

    private void DisposeMediaPlayer()
    {
        if (_mediaPlayer is null)
        {
            return;
        }

        _mediaPlayer.MediaOpened -= MediaPlayer_MediaOpened;
        _mediaPlayer.MediaEnded -= MediaPlayer_MediaEnded;
        _mediaPlayer.MediaFailed -= MediaPlayer_MediaFailed;
        _mediaPlayer.PlaybackSession.PositionChanged -= PlaybackSession_PositionChanged;
        _mediaPlayer.PlaybackSession.PlaybackStateChanged -= PlaybackSession_PlaybackStateChanged;
        _mediaPlayer.PlaybackSession.SeekCompleted -= PlaybackSession_SeekCompleted;
        _mediaPlayer.Source = null;
        _mediaPlayer.Dispose();
        _mediaSource?.Dispose();
        _mediaSource = null;
    }

    private void AudioPlayer_Loaded(object sender, RoutedEventArgs e)
    {
        TryInitializeAudio();
        ViewModel.PropertyChanged += ViewModel_PropertyChanged;
        ViewModel.Waveform.PropertyChanged += Waveform_PropertyChanged;
    }

    private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AudioEditPageViewModel.AudioPath) ||
            e.PropertyName == nameof(AudioEditPageViewModel.IsAudioReady) ||
            e.PropertyName == nameof(AudioEditPageViewModel.MediaLoadState))
        {
            TryInitializeAudio();
        }
    }

    private void Waveform_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        // A new source can arrive while media is already Loading, including at
        // the same path. In that case the page's other properties do not change.
        if (e.PropertyName == nameof(AudioWaveformSessionViewModel.State) &&
            _mediaSourceId != ViewModel.Waveform.State.SourceId)
        {
            TryInitializeAudio();
        }
    }

    private bool TryInitializeAudio()
    {
        if (!_isMediaPlaybackSuspended && !string.IsNullOrEmpty(ViewModel.AudioPath) &&
            ViewModel.IsAudioReady &&
            ViewModel.MediaLoadState == MediaLoadState.Loading)
        {
            if (_mediaSourceId == ViewModel.Waveform.State.SourceId &&
                string.Equals(_currentAudioPath, ViewModel.AudioPath, StringComparison.OrdinalIgnoreCase)) return true;
            _ = InitializeAudioAsync(ViewModel.AudioPath);
            return true;
        }

        return false;
    }

    private async Task InitializeAudioAsync(string filePath)
    {
        long request = ++_mediaRequestVersion;
        Guid sourceId = ViewModel.Waveform.State.SourceId;
        _currentAudioPath = filePath;
        _mediaSourceId = sourceId;
        try
        {
            // Each open gets its own player, so already-queued events from a previous
            // source (including the same path) cannot confirm the new timeline.
            AudioPlayer.SetMediaPlayer(null);
            DisposeMediaPlayer();
            _mediaPlayer = CreateMediaPlayer();
            AudioPlayer.SetMediaPlayer(_mediaPlayer);
            _audioDuration = TimeSpan.Zero;
            _mediaAtEnd = false;
            StopWaveformTimer();
            ReportPosition(TimeSpan.Zero);

            StorageFile file = await StorageFile.GetFileFromPathAsync(filePath);
            if (request != _mediaRequestVersion || sourceId != ViewModel.Waveform.State.SourceId || _mediaPlayer is null) return;
            _mediaSource = MediaSource.CreateFromStorageFile(file);
            _mediaPlayer.Source = _mediaSource;
        }
        catch (Exception exception)
        {
            if (request != _mediaRequestVersion || sourceId != ViewModel.Waveform.State.SourceId) return;
            _currentAudioPath = null;
            _logService.LogException(exception, "Failed to initialize audio playback.");
            ViewModel.ReportMediaFailed(MediaFailureCategory.FileUnavailable);
        }
    }

    private void MediaPlayer_MediaOpened(MediaPlayer sender, object args)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            if (!IsCurrentPlayer(sender)) return;
            _audioDuration = sender.PlaybackSession.NaturalDuration;
            ViewModel.ReportMediaOpened(_audioDuration, sender.PlaybackSession.Position,
                sender.PlaybackSession.PlaybackState == MediaPlaybackState.Playing);
            DetailsHost.EndSeconds = _audioDuration.TotalSeconds;
            if (_resumePosition is { } resumePosition)
            {
                sender.PlaybackSession.Position = _audioDuration > TimeSpan.Zero && resumePosition < _audioDuration
                    ? resumePosition
                    : TimeSpan.Zero;
                _resumePosition = null;
            }

            ReportPosition(sender.PlaybackSession.Position);
            UpdateWaveformTimer(sender.PlaybackSession);
        });
    }

    private void MediaPlayer_MediaFailed(MediaPlayer sender, MediaPlayerFailedEventArgs args)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            if (!IsCurrentPlayer(sender)) return;
            _currentAudioPath = null;
            StopWaveformTimer();
            _logService.LogWarning($"Audio playback failed ({args.Error}): {args.ErrorMessage}");
            MediaFailureCategory category = args.Error == MediaPlayerError.SourceNotSupported
                ? MediaFailureCategory.Unsupported
                : MediaFailureCategory.Playback;
            ViewModel.ReportMediaFailed(category);
        });
    }

    private void MediaPlayer_MediaEnded(MediaPlayer sender, object args)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            if (!IsCurrentPlayer(sender)) return;
            _mediaAtEnd = true;
            StopWaveformTimer();
            ReportPosition(_audioDuration);
        });
    }

    private void PlaybackSession_PositionChanged(MediaPlaybackSession sender, object args)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            if (!IsCurrentSession(sender)) return;
            ReportPosition(sender.Position);
        });
    }

    private void PlaybackSession_PlaybackStateChanged(MediaPlaybackSession sender, object args)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            if (!IsCurrentSession(sender)) return;
            if (sender.PlaybackState == MediaPlaybackState.Playing) _mediaAtEnd = false;
            ReportPosition(sender.Position);
            UpdateWaveformTimer(sender);
        });
    }

    private bool IsCurrentPlayer(MediaPlayer player)
        => !_isMediaPlaybackSuspended && _currentAudioPath is not null && ReferenceEquals(_mediaPlayer, player) &&
            _mediaSourceId == ViewModel.Waveform.State.SourceId;

    private bool IsCurrentSession(MediaPlaybackSession session)
        => _mediaPlayer is { } player && IsCurrentPlayer(player) && ReferenceEquals(player.PlaybackSession, session);

    private void PlaybackSession_SeekCompleted(MediaPlaybackSession sender, object args)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            if (IsCurrentSession(sender)) ReportPosition(sender.Position);
        });
    }

    private void Waveform_NavigationRequested(object? sender, AudioWaveformNavigationIntent intent)
    {
        if (_mediaPlayer is not { } player || !IsCurrentPlayer(player) || intent.SourceId != _mediaSourceId ||
            !ViewModel.Waveform.State.CanSeek || !player.PlaybackSession.CanSeek) return;
        if (intent.Kind == AudioWaveformNavigationKind.BeginPreview)
        {
            player.Pause();
        }
        else
        {
            _mediaAtEnd = false;
            player.PlaybackSession.Position = intent.Position;
            if (intent.ShouldPlay) player.Play();
            else player.Pause();
        }
        // Read the media clock rather than publishing the requested seek as if
        // it had completed. PositionChanged/SeekCompleted confirm later results.
        ReportPosition(player.PlaybackSession.Position);
    }

    private void WaveformTimer_Tick(DispatcherQueueTimer sender, object args)
    {
        if (_mediaPlayer is null || !IsCurrentPlayer(_mediaPlayer))
        {
            StopWaveformTimer();
            return;
        }

        ReportPosition(_mediaPlayer.PlaybackSession.Position);
    }

    private void ReportPosition(TimeSpan position)
    {
        if (_mediaPlayer is { } player && IsCurrentPlayer(player) && ViewModel.IsMediaReady)
        {
            if (_mediaAtEnd && player.PlaybackSession.PlaybackState != MediaPlaybackState.Playing) position = _audioDuration;
            ViewModel.Waveform.ReportMedia(_mediaSourceId, _audioDuration > TimeSpan.Zero ? _audioDuration : null, position,
                player.PlaybackSession.PlaybackState == MediaPlaybackState.Playing ? AudioWaveformMediaState.Playing : AudioWaveformMediaState.Paused);
        }
    }

    private void UpdateWaveformTimer(MediaPlaybackSession playbackSession)
    {
        if (playbackSession.PlaybackState == MediaPlaybackState.Playing)
        {
            StartWaveformTimer();
        }
        else
        {
            StopWaveformTimer();
        }
    }

    private void StartWaveformTimer()
    {
        _waveformTimer ??= CreateWaveformTimer();

        if (!_waveformTimer.IsRunning)
        {
            _waveformTimer.Start();
        }
    }

    private void StopWaveformTimer()
    {
        _waveformTimer?.Stop();
    }

    private DispatcherQueueTimer CreateWaveformTimer()
    {
        DispatcherQueueTimer timer = DispatcherQueue.CreateTimer();
        timer.Interval = WaveformUpdateInterval;
        timer.IsRepeating = true;
        timer.Tick += WaveformTimer_Tick;
        return timer;
    }

    private void DisposeWaveformTimer()
    {
        if (_waveformTimer is null)
        {
            return;
        }

        _waveformTimer.Stop();
        _waveformTimer.Tick -= WaveformTimer_Tick;
        _waveformTimer = null;
    }

}
