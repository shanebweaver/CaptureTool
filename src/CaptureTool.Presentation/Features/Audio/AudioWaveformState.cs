using CaptureTool.Domain.Audio;

namespace CaptureTool.Presentation.Features.Audio;

public enum AudioWaveformAvailability { Unavailable, Loading, Partial, Ready, Failed }
public enum AudioWaveformMediaState { Unavailable, Loading, Ready, Playing, Paused, Recording, Finalizing, Failed }

/// <summary>
/// One source-scoped projection for binding. Duration and position come from media,
/// independently of waveform preparation. A new source must replace this entire snapshot.
/// </summary>
public sealed record AudioWaveformState
{
    public Guid SourceId { get; }
    public AudioWaveformMode Mode { get; }
    public TimeSpan? Duration { get; }
    public TimeSpan Position { get; }
    public AudioTrimRange? Trim { get; }
    public AudioWaveformMediaState MediaState { get; }
    public AudioWaveformAvailability Availability { get; }
    public AudioWaveformEnvelope? Envelope { get; }
    public bool IsPlaying => MediaState == AudioWaveformMediaState.Playing;
    public bool CanSeek => Mode == AudioWaveformMode.Playback && Duration > TimeSpan.Zero &&
        MediaState is AudioWaveformMediaState.Ready or AudioWaveformMediaState.Playing or AudioWaveformMediaState.Paused;

    public AudioWaveformState(Guid sourceId, AudioWaveformMode mode, TimeSpan? duration, TimeSpan position,
        AudioWaveformMediaState mediaState, AudioWaveformAvailability availability, AudioWaveformEnvelope? envelope = null,
        AudioTrimRange? trim = null)
    {
        if (sourceId == Guid.Empty) throw new ArgumentException("A source/session identity is required.", nameof(sourceId));
        if (duration < TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(duration));
        if (availability == AudioWaveformAvailability.Ready && envelope?.IsComplete != true)
            throw new ArgumentException("Ready waveform data must cover the recording, including measured silence.", nameof(envelope));
        if (availability == AudioWaveformAvailability.Partial && envelope is not { Count: > 0 })
            throw new ArgumentException("Partial waveform data must contain measured spans.", nameof(envelope));
        if (availability is not (AudioWaveformAvailability.Ready or AudioWaveformAvailability.Partial) && envelope is not null)
            throw new ArgumentException("Only ready or partial states can contain waveform data.", nameof(envelope));

        SourceId = sourceId;
        Mode = mode;
        Duration = duration;
        Trim = trim;
        Position = trim?.Clamp(position) ?? TimeSpan.FromTicks(Math.Clamp(position.Ticks, 0, duration?.Ticks ?? long.MaxValue));
        MediaState = mediaState;
        Availability = availability;
        Envelope = envelope;
    }

    public AudioWaveformState WithMedia(TimeSpan? duration, TimeSpan position, AudioWaveformMediaState mediaState)
        => new(SourceId, Mode, duration, position, mediaState, Availability, Envelope, Trim);

    public AudioWaveformState WithTrim(AudioTrimRange? trim)
        => new(SourceId, Mode, Duration, Position, MediaState, Availability, Envelope, trim);

    public AudioWaveformState WithWaveform(AudioWaveformAvailability availability, AudioWaveformEnvelope? envelope = null)
        => new(SourceId, Mode, Duration, Position, MediaState, availability, envelope, Trim);
}
