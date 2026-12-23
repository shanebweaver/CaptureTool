using CaptureTool.Application.Abstractions.Ai;
using CaptureTool.Application.Abstractions.Edit.External;
using CaptureTool.Application.Abstractions.Edit.Video.CopyVideoFile;
using CaptureTool.Application.Abstractions.Edit.Video.ExportVideoAudio;
using CaptureTool.Application.Abstractions.Edit.Video.SaveVideoFile;
using CaptureTool.Application.Abstractions.Edit.Video.SaveVideoFrame;
using CaptureTool.Application.Abstractions.Edit.Video.SuperResolution;
using CaptureTool.Application.Abstractions.EditSessions;
using CaptureTool.Application.Abstractions.Files;
using CaptureTool.Application.Abstractions.Localization;
using CaptureTool.Application.Abstractions.Logging;
using CaptureTool.Application.Abstractions.Settings.OpenVideosFolder;
using CaptureTool.Application.Abstractions.Storage;
using CaptureTool.Application.Abstractions.Telemetry;
using CaptureTool.Application.Abstractions.UseCases;
using CaptureTool.Domain.Ai;
using CaptureTool.Domain.Capture;
using CaptureTool.Domain.FileSystem;
using CaptureTool.Presentation.Features.Media;
using CaptureTool.Presentation.Notifications;
using CaptureTool.Application.Abstractions.Outputs;
using CaptureTool.Presentation.ViewModels;
using CommunityToolkit.Mvvm.Input;

namespace CaptureTool.Presentation.Features.VideoEdit;

public sealed partial class VideoEditPageViewModel : AsyncLoadableViewModelBase<VideoFile>, IEditableSession
{
    public string? DetailsSourcePath { get; private set => Set(ref field, value); }
    private VideoFile? _loadedFile;

    public void ApplyCaptureRename(CaptureTool.Application.Abstractions.Capture.Assets.CaptureFileRename rename)
    {
        bool Matches(string? path) => string.Equals(path, rename.OldPath, StringComparison.OrdinalIgnoreCase);
        if (_loadedFile != null)
        {
            if (Matches(_loadedFile.FilePath)) _loadedFile.FilePath = rename.NewPath;
            if (Matches(_loadedFile.PersistentFilePath)) _loadedFile.PersistentFilePath = rename.NewPath;
        }
        if (Matches(_originalVideoPath)) _originalVideoPath = rename.NewPath;
        if (Matches(VideoPath)) VideoPath = rename.NewPath;
        if (Matches(DetailsSourcePath)) DetailsSourcePath = rename.NewPath;
    }


    private const double TrimComparisonToleranceSeconds = 0.01;
    private const double MinimumSelectionSeconds = 0.01;

    private enum VideoVariant
    {
        Original,
        SuperResolution,
    }

    private readonly record struct VideoEditSnapshot(
        double? TrimStartSeconds,
        double? TrimEndSeconds,
        VideoVariant Variant)
    {
        public bool IsEquivalentTo(VideoEditSnapshot other)
        {
            return Variant == other.Variant &&
                AreEquivalent(TrimStartSeconds, other.TrimStartSeconds) &&
                AreEquivalent(TrimEndSeconds, other.TrimEndSeconds);
        }

        private static bool AreEquivalent(double? first, double? second)
        {
            if (!first.HasValue || !second.HasValue)
            {
                return first.HasValue == second.HasValue;
            }

            return Math.Abs(first.Value - second.Value) <= TrimComparisonToleranceSeconds;
        }
    }

    public IAsyncRelayCommand SaveCommand { get; }
    public IAsyncRelayCommand SaveFrameCommand { get; }
    public IAsyncRelayCommand ExportAudioCommand { get; }
    public System.Windows.Input.ICommand CancelAudioExportCommand { get; }
    public double AudioExportProgress { get; private set => Set(ref field, value); }
    public IAsyncRelayCommand CopyCommand { get; }
    public IAsyncRelayCommand EditInClipchampCommand { get; }
    public IAsyncRelayCommand OpenVideosFolderCommand { get; }
    public IAsyncRelayCommand ToggleVideoSuperResolutionCommand { get; }
    public IRelayCommand ToggleTrimModeCommand { get; }
    public IRelayCommand RetryMediaCommand { get; }

    public string? VideoPath
    {
        get;
        private set => Set(ref field, value);
    }

    public int EditRevision { get; private set; }

    public bool IsVideoReady
    {
        get;
        private set => Set(ref field, value);
    }

    public bool IsFinalizingVideo
    {
        get;
        private set
        {
            if (Set(ref field, value))
            {
                RaisePropertyChanged(nameof(IsMediaLoading));
            }
        }
    }

    public MediaLoadState MediaLoadState
    {
        get;
        private set
        {
            if (Set(ref field, value))
            {
                RaisePropertyChanged(nameof(IsMediaLoading));
                RaisePropertyChanged(nameof(IsMediaReady));
                RaisePropertyChanged(nameof(HasMediaFailure));
                RaisePropertyChanged(nameof(CanRetryMedia));
                RetryMediaCommand.NotifyCanExecuteChanged();
                SaveFrameCommand.NotifyCanExecuteChanged();
                ExportAudioCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public MediaFailureCategory? MediaFailureCategory
    {
        get;
        private set => Set(ref field, value);
    }

    public string MediaFailureMessage
    {
        get;
        private set => Set(ref field, value);
    }

    public bool IsMediaLoading => MediaLoadState == MediaLoadState.Loading && !IsFinalizingVideo;
    public bool IsMediaReady => MediaLoadState == MediaLoadState.Ready;
    public bool HasMediaFailure => MediaLoadState == MediaLoadState.Failed;
    public bool CanRetryMedia => HasMediaFailure &&
        MediaFailureCategory != global::CaptureTool.Presentation.Features.Media.MediaFailureCategory.Finalization;

    public bool IsVideoSuperResolutionFeatureEnabled
    {
        get;
        private set => Set(ref field, value);
    }

    public bool IsVideoSuperResolutionAvailable
    {
        get;
        private set => Set(ref field, value);
    }

    public bool IsVideoSuperResolutionActive
    {
        get;
        private set
        {
            if (Set(ref field, value)) EditRevision++;
        }
    }

    public bool IsVideoSuperResolutionGenerating
    {
        get;
        private set => Set(ref field, value);
    }

    public string VideoSuperResolutionStatusMessage
    {
        get;
        private set => Set(ref field, value);
    }

    public bool IsInTrimMode
    {
        get;
        private set
        {
            if (Set(ref field, value))
            {
                RaisePropertyChanged(nameof(AreTransportControlsVisible));
            }
        }
    }

    public bool AreTransportControlsVisible => !IsInTrimMode;

    public double VideoDurationSeconds
    {
        get;
        private set => Set(ref field, value);
    }

    public double TrimStartSeconds
    {
        get;
        private set
        {
            if (Set(ref field, value)) EditRevision++;
        }
    }

    public double TrimEndSeconds
    {
        get;
        private set
        {
            if (Set(ref field, value)) EditRevision++;
        }
    }

    public double PlayheadSeconds
    {
        get;
        private set => Set(ref field, value);
    }

    public bool IsTrimmed => VideoDurationSeconds > 0 &&
        (TrimStartSeconds > 0 || TrimEndSeconds < VideoDurationSeconds);

    private readonly ISaveVideoFileUseCase _saveAction;
    private readonly ISaveVideoFrameUseCase _saveFrame;
    private readonly IExportVideoAudioUseCase _exportAudio;
    private readonly ICopyVideoFileUseCase _copyAction;
    private readonly IOpenExternalEditorUseCase _openExternalEditorAction;
    private readonly IOpenVideosFolderUseCase _openVideosFolderAction;
    private readonly ILogService _logService;
    private readonly IVideoSuperResolutionService _videoSuperResolutionService;
    private readonly IVideoSuperResolutionFeatureAvailability _videoSuperResolutionFeatureAvailability;
    private readonly IAiFeatureConsentService _aiFeatureConsentService;
    private readonly ILocalizationService _localizationService;
    private readonly IAppNotificationService _notificationService;
    private readonly ITelemetryService? _telemetryService;
    private readonly IScratchArtifactStore? _scratchArtifactStore;
    private readonly IFileSystem? _fileSystem;
    private readonly HashSet<string> _scratchArtifactPaths = new(StringComparer.OrdinalIgnoreCase);
    private string? _originalVideoPath;
    private string? _superResolutionVideoPath;
    private VideoEditSnapshot? _savedEditSnapshot;
    private CancellationTokenSource? _enhancementCancellation;
    private int _activeExports;
    private bool _isSaving;
    private bool _isDisposed;

    public string EditSessionName => "video edit session";

    public bool HasUnsavedChanges
    {
        get;
        private set => Set(ref field, value);
    }

    public VideoEditPageViewModel(
        ISaveVideoFileUseCase saveAction,
        ICopyVideoFileUseCase copyAction,
        IExportVideoAudioUseCase exportAudio,
        ISaveVideoFrameUseCase saveFrame,
        IOpenExternalEditorUseCase openExternalEditorAction,
        IOpenVideosFolderUseCase openVideosFolderAction,
        ILogService logService,
        IVideoSuperResolutionService? videoSuperResolutionService = null,
        IVideoSuperResolutionFeatureAvailability? videoSuperResolutionFeatureAvailability = null,
        IAiFeatureConsentService? aiFeatureConsentService = null,
        ILocalizationService? localizationService = null,
        IAppNotificationService? notificationService = null,
        ITelemetryService? telemetryService = null,
        IScratchArtifactStore? scratchArtifactStore = null,
        IFileSystem? fileSystem = null)
    {
        _saveAction = saveAction;
        _exportAudio = exportAudio;
        _saveFrame = saveFrame;
        _copyAction = copyAction;
        _openExternalEditorAction = openExternalEditorAction;
        _openVideosFolderAction = openVideosFolderAction;
        _logService = logService;
        _videoSuperResolutionService = videoSuperResolutionService ?? new UnsupportedVideoSuperResolutionService();
        _videoSuperResolutionFeatureAvailability =
            videoSuperResolutionFeatureAvailability ?? new DisabledVideoSuperResolutionFeatureAvailability();
        _aiFeatureConsentService = aiFeatureConsentService ?? new PermissiveAiFeatureConsentService();
        _localizationService = localizationService ?? new ResourceKeyLocalizationService();
        _notificationService = notificationService ?? new NullAppNotificationService();
        _telemetryService = telemetryService;
        _scratchArtifactStore = scratchArtifactStore;
        _fileSystem = fileSystem;

        SaveCommand = new AsyncRelayCommand(SaveCommandAsync, AsyncRelayCommandOptions.FlowExceptionsToTaskScheduler);
        SaveFrameCommand = new AsyncRelayCommand(SaveFrameAsync, () => IsMediaReady && !_isDisposed);
        ExportAudioCommand = new AsyncRelayCommand(ExportAudioAsync, () => IsMediaReady && !_isDisposed);
        CancelAudioExportCommand = ExportAudioCommand.CreateCancelCommand();
        CopyCommand = new AsyncRelayCommand(CopyAsync, AsyncRelayCommandOptions.FlowExceptionsToTaskScheduler);
        EditInClipchampCommand = new AsyncRelayCommand(EditInClipchampAsync, AsyncRelayCommandOptions.FlowExceptionsToTaskScheduler);
        OpenVideosFolderCommand = new AsyncRelayCommand(OpenVideosFolderAsync, AsyncRelayCommandOptions.FlowExceptionsToTaskScheduler);
        ToggleVideoSuperResolutionCommand = new AsyncRelayCommand(
            ToggleVideoSuperResolutionAsync,
            AsyncRelayCommandOptions.FlowExceptionsToTaskScheduler);
        ToggleTrimModeCommand = new RelayCommand(ToggleTrimMode);
        RetryMediaCommand = new RelayCommand(RetryMedia, () => CanRetryMedia);

        IsVideoReady = false;
        IsFinalizingVideo = false;
        MediaLoadState = MediaLoadState.Loading;
        MediaFailureMessage = string.Empty;
        IsInTrimMode = false;
        VideoDurationSeconds = 0;
        TrimStartSeconds = 0;
        TrimEndSeconds = 0;
        PlayheadSeconds = 0;
        HasUnsavedChanges = false;
        VideoSuperResolutionStatusMessage = string.Empty;
    }

    public override async Task LoadAsync(VideoFile video, CancellationToken cancellationToken)
    {
        ThrowIfNotReadyToLoad();
        await MediaWorkingCopy.RestoreIfMissingAsync(video, video.PersistentFilePath, _fileSystem, _scratchArtifactStore, cancellationToken);
        Load(video);
    }

    internal void Load(VideoFile video)
    {
        ThrowIfNotReadyToLoad();
        _loadedFile = video;
        StartLoading();

        _originalVideoPath = video.FilePath;
        DetailsSourcePath = video.PersistentFilePath ?? video.FilePath;
        TrackScratchArtifact(video.FilePath);
        _superResolutionVideoPath = null;
        _savedEditSnapshot = null;
        VideoPath = _originalVideoPath;
        IsVideoSuperResolutionActive = false;
        IsVideoSuperResolutionGenerating = false;
        VideoSuperResolutionStatusMessage = string.Empty;
        BeginMediaLoading();
        IsVideoSuperResolutionFeatureEnabled =
            _videoSuperResolutionFeatureAvailability.IsVideoSuperResolutionEnabled;
        ResetTrimRange(0);
        _savedEditSnapshot = CaptureEditSnapshot();
        UpdateHasUnsavedChanges();

        if (video is PendingVideoFile pendingVideo)
        {
            IsVideoReady = false;
            IsFinalizingVideo = true;
            _ = WaitForVideoFinalizationAsync(pendingVideo);
        }
        else
        {
            IsVideoReady = true;
            IsFinalizingVideo = false;
        }

        UpdateVideoSuperResolutionAvailability();
        LoadingComplete();
        TrackEditorOpened();
    }

    private async Task WaitForVideoFinalizationAsync(PendingVideoFile pendingVideo)
    {
        try
        {
            await pendingVideo.WhenReadyAsync();
            IsVideoReady = true;
            IsFinalizingVideo = false;
            BeginMediaLoading();
            UpdateVideoSuperResolutionAvailability();
        }
        catch (Exception exception)
        {
            _logService.LogException(exception, "Video finalization failed.");
            IsVideoReady = false;
            IsFinalizingVideo = false;
            ReportMediaFailed(global::CaptureTool.Presentation.Features.Media.MediaFailureCategory.Finalization);
            UpdateVideoSuperResolutionAvailability();
        }
    }

    public void ReloadMedia()
    {
        if (IsVideoReady && IsMediaReady)
        {
            BeginMediaLoading();
        }
    }

    public void ReportMediaOpened()
    {
        MediaFailureCategory = null;
        MediaFailureMessage = string.Empty;
        MediaLoadState = MediaLoadState.Ready;
    }

    public void ReportMediaFailed(MediaFailureCategory category)
    {
        MediaFailureCategory = category;
        MediaFailureMessage = GetMediaFailureMessage(category);
        MediaLoadState = MediaLoadState.Failed;
    }

    private void RetryMedia()
    {
        if (!CanRetryMedia)
        {
            return;
        }

        BeginMediaLoading();
    }

    private void BeginMediaLoading()
    {
        MediaFailureCategory = null;
        MediaFailureMessage = string.Empty;
        MediaLoadState = MediaLoadState.Loading;
    }

    private string GetMediaFailureMessage(MediaFailureCategory category)
    {
        string resourceKey = category switch
        {
            global::CaptureTool.Presentation.Features.Media.MediaFailureCategory.Finalization => "MediaFailure_Finalization",
            global::CaptureTool.Presentation.Features.Media.MediaFailureCategory.FileUnavailable => "MediaFailure_FileUnavailable",
            global::CaptureTool.Presentation.Features.Media.MediaFailureCategory.Unsupported => "MediaFailure_Unsupported",
            _ => "MediaFailure_Playback"
        };

        return GetLocalizedString(resourceKey);
    }

    public void SetVideoDuration(TimeSpan duration)
    {
        double durationSeconds = Math.Max(0, duration.TotalSeconds);
        if (VideoDurationSeconds > 0 &&
            Math.Abs(VideoDurationSeconds - durationSeconds) <= TrimComparisonToleranceSeconds)
        {
            return;
        }

        ResetTrimRange(durationSeconds);
    }

    public void UpdateTrimStart(double seconds)
    {
        TrimStartSeconds = Math.Clamp(seconds, 0, Math.Max(0, TrimEndSeconds - MinimumSelectionSeconds));
        KeepPlayheadInTrimRange();
        RaisePropertyChanged(nameof(IsTrimmed));
        OnTrimChanged();
    }

    public void UpdateTrimEnd(double seconds)
    {
        double minimumEnd = Math.Min(VideoDurationSeconds, TrimStartSeconds + MinimumSelectionSeconds);
        TrimEndSeconds = Math.Clamp(seconds, minimumEnd, VideoDurationSeconds);
        KeepPlayheadInTrimRange();
        RaisePropertyChanged(nameof(IsTrimmed));
        OnTrimChanged();
    }

    public void UpdatePlayhead(double seconds)
    {
        PlayheadSeconds = ClampToTrimRange(seconds);
    }

    private void ToggleTrimMode()
    {
        IsInTrimMode = !IsInTrimMode;
        KeepPlayheadInTrimRange();
        TrackEditTool("trim_mode", TelemetryOutcomes.Succeeded, IsInTrimMode);
    }

    private void ResetTrimRange(double durationSeconds)
    {
        VideoDurationSeconds = durationSeconds;
        TrimStartSeconds = 0;
        TrimEndSeconds = durationSeconds;
        PlayheadSeconds = 0;
        RaisePropertyChanged(nameof(IsTrimmed));
        UpdateHasUnsavedChanges();
    }

    private void KeepPlayheadInTrimRange()
    {
        PlayheadSeconds = ClampToTrimRange(PlayheadSeconds);
    }

    private double ClampToTrimRange(double seconds)
    {
        return Math.Clamp(seconds, TrimStartSeconds, TrimEndSeconds);
    }

    public async Task<bool> SaveAsync(CancellationToken cancellationToken = default)
    {
        // The leave prompt can call SaveAsync directly while the toolbar is rendering.
        if (_isSaving || string.IsNullOrEmpty(VideoPath))
        {
            return false;
        }

        var snapshot = CaptureEditSnapshot();
        var request = new SaveVideoFileRequest(VideoPath,
            snapshot.TrimStartSeconds is double start ? TimeSpan.FromSeconds(start) : null,
            snapshot.TrimEndSeconds is double end ? TimeSpan.FromSeconds(end) : null,
            DetailsSourcePath);
        _isSaving = true;
        _activeExports++;
        UseCaseResponse<SaveVideoFileResponse> response;
        try
        {
            response = await _saveAction.ExecuteAsync(request, cancellationToken);
        }
        finally
        {
            _isSaving = false;
            EndExport();
        }
        bool saved = response?.Value?.Saved == true;
        TrackOutput("save", response?.Result ?? UseCaseResult.Failed, saved);
        if (_isDisposed) return saved;
        if (!saved && response?.Result != UseCaseResult.Cancelled)
        {
            _notificationService.ShowError(OutputFailureNotifier.GetMessage(_localizationService, OutputOperation.Save));
            OutputTelemetry.TrackFailure(_telemetryService, "video", "save", response?.OutputFailure ??
                new OutputFailure(TelemetryFailureStages.Write, TelemetryFailureReasons.Unknown));
        }
        if (saved)
        {
            if (snapshot.TrimStartSeconds.HasValue)
            {
                TrackEditTool("trim", TelemetryOutcomes.Succeeded);
            }

            _savedEditSnapshot = snapshot;
            UpdateHasUnsavedChanges();
            return true;
        }

        return false;
    }

    private async Task SaveCommandAsync()
    {
        await SaveAsync(CancellationToken.None);
    }

    private async Task SaveFrameAsync(CancellationToken token)
    {
        if (_isDisposed || !IsMediaReady || VideoPath is not { } path) return;

        _activeExports++;
        try
        {
            var request = new SaveVideoFrameRequest(path, TimeSpan.FromSeconds(PlayheadSeconds), DetailsSourcePath);
            var response = await _saveFrame.ExecuteAsync(request, token);
            if (_isDisposed) return;

            TrackOutput("save_frame", response.Result, response.Value != null);
            if (response.Result == UseCaseResult.Failed && !token.IsCancellationRequested)
            {
                _notificationService.ShowError(GetLocalizedString("VideoEdit_SaveFrameFailed"));
                OutputTelemetry.TrackFailure(_telemetryService, "video", "save_frame", response.OutputFailure ??
                    new OutputFailure(TelemetryFailureStages.Write, TelemetryFailureReasons.Unknown));
            }
        }
        finally
        {
            EndExport();
        }
    }

    private async Task ExportAudioAsync(CancellationToken token)
    {
        if (_isDisposed || !IsMediaReady || VideoPath is not { } path) return;

        AudioExportProgress = 0;
        var progress = new Progress<int>(percent =>
        {
            if (!token.IsCancellationRequested && ExportAudioCommand.IsRunning)
                AudioExportProgress = Math.Max(AudioExportProgress, percent);
        });
        _activeExports++;
        try
        {
            var request = new ExportVideoAudioRequest(path, GetTrimStartForRequest(), GetTrimEndForRequest(),
                DetailsSourcePath, progress);
            var response = await _exportAudio.ExecuteAsync(request, token);
            if (_isDisposed) return;

            if (response.Result == UseCaseResult.Succeeded && response.Value == ExportVideoAudioResponse.NoAudioTrack)
            {
                _notificationService.ShowInfo(GetLocalizedString("VideoEdit_NoAudioTrack"));
                return;
            }

            TrackOutput("export_audio", response.Result, response.Value == ExportVideoAudioResponse.Exported);
            if (response.Result == UseCaseResult.Failed && !token.IsCancellationRequested)
            {
                _notificationService.ShowError(GetLocalizedString("VideoEdit_AudioExportFailed"));
                OutputTelemetry.TrackFailure(_telemetryService, "video", "export_audio", response.OutputFailure ??
                    new OutputFailure(TelemetryFailureStages.Write, TelemetryFailureReasons.Unknown));
            }
        }
        finally
        {
            EndExport();
        }
    }

    private void EndExport()
    {
        _activeExports--;
        if (_isDisposed && _activeExports == 0) DeleteScratchArtifacts();
    }

    private async Task CopyAsync()
    {
        if (string.IsNullOrEmpty(VideoPath))
        {
            return;
        }

        // Copy may still be reading the working file when the editor closes.
        _activeExports++;
        UseCaseResponse<CopyVideoFileResponse> response;
        try
        {
            response = await _copyAction.ExecuteAsync(
                new CopyVideoFileRequest(VideoPath, GetTrimStartForRequest(), GetTrimEndForRequest()),
                CancellationToken.None);
        }
        finally
        {
            EndExport();
        }
        if (_isDisposed) return;
        TrackOutput(
            "copy",
            response?.Result ?? UseCaseResult.Failed,
            response?.Value?.Copied == true);
        if (response?.Value?.Copied != true && response?.Result != UseCaseResult.Cancelled)
        {
            _notificationService.ShowError(OutputFailureNotifier.GetMessage(_localizationService, OutputOperation.Copy));
            OutputTelemetry.TrackFailure(_telemetryService, "video", "copy", response?.OutputFailure ??
                new OutputFailure(TelemetryFailureStages.ClipboardPrepare, TelemetryFailureReasons.Unknown));
        }
    }

    private async Task OpenVideosFolderAsync()
    {
        await _openVideosFolderAction.ExecuteAsync(new OpenVideosFolderRequest(), CancellationToken.None);
    }

    private async Task ToggleVideoSuperResolutionAsync()
    {
        if (_isDisposed || _enhancementCancellation != null) return;
        if (IsVideoSuperResolutionActive)
        {
            ShowOriginalVideo();
            return;
        }

        if (!IsVideoSuperResolutionAvailable || string.IsNullOrWhiteSpace(_originalVideoPath))
        {
            return;
        }

        using var consentCancellation = new CancellationTokenSource();
        _enhancementCancellation = consentCancellation;
        try
        {
            if (!await EnsureAiFeatureConsentAsync(AiFeatureId.VideoSuperResolution, consentCancellation.Token))
            {
                TrackEditTool("super_resolution", TelemetryOutcomes.Canceled);
                return;
            }
            consentCancellation.Token.ThrowIfCancellationRequested();
            // Consent may create a new authorization generation. Capture its token
            // after the prompt, and let editor disposal cancel this exact operation.
            using var operation = CancellationTokenSource.CreateLinkedTokenSource(_aiFeatureConsentService.Revoked);
            _enhancementCancellation = operation;
            CancellationToken cancellationToken = operation.Token;
            cancellationToken.ThrowIfCancellationRequested();
            if (!string.IsNullOrWhiteSpace(_superResolutionVideoPath) && File.Exists(_superResolutionVideoPath))
            {
                ShowSuperResolutionVideo(_superResolutionVideoPath);
                return;
            }

            VideoSuperResolutionStatusMessage = string.Empty;
            IsVideoSuperResolutionGenerating = true;
            UpdateVideoSuperResolutionAvailability();
            VideoSuperResolutionReadyState readyState = _videoSuperResolutionService.GetReadyState();
            if (readyState == VideoSuperResolutionReadyState.PreparationNeeded)
            {
                VideoSuperResolutionPreparationResult preparationResult =
                    await _videoSuperResolutionService.EnsureReadyAsync(cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                if (preparationResult.Status != VideoSuperResolutionPreparationStatus.Success)
                {
                    ShowVideoSuperResolutionFailure(GetPreparationFailureMessage(preparationResult));
                    return;
                }
            }
            else if (readyState != VideoSuperResolutionReadyState.Ready)
            {
                ShowVideoSuperResolutionFailure(GetReadyStateFailureMessage(readyState));
                return;
            }

            VideoSuperResolutionResult result = await _videoSuperResolutionService.GenerateAsync(
                new VideoSuperResolutionRequest(new VideoFile(_originalVideoPath)),
                cancellationToken);
            if (cancellationToken.IsCancellationRequested && result.VideoFile is { } abandoned)
            {
                // Only the scratch store can delete a generated artifact; it rejects
                // paths outside its owned directory, including retained captures.
                _scratchArtifactStore?.DeleteArtifact(abandoned.FilePath);
            }
            cancellationToken.ThrowIfCancellationRequested();
            if (result.Status != VideoSuperResolutionStatus.Success ||
                result.VideoFile is null)
            {
                ShowVideoSuperResolutionFailure(GetGenerationFailureMessage(result));
                return;
            }

            _superResolutionVideoPath = result.VideoFile.FilePath;
            TrackScratchArtifact(_superResolutionVideoPath);
            ShowSuperResolutionVideo(_superResolutionVideoPath);
        }
        catch (OperationCanceledException)
        {
            if (!_isDisposed) VideoSuperResolutionStatusMessage = string.Empty;
            TrackEditTool("super_resolution", TelemetryOutcomes.Canceled);
        }
        catch (Exception ex)
        {
            _logService.LogException(ex, "Failed to generate super-resolution video.");
            if (!_isDisposed) ShowVideoSuperResolutionFailure(
                GetLocalizedString("VideoSuperResolutionStatus_Failed"));
        }
        finally
        {
            _enhancementCancellation = null;
            if (!_isDisposed)
            {
                IsVideoSuperResolutionGenerating = false;
                UpdateVideoSuperResolutionAvailability();
            }
        }
    }

    private async Task<bool> EnsureAiFeatureConsentAsync(
        AiFeatureId featureId,
        CancellationToken cancellationToken)
    {
        if (_aiFeatureConsentService.GetConsentState(featureId) == AiFeatureConsentState.Granted)
        {
            return true;
        }

        bool consented = await _aiFeatureConsentService.EnsureConsentAsync(cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        UpdateVideoSuperResolutionAvailability();
        return consented;
    }

    private void ShowOriginalVideo()
    {
        if (string.IsNullOrWhiteSpace(_originalVideoPath))
        {
            return;
        }

        VideoPath = _originalVideoPath;
        BeginMediaLoading();
        IsVideoSuperResolutionActive = false;
        UpdateHasUnsavedChanges();
        UpdateVideoSuperResolutionAvailability();
    }

    private void ShowSuperResolutionVideo(string videoPath)
    {
        VideoPath = videoPath;
        BeginMediaLoading();
        IsVideoSuperResolutionActive = true;
        VideoSuperResolutionStatusMessage = string.Empty;
        UpdateHasUnsavedChanges();
        UpdateVideoSuperResolutionAvailability();
        TrackEditTool("super_resolution", TelemetryOutcomes.Succeeded);
    }

    public override void Dispose()
    {
        if (_isDisposed) return;
        _isDisposed = true;
        // Mark the operation canceled immediately; provider callbacks cannot hold
        // the UI thread during disposal. The operation disposes its own token source.
        if (_enhancementCancellation != null) _ = ObserveCancellationAsync(_enhancementCancellation.CancelAsync());
        ExportAudioCommand.Cancel();
        SaveFrameCommand.Cancel();
        // An active export may still hold the working video open until its reader exits.
        if (_activeExports == 0) DeleteScratchArtifacts();
        _originalVideoPath = null;
        _superResolutionVideoPath = null;
        VideoPath = null;
        base.Dispose();
    }

    private void DeleteScratchArtifacts()
    {
        foreach (string artifactPath in _scratchArtifactPaths)
        {
            _scratchArtifactStore?.DeleteArtifact(artifactPath);
        }
        _scratchArtifactPaths.Clear();
    }

    private async Task ObserveCancellationAsync(Task cancellation)
    {
        try { await cancellation.ConfigureAwait(false); }
        catch (Exception ex) { _logService.LogException(ex, "Failed to cancel video enhancement."); }
    }

    private void TrackScratchArtifact(string artifactPath)
    {
        if (string.IsNullOrWhiteSpace(artifactPath))
        {
            return;
        }

        if (LoadState == CaptureTool.Presentation.Loading.LoadState.Disposed)
        {
            _scratchArtifactStore?.DeleteArtifact(artifactPath);
        }
        else
        {
            _scratchArtifactPaths.Add(artifactPath);
        }
    }

    private void UpdateVideoSuperResolutionAvailability()
    {
        IsVideoSuperResolutionFeatureEnabled =
            _videoSuperResolutionFeatureAvailability.IsVideoSuperResolutionEnabled;
        VideoSuperResolutionReadyState readyState = _videoSuperResolutionService.GetReadyState();
        IsVideoSuperResolutionAvailable =
            IsVideoSuperResolutionFeatureEnabled &&
            IsVideoReady &&
            !IsFinalizingVideo &&
            !IsVideoSuperResolutionGenerating &&
            (readyState is VideoSuperResolutionReadyState.Ready or
                VideoSuperResolutionReadyState.PreparationNeeded);
    }

    private string GetReadyStateFailureMessage(VideoSuperResolutionReadyState readyState)
    {
        return readyState switch
        {
            VideoSuperResolutionReadyState.NotSupported =>
                GetLocalizedString("VideoSuperResolutionStatus_NotSupported"),
            VideoSuperResolutionReadyState.Disabled =>
                GetLocalizedString("VideoSuperResolutionStatus_Disabled"),
            _ => GetLocalizedString("VideoSuperResolutionStatus_NotAvailable")
        };
    }

    private string GetPreparationFailureMessage(VideoSuperResolutionPreparationResult result)
    {
        return result.Status switch
        {
            VideoSuperResolutionPreparationStatus.Cancelled => string.Empty,
            VideoSuperResolutionPreparationStatus.NotSupported =>
                GetLocalizedString("VideoSuperResolutionStatus_NotSupported"),
            VideoSuperResolutionPreparationStatus.Failed =>
                string.IsNullOrWhiteSpace(result.ErrorMessage)
                    ? GetLocalizedString("VideoSuperResolutionStatus_PreparationFailed")
                    : result.ErrorMessage,
            _ => GetLocalizedString("VideoSuperResolutionStatus_PreparationFailed")
        };
    }

    private string GetGenerationFailureMessage(VideoSuperResolutionResult result)
    {
        return result.Status switch
        {
            VideoSuperResolutionStatus.Cancelled => string.Empty,
            VideoSuperResolutionStatus.NotReady =>
                GetLocalizedString("VideoSuperResolutionStatus_NotReady"),
            VideoSuperResolutionStatus.NotSupported =>
                GetLocalizedString("VideoSuperResolutionStatus_NotSupported"),
            VideoSuperResolutionStatus.UnsupportedVideo =>
                string.IsNullOrWhiteSpace(result.ErrorMessage)
                    ? GetLocalizedString("VideoSuperResolutionStatus_UnsupportedVideo")
                    : result.ErrorMessage,
            VideoSuperResolutionStatus.Failed =>
                string.IsNullOrWhiteSpace(result.ErrorMessage)
                    ? GetLocalizedString("VideoSuperResolutionStatus_Failed")
                    : result.ErrorMessage,
            _ => GetLocalizedString("VideoSuperResolutionStatus_Failed")
        };
    }

    private void ShowVideoSuperResolutionFailure(string message)
    {
        VideoSuperResolutionStatusMessage = message;
        TrackEditTool(
            "super_resolution",
            string.IsNullOrWhiteSpace(message)
                ? TelemetryOutcomes.Canceled
                : TelemetryOutcomes.Failed);
        if (!string.IsNullOrWhiteSpace(message))
        {
            _notificationService.ShowError(message);
        }
    }

    private string GetLocalizedString(string resourceKey)
    {
        string value = _localizationService.GetString(resourceKey);
        return string.IsNullOrWhiteSpace(value) ? resourceKey : value;
    }

    private async Task EditInClipchampAsync()
    {
        if (string.IsNullOrEmpty(VideoPath))
        {
            return;
        }

        var response = await _openExternalEditorAction.ExecuteAsync(
            new OpenExternalEditorRequest(VideoPath, ExternalMediaEditor.Clipchamp),
            CancellationToken.None);
        TrackOutput(
            "open_external_editor",
            response?.Result ?? UseCaseResult.Failed,
            response?.Value?.Opened == true);
    }

    private TimeSpan? GetTrimStartForRequest()
    {
        return IsTrimmed ? TimeSpan.FromSeconds(TrimStartSeconds) : null;
    }

    private TimeSpan? GetTrimEndForRequest()
    {
        return IsTrimmed ? TimeSpan.FromSeconds(TrimEndSeconds) : null;
    }

    private void OnTrimChanged()
    {
        UpdateHasUnsavedChanges();
    }

    private VideoEditSnapshot CaptureEditSnapshot()
    {
        return new VideoEditSnapshot(
            IsTrimmed ? TrimStartSeconds : null,
            IsTrimmed ? TrimEndSeconds : null,
            IsVideoSuperResolutionActive
                ? VideoVariant.SuperResolution
                : VideoVariant.Original);
    }

    private void UpdateHasUnsavedChanges()
    {
        HasUnsavedChanges = _savedEditSnapshot.HasValue &&
            !_savedEditSnapshot.Value.IsEquivalentTo(CaptureEditSnapshot());
    }

    private void TrackEditorOpened()
    {
        _telemetryService?.TrackEvent(
            TelemetryEvents.EditorOpened,
            new Dictionary<string, object?>
            {
                [TelemetryProperties.MediaType] = "video"
            });
    }

    private void TrackEditTool(string tool, string outcome, bool? enabled = null)
    {
        Dictionary<string, object?> properties = new()
        {
            [TelemetryProperties.Tool] = tool,
            [TelemetryProperties.MediaType] = "video",
            [TelemetryProperties.Outcome] = outcome
        };

        if (enabled.HasValue)
        {
            properties[TelemetryProperties.Enabled] = enabled.Value;
        }

        _telemetryService?.TrackEvent(TelemetryEvents.EditToolInvoked, properties);
    }

    private void TrackOutput(string operation, UseCaseResult result, bool completed)
    {
        _telemetryService?.TrackEvent(
            TelemetryEvents.OutputCompleted,
            new Dictionary<string, object?>
            {
                [TelemetryProperties.Operation] = operation,
                [TelemetryProperties.MediaType] = "video",
                [TelemetryProperties.Outcome] = result == UseCaseResult.Cancelled
                    ? TelemetryOutcomes.Canceled
                    : result == UseCaseResult.Succeeded && completed
                        ? TelemetryOutcomes.Succeeded
                        : TelemetryOutcomes.Failed,
                [TelemetryProperties.Source] = "video_editor"
            });
    }

    private sealed class DisabledVideoSuperResolutionFeatureAvailability :
        IVideoSuperResolutionFeatureAvailability
    {
        public bool IsVideoSuperResolutionEnabled => false;
    }

    private sealed class UnsupportedVideoSuperResolutionService : IVideoSuperResolutionService
    {
        public VideoSuperResolutionReadyState GetReadyState()
        {
            return VideoSuperResolutionReadyState.NotSupported;
        }

        public Task<VideoSuperResolutionPreparationResult> EnsureReadyAsync(
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(VideoSuperResolutionPreparationResult.NotSupported);
        }

        public Task<VideoSuperResolutionResult> GenerateAsync(
            VideoSuperResolutionRequest request,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(VideoSuperResolutionResult.NotSupported);
        }
    }

    private sealed class PermissiveAiFeatureConsentService : IAiFeatureConsentService
    {
        public AiFeatureConsentState GetConsentState(AiFeatureId featureId) => AiFeatureConsentState.Granted;
        public Task<bool> EnsureConsentAsync(CancellationToken cancellationToken = default) => Task.FromResult(true);
        public CancellationToken Revoked => CancellationToken.None;
    }

    private sealed class ResourceKeyLocalizationService : ILocalizationService
    {
        public IAppLanguage? LanguageOverride => null;
        public IAppLanguage? RequestedLanguage => null;
        public IAppLanguage? StartupLanguage => null;
        public IAppLanguage? DefaultLanguage => null;
        public IAppLanguage[] SupportedLanguages => [];

        public void Initialize(string languageOverride)
        {
        }

        public string GetString(string resourceKey)
        {
            return resourceKey;
        }

        public void OverrideLanguage(IAppLanguage? language)
        {
        }
    }

    private sealed class NullAppNotificationService : IAppNotificationService
    {
        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged
        {
            add { }
            remove { }
        }

        public AppNotification? CurrentNotification => null;
        public bool HasNotification => false;
        public int NotificationCount => 0;

        public void ShowError(string message)
        {
        }

        public void ShowInfo(string message)
        {
        }

        public void DismissCurrent()
        {
        }
    }
}
