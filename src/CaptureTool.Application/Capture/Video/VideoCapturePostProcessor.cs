using CaptureTool.Application.Abstractions.Outputs;
using CaptureTool.Application.Abstractions.Clipboard;
using CaptureTool.Application.Abstractions.Library.RecentCaptures;
using CaptureTool.Application.Abstractions.Logging;
using CaptureTool.Application.Abstractions.Settings;
using CaptureTool.Application.Abstractions.Storage;
using CaptureTool.Application.Abstractions.TaskEnvironment;
using CaptureTool.Application.Abstractions.Telemetry;
using CaptureTool.Domain.Capture;
using CaptureTool.Domain.FileSystem;

namespace CaptureTool.Application.Capture.Video;

internal sealed class VideoCapturePostProcessor
{
    private readonly IClipboardService _clipboardService;
    private readonly CaptureFileAllocator _fileAllocator;
    private readonly ISettingsService _settingsService;
    private readonly IStorageService _storageService;
    private readonly ITaskEnvironment _taskEnvironment;
    private readonly ILogService _logService;
    private readonly VideoCaptureFileNameGenerator _fileNameGenerator;
    private readonly IRecentCaptureCatalog _recentCaptureCatalog;
    private readonly ITelemetryService? _telemetryService;
    private readonly CaptureAnalysisIntake? _analysis;
    private readonly IOutputFailureNotifier? _outputFailures;

    public VideoCapturePostProcessor(
        IClipboardService clipboardService,
        CaptureFileAllocator fileAllocator,
        ISettingsService settingsService,
        IStorageService storageService,
        ITaskEnvironment taskEnvironment,
        ILogService logService,
        VideoCaptureFileNameGenerator fileNameGenerator,
        IRecentCaptureCatalog recentCaptureCatalog,
        ITelemetryService? telemetryService = null,
        CaptureAnalysisIntake? analysis = null,
        IOutputFailureNotifier? outputFailures = null)
    {
        _clipboardService = clipboardService;
        _fileAllocator = fileAllocator;
        _settingsService = settingsService;
        _storageService = storageService;
        _taskEnvironment = taskEnvironment;
        _logService = logService;
        _fileNameGenerator = fileNameGenerator;
        _recentCaptureCatalog = recentCaptureCatalog;
        _telemetryService = telemetryService;
        _analysis = analysis;
        _outputFailures = outputFailures;
    }

    public void Process(VideoFile videoFile)
    {
        Task registration = _analysis?.RegisterAsync(videoFile.FilePath, CaptureFileType.Video) ?? Task.CompletedTask;
        _recentCaptureCatalog.RecordCaptured(videoFile.FilePath, CaptureFileType.Video);
        _ = AutoSaveVideoAsync(videoFile, registration);
        AutoCopyVideo(videoFile);
    }

    private void AutoCopyVideo(VideoFile videoFile)
    {
        _taskEnvironment.TryExecute(async () =>
        {
            try
            {
                bool autoCopy = _settingsService.Get(CaptureToolSettings.Settings_VideoCapture_AutoCopy);
                if (!autoCopy)
                {
                    return;
                }

                ClipboardFile clipboardFile = new(videoFile.FilePath);
                await _clipboardService.CopyFileAsync(clipboardFile);
                TrackOutput("auto_copy", TelemetryOutcomes.Succeeded);
            }
            catch (OperationCanceledException)
            {
                TrackOutput("auto_copy", TelemetryOutcomes.Canceled);
            }
            catch (Exception e)
            {
                _logService.LogException(e, "Activity error: AutoCopyVideo");
                TrackOutput("auto_copy", TelemetryOutcomes.Failed);
                OutputTelemetry.TrackFailure(_telemetryService, "video", "auto_copy", OutputFailure.FromException(e, TelemetryFailureStages.ClipboardPrepare));
                _outputFailures?.Notify(OutputOperation.AutoCopy);
            }
        });
    }

    private async Task AutoSaveVideoAsync(VideoFile videoFile, Task registration)
    {
        try
        {
            bool autoSave = _settingsService.Get(CaptureToolSettings.Settings_VideoCapture_AutoSave);
            if (!autoSave)
            {
                return;
            }

            string videosFolder = _settingsService.Get(CaptureToolSettings.Settings_VideoCapture_AutoSaveFolder);
            if (string.IsNullOrWhiteSpace(videosFolder))
            {
                videosFolder = _storageService.GetSystemDefaultVideosFolderPath();
            }

            string newFilePath = _fileAllocator.CopyToUniqueFile(
                videoFile.FilePath,
                videosFolder,
                _fileNameGenerator.GetNewCaptureFileName);
            TrackOutput("auto_save", TelemetryOutcomes.Succeeded);
            try
            {
                if (_analysis != null)
                {
                    await _analysis.SavedAsync(registration, videoFile.FilePath, newFilePath).ConfigureAwait(false);
                }

                _recentCaptureCatalog.ReplacePath(videoFile.FilePath, newFilePath);
            }
            catch (Exception exception)
            {
                _logService.LogException(exception, "Capture saved, but metadata could not be updated.");
                OutputTelemetry.TrackFailure(_telemetryService, "video", "auto_save", OutputFailure.FromException(exception, TelemetryFailureStages.Metadata));
            }
        }
        catch (Exception e)
        {
            _logService.LogException(e, "Activity error: AutoSaveVideo");
            TrackOutput("auto_save", TelemetryOutcomes.Failed);
            OutputTelemetry.TrackFailure(_telemetryService, "video", "auto_save", OutputFailure.FromException(e, TelemetryFailureStages.Write));
            _outputFailures?.Notify(OutputOperation.AutoSave);
        }
    }

    private void TrackOutput(string operation, string outcome)
    {
        _telemetryService?.TrackEvent(
            TelemetryEvents.OutputCompleted,
            new Dictionary<string, object?>
            {
                [TelemetryProperties.Operation] = operation,
                [TelemetryProperties.MediaType] = "video",
                [TelemetryProperties.Outcome] = outcome,
                [TelemetryProperties.Source] = "capture_post_processor"
            });
    }
}
