using CaptureTool.Domain.Audio;
using CaptureTool.Infrastructure.Audio;

namespace CaptureTool.Infrastructure.Tests.Audio;

[TestClass]
public sealed class WaveFileWaveformSourceTests
{
    [TestMethod]
    [DataRow(44100, 1)]
    [DataRow(48000, 2)]
    public void Read_PlacesPeaksInSampleTimeIncludingFinalPartialSpan(int rate, int channels)
    {
        int frames = rate * 2 + 123;
        using var wave = CreateWave(rate, channels, 16, 1, frames, (frame, channel) =>
            frame == rate && channel == channels - 1 || frame == frames - 1 ? .25 : 0);
        AudioWaveformEnvelope result = WaveFileWaveformSource.Read(wave);
        Assert.IsTrue(result.IsComplete);
        Assert.AreEqual(.25, result.Query(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1.05)).Peak);
        Assert.AreEqual(0, result.Query(TimeSpan.Zero, TimeSpan.FromSeconds(1)).Peak);
        Assert.AreEqual(.25, result[result.Count - 1].Peak);
        Assert.AreEqual(result.Duration, result[result.Count - 1].End);
        Assert.AreEqual(TimeSpan.FromTicks((long)Math.Round(frames * (double)TimeSpan.TicksPerSecond / rate)), result.Duration);
    }

    [TestMethod]
    [DataRow(8, 1)]
    [DataRow(16, 1)]
    [DataRow(24, 1)]
    [DataRow(32, 1)]
    [DataRow(32, 3)]
    public void Read_PreservesAbsoluteLevelsForSupportedFormats(int bits, int encoding)
    {
        using var wave = CreateWave(8000, 2, bits, encoding, 8000, (_, channel) => channel == 0 ? -.25 : .125);
        var result = WaveFileWaveformSource.Read(wave);
        Assert.AreEqual(.25, result.Query(TimeSpan.Zero, result.Duration).Peak);
    }

    [TestMethod]
    [DataRow(1)]
    [DataRow(3)]
    [DataRow(7)]
    public void Read_ExtensibleFormatUsesTheCompleteSubformatGuid(int encoding)
    {
        using var wave = CreateWave(8000, 2, 32, encoding, 8000, (_, _) => .25);
        byte[] original = wave.ToArray();
        using var extensible = new MemoryStream();
        using (var writer = new BinaryWriter(extensible, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            writer.Write(original.AsSpan(0, 4));
            writer.Write((uint)(original.Length + 24 - 8));
            writer.Write(original.AsSpan(8, 8));
            writer.Write(40); // WAVEFORMATEXTENSIBLE adds 24 bytes to the base format.
            writer.Write((ushort)0xFFFE);
            writer.Write(original.AsSpan(22, 14));
            writer.Write((ushort)22); writer.Write((ushort)32); writer.Write(3u);
            writer.Write(new Guid($"{encoding:x8}-0000-0010-8000-00aa00389b71").ToByteArray());
            writer.Write(original.AsSpan(36));
        }
        extensible.Position = 0;
        if (encoding == 7)
        {
            Assert.ThrowsExactly<NotSupportedException>(() => WaveFileWaveformSource.Read(extensible));
        }
        else
        {
            var result = WaveFileWaveformSource.Read(extensible);
            Assert.IsTrue(result.IsComplete);
            Assert.AreEqual(.25, result.Query(TimeSpan.Zero, result.Duration).Peak);
        }
    }

    [TestMethod]
    public void Read_SilenceIsCompleteMeasuredData()
    {
        using var wave = CreateWave(8000, 1, 16, 1, 8000, (_, _) => 0);
        var result = WaveFileWaveformSource.Read(wave);
        Assert.IsTrue(result.IsComplete);
        Assert.AreEqual(20, result.Count);
        Assert.AreEqual(0, result.Query(TimeSpan.Zero, result.Duration).Peak);
    }

    [TestMethod]
    public void Read_ShortReadsDoNotLoseFramesOrShiftTime()
    {
        using var wave = CreateWave(8000, 2, 24, 1, 8001, (frame, _) => frame == 4000 ? .5 : 0);
        using var shortReads = new ShortReadStream(wave.ToArray());
        var result = WaveFileWaveformSource.Read(shortReads);
        Assert.AreEqual(.5, result.Query(TimeSpan.FromSeconds(.5), TimeSpan.FromSeconds(.55)).Peak);
        Assert.AreEqual(TimeSpan.FromSeconds(8001d / 8000), result.Duration);
    }

    [TestMethod]
    public void Read_CapsLongRecordingDetailAndRetainsTheLastPeak()
    {
        const int frames = 100 * 60 * 60 * 5;
        using var wave = CreateWave(100, 1, 8, 1, frames, (frame, _) => frame == frames - 1 ? .5 : 0);
        var result = WaveFileWaveformSource.Read(wave);
        Assert.IsLessThanOrEqualTo(WaveFileWaveformSource.MaximumBinCount, result.Count);
        Assert.AreEqual(TimeSpan.FromHours(5), result.Duration);
        Assert.AreEqual(.5, result[result.Count - 1].Peak);
        Assert.IsTrue(result.IsComplete);
    }

    [TestMethod]
    public void Read_RejectsTruncatedPayloadInsteadOfInventingSilentTail()
    {
        using var wave = CreateWave(8000, 1, 16, 1, 8000, (_, _) => .25);
        wave.SetLength(wave.Length - 2);
        Assert.ThrowsExactly<InvalidDataException>(() => WaveFileWaveformSource.Read(wave));
    }

    [TestMethod]
    public void Read_RejectsInvalidBlockAlignment()
    {
        using var wave = CreateWave(8000, 2, 16, 1, 8000, (_, _) => 0);
        wave.Position = 32;
        wave.WriteByte(2);
        wave.Position = 0;
        Assert.ThrowsExactly<NotSupportedException>(() => WaveFileWaveformSource.Read(wave));
    }

    [TestMethod]
    public void Read_AcceptsCaptureKitFinalOddByteWithoutPadding()
    {
        using var wave = CreateWave(8000, 1, 8, 1, 801, (_, _) => .25);
        wave.SetLength(wave.Length - 1);
        wave.Position = 4;
        using (var writer = new BinaryWriter(wave, System.Text.Encoding.UTF8, leaveOpen: true)) writer.Write((uint)(wave.Length - 8));
        wave.Position = 0;
        var result = WaveFileWaveformSource.Read(wave);
        Assert.IsTrue(result.IsComplete);
        Assert.AreEqual(.25, result[result.Count - 1].Peak);
    }

    [TestMethod]
    public void Read_HonorsCancellationBeforeAndDuringDataRead()
    {
        using var wave = CreateWave(8000, 1, 16, 1, 16000, (_, _) => 0);
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        Assert.ThrowsExactly<OperationCanceledException>(() => WaveFileWaveformSource.Read(wave, canceled.Token));
        using var duringRead = new CancellationTokenSource();
        using var stream = new ShortReadStream(wave.ToArray(), () => duringRead.Cancel());
        Assert.ThrowsExactly<OperationCanceledException>(() => WaveFileWaveformSource.Read(stream, duringRead.Token));
    }

    [TestMethod]
    public async Task PrepareAsync_ReopensFileWithoutCaptureHistory()
    {
        string path = Path.Combine(Path.GetTempPath(), $"waveform-{Guid.NewGuid():N}.wav");
        using var wave = CreateWave(8000, 1, 16, 1, 8000, (frame, _) => frame == 4000 ? .5 : 0);
        try
        {
            await File.WriteAllBytesAsync(path, wave.ToArray());
            var source = new WaveFileWaveformSource();
            var first = await source.PrepareAsync(path, CancellationToken.None);
            var reopened = await source.PrepareAsync(path, CancellationToken.None);
            Assert.AreEqual(first.Duration, reopened.Duration);
            Assert.AreEqual(first[10], reopened[10]);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static MemoryStream CreateWave(int rate, int channels, int bits, int encoding, int frames, Func<int, int, double> sample)
    {
        var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        int bytes = frames * channels * (bits / 8);
        writer.Write("RIFF"u8); writer.Write(36 + bytes + bytes % 2); writer.Write("WAVEfmt "u8);
        writer.Write(16); writer.Write((ushort)encoding); writer.Write((ushort)channels); writer.Write(rate);
        writer.Write(rate * channels * (bits / 8)); writer.Write((ushort)(channels * (bits / 8))); writer.Write((ushort)bits);
        writer.Write("data"u8); writer.Write(bytes);
        for (int frame = 0; frame < frames; frame++)
        for (int channel = 0; channel < channels; channel++)
        {
            double value = sample(frame, channel);
            if (encoding == 3) writer.Write((float)value);
            else if (bits == 8) writer.Write((byte)(value * 128 + 128));
            else if (bits == 16) writer.Write((short)(value * 32768));
            else if (bits == 24)
            {
                int pcm = (int)(value * 8388608);
                writer.Write((byte)pcm); writer.Write((byte)(pcm >> 8)); writer.Write((byte)(pcm >> 16));
            }
            else writer.Write((int)(value * 2147483648));
        }
        if (bytes % 2 != 0) writer.Write((byte)0);
        stream.Position = 0;
        return stream;
    }

    private sealed class ShortReadStream(byte[] data, Action? onAudioRead = null) : MemoryStream(data)
    {
        public override int Read(Span<byte> buffer)
        {
            if (Position >= 44) onAudioRead?.Invoke();
            return base.Read(buffer[..Math.Min(3, buffer.Length)]);
        }
    }
}
