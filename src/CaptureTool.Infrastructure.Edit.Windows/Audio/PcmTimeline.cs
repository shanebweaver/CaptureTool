namespace CaptureTool.Infrastructure.Edit.Windows.Audio;

/// <summary>
/// Windows can remove MP3 decoder delay but keep the compressed packet timestamps.
/// Count continuous decoded frames for both the waveform and selections. Only a
/// stream tick can introduce a gap in the timeline.
/// </summary>
internal sealed class PcmTimeline(uint rate)
{
    private long? _origin;
    private bool _streamTick;

    public long SegmentStart { get; private set; }
    public long Frames { get; private set; }
    public long Position => checked(SegmentStart +
        (long)(((Int128)Frames * TimeSpan.TicksPerSecond + rate / 2) / rate));

    public void StreamTick(long timestamp)
    {
        _origin ??= timestamp;
        _streamTick = true;
    }

    public void BeginSample(long timestamp)
    {
        _origin ??= timestamp;
        if (!_streamTick) return;
        _streamTick = false;
        long start = checked(timestamp - _origin.Value);
        if (start <= Position) return;
        SegmentStart = start;
        Frames = 0;
    }

    public void Advance(int frames) => Frames = checked(Frames + frames);
}
