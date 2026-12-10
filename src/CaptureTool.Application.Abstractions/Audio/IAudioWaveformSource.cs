using CaptureTool.Domain.Audio;

namespace CaptureTool.Application.Abstractions.Audio;

/// <summary>
/// Prepares timed peaks from playable media independently of the UI and playback engine.
/// Implementations reuse the WAV/MP3 decoding pipeline, stream PCM, bound output size,
/// honor cancellation, and report failure rather than returning fabricated silence.
/// </summary>
public interface IAudioWaveformSource
{
    Task<AudioWaveformEnvelope> PrepareAsync(string audioPath, CancellationToken cancellationToken);
}
