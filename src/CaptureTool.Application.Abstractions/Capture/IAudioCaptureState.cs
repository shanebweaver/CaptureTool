using CaptureTool.Domain.Capture;
using CaptureTool.Domain.FileSystem;

namespace CaptureTool.Application.Abstractions.Capture;

public interface IAudioCaptureState
{
    event EventHandler<AudioCaptureStateChange>? CaptureStateChanged;
    event EventHandler<bool>? MutedStateChanged;
    event EventHandler<bool>? DesktopAudioStateChanged;
    event EventHandler<string?>? AudioInputSourceChanged;
    event EventHandler<AudioFile>? NewAudioCaptured;
    event EventHandler<AudioCaptureFrameBlock>? AudioFramesCaptured;

    Guid? SessionId { get; }

    bool IsRecording { get; }
    bool IsPaused { get; }
    bool IsMuted { get; }
    bool IsDesktopAudioEnabled { get; }
    string? SelectedAudioInputSourceId { get; }
    AudioCaptureState CaptureState { get; }
    Task PendingAutoSaves { get; }
}
