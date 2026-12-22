namespace CaptureTool.Domain.Audio;

/// <summary>A nonempty interval on the original audio timeline, with an exclusive end.</summary>
public sealed record AudioTrimRange
{
    public TimeSpan Start { get; }
    public TimeSpan End { get; }

    public AudioTrimRange(TimeSpan start, TimeSpan end)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(start, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(end, start);
        Start = start;
        End = end;
    }

    public TimeSpan Clamp(TimeSpan position) => TimeSpan.FromTicks(Math.Clamp(position.Ticks, Start.Ticks, End.Ticks));
}
