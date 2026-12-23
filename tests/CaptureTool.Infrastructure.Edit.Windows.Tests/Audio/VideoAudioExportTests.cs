using CaptureTool.Application.Abstractions.Edit.Audio.SaveAudioFile;
using CaptureTool.Application.Abstractions.Edit.Video.ExportVideoAudio;
using CaptureTool.Application.Abstractions.Outputs;
using CaptureTool.Domain.Audio;
using CaptureTool.Domain.Capture;
using CaptureTool.Infrastructure.Edit.Windows.Audio;
using CaptureTool.Infrastructure.Edit.Windows.DependencyInjection;
using CaptureTool.Tests.Fixtures;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;

namespace CaptureTool.Infrastructure.Edit.Windows.Tests.Audio;

[TestClass]
public sealed class VideoAudioExportTests
{
    public TestContext TestContext { get; set; } = null!;
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("VideoAudio-");

    [TestCleanup]
    public void Cleanup()
    {
        var leftovers = _folder.GetFiles(".CaptureTool-*");
        _folder.Delete(true);
        Assert.IsEmpty(leftovers);
    }

    [TestMethod]
    [DataRow(AudioFileFormat.Wav)]
    [DataRow(AudioFileFormat.Mp3)]
    public async Task ExportsFullAndSelectedAudioWithTheExpectedPitch(AudioFileFormat format)
    {
        using var services = new ServiceCollection().AddWindowsEditDomains().BuildServiceProvider();
        var exporter = services.GetRequiredService<IVideoAudioExporter>();
        var token = TestContext.CancellationToken;
        string video = Path.Combine(_folder.FullName, "Demo.v2.mp4");
        await VideoAudioFixture.CreateAsync(video, token);
        byte[] original = File.ReadAllBytes(video);
        Assert.IsTrue(await exporter.HasAudioAsync(video, token));
        foreach (bool trimmed in new[] { false, true })
        {
            string output = Path.Combine(_folder.FullName, (trimmed ? "selection" : "full") + format.GetExtension());
            var request = new ExportVideoAudioRequest(video, trimmed ? TimeSpan.FromSeconds(2) : null,
                trimmed ? TimeSpan.FromSeconds(7) : null, video);
            await exporter.ExportAsync(request, new(output, format), token);

            byte[] bytes = File.ReadAllBytes(output);
            if (format == AudioFileFormat.Wav) Assert.IsTrue(bytes.AsSpan().StartsWith("RIFF"u8));
            else Assert.AreEqual(0xff, (int)bytes[0]);
            var audio = new DecodedAudio();
            WindowsPcmReader.Read(output, format, audio, token);
            Assert.AreEqual(trimmed ? 5d : 10d, audio.Duration, .12);
            Assert.AreEqual(trimmed ? 880d : 440d, audio.FrequencyAt(.25), 5);
            Assert.AreEqual(880d, audio.FrequencyAt(3), 5);
            Assert.AreEqual(trimmed ? 880d : 440d, audio.FrequencyAt(trimmed ? 4.25 : 9.25), 5);
        }
        CollectionAssert.AreEqual(original, File.ReadAllBytes(video));
    }

    [TestMethod]
    [DataRow(AudioFileFormat.Wav)]
    [DataRow(AudioFileFormat.Mp3)]
    public async Task ShortCutRetainsTheFirstTenMillisecondsOfTone(AudioFileFormat format)
    {
        var token = TestContext.CancellationToken;
        string video = Path.Combine(_folder.FullName, "tone.mp4");
        await VideoAudioFixture.CreateAsync(video, token);
        var exporter = new WindowsAudioExportService();
        string output = Path.Combine(_folder.FullName, "attack" + format.GetExtension());
        await exporter.ExportAsync(new ExportVideoAudioRequest(video, TimeSpan.FromMilliseconds(4900),
            TimeSpan.FromMilliseconds(4910)), new(output, format), token);
        var audio = new DecodedAudio();
        WindowsPcmReader.Read(output, format, audio, token);
        // The source is a continuous 880 Hz sine with a peak of 12,000.
        // MP3 can add padding, so count strong samples across the short clip.
        audio.StrongSampleDuration.Should().BeGreaterThan(.004);
        if (format == AudioFileFormat.Wav) audio.Duration.Should().BeApproximately(.010, .0001);
    }

    [TestMethod]
    [DataRow(AudioFileFormat.Wav)]
    [DataRow(AudioFileFormat.Mp3)]
    public async Task CutPreservesTheOffsetOfADelayedSoundtrack(AudioFileFormat format)
    {
        var token = TestContext.CancellationToken;
        string video = Path.Combine(_folder.FullName, "delayed.mp4");
        await VideoAudioFixture.CreateAsync(video, token, audioDelay: TimeSpan.FromSeconds(1));
        string output = Path.Combine(_folder.FullName, "selection" + format.GetExtension());
        await new WindowsAudioExportService().ExportAsync(new ExportVideoAudioRequest(video,
            TimeSpan.FromMilliseconds(500), TimeSpan.FromSeconds(2)), new(output, format), token);
        var audio = new DecodedAudio();
        WindowsPcmReader.Read(output, format, audio, token);

        audio.Duration.Should().BeApproximately(1.5, .12);
        audio.FirstStrongSampleSeconds.Should().BeApproximately(.5, .06);
        audio.FrequencyAt(.75).Should().BeApproximately(440, 5);
    }

    [TestMethod]
    public async Task CancelingMidExportPreservesTheConfirmedDestination()
    {
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(TestContext.CancellationToken);
        string video = Path.Combine(_folder.FullName, "source.mp4");
        await VideoAudioFixture.CreateAsync(video, cancel.Token);
        string path = Path.Combine(_folder.FullName, "existing.mp3");
        File.WriteAllText(path, "keep");
        var target = new AudioSaveTarget(path, AudioFileFormat.Mp3, WindowsAudioExportService.VersionOf(path));
        var request = new ExportVideoAudioRequest(video, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(7),
            Progress: new CancelHalfway(cancel));
        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            new WindowsAudioExportService().ExportAsync(request, target, cancel.Token));
        Assert.AreEqual("keep", File.ReadAllText(path));
    }

    private sealed class CancelHalfway(CancellationTokenSource cancellation) : IProgress<int>
    {
        public void Report(int value)
        {
            if (value >= 50 && value < 95) cancellation.Cancel();
        }
    }

    [TestMethod]
    [DataRow(AudioFileFormat.Wav, AudioFileFormat.Wav)]
    [DataRow(AudioFileFormat.Wav, AudioFileFormat.Mp3)]
    [DataRow(AudioFileFormat.Mp3, AudioFileFormat.Wav)]
    [DataRow(AudioFileFormat.Mp3, AudioFileFormat.Mp3)]
    public async Task AudioEditorExportsOnlyTheSelectedTone(AudioFileFormat input, AudioFileFormat output)
    {
        var token = TestContext.CancellationToken;
        var exporter = new WindowsAudioExportService();
        string wav = Path.Combine(_folder.FullName, "source.wav");
        VideoAudioFixture.WriteTones(wav);
        string source = Path.ChangeExtension(wav, input.GetExtension());
        if (input == AudioFileFormat.Mp3)
            await exporter.ExportAsync(wav, null, new(source, input), null, token);
        byte[] original = File.ReadAllBytes(source);
        string path = Path.Combine(_folder.FullName, "selection" + output.GetExtension());
        var trim = new AudioTrimRange(TimeSpan.FromSeconds(2.125), TimeSpan.FromSeconds(6.875));

        await exporter.ExportAsync(source, source, new(path, output), null, token, trim);

        var audio = new DecodedAudio();
        WindowsPcmReader.Read(path, output, audio, token);
        audio.Duration.Should().BeApproximately(4.75, input == AudioFileFormat.Wav && output == AudioFileFormat.Wav ? .0001 : .12);
        audio.FrequencyAt(.1).Should().BeApproximately(880, 5);
        audio.FrequencyAt(4).Should().BeApproximately(880, 5);
        File.ReadAllBytes(source).Should().Equal(original);
    }

    [TestMethod]
    public void ClipsBothEdgesWithinOneStereoBufferWithoutSplittingFrames()
    {
        var range = new PcmRange(TimeSpan.TicksPerSecond + 1250, TimeSpan.TicksPerSecond + 3750);
        short[] samples = [1, 2, 3, 4, 5, 6, 7, 8];
        var selected = range.Clip(samples, TimeSpan.TicksPerSecond, new PcmFormat(8000, 2));
        CollectionAssert.AreEqual(new short[] { 3, 4, 5, 6 }, selected.ToArray());
    }

    [TestMethod]
    public async Task TracklessVideoIsDetectedAndFailedRenderPreservesAnExistingFile()
    {
        var token = TestContext.CancellationToken;
        var exporter = new WindowsAudioExportService();
        string video = Path.Combine(_folder.FullName, "silent.mp4");
        await VideoAudioFixture.CreateAsync(video, token, withAudio: false);
        Assert.IsFalse(await exporter.HasAudioAsync(video, token));
        string path = Path.Combine(_folder.FullName, "existing.wav");
        File.WriteAllText(path, "original");
        var target = new AudioSaveTarget(path, AudioFileFormat.Wav, WindowsAudioExportService.VersionOf(path));
        await Assert.ThrowsAsync<OutputOperationException>(() =>
            exporter.ExportAsync(new ExportVideoAudioRequest(video), target, token));
        Assert.AreEqual("original", File.ReadAllText(path));
    }

    private sealed class DecodedAudio : IPcmSink
    {
        private readonly List<short> _samples = [];
        private PcmFormat _format;
        public double Duration => _samples.Count / (double)_format.Rate;
        public double StrongSampleDuration => _samples.Count(x => Math.Abs((int)x) > 4000) / (double)_format.Rate;
        public double FirstStrongSampleSeconds => _samples.FindIndex(x => Math.Abs((int)x) > 4000) / (double)_format.Rate;
        public void Begin(PcmFormat format) => _format = format;
        public void Write(ReadOnlySpan<short> samples, long timestamp, CancellationToken token)
        {
            for (int i = 0; i < samples.Length; i += _format.Channels) _samples.Add(samples[i]);
        }
        public void Complete(CancellationToken token) { }

        public double FrequencyAt(double seconds)
        {
            int first = (int)(seconds * _format.Rate);
            int crossings = 0;
            for (int i = first; i < first + _format.Rate / 2; i++)
                if (_samples[i] < 0 && _samples[i + 1] >= 0) crossings++;
            return crossings * 2;
        }
    }
}
