namespace CaptureTool.Domain.Audio;

/// <summary>
/// A peak over successfully recorded mixed-audio frames. Frame offsets exclude
/// paused wall time. Null means unmeasured audio; zero means verified silence.
/// Producers must know the PCM encoding and write outcome before supplying a peak.
/// Summaries should span at most 50 ms where practical to preserve event timing.
/// </summary>
public readonly record struct AudioWaveformFrameBlock
{
    public long FirstFrame { get; }
    public long FrameCount { get; }
    public uint SampleRate { get; }
    public double? Peak { get; }
    public long EndFrame => FirstFrame + FrameCount;

    public AudioWaveformFrameBlock(long firstFrame, long frameCount, uint sampleRate, double? peak)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(firstFrame);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(frameCount);
        if (sampleRate is 0 or > 768000) throw new ArgumentOutOfRangeException(nameof(sampleRate));
        if (peak is { } value && (!double.IsFinite(value) || value is < 0 or > 1))
            throw new ArgumentOutOfRangeException(nameof(peak));
        _ = FrameTime(checked(firstFrame + frameCount), sampleRate);
        FirstFrame = firstFrame;
        FrameCount = frameCount;
        SampleRate = sampleRate;
        Peak = peak;
    }

    internal static TimeSpan FrameTime(long frame, uint sampleRate)
        => TimeSpan.FromTicks(checked((long)(((Int128)frame * TimeSpan.TicksPerSecond + sampleRate / 2) / sampleRate)));
}
