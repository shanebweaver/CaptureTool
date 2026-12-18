using CaptureTool.Application.Abstractions.Capture;
using CaptureTool.Domain.Capture;

namespace CaptureTool.Application.Capture.Audio;

internal sealed class AudioCaptureSession
{
    public Guid Id { get; } = Guid.NewGuid();
    public string TempAudioPath { get; }
    public AudioFileFormat Format { get; }
    public AudioCaptureState CaptureState { get; private set; } = AudioCaptureState.Recording;
    public AudioCaptureSettings Settings { get; private set; }

    public AudioCaptureSession(string tempAudioPath, AudioCaptureSettings settings, AudioFileFormat format)
    {
        TempAudioPath = tempAudioPath;
        Format = format;
        Settings = settings;
    }

    public bool IsRecording => CaptureState is AudioCaptureState.Recording or AudioCaptureState.Paused or AudioCaptureState.Finalizing;
    public bool IsPaused => CaptureState == AudioCaptureState.Paused;

    public AudioCaptureRecordingOptions CreateRecordingOptions()
        => new(
            TempAudioPath,
            Settings.IsDesktopAudioEnabled,
            Settings.ActiveAudioInputSourceId,
            SessionId: Id,
            Format: Format);

    public AudioCaptureState PauseOrResume()
    {
        if (CaptureState is not (AudioCaptureState.Recording or AudioCaptureState.Paused))
        {
            throw new InvalidOperationException("Audio capture is not in progress.");
        }

        CaptureState = IsPaused
            ? AudioCaptureState.Recording
            : AudioCaptureState.Paused;

        return CaptureState;
    }

    public void SetSettings(AudioCaptureSettings settings)
    {
        Settings = settings;
    }

    public void BeginFinalization()
    {
        if (CaptureState is not (AudioCaptureState.Recording or AudioCaptureState.Paused))
            throw new InvalidOperationException("Audio capture is not ready to finalize.");
        CaptureState = AudioCaptureState.Finalizing;
    }
}
