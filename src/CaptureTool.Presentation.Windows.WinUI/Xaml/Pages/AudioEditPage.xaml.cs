using CaptureTool.Application.Abstractions.Edit.Audio.SaveAudioFile;
using CaptureTool.Application.Abstractions.Logging;
using CaptureTool.Application.Abstractions.Storage;
using CaptureTool.Domain.Audio;
using CaptureTool.Domain.Capture;
using CaptureTool.Presentation.Features.Audio;
using CaptureTool.Presentation.Features.AudioEdit;
using CaptureTool.Presentation.Features.Media;
using CaptureTool.Presentation.Windows.WinUI.Xaml.Controls;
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
    private readonly IAudioExportService _exporter;
    private readonly IScratchArtifactStore _scratch;
    private readonly FloatingToolbarAnimator _toolbars = new();
    private MediaPlayer? _mediaPlayer;
    private string? _currentAudioPath;
    private Guid _mediaSourceId;
    private CancellationTokenSource? _pendingOpen;
    private string? _previewPath;
    private double _volume = 1;
    private bool _muted;
    private MediaSource? _mediaSource;
    private DispatcherQueueTimer? _waveformTimer;
    private TimeSpan? _resumePosition;
    private bool _isMediaPlaybackSuspended;
    private bool _mediaAtEnd;

    public AudioEditPage()
    {
        InitializeComponent();
        DetailsHost.ToggleControl = DetailsToggle;
        DetailsHost.ActivateMode = () =>
        {
            if (ViewModel.IsInTrimMode) ViewModel.ToggleTrimModeCommand.Execute(null);
        };
        DetailsHost.FileRenamed = ViewModel.ApplyCaptureRename;
        DetailsHost.Navigate = passage =>
        {
            if (!ViewModel.IsMediaReady || passage.SelectedLocation?.Time is not { } time ||
                time < ViewModel.TrimStart || time > ViewModel.TrimEnd) return false;
            Waveform.AbandonInteraction();
            return Seek(time, play: false);
        };
        _logService = App.Current.ServiceProvider.GetService<ILogService>();
        _exporter = App.Current.ServiceProvider.GetService<IAudioExportService>();
        _scratch = App.Current.ServiceProvider.GetService<IScratchArtifactStore>();
        AudioPlayer.Loaded += AudioPlayer_Loaded;
        AudioPlayer.Unloaded += AudioPlayer_Unloaded;
    }

    private MediaPlayer CreateMediaPlayer()
    {
        var mediaPlayer = new MediaPlayer { AutoPlay = false, IsMuted = _muted, Volume = _volume };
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
        if (_isMediaPlaybackSuspended) return;
        _resumePosition ??= ViewModel.Waveform.State.Position;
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
        _toolbars.StopAll();
        ViewModel.PropertyChanged -= ViewModel_PropertyChanged;
        ViewModel.Waveform.PropertyChanged -= Waveform_PropertyChanged;
        StopAndClearMediaPlayer();
        DisposeWaveformTimer();
    }

    private void PauseMediaPlayer()
    {
        Waveform.AbandonInteraction();
        _pendingOpen?.Cancel();
        ViewModel.Waveform.CancelPreparation();
        StopWaveformTimer();
        _currentAudioPath = null;
        _mediaPlayer?.Pause();
    }

    private void StopAndClearMediaPlayer()
    {
        PauseMediaPlayer();

        AudioPlayer.SetMediaPlayer(null);
        DisposeMediaPlayer();
    }

    private void DisposeMediaPlayer()
    {
        if (_mediaPlayer is null)
        {
            return;
        }

        _muted = _mediaPlayer.IsMuted;
        _volume = _mediaPlayer.Volume;
        _mediaPlayer.MediaOpened -= MediaPlayer_MediaOpened;
        _mediaPlayer.MediaEnded -= MediaPlayer_MediaEnded;
        _mediaPlayer.MediaFailed -= MediaPlayer_MediaFailed;
        _mediaPlayer.PlaybackSession.PositionChanged -= PlaybackSession_PositionChanged;
        _mediaPlayer.PlaybackSession.PlaybackStateChanged -= PlaybackSession_PlaybackStateChanged;
        _mediaPlayer.PlaybackSession.SeekCompleted -= PlaybackSession_SeekCompleted;
        _mediaPlayer.Source = null;
        _mediaPlayer.Dispose();
        _mediaPlayer = null;
        _mediaSource?.Dispose();
        _mediaSource = null;
        if (_previewPath != null) _scratch.DeleteArtifact(_previewPath);
        _previewPath = null;
    }

    private void AudioPlayer_Loaded(object sender, RoutedEventArgs e)
    {
        _toolbars.SetVisible(TrimToolbarHost, ViewModel.IsInTrimMode);
        TryInitializeAudio();
        ViewModel.PropertyChanged += ViewModel_PropertyChanged;
        ViewModel.Waveform.PropertyChanged += Waveform_PropertyChanged;
    }

    private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AudioEditPageViewModel.AudioDuration)) PositionTrimHandles();
        if (e.PropertyName == nameof(AudioEditPageViewModel.IsInTrimMode))
        {
            _toolbars.Animate(TrimToolbarHost, ViewModel.IsInTrimMode);
            if (ViewModel.IsInTrimMode)
            {
                DetailsHost.IsPaneOpen = false;
                PositionTrimHandles();
            }
        }
        if (e.PropertyName == nameof(AudioEditPageViewModel.Trim))
        {
            PositionTrimHandles();
            if (ViewModel.IsMediaReady && !_isMediaPlaybackSuspended && ViewModel.AudioPath is { } path)
            {
                Waveform.AbandonInteraction();
                _resumePosition = null;
                _ = InitializeAudioAsync(path, ViewModel.Trim);
            }
        }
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

    private async Task InitializeAudioAsync(string filePath, AudioTrimRange? trim = null)
    {
        _pendingOpen?.Cancel();
        using var request = new CancellationTokenSource();
        _pendingOpen = request;
        string? preview = null;
        Guid sourceId = ViewModel.Waveform.State.SourceId;
        _currentAudioPath = filePath;
        _mediaSourceId = sourceId;
        try
        {
            // Each open gets its own player, so already-queued events from a previous
            // source (including the same path) cannot confirm the new timeline.
            AudioPlayer.IsEnabled = false;
            PreviewError.IsOpen = false;
            PreviewLoading.Visibility = Visibility.Collapsed;
            if (_mediaPlayer != null)
            {
                AudioPlayer.SetMediaPlayer(null);
                DisposeMediaPlayer();
            }
            _mediaAtEnd = false;
            StopWaveformTimer();
            if (ViewModel.IsMediaReady)
                ViewModel.Waveform.ReportMedia(sourceId, ViewModel.AudioDuration, _resumePosition ?? ViewModel.TrimStart, AudioWaveformMediaState.Paused);

            if (trim != null)
            {
                // Coalesce handle movement. A bounded PCM source prevents playback
                // beyond either cut, even while the UI thread is busy.
                await Task.Delay(150, request.Token);
                PreviewLoading.Visibility = Visibility.Visible;
                preview = _scratch.CreateLeasedArtifactPath("audio-trim-preview", ".wav");
                await _exporter.ExportAsync(filePath, null, new(preview, AudioFileFormat.Wav), null, request.Token, trim);
            }

            request.Token.ThrowIfCancellationRequested();
            StorageFile file = await StorageFile.GetFileFromPathAsync(preview ?? filePath).AsTask(request.Token);
            if (request.IsCancellationRequested || sourceId != ViewModel.Waveform.State.SourceId) return;
            _mediaPlayer = CreateMediaPlayer();
            _previewPath = preview;
            preview = null;
            _mediaSource = MediaSource.CreateFromStorageFile(file);
            AudioPlayer.SetMediaPlayer(_mediaPlayer);
            _mediaPlayer.Source = _mediaSource;
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception exception)
        {
            if (request.IsCancellationRequested || sourceId != ViewModel.Waveform.State.SourceId) return;
            _logService.LogException(exception, "Failed to initialize audio playback.");
            PlaybackFailed(MediaFailureCategory.FileUnavailable, trim != null);
        }
        finally
        {
            if (_pendingOpen == request) _pendingOpen = null;
            if (preview != null) _scratch.DeleteArtifact(preview);
        }
    }

    private void MediaPlayer_MediaOpened(MediaPlayer sender, object args)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            if (!IsCurrentPlayer(sender)) return;
            if (_previewPath == null)
            {
                ViewModel.ReportMediaOpened(sender.PlaybackSession.NaturalDuration);
                // On resume, validate the selection against the reopened original first.
                if (ViewModel.Trim is { } trim)
                {
                    _ = InitializeAudioAsync(_currentAudioPath!, trim);
                    return;
                }
            }

            PreviewLoading.Visibility = Visibility.Collapsed;
            AudioPlayer.IsEnabled = true;
            if (_resumePosition is { } resume && resume >= ViewModel.TrimStart && resume <= ViewModel.TrimEnd)
                sender.PlaybackSession.Position = resume - ViewModel.TrimStart;
            _resumePosition = null;
            ReportPosition(sender.PlaybackSession.Position);
            UpdateWaveformTimer(sender.PlaybackSession);
        });
    }

    private void MediaPlayer_MediaFailed(MediaPlayer sender, MediaPlayerFailedEventArgs args)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            if (!IsCurrentPlayer(sender)) return;
            _logService.LogWarning($"Audio playback failed ({args.Error}): {args.ErrorMessage}");
            MediaFailureCategory category = args.Error == MediaPlayerError.SourceNotSupported
                ? MediaFailureCategory.Unsupported
                : MediaFailureCategory.Playback;
            PlaybackFailed(category, _previewPath != null);
        });
    }

    private void PlaybackFailed(MediaFailureCategory category, bool preview)
    {
        _currentAudioPath = null;
        StopWaveformTimer();
        AudioPlayer.SetMediaPlayer(null);
        DisposeMediaPlayer();
        PreviewLoading.Visibility = Visibility.Collapsed;
        if (preview) PreviewError.IsOpen = true;
        else ViewModel.ReportMediaFailed(category);
    }

    private void RetryPreview_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.AudioPath is { } path && ViewModel.Trim is { } trim)
            _ = InitializeAudioAsync(path, trim);
    }

    private void MediaPlayer_MediaEnded(MediaPlayer sender, object args)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            if (!IsCurrentPlayer(sender)) return;
            _mediaAtEnd = true;
            StopWaveformTimer();
            ReportPosition(ViewModel.TrimEnd);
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
        if (intent.SourceId != _mediaSourceId || !ViewModel.Waveform.State.CanSeek) return;
        if (intent.Kind == AudioWaveformNavigationKind.BeginPreview)
        {
            _mediaPlayer?.Pause();
            return;
        }
        Seek(intent.Position, intent.ShouldPlay);
    }

    private bool Seek(TimeSpan position, bool play)
    {
        if (_isMediaPlaybackSuspended || _currentAudioPath == null) return false;
        if (!AudioPlayer.IsEnabled)
        {
            _resumePosition = position;
            return true;
        }
        if (_mediaPlayer is not { } player || !IsCurrentPlayer(player) || !player.PlaybackSession.CanSeek) return false;
        _mediaAtEnd = false;
        player.PlaybackSession.Position = position - ViewModel.TrimStart;
        if (play) player.Play();
        else player.Pause();
        // Read the media clock rather than publishing the requested seek as if
        // it had completed. PositionChanged/SeekCompleted confirm later results.
        ReportPosition(player.PlaybackSession.Position);
        return true;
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
        if (_mediaPlayer is { } player && IsCurrentPlayer(player) && ViewModel.IsMediaReady && AudioPlayer.IsEnabled)
        {
            bool playing = player.PlaybackSession.PlaybackState == MediaPlaybackState.Playing;
            position = _mediaAtEnd ? ViewModel.TrimEnd : ViewModel.TrimStart + position;
            ViewModel.Waveform.ReportMedia(_mediaSourceId, ViewModel.AudioDuration > TimeSpan.Zero ? ViewModel.AudioDuration : null, position,
                playing && !_mediaAtEnd ? AudioWaveformMediaState.Playing : AudioWaveformMediaState.Paused);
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
