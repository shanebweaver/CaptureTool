using CaptureTool.Application.Abstractions.Logging;
using CaptureTool.Application.Abstractions.Media;
using CaptureTool.Application.Abstractions.Storage;
using CaptureTool.Presentation.Features.Media;
using CaptureTool.Presentation.Features.VideoEdit;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Navigation;
using System.ComponentModel;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Storage;

namespace CaptureTool.Presentation.Windows.WinUI.Xaml.Pages;

public sealed partial class VideoEditPage : VideoEditPageBase
{
    private readonly DispatcherTimer _boundedPlaybackTimer;
    private readonly ILogService _logService;
    private readonly IScratchArtifactStore _scratchArtifactStore;
    private readonly IVideoFileTrimmer _videoFileTrimmer;
    private MediaPlayer? _originalMediaPlayer;
    private MediaPlayer? _renderedTrimMediaPlayer;
    private string? _originalVideoPath;
    private string? _renderedTrimPreviewPath;
    private double? _renderedTrimPreviewStartSeconds;
    private double? _renderedTrimPreviewEndSeconds;
    private bool _hasLoadedOriginalDuration;
    private int _sourceVersion;
    private bool _isRenderedTrimPlayerActive;
    private bool _isUpdatingPlayheadFromMedia;
    private bool _isSyncingMediaPosition;
    private bool _isMediaPlaybackSuspended;
    private int _renderedTrimPreviewVersion;

    public VideoEditPage()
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
            if (!ViewModel.IsMediaReady || ActiveMediaPlayer == null || passage.SelectedLocation?.Time is not { } time ||
                time.TotalSeconds < ViewModel.TrimStartSeconds || time.TotalSeconds > ViewModel.TrimEndSeconds) return false;
            PauseTrimPreview();
            ViewModel.UpdatePlayhead(time.TotalSeconds);
            SyncMediaPositionToPlayhead();
            return true;
        };
        _logService = App.Current.ServiceProvider.GetService<ILogService>();
        _scratchArtifactStore = App.Current.ServiceProvider.GetService<IScratchArtifactStore>();
        _videoFileTrimmer = App.Current.ServiceProvider.GetService<IVideoFileTrimmer>();

        _originalMediaPlayer = CreateMediaPlayer();
        OriginalVideoPlayer.SetMediaPlayer(_originalMediaPlayer);

        _renderedTrimMediaPlayer = CreateMediaPlayer();
        RenderedTrimVideoPlayer.SetMediaPlayer(_renderedTrimMediaPlayer);

        OriginalVideoPlayer.Loaded += VideoPlayer_Loaded;
        OriginalVideoPlayer.Unloaded += VideoPlayer_Unloaded;

        _boundedPlaybackTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(50),
        };
        _boundedPlaybackTimer.Tick += BoundedPlaybackTimer_Tick;
    }

    private MediaPlayer CreateMediaPlayer()
    {
        var mediaPlayer = new MediaPlayer();
        mediaPlayer.MediaOpened += MediaPlayer_MediaOpened;
        mediaPlayer.MediaEnded += MediaPlayer_MediaEnded;
        mediaPlayer.MediaFailed += MediaPlayer_MediaFailed;
        mediaPlayer.PlaybackSession.PlaybackStateChanged += PlaybackSession_PlaybackStateChanged;
        mediaPlayer.PlaybackSession.PositionChanged += PlaybackSession_PositionChanged;
        return mediaPlayer;
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        ViewModel.ExportAudioCommand.Cancel();
        ViewModel.SaveFrameCommand.Cancel();
        _isMediaPlaybackSuspended = false;
        PauseMediaPlayers();
        base.OnNavigatedFrom(e);
    }

    public void SuspendMediaPlayback()
    {
        if (_isMediaPlaybackSuspended) return;
        _isMediaPlaybackSuspended = true;
        _sourceVersion++;
        StopAndClearMediaPlayers();
    }

    public void ResumeMediaPlayback()
    {
        if (!_isMediaPlaybackSuspended)
        {
            return;
        }

        // Reload raises MediaLoadState synchronously. Keep initialization gated until it returns.
        ViewModel.ReloadMedia();
        _isMediaPlaybackSuspended = false;
        TryInitializeVideo();
    }

    private void VideoPlayer_Unloaded(object sender, RoutedEventArgs e)
    {
        _sourceVersion++;
        ViewModel.PropertyChanged -= ViewModel_PropertyChanged;
        OriginalVideoPlayer.SetMediaPlayer(null);
        RenderedTrimVideoPlayer.SetMediaPlayer(null);
        StopAndClearMediaPlayers();
        DisposeMediaPlayer(ref _originalMediaPlayer);
        DisposeMediaPlayer(ref _renderedTrimMediaPlayer);
        DeleteRenderedTrimPreview();
    }

    private void PauseMediaPlayers()
    {
        _boundedPlaybackTimer.Stop();
        _originalMediaPlayer?.Pause();
        _renderedTrimMediaPlayer?.Pause();
        UpdateTrimPreviewPlayIcon(false);
    }

    private void StopAndClearMediaPlayers()
    {
        PauseMediaPlayers();
        PauseAndClearMediaPlayer(_originalMediaPlayer);
        PauseAndClearMediaPlayer(_renderedTrimMediaPlayer);
    }

    private static void PauseAndClearMediaPlayer(MediaPlayer? mediaPlayer)
    {
        if (mediaPlayer is null)
        {
            return;
        }

        mediaPlayer.Source = null;
    }

    private void DisposeMediaPlayer(ref MediaPlayer? mediaPlayer)
    {
        if (mediaPlayer is null)
        {
            return;
        }

        mediaPlayer.MediaOpened -= MediaPlayer_MediaOpened;
        mediaPlayer.MediaEnded -= MediaPlayer_MediaEnded;
        mediaPlayer.MediaFailed -= MediaPlayer_MediaFailed;
        mediaPlayer.PlaybackSession.PlaybackStateChanged -= PlaybackSession_PlaybackStateChanged;
        mediaPlayer.PlaybackSession.PositionChanged -= PlaybackSession_PositionChanged;
        mediaPlayer.Source = null;
        mediaPlayer.Dispose();
        mediaPlayer = null;
    }

    private void VideoPlayer_Loaded(object sender, RoutedEventArgs e)
    {
        TryInitializeVideo();
        ViewModel.PropertyChanged += ViewModel_PropertyChanged;
    }

    private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(VideoEditPageViewModel.VideoPath) ||
            e.PropertyName == nameof(VideoEditPageViewModel.IsVideoReady) ||
            e.PropertyName == nameof(VideoEditPageViewModel.MediaLoadState) ||
            e.PropertyName == nameof(VideoEditPageViewModel.IsFinalizingVideo))
        {
            TryInitializeVideo();
        }

        if (e.PropertyName == nameof(VideoEditPageViewModel.IsInTrimMode))
        {
            if (ViewModel.IsInTrimMode) DetailsHost.IsPaneOpen = false;
            else if (ViewModel.IsTrimmed && !IsRenderedTrimPreviewCurrent())
                ViewModel.UpdatePlayhead(ViewModel.TrimStartSeconds);
            _ = UpdateRenderedTrimPreviewAsync();
        }

        if (e.PropertyName == nameof(VideoEditPageViewModel.TrimStartSeconds) ||
            e.PropertyName == nameof(VideoEditPageViewModel.TrimEndSeconds))
        {
            _renderedTrimPreviewVersion++;
            DeleteRenderedTrimPreview();
            if (ViewModel.IsInTrimMode)
            {
                ShowOriginalPlayer();
            }
            SyncMediaPositionToPlayhead();
        }

        if (e.PropertyName == nameof(VideoEditPageViewModel.PlayheadSeconds))
        {
            SyncMediaPositionToPlayhead();
        }

        if (e.PropertyName == nameof(VideoEditPageViewModel.IsVideoSuperResolutionGenerating) &&
            ViewModel.IsVideoSuperResolutionGenerating)
        {
            PauseMediaPlayers();
        }
    }

    private bool TryInitializeVideo()
    {
        if (!_isMediaPlaybackSuspended && !string.IsNullOrEmpty(ViewModel.VideoPath) &&
            ViewModel.IsVideoReady &&
            ViewModel.MediaLoadState == MediaLoadState.Loading)
        {
            _ = InitializeVideoAsync(ViewModel.VideoPath);
            return true;
        }

        return false;
    }

    private async Task InitializeVideoAsync(string filePath)
    {
        int version = ++_sourceVersion;
        try
        {
            if (filePath == _originalVideoPath && _isRenderedTrimPlayerActive &&
                !ViewModel.IsInTrimMode && IsRenderedTrimPreviewCurrent() &&
                _renderedTrimPreviewPath is { } previewPath)
            {
                // Suspension clears the players but leaves the completed preview leased.
                // Reattach both sources so entering trim mode can switch back immediately.
                try
                {
                    var preview = await StorageFile.GetFileFromPathAsync(previewPath);
                    if (version != _sourceVersion) return;
                    if (previewPath == _renderedTrimPreviewPath && _renderedTrimMediaPlayer != null)
                    {
                        _renderedTrimMediaPlayer.Source = MediaSource.CreateFromStorageFile(preview);
                        await AttachOriginalSourceAsync(filePath, version);
                        return;
                    }
                }
                catch (FileNotFoundException) when (version == _sourceVersion && !File.Exists(previewPath))
                {
                    // Fall through to rendering if the cached preview disappeared.
                }
            }

            _originalVideoPath = filePath;
            _hasLoadedOriginalDuration = ViewModel.VideoDurationSeconds > 0;
            _renderedTrimPreviewVersion++;
            DeleteRenderedTrimPreview();
            if (!await AttachOriginalSourceAsync(filePath, version)) return;
            if (!ViewModel.IsInTrimMode && ViewModel.IsTrimmed)
            {
                await UpdateRenderedTrimPreviewAsync();
            }
            else
            {
                ShowOriginalPlayer();
            }
        }
        catch (Exception exception)
        {
            if (version != _sourceVersion) return;
            _logService.LogException(exception, "Failed to initialize video playback.");
            ViewModel.ReportMediaFailed(MediaFailureCategory.FileUnavailable);
        }
    }

    private async Task<bool> AttachOriginalSourceAsync(string filePath, int version)
    {
        StorageFile file = await StorageFile.GetFileFromPathAsync(filePath);
        if (version != _sourceVersion || _originalMediaPlayer is null) return false;
        _originalMediaPlayer.Source = MediaSource.CreateFromStorageFile(file);
        return true;
    }

    private bool IsCurrentPlayer(MediaPlayer player) =>
        !_isMediaPlaybackSuspended && (player == _originalMediaPlayer || player == _renderedTrimMediaPlayer)
            && player.Source != null;

    private void MediaPlayer_MediaOpened(MediaPlayer sender, object args)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            if (!IsCurrentPlayer(sender)) return;
            if (sender == _originalMediaPlayer && !_hasLoadedOriginalDuration)
            {
                ViewModel.SetVideoDuration(sender.PlaybackSession.NaturalDuration);
                _hasLoadedOriginalDuration = true;
            }
            if (sender == _originalMediaPlayer)
            {
                ViewModel.ReportMediaOpened();
                if (_isRenderedTrimPlayerActive && _renderedTrimMediaPlayer?.Source != null)
                {
                    ShowRenderedTrimPlayer();
                    return;
                }
            }
            SyncMediaPositionToPlayhead();
        });
    }

    private void MediaPlayer_MediaFailed(MediaPlayer sender, MediaPlayerFailedEventArgs args)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            if (!IsCurrentPlayer(sender)) return;
            _logService.LogWarning($"Video playback failed ({args.Error}): {args.ErrorMessage}");
            if (sender == _renderedTrimMediaPlayer)
            {
                ShowOriginalPlayer();
                return;
            }

            PauseMediaPlayers();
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
            if (sender == ActiveMediaPlayer && IsCurrentPlayer(sender)) StopPlaybackAtTrimEnd();
        });
    }

    private void PlaybackSession_PlaybackStateChanged(MediaPlaybackSession sender, object args)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            if (_isMediaPlaybackSuspended || sender != ActivePlaybackSession) return;
            if (sender.PlaybackState == MediaPlaybackState.Playing)
            {
                PauseInactivePlayer();
                EnsurePlaybackIsInsideTrimRange();
                _boundedPlaybackTimer.Start();
                UpdateTrimPreviewPlayIcon(true);
            }
            else if (ActiveMediaPlayer?.PlaybackSession.PlaybackState != MediaPlaybackState.Playing)
            {
                _boundedPlaybackTimer.Stop();
                UpdateTrimPreviewPlayIcon(false);
            }
        });
    }

    private void PlaybackSession_PositionChanged(MediaPlaybackSession sender, object args)
    {
        if (_isSyncingMediaPosition || sender != ActivePlaybackSession)
        {
            return;
        }

        DispatcherQueue.TryEnqueue(() =>
        {
            if (_isMediaPlaybackSuspended || !ViewModel.IsMediaReady || sender != ActivePlaybackSession ||
                ActiveMediaPlayer?.Source is null || _isSyncingMediaPosition)
            {
                return;
            }

            double currentSeconds = sender.Position.TotalSeconds;
            if (currentSeconds < PlaybackStartSeconds)
            {
                UpdatePlayheadFromMedia(PlaybackStartSeconds);
                SetMediaPosition(TimeSpan.FromSeconds(PlaybackStartSeconds));
                return;
            }

            if (currentSeconds > PlaybackEndSeconds)
            {
                if (sender.PlaybackState == MediaPlaybackState.Playing)
                {
                    StopPlaybackAtTrimEnd();
                }
                else
                {
                    UpdatePlayheadFromMedia(PlaybackEndSeconds);
                    SetMediaPosition(TimeSpan.FromSeconds(PlaybackEndSeconds));
                }
                return;
            }

            UpdatePlayheadFromMedia(currentSeconds);
        });
    }

    private void SaveFrameButton_Click(object sender, RoutedEventArgs e)
    {
        // Refresh the playhead before the command runs, between playback timer ticks.
        if (ActivePlaybackSession is { PlaybackState: MediaPlaybackState.Playing } session)
        {
            UpdatePlayheadFromMedia(session.Position.TotalSeconds);
        }
    }

    private void TrimPreviewPlayButton_Click(object sender, RoutedEventArgs e)
    {
        if (ActiveMediaPlayer is null)
        {
            return;
        }

        if (ActiveMediaPlayer.PlaybackSession.PlaybackState == MediaPlaybackState.Playing)
        {
            PauseTrimPreview();
            return;
        }

        if (ViewModel.PlayheadSeconds >= ViewModel.TrimEndSeconds)
        {
            ViewModel.UpdatePlayhead(ViewModel.TrimStartSeconds);
        }

        SyncMediaPositionToPlayhead();
        ActiveMediaPlayer.Play();
        _boundedPlaybackTimer.Start();
        UpdateTrimPreviewPlayIcon(true);
    }

    private void BoundedPlaybackTimer_Tick(object? sender, object e)
    {
        if (ActiveMediaPlayer is null)
        {
            _boundedPlaybackTimer.Stop();
            return;
        }

        double currentSeconds = ActiveMediaPlayer.PlaybackSession.Position.TotalSeconds;
        if (currentSeconds < PlaybackStartSeconds)
        {
            UpdatePlayheadFromMedia(PlaybackStartSeconds);
            SetMediaPosition(TimeSpan.FromSeconds(PlaybackStartSeconds));
            return;
        }

        if (currentSeconds >= PlaybackEndSeconds)
        {
            StopPlaybackAtTrimEnd();
            return;
        }

        UpdatePlayheadFromMedia(currentSeconds);
    }

    private void VideoTrimRangeSlider_StartSecondsChanged(object sender, double seconds)
    {
        ViewModel.UpdateTrimStart(seconds);
    }

    private void VideoTrimRangeSlider_EndSecondsChanged(object sender, double seconds)
    {
        ViewModel.UpdateTrimEnd(seconds);
    }

    private void VideoTrimRangeSlider_PlayheadSecondsChanged(object sender, double seconds)
    {
        ViewModel.UpdatePlayhead(seconds);
    }

    private void SyncMediaPositionToPlayhead()
    {
        if (ActiveMediaPlayer is null || _isUpdatingPlayheadFromMedia)
        {
            return;
        }

        if (ActiveMediaPlayer.PlaybackSession.PlaybackState == MediaPlaybackState.Playing &&
            GetPlaybackSecondsFromOriginalSeconds(ViewModel.PlayheadSeconds) >= PlaybackEndSeconds)
        {
            StopPlaybackAtTrimEnd();
            return;
        }

        SetMediaPosition(TimeSpan.FromSeconds(GetPlaybackSecondsFromOriginalSeconds(ViewModel.PlayheadSeconds)));
    }

    private void StopPlaybackAtTrimEnd()
    {
        PauseTrimPreview();
        UpdatePlayheadFromMedia(PlaybackEndSeconds);
    }

    private void PauseTrimPreview()
    {
        _originalMediaPlayer?.Pause();
        _renderedTrimMediaPlayer?.Pause();
        _boundedPlaybackTimer.Stop();
        UpdateTrimPreviewPlayIcon(false);
    }

    private void PauseInactivePlayer()
    {
        if (ActiveMediaPlayer == _originalMediaPlayer)
        {
            _renderedTrimMediaPlayer?.Pause();
        }
        else
        {
            _originalMediaPlayer?.Pause();
        }
    }

    private void EnsurePlaybackIsInsideTrimRange()
    {
        if (ActiveMediaPlayer is null)
        {
            return;
        }

        double currentSeconds = ActiveMediaPlayer.PlaybackSession.Position.TotalSeconds;
        if (currentSeconds < PlaybackStartSeconds || currentSeconds >= PlaybackEndSeconds)
        {
            ViewModel.UpdatePlayhead(ViewModel.TrimStartSeconds);
            SetMediaPosition(TimeSpan.FromSeconds(PlaybackStartSeconds));
        }
        else
        {
            UpdatePlayheadFromMedia(currentSeconds);
        }
    }

    private void UpdatePlayheadFromMedia(double seconds)
    {
        _isUpdatingPlayheadFromMedia = true;
        try
        {
            ViewModel.UpdatePlayhead(GetOriginalSecondsFromPlaybackSeconds(seconds));
        }
        finally
        {
            _isUpdatingPlayheadFromMedia = false;
        }
    }

    private void SetMediaPosition(TimeSpan position)
    {
        if (ActiveMediaPlayer is null)
        {
            return;
        }

        _isSyncingMediaPosition = true;
        try
        {
            ActiveMediaPlayer.PlaybackSession.Position = position;
        }
        finally
        {
            _isSyncingMediaPosition = false;
        }
    }

    private async Task UpdateRenderedTrimPreviewAsync()
    {
        if (ViewModel.IsInTrimMode)
        {
            ShowOriginalPlayer();
            return;
        }

        if (!ViewModel.IsTrimmed || string.IsNullOrEmpty(_originalVideoPath))
        {
            ShowOriginalPlayer();
            return;
        }

        if (IsRenderedTrimPreviewCurrent())
        {
            ShowRenderedTrimPlayer();
            return;
        }

        int renderVersion = ++_renderedTrimPreviewVersion;
        string? renderedTrimPreviewPath = null;
        try
        {
            PauseTrimPreview();
            SetTrimPreviewLoading(true);

            renderedTrimPreviewPath = GetRenderedTrimPreviewPath();
            await _videoFileTrimmer.TrimAsync(
                _originalVideoPath,
                renderedTrimPreviewPath,
                TimeSpan.FromSeconds(ViewModel.TrimStartSeconds),
                TimeSpan.FromSeconds(ViewModel.TrimEndSeconds));

            if (renderVersion != _renderedTrimPreviewVersion || ViewModel.IsInTrimMode)
            {
                return;
            }

            await LoadMediaSourceAsync(_renderedTrimMediaPlayer, renderedTrimPreviewPath);
            DeleteRenderedTrimPreview();
            _renderedTrimPreviewPath = renderedTrimPreviewPath;
            renderedTrimPreviewPath = null;
            _renderedTrimPreviewStartSeconds = ViewModel.TrimStartSeconds;
            _renderedTrimPreviewEndSeconds = ViewModel.TrimEndSeconds;
            ShowRenderedTrimPlayer();
        }
        catch (Exception ex)
        {
            _logService.LogException(ex, "Failed to render trimmed video preview.");
            ShowOriginalPlayer();
        }
        finally
        {
            if (!string.IsNullOrWhiteSpace(renderedTrimPreviewPath))
            {
                _scratchArtifactStore.DeleteArtifact(renderedTrimPreviewPath);
            }

            if (renderVersion == _renderedTrimPreviewVersion)
            {
                SetTrimPreviewLoading(false);
            }
        }
    }

    private static async Task LoadMediaSourceAsync(MediaPlayer? mediaPlayer, string filePath)
    {
        if (mediaPlayer is null)
        {
            return;
        }

        StorageFile file = await StorageFile.GetFileFromPathAsync(filePath);
        mediaPlayer.Source = MediaSource.CreateFromStorageFile(file);
    }

    private void ShowOriginalPlayer()
    {
        _renderedTrimMediaPlayer?.Pause();
        _isRenderedTrimPlayerActive = false;
        OriginalVideoPlayer.Visibility = ViewModel.IsMediaReady ? Visibility.Visible : Visibility.Collapsed;
        RenderedTrimVideoPlayer.Visibility = Visibility.Collapsed;
        SyncMediaPositionToPlayhead();
    }

    private void ShowRenderedTrimPlayer()
    {
        _originalMediaPlayer?.Pause();
        _isRenderedTrimPlayerActive = true;
        OriginalVideoPlayer.Visibility = Visibility.Collapsed;
        RenderedTrimVideoPlayer.Visibility = ViewModel.IsMediaReady ? Visibility.Visible : Visibility.Collapsed;
        SyncMediaPositionToPlayhead();
    }

    private void SetTrimPreviewLoading(bool isLoading)
    {
        TrimPreviewLoadingOverlay.Visibility = isLoading ? Visibility.Visible : Visibility.Collapsed;
    }

    private string GetRenderedTrimPreviewPath()
    {
        return _scratchArtifactStore.CreateLeasedArtifactPath("video-trim-preview", ".mp4");
    }

    private bool IsRenderedTrimPreviewCurrent()
    {
        return !string.IsNullOrEmpty(_renderedTrimPreviewPath) &&
            File.Exists(_renderedTrimPreviewPath) &&
            _renderedTrimPreviewStartSeconds == ViewModel.TrimStartSeconds &&
            _renderedTrimPreviewEndSeconds == ViewModel.TrimEndSeconds;
    }

    private void DeleteRenderedTrimPreview()
    {
        if (string.IsNullOrEmpty(_renderedTrimPreviewPath))
        {
            return;
        }

        _scratchArtifactStore.DeleteArtifact(_renderedTrimPreviewPath);
        _renderedTrimPreviewPath = null;
        _renderedTrimPreviewStartSeconds = null;
        _renderedTrimPreviewEndSeconds = null;
    }

    private MediaPlayer? ActiveMediaPlayer => _isRenderedTrimPlayerActive ? _renderedTrimMediaPlayer : _originalMediaPlayer;

    private MediaPlaybackSession? ActivePlaybackSession => _isRenderedTrimPlayerActive
        ? _renderedTrimMediaPlayer?.PlaybackSession
        : _originalMediaPlayer?.PlaybackSession;

    private double PlaybackStartSeconds => _isRenderedTrimPlayerActive ? 0 : ViewModel.TrimStartSeconds;

    private double PlaybackEndSeconds => _isRenderedTrimPlayerActive
        ? Math.Max(0, ViewModel.TrimEndSeconds - ViewModel.TrimStartSeconds)
        : ViewModel.TrimEndSeconds;

    private double GetOriginalSecondsFromPlaybackSeconds(double seconds)
    {
        return _isRenderedTrimPlayerActive ? seconds + ViewModel.TrimStartSeconds : seconds;
    }

    private double GetPlaybackSecondsFromOriginalSeconds(double seconds)
    {
        return _isRenderedTrimPlayerActive ? seconds - ViewModel.TrimStartSeconds : seconds;
    }

    private void UpdateTrimPreviewPlayIcon(bool isPlaying)
    {
        TrimPreviewPlayIcon.Glyph = isPlaying ? "\uE769" : "\uE768";
    }

    private string FormatTime(double seconds)
    {
        TimeSpan time = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return time.TotalHours >= 1
            ? time.ToString(@"h\:mm\:ss")
            : time.ToString(@"m\:ss");
    }

    private string FormatTrimDuration(double startSeconds, double endSeconds)
    {
        return FormatTime(Math.Max(0, endSeconds - startSeconds));
    }
}
