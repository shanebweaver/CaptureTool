using CaptureKit.Windows;
using CaptureTool.Application.Abstractions.Audio;
using CaptureTool.Application.Abstractions.Capture;
using CaptureTool.Application.Abstractions.Clipboard;
using CaptureTool.Application.Abstractions.Edit.Audio.SaveAudioFile;
using CaptureTool.Application.Abstractions.Library.RecentCaptures;
using CaptureTool.Application.Abstractions.Logging;
using CaptureTool.Application.Abstractions.Settings;
using CaptureTool.Application.Abstractions.Storage;
using CaptureTool.Application.Abstractions.TaskEnvironment;
using CaptureTool.Application.Capture;
using CaptureTool.Application.Capture.Audio;
using CaptureTool.Domain.Capture;
using CaptureTool.Infrastructure.DependencyInjection;
using CaptureTool.Infrastructure.Edit.Windows.DependencyInjection;
using CaptureTool.Infrastructure.Files;
using CaptureTool.Infrastructure.Time;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using System.Collections.Concurrent;
using System.Diagnostics;
using Windows.Media.Core;

namespace CaptureTool.Infrastructure.Capture.Windows.Tests;

[TestClass]
[DoNotParallelize]
public sealed class CaptureKitAudioRecordingIntegrationTests
{
    [TestMethod]
    [TestCategory("AudioIntegration")]
    public async Task NativeRecordedFrames_MatchFinalizedWavAcrossPauseResumeAndRestart()
    {
        if (Environment.GetEnvironmentVariable("CAPTURETOOL_RUN_AUDIO_INTEGRATION_TESTS") != "1")
            Assert.Inconclusive("Enable native audio integration on a Windows desktop with an audio endpoint.");
        var recorder = new WindowsAudioRecorder(new AudioCaptureService());
        var received = new ConcurrentQueue<AudioCaptureFrameBlock>();
        recorder.AudioFramesCaptured += (_, block) => received.Enqueue(block);
        string folder = Path.Combine(Path.GetTempPath(), "CaptureToolAudioIntegration", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        for (int run = 0; run < 2; run++)
        {
            string path = Path.Combine(folder, $"silent-{run}.wav");
            Guid id = Guid.NewGuid();
            bool active = false;
            try
            {
                // Neither microphone nor system content is recorded. Native WASAPI
                // and the real WAV writer still supply accepted, timed silence.
                recorder.StartCapture(new(path, CaptureDesktopAudio: false, AudioInputSourceId: null, SessionId: id));
                active = true;
                await WaitFor(() => received.Count(block => block.SessionId == id) >= 10);
                recorder.Pause();
                int pausedCount = received.Count;
                await Task.Delay(250);
                received.Count.Should().Be(pausedCount);
                recorder.Resume();
                await WaitFor(() => received.Count >= pausedCount + 10);
                active = false;
                recorder.StopCapture().FilePath.Should().Be(path);
                var frames = received.Where(block => block.SessionId == id).Select(block => block.Frames).ToArray();
                frames[0].FirstFrame.Should().Be(0);
                frames.Should().OnlyContain(block => block.Peak == 0);
                for (int index = 1; index < frames.Length; index++)
                    frames[index].FirstFrame.Should().Be(frames[index - 1].EndFrame);
                var (rate, alignment, dataSize) = ReadWavMetadata(path);
                frames.Should().OnlyContain(block => block.SampleRate == rate);
                frames[^1].EndFrame.Should().Be(dataSize / alignment);
                int stoppedCount = received.Count;
                await Task.Delay(100);
                received.Count.Should().Be(stoppedCount);
            }
            finally
            {
                if (active) recorder.StopCapture();
                if (File.Exists(path)) File.Delete(path);
            }
        }
        Directory.Delete(folder);
    }

    [TestMethod]
    [TestCategory("AudioIntegration")]
    [DataRow(AudioFileFormat.Wav, false)]
    [DataRow(AudioFileFormat.Wav, true)]
    [DataRow(AudioFileFormat.Mp3, false)]
    [DataRow(AudioFileFormat.Mp3, true)]
    public async Task RecordingWorkflow_PublishesFinalizedMediaAndPreservesTheChosenFormat(
        AudioFileFormat format, bool autoSave)
    {
        if (Environment.GetEnvironmentVariable("CAPTURETOOL_RUN_AUDIO_INTEGRATION_TESTS") != "1")
            Assert.Inconclusive("Enable native audio integration on a Windows desktop with an audio endpoint.");

        var root = Directory.CreateTempSubdirectory("CaptureTool-Audio-");
        string retained = Path.Combine(root.FullName, "retained");
        string saved = Path.Combine(root.FullName, "saved");
        var storage = new Mock<IStorageService>();
        storage.Setup(s => s.GetApplicationDataFolderPath()).Returns(root.FullName);
        storage.Setup(s => s.GetApplicationRetainedCaptureFolderPath()).Returns(retained);
        storage.Setup(s => s.GetSystemDefaultMusicFolderPath()).Returns(saved);
        var settings = new Mock<ISettingsService>();
        string selection = format.GetExtension();
        settings.Setup(s => s.Get(CaptureToolSettings.Settings_AudioCapture_DefaultSaveFormat)).Returns(() => selection);
        settings.Setup(s => s.Get(CaptureToolSettings.Settings_AudioCapture_DefaultLocalAudioEnabled)).Returns(false);
        settings.Setup(s => s.Get(CaptureToolSettings.Settings_AudioCapture_AutoSave)).Returns(autoSave);
        settings.Setup(s => s.Get(CaptureToolSettings.Settings_AudioCapture_AutoCopy)).Returns(true);
        var clipboard = new Mock<IClipboardService>();
        var tasks = new Mock<ITaskEnvironment>();
        tasks.Setup(t => t.TryExecute(It.IsAny<Action>())).Callback<Action>(a => a()).Returns(true);
        var log = Mock.Of<ILogService>();
        var services = new ServiceCollection().AddGenericServices()
            .AddWindowsEditDomains()
            .AddSingleton(log).AddSingleton(storage.Object).AddSingleton(Mock.Of<IRecentCapturesChangeNotifier>());
        using var provider = services.BuildServiceProvider();
        var catalog = provider.GetRequiredService<IRecentCaptureCatalog>();
        var fileSystem = new LocalFileSystem();
        var allocator = new CaptureFileAllocator(fileSystem);
        var names = new AudioCaptureFileNameGenerator(new SystemClock());
        var processor = new AudioCapturePostProcessor(clipboard.Object, allocator, settings.Object,
            storage.Object, tasks.Object, log, names, catalog);
        var workflow = new AudioCaptureWorkflow(new WindowsAudioRecorder(new AudioCaptureService()),
            fileSystem, settings.Object, storage.Object, allocator, new AudioCaptureStateStore(), processor, names);
        var received = new ConcurrentQueue<AudioCaptureFrameBlock>();
        workflow.AudioFramesCaptured += (_, block) => received.Enqueue(block);
        byte[]? published = null;
        workflow.NewAudioCaptured += (_, file) => published = File.ReadAllBytes(file.FilePath);
        try
        {
            // No microphone is selected and desktop audio stays muted throughout.
            workflow.StartCapture();
            await WaitFor(() => received.Count >= 10);
            workflow.CancelCapture();
            Directory.EnumerateFileSystemEntries(retained).Should().BeEmpty();
            catalog.GetEntries().Should().BeEmpty();
            published.Should().BeNull();
            received.Clear();

            workflow.StartCapture();
            await WaitFor(() => received.Count >= 10);
            workflow.PauseCapture();
            selection = format == AudioFileFormat.Mp3 ? ".wav" : ".mp3";
            int paused = received.Count;
            workflow.PauseCapture();
            await WaitFor(() => received.Count >= paused + 10);
            string path = workflow.StopCapture().FilePath;
            await workflow.PendingAutoSaves;

            Path.GetDirectoryName(path).Should().Be(retained);
            path.Should().EndWith(format.GetExtension());
            Directory.GetFiles(retained).Should().Equal(path);
            byte[] bytes = File.ReadAllBytes(path);
            bytes.Should().Equal(published!);
            received.Should().OnlyContain(b => b.Frames.Peak == 0);
            var last = received.Last().Frames;
            var waveform = await provider.GetRequiredService<IAudioWaveformSource>().PrepareAsync(path, default);
            waveform.IsComplete.Should().BeTrue();
            waveform.Duration.TotalSeconds.Should().BeApproximately(last.EndFrame / (double)last.SampleRate, .12);
            waveform.Query(TimeSpan.Zero, waveform.Duration).Peak.Should().BeLessThan(.001);
            if (format == AudioFileFormat.Mp3)
            {
                bytes[0].Should().Be(0xff);
                (bytes[1] & 0xfe).Should().Be(0xfa);
                (bytes[2] >> 4).Should().Be(11, "192 kbps MPEG-1 Layer III");
                using var stream = new MemoryStream(bytes, writable: false).AsRandomAccessStream();
                using var media = MediaSource.CreateFromStream(stream, "audio/mpeg");
                await media.OpenAsync();
                Assert.IsNotNull(media.Duration);
                media.Duration.Value.TotalSeconds.Should().BeApproximately(last.EndFrame / (double)last.SampleRate, 0.12);
            }
            else
            {
                var (_, stride, dataSize) = ReadWavMetadata(path);
                (dataSize / stride).Should().Be(last.EndFrame);
            }

            clipboard.Verify(c => c.CopyFileAsync(It.Is<ClipboardFile>(f => f.FilePath == path)), Times.Once);
            string preferred = path;
            if (autoSave)
            {
                preferred = Directory.GetFiles(saved).Single();
                preferred.Should().EndWith(format.GetExtension());
                File.ReadAllBytes(preferred).Should().Equal(bytes);
            }
            else
            {
                Directory.Exists(saved).Should().BeFalse();
            }

            using var reopened = services.BuildServiceProvider();
            var entry = reopened.GetRequiredService<IRecentCaptureCatalog>().GetEntries().Single();
            entry.FilePath.Should().Be(preferred);
            entry.CaptureFileType.Should().Be(CaptureFileType.Audio);

            // Exercise the actual CaptureKit container and sample format in both directions.
            var other = format == AudioFileFormat.Wav ? AudioFileFormat.Mp3 : AudioFileFormat.Wav;
            string converted = Path.Combine(root.FullName, "converted" + other.GetExtension());
            await provider.GetRequiredService<IAudioExportService>().ExportAsync(preferred, preferred,
                new(converted, other), null, default);
            var exported = await provider.GetRequiredService<IAudioWaveformSource>().PrepareAsync(converted, default);
            exported.IsComplete.Should().BeTrue();
            exported.Duration.TotalSeconds.Should().BeApproximately(waveform.Duration.TotalSeconds, .12);
            File.ReadAllBytes(preferred).Should().Equal(bytes);
        }
        finally
        {
            if (workflow.IsRecording) workflow.CancelCapture();
            root.Delete(recursive: true);
        }
    }

    private static async Task WaitFor(Func<bool> condition)
    {
        var elapsed = Stopwatch.StartNew();
        while (!condition() && elapsed.Elapsed < TimeSpan.FromSeconds(5)) await Task.Delay(20);
        condition().Should().BeTrue("the native writer must emit recorded-frame callbacks");
    }

    private static (uint Rate, ushort Alignment, long DataSize) ReadWavMetadata(string path)
    {
        using var reader = new BinaryReader(File.OpenRead(path));
        reader.BaseStream.Position = 12;
        uint rate = 0;
        ushort alignment = 0;
        while (reader.BaseStream.Position + 8 <= reader.BaseStream.Length)
        {
            string kind = new(reader.ReadChars(4));
            uint size = reader.ReadUInt32();
            long end = reader.BaseStream.Position + size;
            if (kind == "fmt ")
            {
                reader.ReadUInt16(); reader.ReadUInt16();
                rate = reader.ReadUInt32(); reader.ReadUInt32();
                alignment = reader.ReadUInt16();
            }
            if (kind == "data") return (rate, alignment, size);
            reader.BaseStream.Position = end + (size & 1);
        }
        throw new InvalidDataException("The finalized recording contains no WAV data chunk.");
    }
}
