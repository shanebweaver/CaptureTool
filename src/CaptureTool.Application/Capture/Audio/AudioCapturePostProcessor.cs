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

namespace CaptureTool.Application.Capture.Audio;

internal sealed class AudioCapturePostProcessor
{
    private readonly IClipboardService _clipboardService;
    private readonly CaptureFileAllocator _fileAllocator;
    private readonly ISettingsService _settingsService;
    private readonly IStorageService _storageService;
    private readonly ITaskEnvironment _taskEnvironment;
    private readonly ILogService _logService;
    private readonly AudioCaptureFileNameGenerator _fileNameGenerator;
    private readonly IRecentCaptureCatalog _recentCaptureCatalog;
    private readonly ITelemetryService? _telemetryService;
    private readonly CaptureAnalysisIntake? _analysis;
    private readonly IOutputFailureNotifier? _outputFailures;
    private readonly Lock _saveLock = new();
    private Task _pendingAutoSaves = Task.CompletedTask;

    public Task PendingAutoSaves
    {
        get { lock (_saveLock) return _pendingAutoSaves; }
    }

    public AudioCapturePostProcessor(
        IClipboardService clipboardService,
        CaptureFileAllocator fileAllocator,
        ISettingsService settingsService,
        IStorageService storageService,
        ITaskEnvironment taskEnvironment,
        ILogService logService,
        AudioCaptureFileNameGenerator fileNameGenerator,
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

    public void Process(AudioFile audioFile)
    {
        Task registration = _analysis?.RegisterAsync(audioFile.FilePath, CaptureFileType.Audio) ?? Task.CompletedTask;
        _recentCaptureCatalog.RecordCaptured(audioFile.FilePath, CaptureFileType.Audio);
        Task saving = AutoSaveAudioAsync(audioFile.FilePath, registration);
        lock (_saveLock)
        {
            // A second recording can finish while an earlier copy is still in progress.
            _pendingAutoSaves = _pendingAutoSaves.IsCompleted ? saving : Task.WhenAll(_pendingAutoSaves, saving);
        }
        AutoCopyAudio(audioFile);
    }

    private void AutoCopyAudio(AudioFile audioFile)
    {
        _taskEnvironment.TryExecute(async () =>
        {
            try
            {
                bool autoCopy = _settingsService.Get(CaptureToolSettings.Settings_AudioCapture_AutoCopy);
                if (!autoCopy)
                {
                    return;
                }

                ClipboardFile clipboardFile = new(audioFile.FilePath);
                await _clipboardService.CopyFileAsync(clipboardFile);
                TrackOutput("auto_copy", TelemetryOutcomes.Succeeded);
            }
            catch (OperationCanceledException)
            {
                TrackOutput("auto_copy", TelemetryOutcomes.Canceled);
            }
            catch (Exception e)
            {
                _logService.LogException(e, "Activity error: AutoCopyAudio");
                TrackOutput("auto_copy", TelemetryOutcomes.Failed);
                OutputTelemetry.TrackFailure(_telemetryService, "audio", "auto_copy", OutputFailure.FromException(e, TelemetryFailureStages.ClipboardPrepare));
                _outputFailures?.Notify(OutputOperation.AutoCopy);
            }
        });
    }

    private async Task AutoSaveAudioAsync(string sourcePath, Task registration)
    {
        try
        {
            bool autoSave = _settingsService.Get(CaptureToolSettings.Settings_AudioCapture_AutoSave);
            if (!autoSave)
            {
                return;
            }

            string audioFolder = _settingsService.Get(CaptureToolSettings.Settings_AudioCapture_AutoSaveFolder);
            if (string.IsNullOrWhiteSpace(audioFolder))
            {
                audioFolder = _storageService.GetSystemDefaultMusicFolderPath();
            }

            var format = AudioFileFormats.FromExtension(Path.GetExtension(sourcePath))
                ?? throw new InvalidDataException("The completed recording has an unknown audio format.");
            string fileName = _fileNameGenerator.GetNewCaptureFileName(format);
            int attempt = 0;
            string NextName() => attempt++ == 0 ? fileName : _fileNameGenerator.GetNewCaptureFileName(format);
            string newFilePath = await Task.Run(() => _fileAllocator.CopyToUniqueFile(sourcePath, audioFolder, NextName));
            TrackOutput("auto_save", TelemetryOutcomes.Succeeded);
            try
            {
                if (_analysis != null)
                {
                    await _analysis.SavedAsync(registration, sourcePath, newFilePath);
                }

                _recentCaptureCatalog.UpdateAutoSavePath(sourcePath, newFilePath);
            }
            catch (Exception exception)
            {
                _logService.LogException(exception, "Capture saved, but metadata could not be updated.");
                OutputTelemetry.TrackFailure(_telemetryService, "audio", "auto_save", OutputFailure.FromException(exception, TelemetryFailureStages.Metadata));
            }
        }
        catch (Exception e)
        {
            _logService.LogException(e, "Activity error: AutoSaveAudio");
            TrackOutput("auto_save", TelemetryOutcomes.Failed);
            OutputTelemetry.TrackFailure(_telemetryService, "audio", "auto_save", OutputFailure.FromException(e, TelemetryFailureStages.Write));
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
                [TelemetryProperties.MediaType] = "audio",
                [TelemetryProperties.Outcome] = outcome,
                [TelemetryProperties.Source] = "capture_post_processor"
            });
    }
}
