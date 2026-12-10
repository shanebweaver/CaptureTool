namespace CaptureTool.Domain.Audio;

/// <summary>
/// Immutable, time-indexed peaks. Queries preserve maxima and measured coverage in O(log N),
/// so rendering cost depends on available width rather than recording length.
/// </summary>
public sealed class AudioWaveformEnvelope
{
    private readonly AudioWaveformBin[] _bins;
    private readonly long[] _coveredTicks;
    private readonly double[] _peaks;
    private readonly int _leafCount;

    public TimeSpan Duration { get; }
    public int Count => _bins.Length;
    public bool IsComplete => Duration > TimeSpan.Zero && _coveredTicks[^1] == Duration.Ticks;
    public AudioWaveformBin this[int index] => _bins[index];

    public AudioWaveformEnvelope(TimeSpan duration, IReadOnlyList<AudioWaveformBin> bins)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(duration, TimeSpan.Zero);
        ArgumentNullException.ThrowIfNull(bins);
        Duration = duration;
        _bins = new AudioWaveformBin[bins.Count];
        _coveredTicks = new long[bins.Count + 1];
        TimeSpan previousEnd = TimeSpan.Zero;
        for (int i = 0; i < bins.Count; i++)
        {
            AudioWaveformBin bin = bins[i];
            if (bin.Start < previousEnd || bin.End <= bin.Start || bin.End > duration)
            {
                throw new ArgumentException("Spans must be ordered, non-overlapping, and within the duration.", nameof(bins));
            }

            _bins[i] = bin;
            _coveredTicks[i + 1] = _coveredTicks[i] + (bin.End - bin.Start).Ticks;
            previousEnd = bin.End;
        }

        _leafCount = 1;
        while (_leafCount < bins.Count)
        {
            _leafCount = checked(_leafCount * 2);
        }

        _peaks = new double[checked(_leafCount * 2)];
        for (int i = 0; i < _bins.Length; i++)
        {
            _peaks[_leafCount + i] = _bins[i].Peak;
        }

        for (int i = _leafCount - 1; i > 0; i--)
        {
            _peaks[i] = Math.Max(_peaks[i * 2], _peaks[i * 2 + 1]);
        }
    }

    /// <summary>Queries [start, end), clipped to the recording. Gaps never count as silence.</summary>
    public AudioWaveformRange Query(TimeSpan start, TimeSpan end)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(end, start);
        long startTicks = Math.Clamp(start.Ticks, 0, Duration.Ticks);
        long endTicks = Math.Clamp(end.Ticks, 0, Duration.Ticks);
        TimeSpan queryDuration = TimeSpan.FromTicks(endTicks - startTicks);
        if (startTicks == endTicks)
        {
            return new(0, TimeSpan.Zero, queryDuration);
        }

        int first = FindFirstEndingAfter(startTicks);
        int afterLast = FindFirstStartingAtOrAfter(endTicks);
        if (first >= afterLast)
        {
            return new(0, TimeSpan.Zero, queryDuration);
        }

        long covered = _coveredTicks[afterLast] - _coveredTicks[first];
        covered -= Math.Max(0, startTicks - _bins[first].Start.Ticks);
        covered -= Math.Max(0, _bins[afterLast - 1].End.Ticks - endTicks);

        double peak = 0;
        for (int left = first + _leafCount, right = afterLast + _leafCount; left < right; left /= 2, right /= 2)
        {
            if ((left & 1) != 0) peak = Math.Max(peak, _peaks[left++]);
            if ((right & 1) != 0) peak = Math.Max(peak, _peaks[--right]);
        }

        return new(peak, TimeSpan.FromTicks(covered), queryDuration);
    }

    private int FindFirstEndingAfter(long ticks)
    {
        int low = 0, high = _bins.Length;
        while (low < high)
        {
            int middle = low + (high - low) / 2;
            if (_bins[middle].End.Ticks <= ticks) low = middle + 1;
            else high = middle;
        }

        return low;
    }

    private int FindFirstStartingAtOrAfter(long ticks)
    {
        int low = 0, high = _bins.Length;
        while (low < high)
        {
            int middle = low + (high - low) / 2;
            if (_bins[middle].Start.Ticks < ticks) low = middle + 1;
            else high = middle;
        }

        return low;
    }
}
