using CaptureTool.Domain.Capture;
using CaptureTool.Domain.FileSystem;

namespace CaptureTool.Application.Abstractions.Capture;

public interface IAudioRecorder
{
    event EventHandler<AudioCaptureFrameBlock>? AudioFramesCaptured;

    void Pause();
    void Resume();
    void StartCapture(AudioCaptureRecordingOptions options);
    AudioFile StopCapture();
    void CancelCapture();
    void SetDesktopAudioEnabled(bool enabled);
    void SetAudioInputSource(string? sourceId);
}

public readonly record struct AudioCaptureRecordingOptions(
    string OutputPath,
    bool CaptureDesktopAudio,
    string? AudioInputSourceId = null,
    int AudioInputVolumePercentage = 100,
    Guid SessionId = default,
    AudioFileFormat Format = AudioFileFormat.Wav);
