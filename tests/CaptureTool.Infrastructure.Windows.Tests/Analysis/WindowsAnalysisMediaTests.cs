using CaptureTool.Application.Abstractions.Storage;
using CaptureTool.Application.DependencyInjection;
using CaptureTool.Domain.Analysis;
using CaptureTool.Infrastructure.Analysis.Windows.Media;
using CaptureTool.Infrastructure.DependencyInjection;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace CaptureTool.Infrastructure.Windows.Tests.Analysis;

[TestClass]
public sealed class WindowsAnalysisMediaTests
{
    public TestContext TestContext { get; set; } = null!;
    private CancellationToken Ct => TestContext.CancellationToken;
    private readonly string _root = Path.Combine(Path.GetTempPath(), "CaptureToolAnalysisMediaTests", Guid.NewGuid().ToString("N"));

    [TestCleanup]
    public void Cleanup() { if (Directory.Exists(_root)) Directory.Delete(_root, true); }

    [TestMethod]
    [DataRow("mono-cbr.mp3")]
    [DataRow("stereo-vbr.mp3")]
    public async Task Analysis_DecodesMp3ToSpeechPcmAndReleasesScratchFile(string fixture)
    {
        string source = Path.Combine(AppContext.BaseDirectory, "Audio", fixture);
        byte[] original = await File.ReadAllBytesAsync(source, Ct);
        string scratchRoot = Path.Combine(_root, "scratch");
        using var services = CreateServices(scratchRoot);
        var media = new WindowsAnalysisMedia(services.GetRequiredService<IScratchArtifactStore>());
        int count = 0;
        await foreach (var chunk in media.ReadAudioChunksAsync(source, AnalysisMediaKind.Audio, Ct))
        {
            count++;
            Assert.AreEqual(TimeSpan.Zero, chunk.Offset);
            byte[] wav = await File.ReadAllBytesAsync(chunk.Path, Ct);
            Assert.IsTrue(wav.AsSpan().StartsWith("RIFF"u8));
            Assert.IsTrue(wav.AsSpan(8, 4).SequenceEqual("WAVE"u8));
            var format = FindChunk(wav, "fmt "u8);
            Assert.AreEqual(1, (int)BitConverter.ToUInt16(format[2..]));
            Assert.AreEqual(16000, BitConverter.ToInt32(format[4..]));
            Assert.AreEqual(16, (int)BitConverter.ToUInt16(format[14..]));
            var samples = FindChunk(wav, "data"u8);
            Assert.IsGreaterThan(32000, samples.Length);
            Assert.IsTrue(samples.ContainsAnyExcept((byte)0), "Expected decoded tones.");
        }

        Assert.AreEqual(1, count);
        Assert.IsEmpty(Directory.EnumerateFileSystemEntries(scratchRoot));
        CollectionAssert.AreEqual(original, await File.ReadAllBytesAsync(source, Ct));
    }

    private static ReadOnlySpan<byte> FindChunk(ReadOnlySpan<byte> wav, ReadOnlySpan<byte> id)
    {
        // Windows can place metadata before the format and sample data.
        for (int offset = 12; offset <= wav.Length - 8;)
        {
            int size = BitConverter.ToInt32(wav[(offset + 4)..]);
            if (size < 0 || size > wav.Length - offset - 8) break;
            if (wav.Slice(offset, 4).SequenceEqual(id)) return wav.Slice(offset + 8, size);
            offset += 8 + size + (size & 1);
        }
        throw new InvalidDataException("Missing or incomplete WAV chunk.");
    }

    private static ServiceProvider CreateServices(string scratchRoot)
    {
        var storage = new Mock<IStorageService>();
        storage.Setup(value => value.GetApplicationScratchFolderPath()).Returns(scratchRoot);
        storage.Setup(value => value.GetTemporaryFileName()).Returns(() => Guid.NewGuid().ToString("N") + ".tmp");
        return new ServiceCollection().AddGenericServices().AddApplicationServices()
            .AddSingleton(storage.Object).BuildServiceProvider();
    }

    [TestMethod]
    [DataRow("complete")]
    [DataRow("dispose")]
    [DataRow("cancel")]
    public async Task ClearTemporaryFilesPreservesActiveAudioAndIteratorExitReleasesItsLease(string exit)
    {
        Directory.CreateDirectory(_root);
        string source = Path.Combine(_root, "source.wav");
        byte[] sourceBytes = CreateWav(seconds: 16);
        await File.WriteAllBytesAsync(source, sourceBytes, Ct);
        string scratchRoot = Path.Combine(_root, "scratch");
        using var services = CreateServices(scratchRoot);
        var scratch = services.GetRequiredService<IScratchArtifactStore>();
        var media = new WindowsAnalysisMedia(scratch);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        await using (var chunks = media.ReadAudioChunksAsync(source, AnalysisMediaKind.Audio, cancellation.Token).GetAsyncEnumerator(cancellation.Token))
        {
            Assert.IsTrue(await chunks.MoveNextAsync());
            string firstPath = chunks.Current.Path;
            Assert.AreEqual(TimeSpan.Zero, chunks.Current.Offset);
            Assert.AreEqual(TimeSpan.FromSeconds(15), chunks.Current.Duration);
            Assert.IsLessThanOrEqualTo(1024 * 1024L, new FileInfo(firstPath).Length);
            string abandoned = Path.Combine(scratchRoot, "abandoned.wav");
            await File.WriteAllTextAsync(abandoned, "unleased", Ct);

            scratch.ClearUnleasedArtifacts();
            Assert.IsFalse(File.Exists(abandoned), "The temporary-files action must still clear unleased artifacts.");
            Assert.IsTrue(File.Exists(firstPath), "The provider still owns the current audio chunk.");

            if (exit == "complete")
            {
                Assert.IsTrue(await chunks.MoveNextAsync(), "Clearing scratch must not prevent creating the next chunk.");
                Assert.AreEqual(firstPath, chunks.Current.Path, "Only one leased output is needed for an extraction.");
                Assert.AreEqual(TimeSpan.FromSeconds(15), chunks.Current.Offset);
                Assert.AreEqual(TimeSpan.FromSeconds(1), chunks.Current.Duration);
                scratch.ClearUnleasedArtifacts();
                Assert.IsTrue(File.Exists(chunks.Current.Path));
                Assert.IsFalse(await chunks.MoveNextAsync());
            }
            else if (exit == "cancel")
            {
                await cancellation.CancelAsync();
                await Assert.ThrowsExactlyAsync<OperationCanceledException>(async () => await chunks.MoveNextAsync());
            }
        }

        Assert.IsEmpty(Directory.EnumerateFileSystemEntries(scratchRoot), "Completion, disposal, and cancellation must release and remove the scratch artifact.");
        CollectionAssert.AreEqual(sourceBytes, await File.ReadAllBytesAsync(source, Ct));
    }

    private static byte[] CreateWav(int seconds)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, System.Text.Encoding.ASCII, true);
        int bytes = 48000 * 2 * 2 * seconds;
        writer.Write("RIFF"u8); writer.Write(36 + bytes); writer.Write("WAVEfmt "u8);
        writer.Write(16); writer.Write((short)1); writer.Write((short)2); writer.Write(48000);
        writer.Write(192000); writer.Write((short)4); writer.Write((short)16);
        writer.Write("data"u8); writer.Write(bytes); writer.Write(new byte[bytes]);
        return stream.ToArray();
    }
}
