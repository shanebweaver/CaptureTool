using CaptureTool.Application.Abstractions.Edit.Audio.SaveAudioFile;
using CaptureTool.Application.Abstractions.Outputs;
using CaptureTool.Domain.Audio;
using FluentAssertions;
using CaptureTool.Domain.Capture;
using CaptureTool.Infrastructure.Edit.Windows.Audio;
using Microsoft.Extensions.DependencyInjection;
using CaptureTool.Infrastructure.Edit.Windows.DependencyInjection;
using Windows.Media.Core;

namespace CaptureTool.Infrastructure.Edit.Windows.Tests.Audio;

[TestClass]
public sealed class WindowsAudioExportServiceTests
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("AudioExport-");
    private readonly WindowsAudioExportService _export = new();
    public TestContext TestContext { get; set; } = null!;

    [TestCleanup]
    public void Cleanup()
    {
        var leftovers = _folder.GetFiles(".CaptureTool-*");
        _folder.Delete(true);
        Assert.IsEmpty(leftovers, "Temporary export files must be removed.");
    }

    private string FilePath(string name) => Path.Combine(_folder.FullName, name);
    private static string Fixture(string name) => Path.Combine(AppContext.BaseDirectory, "Audio", name);

    [TestMethod]
    [DataRow(32000, 1, 1000)]
    [DataRow(44100, 2, 1000)]
    [DataRow(48000, 2, 10)]
    [DataRow(48000, 1, 1000)]
    [DataRow(16000, 1, 1000)]
    [DataRow(96000, 2, 1000)]
    [DataRow(48000, 6, 1000)]
    public async Task WavToMp3_PreservesTheFinalToneAndEnforcesProfile(int rate, int channels, int milliseconds)
    {
        var token = TestContext.CancellationToken;
        string source = WriteWav(rate, channels, milliseconds);
        string target = FilePath("target.MP3");
        var progress = new List<int>();
        using var services = new ServiceCollection().AddWindowsEditDomains().BuildServiceProvider();
        await services.GetRequiredService<IAudioExportService>().ExportAsync(source, null,
            new(target, AudioFileFormat.Mp3), new InlineProgress(progress.Add), token);

        var bytes = await File.ReadAllBytesAsync(target, token);
        int expectedRate = rate is 32000 or 48000 ? rate : 44100;
        Assert.AreEqual(0xff, (int)bytes[0]);
        Assert.AreEqual(11, bytes[2] >> 4, "192 kbps MPEG-1 Layer III");
        Assert.AreEqual(expectedRate, new[] { 44100, 48000, 32000, 0 }[(bytes[2] >> 2) & 3]);
        Assert.AreEqual(channels == 1, bytes[3] >> 6 == 3);
        // Probe the exported bytes without giving a long-lived Windows media object a file handle.
        using var stream = new MemoryStream(bytes, writable: false).AsRandomAccessStream();
        using var media = MediaSource.CreateFromStream(stream, "audio/mpeg");
        await media.OpenAsync().AsTask(token);
        Assert.IsNotNull(media.Duration);
        Assert.AreEqual(milliseconds / 1000d, media.Duration.Value.TotalSeconds, .12);
        var waveform = await new WindowsAudioWaveformSource().PrepareAsync(target, token);
        Assert.IsGreaterThan(.05, waveform.Query(TimeSpan.FromMilliseconds(Math.Max(0, milliseconds - 50)), waveform.Duration).Peak);
        Assert.AreEqual(0, progress.First());
        Assert.IsTrue(progress.SequenceEqual(progress.Order()));
        Assert.AreEqual(99, progress.Last());
    }

    [TestMethod]
    [DataRow("mono-cbr.mp3", 48000, 1)]
    [DataRow("stereo-vbr.mp3", 44100, 2)]
    public async Task Mp3ToWav_WritesDecodedPcm16(string fixture, int rate, int channels)
    {
        var token = TestContext.CancellationToken;
        string path = FilePath("converted.wav");
        await _export.ExportAsync(Fixture(fixture), null, new(path, AudioFileFormat.Wav), null, token);
        byte[] wav = await File.ReadAllBytesAsync(path, token);
        Assert.IsTrue(wav.AsSpan(0, 4).SequenceEqual("RIFF"u8));
        Assert.AreEqual(wav.Length - 8, BitConverter.ToInt32(wav, 4));
        Assert.AreEqual(1, (int)BitConverter.ToInt16(wav, 20));
        Assert.AreEqual(channels, (int)BitConverter.ToInt16(wav, 22));
        Assert.AreEqual(rate, BitConverter.ToInt32(wav, 24));
        Assert.AreEqual(16, (int)BitConverter.ToInt16(wav, 34));
        Assert.AreEqual(wav.Length - 44, BitConverter.ToInt32(wav, 40));
        var reader = new WindowsAudioWaveformSource();
        var original = await reader.PrepareAsync(Fixture(fixture), token);
        var result = await reader.PrepareAsync(path, token);
        Assert.AreEqual(original.Duration, result.Duration);
        Assert.AreEqual(original.Count, result.Count);
        for (int i = 0; i < original.Count; i++) Assert.AreEqual(original[i].Peak, result[i].Peak, .0001);
    }

    [TestMethod]
    [DataRow("stereo-vbr.mp3", 1000, 100)]
    [DataRow("stereo-vbr.mp3", 4980, 20)]
    [DataRow("stereo-vbr.mp3", 700, 550)]
    [DataRow("stereo-vbr.mp3", 8920, 180)]
    [DataRow("mono-cbr.mp3", 1100, 500)]
    public async Task TrimMp3_PreservesTheSelectedPcmFramesAndTone(string fixture, int startMs, int lengthMs)
    {
        var token = TestContext.CancellationToken;
        var trim = new AudioTrimRange(TimeSpan.FromMilliseconds(startMs), TimeSpan.FromMilliseconds(startMs + lengthMs));
        string source = Fixture(fixture);
        string full = FilePath("full.wav");
        string cut = FilePath("cut.wav");
        string mp3 = FilePath("cut.mp3");
        await _export.ExportAsync(source, null, new(full, AudioFileFormat.Wav), null, token);
        await _export.ExportAsync(source, null, new(cut, AudioFileFormat.Wav), null, token, trim);
        var decoded = await File.ReadAllBytesAsync(full, token);
        int rate = BitConverter.ToInt32(decoded, 24);
        int stride = BitConverter.ToUInt16(decoded, 32);
        int offset = 44 + startMs * rate / 1000 * stride;
        int length = lengthMs * rate / 1000 * stride;
        var selection = await File.ReadAllBytesAsync(cut, token);
        selection.Length.Should().Be(44 + length);
        selection.AsSpan(44).SequenceEqual(decoded.AsSpan(offset, length)).Should().BeTrue();

        await _export.ExportAsync(source, null, new(mp3, AudioFileFormat.Mp3), null, token, trim);
        var encoded = await new WindowsAudioWaveformSource().PrepareAsync(mp3, token);
        encoded.Query(TimeSpan.Zero, encoded.Duration).Peak.Should().BeGreaterThan(.35);
    }

    [TestMethod]
    [DataRow(AudioFileFormat.Wav)]
    [DataRow(AudioFileFormat.Mp3)]
    public async Task SameFormat_ConfirmedOverwriteCopiesEveryByteAndSelfSaveIsHarmless(AudioFileFormat format)
    {
        var token = TestContext.CancellationToken;
        string source = format == AudioFileFormat.Wav ? WriteWav(44100, 2, 1000) : Fixture("stereo-vbr.mp3");
        byte[] original = File.ReadAllBytes(source);
        string path = FilePath("copy" + format.GetExtension());
        File.WriteAllText(path, "old");
        await _export.ExportAsync(source, source, new(path, format, WindowsAudioExportService.VersionOf(path)), null, token);
        await _export.ExportAsync(path, path, new(path.ToUpperInvariant(), format, WindowsAudioExportService.VersionOf(path)), null, token);

        CollectionAssert.AreEqual(original, File.ReadAllBytes(path));
        CollectionAssert.AreEqual(original, File.ReadAllBytes(source));
        Assert.IsGreaterThan(TimeSpan.Zero, (await new WindowsAudioWaveformSource().PrepareAsync(path, token)).Duration);
    }

    [TestMethod]
    public async Task TrimCannotReplaceItsOwnSourceOrOverwriteOnCancellation()
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.CancellationToken);
        string source = WriteWav(48000, 2, 2000);
        byte[] original = File.ReadAllBytes(source);
        string path = FilePath("target.wav");
        File.WriteAllText(path, "existing");
        var trim = new AudioTrimRange(TimeSpan.FromMilliseconds(50), TimeSpan.FromSeconds(1));
        AudioSaveTarget Target(string file) => new(file, AudioFileFormat.Wav, WindowsAudioExportService.VersionOf(file));
        Func<Task> self = () => _export.ExportAsync(source, source, Target(source), null, cancellation.Token, trim);
        await self.Should().ThrowAsync<IOException>();
        var progress = new InlineProgress(percent => { if (percent > 0) cancellation.Cancel(); });
        Func<Task> cancel = () => _export.ExportAsync(source, source, Target(path), progress, cancellation.Token, trim);
        await cancel.Should().ThrowAsync<OperationCanceledException>();
        File.ReadAllBytes(source).Should().Equal(original);
        File.ReadAllText(path).Should().Be("existing");
    }

    [TestMethod]
    [DataRow(AudioFileFormat.Wav, 1, true)]
    [DataRow(AudioFileFormat.Mp3, 1, true)]
    [DataRow(AudioFileFormat.Mp3, 99, false)]
    public async Task CancelBeforeCommit_PreservesFiles(AudioFileFormat format, int threshold, bool existing)
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.CancellationToken);
        var source = WriteWav(48000, 2, 2000);
        byte[] original = File.ReadAllBytes(source);
        string path = FilePath("target" + format.GetExtension());
        if (existing) File.WriteAllText(path, "old");
        int last = 0;
        var progress = new InlineProgress(value =>
        {
            last = value;
            if (value >= threshold) cancellation.Cancel();
        });
        await Assert.ThrowsAsync<OperationCanceledException>(() => _export.ExportAsync(source, null,
            new(path, format, WindowsAudioExportService.VersionOf(path)), progress, cancellation.Token));
        if (threshold == 1) Assert.IsTrue(last is > 0 and < 99);
        if (existing) Assert.AreEqual("old", File.ReadAllText(path));
        else Assert.IsFalse(File.Exists(path));
        CollectionAssert.AreEqual(original, File.ReadAllBytes(source));
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task DestinationChangedDuringConversion_RequiresNewConfirmation(bool existing)
    {
        string path = FilePath("target.wav");
        if (existing) File.WriteAllText(path, "old");
        var target = new AudioSaveTarget(path, AudioFileFormat.Wav, WindowsAudioExportService.VersionOf(path));
        var progress = new InlineProgress(value =>
        {
            if (value == 99) File.WriteAllText(path, "other app's data");
        });
        await Assert.ThrowsAsync<IOException>(() => _export.ExportAsync(Fixture("mono-cbr.mp3"), null,
            target, progress, TestContext.CancellationToken));
        Assert.AreEqual("other app's data", File.ReadAllText(path));
    }

    [TestMethod]
    public async Task CommitBlocked_KeepsExistingFileAndAllowsRetry()
    {
        string source = Fixture("stereo-vbr.mp3");
        string path = FilePath("target.wav");
        File.WriteAllText(path, "old");
        var target = new AudioSaveTarget(path, AudioFileFormat.Wav, WindowsAudioExportService.VersionOf(path));
        FileStream? locked = null;
        var progress = new InlineProgress(value =>
        {
            if (value == 99) locked = File.OpenRead(path);
        });
        try
        {
            await Assert.ThrowsAsync<System.ComponentModel.Win32Exception>(() =>
                _export.ExportAsync(source, null, target, progress, TestContext.CancellationToken));
            Assert.AreEqual("old", File.ReadAllText(path));
        }
        finally { locked?.Dispose(); }
        await _export.ExportAsync(source, null, target, null, TestContext.CancellationToken);
        Assert.IsTrue(File.ReadAllBytes(path).AsSpan().StartsWith("RIFF"u8));
    }

    [TestMethod]
    public async Task OriginalBehindScratchCopyAndUnconfirmedTarget_AreProtected()
    {
        string source = WriteWav(48000, 1, 1000);
        string path = FilePath("original.wav");
        File.WriteAllText(path, "retained");
        await Assert.ThrowsAsync<IOException>(() => _export.ExportAsync(source, path,
            new(path, AudioFileFormat.Wav, WindowsAudioExportService.VersionOf(path)), null, TestContext.CancellationToken));
        await Assert.ThrowsAsync<IOException>(() => _export.ExportAsync(source, null,
            new(path, AudioFileFormat.Wav), null, TestContext.CancellationToken));
        Assert.AreEqual("retained", File.ReadAllText(path));
    }

    [TestMethod]
    public async Task InvalidCodec_DiskFullAndDeniedAccess_LeaveNoPartialExport()
    {
        string source = FilePath("invalid.mp3");
        string path = FilePath("target.wav");
        File.WriteAllText(source, "broken");
        File.WriteAllText(path, "old");
        var target = new AudioSaveTarget(path, AudioFileFormat.Wav, WindowsAudioExportService.VersionOf(path));
        var token = TestContext.CancellationToken;
        await Assert.ThrowsAsync<OutputOperationException>(() => _export.ExportAsync(source, null, target, null, token));
        Assert.AreEqual("broken", File.ReadAllText(source));
        string input = Fixture("stereo-vbr.mp3");
        var noSpace = new WindowsAudioExportService(p => new DiskFullStream(p));
        var error = await Assert.ThrowsAsync<OutputOperationException>(() => noSpace.ExportAsync(input, null, target, null, token));
        Assert.AreEqual(unchecked((int)0x80070070), error.HResult);
        var denied = new WindowsAudioExportService(_ => throw new UnauthorizedAccessException());
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => denied.ExportAsync(input, null, target, null, token));
        Assert.AreEqual("old", File.ReadAllText(path));
    }

    private sealed class DiskFullStream(string path) : FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None)
    {
        public override void Write(ReadOnlySpan<byte> buffer)
        {
            base.Write(buffer[..Math.Min(buffer.Length, 16)]);
            throw new IOException("Disk full", unchecked((int)0x80070070));
        }
    }

    [TestMethod]
    [DataRow(24)]
    [DataRow(32)]
    public async Task WavToMp3_AcceptsPcm24AndFloat32(int bits)
    {
        string input = WriteWav(48000, 2, 500, bits);
        string path = FilePath("converted.mp3");
        var token = TestContext.CancellationToken;
        await _export.ExportAsync(input, null, new(path, AudioFileFormat.Mp3), null, token);
        var waveform = await new WindowsAudioWaveformSource().PrepareAsync(path, token);
        Assert.IsGreaterThan(.1, waveform.Query(TimeSpan.FromMilliseconds(450), waveform.Duration).Peak);
    }

    private string WriteWav(int rate, int channels, int milliseconds, int bits = 16)
    {
        string path = FilePath("input.wav");
        using var writer = new BinaryWriter(File.Create(path));
        int frames = rate * milliseconds / 1000;
        int stride = channels * bits / 8;
        int size = frames * stride;
        bool surround = channels == 6;
        writer.Write("RIFF"u8);
        writer.Write(size + (surround ? 60 : 36));
        writer.Write("WAVEfmt "u8);
        writer.Write(surround ? 40 : 16);
        writer.Write((ushort)(surround ? 0xfffe : bits == 32 ? 3 : 1));
        writer.Write((ushort)channels);
        writer.Write(rate);
        writer.Write(rate * stride);
        writer.Write((ushort)stride);
        writer.Write((ushort)bits);
        if (surround)
        {
            writer.Write((ushort)22);
            writer.Write((ushort)16);
            writer.Write(0x3f);
            writer.Write(new Guid("00000001-0000-0010-8000-00aa00389b71").ToByteArray());
        }
        writer.Write("data"u8);
        writer.Write(size);
        for (int i = 0; i < frames; i++)
        {
            short sample = i < frames - rate / 25 ? (short)0 : (short)(24000 * Math.Sin(2 * Math.PI * 880 * i / rate));
            for (int channel = 0; channel < channels; channel++)
            {
                if (bits == 32) writer.Write(sample / 32768f);
                else
                {
                    if (bits == 24) writer.Write((byte)0);
                    writer.Write((short)(!surround || channel == 2 ? sample : 0));
                }
            }
        }
        return path;
    }

    private sealed class InlineProgress(Action<int> report) : IProgress<int>
    {
        public void Report(int value) => report(value);
    }
}
