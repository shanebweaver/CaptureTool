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

namespace CaptureTool.Application.Capture.Image;

internal sealed class ImageCapturePostProcessor
{
    private readonly IClipboardService _clipboardService;
    private readonly CaptureFileAllocator _fileAllocator;
    private readonly ISettingsService _settingsService;
    private readonly IStorageService _storageService;
    private readonly ITaskEnvironment _taskEnvironment;
    private readonly ILogService _logService;
    private readonly ImageCaptureFileNameGenerator _fileNameGenerator;
    private readonly IRecentCaptureCatalog _recentCaptureCatalog;
    private readonly ITelemetryService? _telemetryService;
    private readonly CaptureAnalysisIntake? _analysis;
    private readonly IOutputFailureNotifier? _outputFailures;

    public ImageCapturePostProcessor(
        IClipboardService clipboardService,
        CaptureFileAllocator fileAllocator,
        ISettingsService settingsService,
        IStorageService storageService,
        ITaskEnvironment taskEnvironment,
        ILogService logService,
        ImageCaptureFileNameGenerator fileNameGenerator,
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

    public void Process(ImageFile imageFile)
    {
        Task registration = _analysis?.RegisterAsync(imageFile.FilePath, CaptureFileType.Image) ?? Task.CompletedTask;
        _recentCaptureCatalog.RecordCaptured(imageFile.FilePath, CaptureFileType.Image);
        AutoSaveImage(imageFile, registration);
        AutoCopyImage(imageFile);
    }

    private void AutoCopyImage(ImageFile imageFile)
    {
        _taskEnvironment.TryExecute(async () =>
        {
            try
            {
                bool autoCopy = _settingsService.Get(CaptureToolSettings.Settings_ImageCapture_AutoCopy);
                if (!autoCopy)
                {
                    return;
                }

                ClipboardFile clipboardFile = new(imageFile.FilePath);
                await _clipboardService.CopyBitmapAsync(clipboardFile);
                TrackOutput("auto_copy", TelemetryOutcomes.Succeeded);
            }
            catch (OperationCanceledException)
            {
                TrackOutput("auto_copy", TelemetryOutcomes.Canceled);
            }
            catch (Exception e)
            {
                _logService.LogException(e, "Activity error: AutoCopyImage");
                TrackOutput("auto_copy", TelemetryOutcomes.Failed);
                OutputTelemetry.TrackFailure(_telemetryService, "image", "auto_copy", OutputFailure.FromException(e, TelemetryFailureStages.ClipboardPrepare));
                _outputFailures?.Notify(OutputOperation.AutoCopy);
            }
        });
    }

    private void AutoSaveImage(ImageFile imageFile, Task registration)
    {
        _taskEnvironment.TryExecute(async () =>
        {
            try
            {
                bool autoSave = _settingsService.Get(CaptureToolSettings.Settings_ImageCapture_AutoSave);
                if (!autoSave)
                {
                    return;
                }

                string screenshotsFolder = _settingsService.Get(CaptureToolSettings.Settings_ImageCapture_AutoSaveFolder);
                if (string.IsNullOrWhiteSpace(screenshotsFolder))
                {
                    screenshotsFolder = _storageService.GetSystemDefaultScreenshotsFolderPath();
                }

                string newFilePath = _fileAllocator.CopyToUniqueFile(
                    imageFile.FilePath,
                    screenshotsFolder,
                    _fileNameGenerator.GetNewCaptureFileName);
                imageFile.PersistentFilePath = newFilePath;
                TrackOutput("auto_save", TelemetryOutcomes.Succeeded);
                try
                {
                    if (_analysis != null)
                    {
                        await _analysis.SavedAsync(registration, imageFile.FilePath, newFilePath);
                    }

                    _recentCaptureCatalog.ReplacePath(imageFile.FilePath, newFilePath);
                }
                catch (Exception exception)
                {
                    _logService.LogException(exception, "Capture saved, but metadata could not be updated.");
                    OutputTelemetry.TrackFailure(_telemetryService, "image", "auto_save", OutputFailure.FromException(exception, TelemetryFailureStages.Metadata));
                }
            }
            catch (Exception e)
            {
                _logService.LogException(e, "Activity error: AutoSaveImage");
                TrackOutput("auto_save", TelemetryOutcomes.Failed);
                OutputTelemetry.TrackFailure(_telemetryService, "image", "auto_save", OutputFailure.FromException(e, TelemetryFailureStages.Write));
                _outputFailures?.Notify(OutputOperation.AutoSave);
            }
        });
    }

    private void TrackOutput(string operation, string outcome)
    {
        _telemetryService?.TrackEvent(
            TelemetryEvents.OutputCompleted,
            new Dictionary<string, object?>
            {
                [TelemetryProperties.Operation] = operation,
                [TelemetryProperties.MediaType] = "image",
                [TelemetryProperties.Outcome] = outcome,
                [TelemetryProperties.Source] = "capture_post_processor"
            });
    }
}
