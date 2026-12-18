using CaptureTool.Domain.Audio;
using CaptureTool.Domain.Capture;

namespace CaptureTool.Infrastructure.Edit.Windows.Audio;

internal sealed class Mp3WaveformReader : IPcmSink
{
    private PcmWaveformBuilder _peaks = null!;

    public static AudioWaveformEnvelope Read(string path, CancellationToken token)
    {
        var sink = new Mp3WaveformReader();
        WindowsPcmReader.Read(path, AudioFileFormat.Mp3, sink, token);
        return sink._peaks.Finish(token);
    }

    public void Begin(PcmFormat format) => _peaks = new(format.Rate, format.Channels);
    public void StreamTick(long timestamp) => _peaks.StreamTick(timestamp);
    public void Write(ReadOnlySpan<short> samples, long timestamp, CancellationToken token) =>
        _peaks.Append(samples, timestamp, token);
    public void Complete(CancellationToken token) { }
}
