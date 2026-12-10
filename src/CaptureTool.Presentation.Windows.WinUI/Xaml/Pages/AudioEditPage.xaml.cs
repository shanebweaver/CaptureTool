using CaptureTool.Application.Abstractions.Logging;
using CaptureTool.Presentation.Features.Audio;
using CaptureTool.Presentation.Features.AudioEdit;
using CaptureTool.Presentation.Features.Media;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using System.ComponentModel;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Storage;

namespace CaptureTool.Presentation.Windows.WinUI.Xaml.Pages;

public sealed partial class AudioEditPage : AudioEditPageBase
{
    private const double WaveformBarDefaultSpacing = 4;
    private const double WaveformBarMinWidth = 2;
    private const double WaveformBarMinSpacing = 1;
    private const double WaveformDefaultSurfaceHeight = 140;
    private const double WaveformDefaultMaxBarHeight = 132;
    private const double WaveformPlayheadScrollMargin = 24;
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
    private XamlRoot? _waveformXamlRoot;
    private double _waveformRasterizationScale = 1;

    public AudioEditPage()
    {
        InitializeComponent();
        DetailsHost.ToggleControl = DetailsToggle;
        DetailsHost.FileRenamed = ViewModel.ApplyCaptureRename;
        DetailsHost.Navigate = passage =>
        {
            if (!ViewModel.IsMediaReady || _mediaPlayer == null || passage.SelectedLocation?.Time is not { } time || time > _audioDuration) return false;
            _mediaPlayer.Pause();
            _mediaPlayer.PlaybackSession.Position = time;
            UpdateWaveformPlayhead(time, scrollIntoView: true);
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
        return mediaPlayer;
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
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
        _waveformXamlRoot?.Changed -= WaveformXamlRoot_Changed;
        _waveformXamlRoot = null;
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
        _mediaPlayer.Source = null;
        _mediaPlayer.Dispose();
        _mediaSource?.Dispose();
        _mediaSource = null;
    }

    private void AudioPlayer_Loaded(object sender, RoutedEventArgs e)
    {
        _waveformXamlRoot?.Changed -= WaveformXamlRoot_Changed;
        _waveformXamlRoot = XamlRoot;
        if (_waveformXamlRoot is not null)
        {
            _waveformRasterizationScale = _waveformXamlRoot.RasterizationScale;
            _waveformXamlRoot.Changed += WaveformXamlRoot_Changed;
        }

        TryInitializeAudio();
        ViewModel.PropertyChanged += ViewModel_PropertyChanged;
        ViewModel.Waveform.PropertyChanged += Waveform_PropertyChanged;
    }

    private void WaveformXamlRoot_Changed(XamlRoot sender, XamlRootChangedEventArgs args)
    {
        if (sender.RasterizationScale == _waveformRasterizationScale)
        {
            return;
        }

        _waveformRasterizationScale = sender.RasterizationScale;
        UpdateWaveformSizing();
        UpdateWaveformPlayhead(_mediaPlayer?.PlaybackSession.Position ?? TimeSpan.Zero);
    }

    private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AudioEditPageViewModel.WaveformBars))
        {
            UpdateWaveformSizing();
            UpdateWaveformPlayhead(_mediaPlayer?.PlaybackSession.Position ?? TimeSpan.Zero);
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
            StopWaveformTimer();
            UpdateWaveformSizing();
            WaveformScrollViewer.ChangeView(0, null, null, true);
            UpdateWaveformPlayhead(TimeSpan.Zero);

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
            bool shouldScrollToResumePosition = _resumePosition is not null;
            if (_resumePosition is { } resumePosition)
            {
                sender.PlaybackSession.Position = _audioDuration > TimeSpan.Zero && resumePosition < _audioDuration
                    ? resumePosition
                    : TimeSpan.Zero;
                _resumePosition = null;
            }

            UpdateWaveformPlayhead(sender.PlaybackSession.Position, scrollIntoView: shouldScrollToResumePosition);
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
            StopWaveformTimer();
            UpdateWaveformPlayhead(GetAudioDuration(), scrollIntoView: true);
        });
    }

    private void PlaybackSession_PositionChanged(MediaPlaybackSession sender, object args)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            if (!IsCurrentSession(sender)) return;
            UpdateWaveformPlayhead(sender.Position, scrollIntoView: sender.PlaybackState == MediaPlaybackState.Playing);
        });
    }

    private void PlaybackSession_PlaybackStateChanged(MediaPlaybackSession sender, object args)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            if (!IsCurrentSession(sender)) return;
            UpdateWaveformPlayhead(sender.Position);
            UpdateWaveformTimer(sender);
        });
    }

    private bool IsCurrentPlayer(MediaPlayer player)
        => !_isMediaPlaybackSuspended && _currentAudioPath is not null && ReferenceEquals(_mediaPlayer, player) &&
            _mediaSourceId == ViewModel.Waveform.State.SourceId;

    private bool IsCurrentSession(MediaPlaybackSession session)
        => _mediaPlayer is { } player && IsCurrentPlayer(player) && ReferenceEquals(player.PlaybackSession, session);

    private void WaveformTimer_Tick(DispatcherQueueTimer sender, object args)
    {
        if (_mediaPlayer is null || !IsCurrentPlayer(_mediaPlayer))
        {
            StopWaveformTimer();
            return;
        }

        UpdateWaveformPlayhead(_mediaPlayer.PlaybackSession.Position, scrollIntoView: true);
    }

    private void WaveformSurface_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateWaveformSizing();
        TimeSpan position = _mediaPlayer?.PlaybackSession.Position ?? TimeSpan.Zero;
        UpdateWaveformPlayhead(position);
        DispatcherQueue.TryEnqueue(() => UpdateWaveformPlayhead(_mediaPlayer?.PlaybackSession.Position ?? position));
    }

    private void WaveformBarsRepeater_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateWaveformPlayhead(_mediaPlayer?.PlaybackSession.Position ?? TimeSpan.Zero);
    }

    private void UpdateWaveformSizing()
    {
        int barCount = ViewModel.WaveformBars.Count;
        if (barCount == 0)
        {
            SetWaveformTrackSize(GetWaveformSizing(barCount).TrackWidth);
            return;
        }

        WaveformSizing sizing = GetWaveformSizing(barCount);
        double maxBarHeight = GetWaveformMaxBarHeight();

        SetWaveformTrackSize(sizing.TrackWidth);

        if (WaveformBarsRepeater.Layout is StackLayout layout)
        {
            layout.Spacing = sizing.Spacing;
        }

        foreach (var bar in ViewModel.WaveformBars)
        {
            bar.Width = sizing.BarWidth;
            bar.Height = bar.Level * maxBarHeight;
        }
    }

    private void SetWaveformTrackSize(double trackWidth)
    {
        double surfaceWidth = Math.Max(0, WaveformSurface.ActualWidth);
        double surfaceHeight = WaveformSurface.ActualHeight > 0
            ? WaveformSurface.ActualHeight
            : WaveformDefaultSurfaceHeight;

        WaveformScrollContent.Width = Math.Max(surfaceWidth, trackWidth);
        WaveformScrollContent.Height = surfaceHeight;
        WaveformTrack.Width = trackWidth;
        WaveformTrack.Height = surfaceHeight;
        WaveformBarsRepeater.Width = trackWidth;
        WaveformBarsRepeater.Height = surfaceHeight;
    }

    private double GetWaveformMaxBarHeight()
    {
        double surfaceHeight = WaveformSurface.ActualHeight;
        if (surfaceHeight <= 0)
        {
            return WaveformDefaultMaxBarHeight;
        }

        return surfaceHeight * (WaveformDefaultMaxBarHeight / WaveformDefaultSurfaceHeight);
    }

    private void WaveformSurface_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        TimeSpan duration = GetAudioDuration();
        if (_mediaPlayer is null || !ViewModel.Waveform.State.CanSeek || duration <= TimeSpan.Zero || WaveformSurface.ActualWidth <= 0)
        {
            return;
        }

        double trackWidth = GetWaveformTrackWidth();
        if (trackWidth <= 0)
        {
            return;
        }

        double pointerX = e.GetCurrentPoint(WaveformTrack).Position.X;
        double progress = Math.Clamp(pointerX / trackWidth, 0, 1);
        TimeSpan position = TimeSpan.FromTicks((long)(duration.Ticks * progress));
        _mediaPlayer.PlaybackSession.Position = position;
        UpdateWaveformPlayhead(position, scrollIntoView: true);
    }

    private void UpdateWaveformPlayhead(TimeSpan position, bool scrollIntoView = false)
    {
        TimeSpan duration = GetAudioDuration();
        if (_mediaPlayer is { } player && IsCurrentPlayer(player) && ViewModel.IsMediaReady)
        {
            ViewModel.Waveform.ReportMedia(_mediaSourceId, duration > TimeSpan.Zero ? duration : null, position,
                player.PlaybackSession.PlaybackState == MediaPlaybackState.Playing ? AudioWaveformMediaState.Playing : AudioWaveformMediaState.Paused);
        }
        double progress = duration > TimeSpan.Zero
            ? Math.Clamp(position.TotalMilliseconds / duration.TotalMilliseconds, 0, 1)
            : 0;

        double trackWidth = Math.Max(0, GetWaveformTrackWidth() - WaveformPlayhead.ActualWidth);
        double playheadX = trackWidth * progress;
        WaveformPlayheadTransform.X = playheadX;

        if (scrollIntoView)
        {
            ScrollWaveformPlayheadIntoView(playheadX);
        }
    }

    private double GetWaveformTrackWidth()
    {
        double width = WaveformTrack.Width;
        if (!double.IsNaN(width) && width > 0)
        {
            return width;
        }

        return GetWaveformSizing(ViewModel.WaveformBars.Count).TrackWidth;
    }

    private void ScrollWaveformPlayheadIntoView(double playheadX)
    {
        double viewportWidth = WaveformScrollViewer.ViewportWidth;
        if (viewportWidth <= 0 || WaveformScrollViewer.ScrollableWidth <= 0)
        {
            return;
        }

        double trackLeft = Math.Max(0, (WaveformScrollContent.Width - GetWaveformTrackWidth()) / 2);
        double contentPlayheadX = trackLeft + playheadX;
        double viewportLeft = WaveformScrollViewer.HorizontalOffset;
        double viewportRight = viewportLeft + viewportWidth;

        if (contentPlayheadX < viewportLeft + WaveformPlayheadScrollMargin)
        {
            double targetOffset = Math.Max(0, contentPlayheadX - WaveformPlayheadScrollMargin);
            WaveformScrollViewer.ChangeView(targetOffset, null, null, true);
        }
        else if (contentPlayheadX > viewportRight - WaveformPlayheadScrollMargin)
        {
            double targetOffset = Math.Min(
                WaveformScrollViewer.ScrollableWidth,
                contentPlayheadX - viewportWidth + WaveformPlayheadScrollMargin);
            WaveformScrollViewer.ChangeView(targetOffset, null, null, true);
        }
    }

    private WaveformSizing GetWaveformSizing(int barCount)
    {
        if (barCount <= 0)
        {
            double width = Math.Max(0, WaveformSurface.ActualWidth);
            return new WaveformSizing(AudioWaveformBarViewModel.DefaultWidth, WaveformBarDefaultSpacing, width);
        }

        double naturalWidth = GetWaveformWidth(
            barCount,
            AudioWaveformBarViewModel.DefaultWidth,
            WaveformBarDefaultSpacing);
        double availableWidth = Math.Max(0, WaveformSurface.ActualWidth);
        double scale = naturalWidth > 0 && availableWidth > 0
            ? Math.Min(1, availableWidth / naturalWidth)
            : 1;

        double barWidth = Math.Max(WaveformBarMinWidth, AudioWaveformBarViewModel.DefaultWidth * scale);
        double spacing = Math.Max(WaveformBarMinSpacing, WaveformBarDefaultSpacing * scale);

        // XAML measures each bar on the physical-pixel grid. Computing the track
        // from unsnapped widths accumulates that rounding error across every bar,
        // while the playhead still follows the shorter calculated track. Use one
        // pixel-aligned pitch for the rendered bars, track, playhead, and hit testing.
        double rasterizationScale = XamlRoot?.RasterizationScale ?? 1;
        barWidth = Math.Max(1, Math.Round(barWidth * rasterizationScale, MidpointRounding.AwayFromZero)) / rasterizationScale;
        spacing = Math.Max(1, Math.Round(spacing * rasterizationScale, MidpointRounding.AwayFromZero)) / rasterizationScale;
        double trackWidth = GetWaveformWidth(barCount, barWidth, spacing);

        return new WaveformSizing(barWidth, spacing, trackWidth);
    }

    private static double GetWaveformWidth(int barCount, double barWidth, double spacing)
    {
        if (barCount <= 0)
        {
            return 0;
        }

        return (barCount * barWidth) + ((barCount - 1) * spacing);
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

    private TimeSpan GetAudioDuration() => _audioDuration;

    private readonly record struct WaveformSizing(double BarWidth, double Spacing, double TrackWidth);

}
