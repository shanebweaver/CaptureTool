namespace CaptureTool.Domain.Audio;

/// <summary>Coverage distinguishes measured silence (zero peak) from missing audio information.</summary>
public readonly record struct AudioWaveformRange(double Peak, TimeSpan CoveredDuration, TimeSpan Duration)
{
    public bool HasData => CoveredDuration > TimeSpan.Zero;
    public bool IsComplete => Duration > TimeSpan.Zero && CoveredDuration == Duration;
}
