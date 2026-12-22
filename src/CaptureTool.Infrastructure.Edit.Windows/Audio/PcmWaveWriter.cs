using System.Runtime.InteropServices;

namespace CaptureTool.Infrastructure.Edit.Windows.Audio;

internal sealed class PcmWaveWriter(Stream output) : IPcmSink
{
    private PcmFormat _format;

    public PcmFormat SelectFormat(PcmFormat source) =>
        new(Math.Clamp(source.Rate, 8000u, 48000u), Math.Min(source.Channels, 2));

    public void Begin(PcmFormat format)
    {
        _format = format;
        output.Position = 44;
    }

    public void Write(ReadOnlySpan<short> samples, long timestamp, CancellationToken token)
    {
        var bytes = MemoryMarshal.AsBytes(samples);
        if (output.Position + bytes.Length - 8 > uint.MaxValue)
            throw new IOException("Audio exceeds the RIFF file size limit.");
        output.Write(bytes);
    }

    public void Complete(CancellationToken token)
    {
        uint size = checked((uint)(output.Position - 44));
        if (size == 0) throw new InvalidDataException("No decoded audio.");
        output.Position = 0;
        using var writer = new BinaryWriter(output, System.Text.Encoding.ASCII, leaveOpen: true);
        writer.Write("RIFF"u8);
        writer.Write(checked(size + 36));
        writer.Write("WAVEfmt "u8);
        writer.Write(16);
        writer.Write((ushort)1);
        writer.Write((ushort)_format.Channels);
        writer.Write(_format.Rate);
        writer.Write(checked((uint)(_format.Rate * _format.Stride)));
        writer.Write((ushort)_format.Stride);
        writer.Write((ushort)16);
        writer.Write("data"u8);
        writer.Write(size);
        output.Position = output.Length;
    }
}
