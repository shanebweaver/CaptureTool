using CaptureTool.Domain.Audio;

namespace CaptureTool.Application.Abstractions.Capture;

/// <summary>A measured or unknown span of saved audio, scoped to one recording.</summary>
public readonly record struct AudioCaptureFrameBlock(Guid SessionId, AudioWaveformFrameBlock Frames);
