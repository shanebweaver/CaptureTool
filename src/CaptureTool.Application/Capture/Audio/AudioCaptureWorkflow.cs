using CaptureTool.Application.Abstractions.Capture;
using CaptureTool.Application.Abstractions.Files;
using CaptureTool.Application.Abstractions.Settings;
using CaptureTool.Application.Abstractions.Storage;
using CaptureTool.Application.Abstractions.Telemetry;
using CaptureTool.Domain.Capture;
using CaptureTool.Domain.FileSystem;

namespace CaptureTool.Application.Capture.Audio;

internal sealed class AudioCaptureWorkflow : IAudioCaptureWorkflow
{
    private readonly IAudioRecorder _audioRecorder;
    private readonly IFileSystem _fileSystem;
    private readonly ISettingsService _settingsService;
    private readonly IStorageService _storageService;
    private readonly CaptureFileAllocator _fileAllocator;
    private readonly AudioCaptureStateStore _stateStore;
    private readonly AudioCapturePostProcessor _postProcessor;
    private readonly AudioCaptureFileNameGenerator _fileNameGenerator;
    private readonly ITelemetryService? _telemetryService;
    private readonly Lock _audioRoutingLock = new();

    public event EventHandler<AudioCaptureStateChange>? CaptureStateChanged;
    public event EventHandler<bool>? MutedStateChanged;
    public event EventHandler<bool>? DesktopAudioStateChanged;
    public event EventHandler<string?>? AudioInputSourceChanged;
    public event EventHandler<AudioFile>? NewAudioCaptured;
    public event EventHandler<AudioCaptureFrameBlock>? AudioFramesCaptured;

    public Guid? SessionId => Snapshot.SessionId;

    public bool IsRecording => Snapshot.IsRecording;
    public bool IsPaused => Snapshot.IsPaused;
    public bool IsMuted => Snapshot.IsMuted;
    public bool IsDesktopAudioEnabled => Snapshot.IsDesktopAudioEnabled;
    public string? SelectedAudioInputSourceId => Snapshot.SelectedAudioInputSourceId;
    public AudioCaptureState CaptureState => Snapshot.CaptureState;
    public Task PendingAutoSaves => _postProcessor.PendingAutoSaves;

    private AudioCaptureStateSnapshot Snapshot => _stateStore.GetSnapshot();

    public AudioCaptureWorkflow(
        IAudioRecorder audioRecorder,
        IFileSystem fileSystem,
        ISettingsService settingsService,
        IStorageService storageService,
        CaptureFileAllocator fileAllocator,
        AudioCaptureStateStore stateStore,
        AudioCapturePostProcessor postProcessor,
        AudioCaptureFileNameGenerator fileNameGenerator,
        ITelemetryService? telemetryService = null)
    {
        _audioRecorder = audioRecorder;
        _fileSystem = fileSystem;
        _settingsService = settingsService;
        _storageService = storageService;
        _fileAllocator = fileAllocator;
        _stateStore = stateStore;
        _postProcessor = postProcessor;
        _fileNameGenerator = fileNameGenerator;
        _telemetryService = telemetryService;

        _audioRecorder.AudioFramesCaptured += OnAudioFramesCaptured;
    }

    public void StartCapture()
    {
        bool defaultDesktopAudioEnabled = _settingsService.Get(CaptureToolSettings.Settings_AudioCapture_DefaultLocalAudioEnabled);
        lock (_audioRoutingLock)
        {
            _stateStore.PrepareForAudioCapture(defaultDesktopAudioEnabled);
        }
        TrackCapture(TelemetryEvents.CaptureRequested);

        AudioFileFormat format = _settingsService.GetDefaultAudioFormat();
        string folder = _storageService.GetApplicationRetainedCaptureFolderPath();
        string CreateFileName() => _fileNameGenerator.GetNewCaptureFileName(format);
        // WAV writes into our reservation. CaptureKit owns the pending MP3 and
        // publishes it exclusively at Stop, so its destination must remain absent.
        string tempAudioPath = format == AudioFileFormat.Wav
            ? _fileAllocator.ReserveUniqueFile(folder, CreateFileName)
            : _fileAllocator.GetUnusedPath(folder, CreateFileName);

        AudioCaptureSession? session = null;

        try
        {
            lock (_audioRoutingLock)
            {
                session = _stateStore.StartSession(tempAudioPath, format);
                // Establish the source before Start can deliver the first accepted buffer.
                CaptureStateChanged?.Invoke(this, new(AudioCaptureState.Recording, SessionId: session.Id));
                _audioRecorder.StartCapture(session.CreateRecordingOptions());
            }
        }
        catch (Exception exception)
        {
            if (session is not null)
            {
                _stateStore.StopSession(session.Id);
                CaptureStateChanged?.Invoke(this, new(AudioCaptureState.Stopped,
                    AudioCaptureFailure.FromException(AudioCaptureFailureStage.RecorderStart, exception), session.Id));
            }

            if (format == AudioFileFormat.Wav) _fileAllocator.TryDeleteFile(tempAudioPath);
            TrackCapture(TelemetryEvents.CaptureFailed, TelemetryOutcomes.Failed);
            throw;
        }

        TrackCapture(TelemetryEvents.CaptureStarted);
    }

    public AudioFile StopCapture()
    {
        AudioCaptureSession session = _stateStore.BeginFinalization();
        Guid sessionId = session.Id;
        AudioCaptureFailure? failure = null;
        AudioCaptureFailureStage failureStage = AudioCaptureFailureStage.RecorderStop;

        try
        {
            CaptureStateChanged?.Invoke(this, new(AudioCaptureState.Finalizing, SessionId: sessionId));
            AudioFile audioFile = _audioRecorder.StopCapture();
            if (AudioFileFormats.FromExtension(Path.GetExtension(audioFile.FilePath)) != session.Format)
                throw new InvalidDataException("The finalized audio format does not match the recording.");
            failureStage = AudioCaptureFailureStage.PostProcessing;

            NewAudioCaptured?.Invoke(this, audioFile);
            _postProcessor.Process(audioFile);
            TrackCapture(TelemetryEvents.CaptureCompleted, TelemetryOutcomes.Succeeded);
            return audioFile;
        }
        catch (Exception exception)
        {
            if (failureStage == AudioCaptureFailureStage.RecorderStop && session.Format == AudioFileFormat.Wav)
                _fileAllocator.TryDeleteFile(session.TempAudioPath);

            failure = AudioCaptureFailure.FromException(failureStage, exception);
            TrackCapture(TelemetryEvents.CaptureFailed, TelemetryOutcomes.Failed);
            throw;
        }
        finally
        {
            _stateStore.StopSession(sessionId);
            CaptureStateChanged?.Invoke(
                this,
                new AudioCaptureStateChange(AudioCaptureState.Stopped, failure, sessionId));
        }
    }

    public void CancelCapture()
    {
        AudioCaptureSession? session = _stateStore.TryBeginCancellation();
        if (session is null) return;

        try
        {
            try
            {
                _audioRecorder.CancelCapture();
            }
            catch
            {
                if (session.Format == AudioFileFormat.Wav) _fileAllocator.TryDeleteFile(session.TempAudioPath);
                throw;
            }

            if (session.Format == AudioFileFormat.Wav) DeleteCanceledAudioFile(session.TempAudioPath);
            TrackCapture(TelemetryEvents.CaptureCanceled, TelemetryOutcomes.Canceled);
        }
        catch
        {
            TrackCapture(TelemetryEvents.CaptureFailed, TelemetryOutcomes.Failed);
            throw;
        }
        finally
        {
            _stateStore.StopSession(session.Id);
            CaptureStateChanged?.Invoke(this, new AudioCaptureStateChange(AudioCaptureState.Stopped, SessionId: session.Id));
        }
    }

    public void PauseCapture()
    {
        Guid sessionId = _stateStore.GetRequiredActiveSessionId();
        if (CaptureState is not (AudioCaptureState.Recording or AudioCaptureState.Paused))
            throw new InvalidOperationException("Audio capture cannot pause while finalizing.");
        bool shouldResume = IsPaused;

        if (shouldResume)
        {
            _audioRecorder.Resume();
        }
        else
        {
            _audioRecorder.Pause();
        }

        AudioCaptureState newState = _stateStore.PauseOrResume(sessionId);
        CaptureStateChanged?.Invoke(this, new AudioCaptureStateChange(newState, SessionId: sessionId));
    }

    public void ToggleLocalAudio()
    {
        (AudioCaptureStateSnapshot snapshot, bool changed) = UpdateAudioSettings(
            settings => settings.WithDesktopAudioEnabled(!settings.IsDesktopAudioEnabled),
            settings => _audioRecorder.SetDesktopAudioEnabled(settings.IsDesktopAudioEnabled));

        if (changed)
        {
            DesktopAudioStateChanged?.Invoke(this, snapshot.IsDesktopAudioEnabled);
        }
    }

    public void SelectAudioInputSource(string? sourceId)
    {
        (AudioCaptureStateSnapshot snapshot, bool changed) = UpdateAudioSettings(
            settings => settings.WithAudioInputSource(sourceId),
            settings => _audioRecorder.SetAudioInputSource(settings.ActiveAudioInputSourceId));

        if (changed)
        {
            AudioInputSourceChanged?.Invoke(this, snapshot.SelectedAudioInputSourceId);
        }
    }

    public void ToggleMute()
    {
        (AudioCaptureStateSnapshot snapshot, bool changed) = UpdateAudioSettings(
            settings => settings.WithMuted(!settings.IsMuted),
            settings => _audioRecorder.SetAudioInputSource(settings.ActiveAudioInputSourceId));

        if (changed)
        {
            MutedStateChanged?.Invoke(this, snapshot.IsMuted);
        }
    }

    private (AudioCaptureStateSnapshot Snapshot, bool Changed) UpdateAudioSettings(
        Func<AudioCaptureSettings, AudioCaptureSettings> update,
        Action<AudioCaptureSettings> applyToRecorder)
    {
        lock (_audioRoutingLock)
        {
            AudioCaptureStateSnapshot current = Snapshot;
            AudioCaptureSettings candidate = update(current.Settings);
            if (candidate == current.Settings)
            {
                return (current, false);
            }

            if (current.CaptureState is AudioCaptureState.Recording or AudioCaptureState.Paused)
            {
                applyToRecorder(candidate);
            }

            return (_stateStore.SetSettings(candidate), true);
        }
    }

    private void OnAudioFramesCaptured(object? sender, AudioCaptureFrameBlock block)
    {
        AudioCaptureStateSnapshot snapshot = Snapshot;
        // CaptureKit has already confirmed acceptance. A final in-flight buffer,
        // or one arriving inside Resume(), must not be discarded by UI state.
        if (snapshot.IsRecording && snapshot.SessionId == block.SessionId)
        {
            AudioFramesCaptured?.Invoke(this, block);
        }
    }

    private void DeleteCanceledAudioFile(string filePath)
    {
        if (_fileSystem.FileExists(filePath))
        {
            _fileSystem.DeleteFile(filePath);
        }
    }

    private void TrackCapture(string eventName, string? outcome = null)
    {
        AudioCaptureStateSnapshot snapshot = Snapshot;
        var properties = new Dictionary<string, object?>
        {
            [TelemetryProperties.MediaType] = "audio",
            [TelemetryProperties.CaptureType] = "audio_only",
            [TelemetryProperties.DesktopAudioEnabled] = snapshot.IsDesktopAudioEnabled,
            [TelemetryProperties.AudioInputEnabled] =
                snapshot.SelectedAudioInputSourceId is not null && !snapshot.IsMuted
        };

        if (outcome is not null)
        {
            properties[TelemetryProperties.Outcome] = outcome;
        }

        _telemetryService?.TrackEvent(eventName, properties);
    }
}
