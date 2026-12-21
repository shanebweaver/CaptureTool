using CaptureTool.Domain.Audio;

namespace CaptureTool.Infrastructure.Edit.Windows.Audio;

/// <summary>
/// Accumulates interleaved PCM16 without a duration estimate. Use decoded frames for
/// continuous audio so rounding individual packet timestamps cannot accumulate drift.
/// </summary>
internal sealed class PcmWaveformBuilder
{
    private readonly List<AudioWaveformBin> _bins = [];
    private readonly uint _rate;
    private readonly int _channels;
    private readonly int _limit;
    private long _framesPerBin;
    private long? _origin;
    private long _segmentStart;
    private long _segmentFrames;
    private long _binStart;
    private long _binFrames;
    private int _peak;
    private bool _streamTick;

    public PcmWaveformBuilder(uint rate, int channels, int limit = 262_144)
    {
        ArgumentOutOfRangeException.ThrowIfZero(rate);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(channels);
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 2);
        _rate = rate;
        _channels = channels;
        _limit = limit;
        _framesPerBin = Math.Max(1, (rate + 10L) / 20);
    }

    private long Position => checked(_segmentStart +
        (long)(((Int128)_segmentFrames * TimeSpan.TicksPerSecond + _rate / 2) / _rate));

    public void StreamTick(long timestamp)
    {
        _origin ??= timestamp;
        _streamTick = true;
    }

    public void Append(ReadOnlySpan<short> samples, long timestamp, CancellationToken token)
    {
        if (samples.Length % _channels != 0) throw new InvalidDataException("Incomplete PCM frame.");
        if (samples.IsEmpty) return;

        _origin ??= timestamp;
        long start = checked(timestamp - _origin.Value);
        // Windows can trim decoder delay from the first PCM packet while
        // retaining compressed packet timestamps. Only a stream tick marks
        // a gap. Otherwise the decoded frames are contiguous.
        if (_streamTick && start > Position)
        {
            Flush();
            _segmentStart = start;
            _segmentFrames = 0;
        }
        _streamTick = false;

        while (!samples.IsEmpty)
        {
            token.ThrowIfCancellationRequested();
            if (_binFrames == 0)
            {
                if (_bins.Count == _limit) Coarsen(token);
                _binStart = Position;
            }
            int frames = (int)Math.Min(_framesPerBin - _binFrames, Math.Min(4096, samples.Length / _channels));
            int count = frames * _channels;
            foreach (short sample in samples[..count]) _peak = Math.Max(_peak, Math.Abs((int)sample));
            samples = samples[count..];
            _segmentFrames += frames;
            _binFrames += frames;
            if (_binFrames == _framesPerBin) Flush();
        }
    }

    public AudioWaveformEnvelope Finish(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        Flush();
        if (_bins.Count == 0) throw new InvalidDataException("The file contains no decodable audio.");
        return new(TimeSpan.FromTicks(Position), _bins);
    }

    private void Flush()
    {
        if (_binFrames == 0) return;
        _bins.Add(new(TimeSpan.FromTicks(_binStart), TimeSpan.FromTicks(Position), _peak / 32768d));
        _binFrames = 0;
        _peak = 0;
    }

    private void Coarsen(CancellationToken token)
    {
        int written = 0;
        for (int i = 0; i < _bins.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            var bin = _bins[i];
            // Only merge neighbors with continuous coverage. A dropout must
            // remain unmeasured even after multiple reductions.
            if (i + 1 < _bins.Count && bin.End == _bins[i + 1].Start)
            {
                var next = _bins[++i];
                bin = new(bin.Start, next.End, Math.Max(bin.Peak, next.Peak));
            }
            _bins[written++] = bin;
        }
        if (written == _bins.Count) throw new InvalidDataException("Too many discontinuities in the audio.");
        _bins.RemoveRange(written, _bins.Count - written);
        _framesPerBin = checked(_framesPerBin * 2);
    }
}
