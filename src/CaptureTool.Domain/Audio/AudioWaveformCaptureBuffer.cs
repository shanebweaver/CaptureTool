namespace CaptureTool.Domain.Audio;

/// <summary>
/// Bounded recent history for live display. Append every recorded block before
/// throttling snapshots. Older display history can expire; the completed file
/// remains authoritative for full-recording playback. Callers serialize access.
/// </summary>
public sealed class AudioWaveformCaptureBuffer
{
    public const int DefaultMaximumBinCount = 8192;
    public static readonly TimeSpan DefaultHistoryDuration = TimeSpan.FromMinutes(5);
    private readonly record struct FrameBin(long Start, long End, double Peak);
    private readonly FrameBin[] _bins;
    private readonly long _framesPerBin;
    private readonly long _historyFrames;
    private int _first;
    private long _retainedFromFrame;

    public uint SampleRate { get; }
    public long FramePosition { get; private set; }
    public int Count { get; private set; }
    public TimeSpan Duration => AudioWaveformFrameBlock.FrameTime(FramePosition, SampleRate);
    public TimeSpan RetainedFrom => AudioWaveformFrameBlock.FrameTime(_retainedFromFrame, SampleRate);

    public AudioWaveformCaptureBuffer(uint sampleRate, int maximumBinCount = DefaultMaximumBinCount, TimeSpan? historyDuration = null)
    {
        if (sampleRate is 0 or > 768000) throw new ArgumentOutOfRangeException(nameof(sampleRate));
        if (maximumBinCount is <= 0 or > DefaultMaximumBinCount) throw new ArgumentOutOfRangeException(nameof(maximumBinCount));
        TimeSpan history = historyDuration ?? DefaultHistoryDuration;
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(history, TimeSpan.Zero);
        SampleRate = sampleRate;
        _bins = new FrameBin[maximumBinCount];
        _framesPerBin = Math.Max(1, (sampleRate + 10L) / 20);
        _historyFrames = Math.Max(1, checked((long)((Int128)history.Ticks * sampleRate / TimeSpan.TicksPerSecond)));
    }

    public void Append(AudioWaveformFrameBlock block)
    {
        if (block.SampleRate != SampleRate || block.FrameCount <= 0)
            throw new ArgumentException("Blocks must have the session's sample rate and contain recorded frames.", nameof(block));
        if (block.FirstFrame < FramePosition)
            throw new ArgumentException("Recorded frame blocks must be ordered and non-overlapping.", nameof(block));

        FramePosition = block.EndFrame;
        _retainedFromFrame = Math.Max(_retainedFromFrame, Math.Max(0, FramePosition - _historyFrames));
        TrimHistory();
        if (block.Peak is not { } peak) return;

        long start = Math.Max(block.FirstFrame, _retainedFromFrame);
        while (start < block.EndFrame)
        {
            long length = Math.Min(_framesPerBin - start % _framesPerBin, block.EndFrame - start);
            long end = start + length;
            int lastIndex = (_first + Count - 1) % _bins.Length;
            if (Count > 0 && _bins[lastIndex].End == start && _bins[lastIndex].Start / _framesPerBin == start / _framesPerBin)
            {
                FrameBin last = _bins[lastIndex];
                _bins[lastIndex] = last with { End = end, Peak = Math.Max(last.Peak, peak) };
            }
            else
            {
                if (Count == _bins.Length)
                {
                    _retainedFromFrame = Math.Max(_retainedFromFrame, _bins[_first].End);
                    RemoveFirst();
                }
                _bins[(_first + Count) % _bins.Length] = new(start, end, peak);
                Count++;
            }
            start = end;
        }
    }

    /// <summary>Immutable snapshot whose cost is bounded by retained history, not session duration.</summary>
    public AudioWaveformEnvelope CreateSnapshot()
    {
        var bins = new AudioWaveformBin[Count];
        for (int i = 0; i < Count; i++)
        {
            FrameBin bin = _bins[(_first + i) % _bins.Length];
            bins[i] = new(AudioWaveformFrameBlock.FrameTime(bin.Start, SampleRate),
                AudioWaveformFrameBlock.FrameTime(bin.End, SampleRate), bin.Peak);
        }
        return new(Duration, bins);
    }

    private void TrimHistory()
    {
        while (Count > 0 && _bins[_first].End <= _retainedFromFrame) RemoveFirst();
        if (Count > 0 && _bins[_first].Start < _retainedFromFrame)
            _bins[_first] = _bins[_first] with { Start = _retainedFromFrame };
    }

    private void RemoveFirst()
    {
        _first = (_first + 1) % _bins.Length;
        Count--;
    }
}
