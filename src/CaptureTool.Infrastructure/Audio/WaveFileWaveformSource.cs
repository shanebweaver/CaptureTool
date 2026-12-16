using CaptureTool.Application.Abstractions.Audio;
using CaptureTool.Domain.Audio;
using System.Buffers.Binary;
using System.Text;

namespace CaptureTool.Infrastructure.Audio;

/// <summary>
/// The editor's existing PCM/float RIFF reader, isolated behind the shared preparation
/// contract. The Windows decoder from #519 will replace this registration for WAV/MP3.
/// </summary>
public sealed class WaveFileWaveformSource : IAudioWaveformSource
{
    internal const int MaximumBinCount = 262_144;

    public Task<AudioWaveformEnvelope> PrepareAsync(string audioPath, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(audioPath);
        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            // Closing/renaming a document can release its working copy while a canceled
            // read is unwinding. Never hold the scratch file against deletion.
            using FileStream stream = new(audioPath, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            return Read(stream, cancellationToken);
        }, cancellationToken);
    }

    internal static AudioWaveformEnvelope Read(Stream stream, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using BinaryReader reader = new(stream, Encoding.UTF8, leaveOpen: true);
        if (ReadFourCc(reader) != "RIFF") throw new NotSupportedException("Waveform source is not RIFF audio.");
        long riffEnd = 8L + reader.ReadUInt32();
        if (ReadFourCc(reader) != "WAVE") throw new NotSupportedException("Waveform source is not WAVE audio.");
        if (riffEnd < 12 || riffEnd > stream.Length) throw new InvalidDataException("The RIFF payload is truncated.");

        WaveFormat? format = null;
        long dataOffset = -1, dataLength = 0;
        while (stream.Position < riffEnd)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (riffEnd - stream.Position < 8) throw new InvalidDataException("Incomplete WAVE chunk header.");
            string chunkId = ReadFourCc(reader);
            uint chunkSize = reader.ReadUInt32();
            long chunkStart = stream.Position;
            long payloadEnd = chunkStart + chunkSize;
            if (payloadEnd > riffEnd) throw new InvalidDataException("The WAVE chunk is truncated.");
            // CaptureKit's WAV writer omits a final odd-byte pad. Accept that
            // producer convention while still enforcing every payload boundary.
            long nextChunk = Math.Min(riffEnd, payloadEnd + (chunkSize % 2));
            if (chunkId == "fmt ")
            {
                if (format is not null) throw new NotSupportedException("Multiple WAVE formats are unsupported.");
                format = ReadFormat(reader, chunkSize);
            }
            else if (chunkId == "data")
            {
                if (dataOffset >= 0) throw new NotSupportedException("Multiple WAVE data chunks are unsupported.");
                dataOffset = chunkStart;
                dataLength = chunkSize;
            }

            stream.Position = nextChunk;
        }

        if (format is not { } waveFormat || dataOffset < 0) throw new InvalidDataException("WAVE format or audio data is missing.");
        if (!waveFormat.IsSupported) throw new NotSupportedException("Unsupported WAVE sample format.");
        if (dataLength % waveFormat.BlockAlign != 0) throw new InvalidDataException("Incomplete audio frame.");
        stream.Position = dataOffset;
        return ReadEnvelope(stream, waveFormat, dataLength, cancellationToken);
    }

    private static AudioWaveformEnvelope ReadEnvelope(Stream stream, WaveFormat format, long dataLength, CancellationToken token)
    {
        long totalFrames = dataLength / format.BlockAlign;
        TimeSpan duration = FrameTime(totalFrames, format.SampleRate);
        if (totalFrames == 0) return new(duration, []);
        // Use approximately 50 ms spans, coarsening longer files to bound storage.
        // Time is always derived from sample frames, including the final partial span.
        long framesPerBin = Math.Max(1, Math.Max((long)Math.Round(format.SampleRate * .05),
            (totalFrames + MaximumBinCount - 1) / MaximumBinCount));
        int count = (int)((totalFrames + framesPerBin - 1) / framesPerBin);
        double[] peaks = new double[count];
        byte[] buffer = new byte[Math.Max(format.BlockAlign, 64 * 1024 / format.BlockAlign * format.BlockAlign)];
        long framesRead = 0;
        while (framesRead < totalFrames)
        {
            token.ThrowIfCancellationRequested();
            int bytes = (int)Math.Min(buffer.Length, (totalFrames - framesRead) * format.BlockAlign);
            stream.ReadExactly(buffer.AsSpan(0, bytes));
            for (int offset = 0; offset < bytes; offset += format.BlockAlign, framesRead++)
            {
                if ((framesRead & 4095) == 0) token.ThrowIfCancellationRequested();
                int bin = (int)(framesRead / framesPerBin);
                peaks[bin] = Math.Max(peaks[bin], GetFramePeak(buffer.AsSpan(offset, format.BlockAlign), format));
            }
        }

        AudioWaveformBin[] bins = new AudioWaveformBin[count];
        for (int i = 0; i < count; i++)
        {
            if ((i & 4095) == 0) token.ThrowIfCancellationRequested();
            bins[i] = new(FrameTime(i * framesPerBin, format.SampleRate),
                FrameTime(Math.Min(totalFrames, (i + 1) * framesPerBin), format.SampleRate), peaks[i]);
        }

        return new(duration, bins);
    }

    private static TimeSpan FrameTime(long frame, uint sampleRate)
        => TimeSpan.FromTicks((long)Math.Round(frame * (double)TimeSpan.TicksPerSecond / sampleRate));

    private static WaveFormat ReadFormat(BinaryReader reader, uint size)
    {
        if (size < 16) throw new InvalidDataException("Incomplete WAVE format.");
        ushort encoding = reader.ReadUInt16();
        ushort channels = reader.ReadUInt16();
        uint rate = reader.ReadUInt32();
        _ = reader.ReadUInt32();
        ushort align = reader.ReadUInt16();
        ushort bits = reader.ReadUInt16();
        if (encoding == 0xFFFE)
        {
            if (size < 40 || reader.ReadUInt16() < 22) throw new InvalidDataException("Incomplete extensible WAVE format.");
            _ = reader.ReadUInt16(); // Valid bits are left-aligned in the sample container.
            _ = reader.ReadUInt32(); // Channel mask does not change frame timing.
            var subFormat = new Guid(reader.ReadBytes(16));
            encoding = subFormat == new Guid("00000001-0000-0010-8000-00aa00389b71") ? (ushort)1
                : subFormat == new Guid("00000003-0000-0010-8000-00aa00389b71") ? (ushort)3 : (ushort)0;
        }

        return new(encoding, channels, rate, align, bits);
    }

    private static double GetFramePeak(ReadOnlySpan<byte> frame, WaveFormat format)
    {
        int bytesPerSample = format.BitsPerSample / 8;
        double peak = 0;
        for (int channel = 0; channel < format.Channels; channel++)
        {
            ReadOnlySpan<byte> sample = frame[(channel * bytesPerSample)..];
            double value = format.Encoding == 3
                ? BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(sample))
                : format.BitsPerSample switch
                {
                    8 => (sample[0] - 128) / 128d,
                    16 => BinaryPrimitives.ReadInt16LittleEndian(sample) / 32768d,
                    24 => ReadSigned24Bit(sample) / 8388608d,
                    32 => BinaryPrimitives.ReadInt32LittleEndian(sample) / 2147483648d,
                    _ => 0
                };
            if (double.IsFinite(value)) peak = Math.Max(peak, Math.Min(1, Math.Abs(value)));
        }

        return peak;
    }

    private static int ReadSigned24Bit(ReadOnlySpan<byte> sample)
    {
        int value = sample[0] | (sample[1] << 8) | (sample[2] << 16);
        return (value & 0x800000) != 0 ? value | unchecked((int)0xFF000000) : value;
    }

    private static string ReadFourCc(BinaryReader reader)
    {
        Span<byte> bytes = stackalloc byte[4];
        reader.BaseStream.ReadExactly(bytes);
        return Encoding.ASCII.GetString(bytes);
    }

    private readonly record struct WaveFormat(ushort Encoding, ushort Channels, uint SampleRate, ushort BlockAlign, ushort BitsPerSample)
    {
        public bool IsSupported => Channels > 0 && SampleRate is > 0 and <= 768000 &&
            BitsPerSample is 8 or 16 or 24 or 32 && BlockAlign == Channels * (BitsPerSample / 8) &&
            (Encoding == 1 || Encoding == 3 && BitsPerSample == 32);
    }
}
