namespace CaptureTool.Domain.Audio;

/// <summary>A measured peak over [Start, End) in recording time, independent of display geometry.</summary>
public readonly record struct AudioWaveformBin
{
    public TimeSpan Start { get; }
    public TimeSpan End { get; }
    public double Peak { get; }

    public AudioWaveformBin(TimeSpan start, TimeSpan end, double peak)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(start, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(end, start);
        if (!double.IsFinite(peak) || peak is < 0 or > 1)
        {
            throw new ArgumentOutOfRangeException(nameof(peak));
        }

        Start = start;
        End = end;
        Peak = peak;
    }
}
