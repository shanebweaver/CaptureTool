using CaptureTool.Application.Abstractions.Analysis;
using CaptureTool.Application.Abstractions.Clipboard;
using CaptureTool.Application.Abstractions.Files;
using CaptureTool.Application.Abstractions.Library.RecentCaptures;
using CaptureTool.Application.Abstractions.Logging;
using CaptureTool.Application.Abstractions.Outputs;
using CaptureTool.Application.Abstractions.Settings;
using CaptureTool.Application.Abstractions.Storage;
using CaptureTool.Application.Abstractions.TaskEnvironment;
using CaptureTool.Application.Abstractions.Windowing;
using CaptureTool.Application.Capture;
using CaptureTool.Application.Capture.Audio;
using CaptureTool.Application.Capture.Image;
using CaptureTool.Application.Capture.Video;
using CaptureTool.Domain.Capture;
using CaptureTool.Domain.FileSystem;
using Moq;

namespace CaptureTool.Application.Tests.Capture;

[TestClass]
public sealed class CapturePostProcessorTests
{
    [TestMethod]
    public void ImageAutoSave_CopiesWithoutOverwrite()
    {
        const string SourcePath = @"C:\Temp\capture.png";
        const string DestinationFolder = @"C:\Captures";
        var memory = CreateCaptureMemory();
        var fileSystem = new Mock<IFileSystem>();
        Mock<ISettingsService> settings = CreateSettings(
            CaptureToolSettings.Settings_ImageCapture_AutoSave,
            CaptureToolSettings.Settings_ImageCapture_AutoCopy,
            CaptureToolSettings.Settings_ImageCapture_AutoSaveFolder,
            DestinationFolder);
        ImageCapturePostProcessor processor = new(
            Mock.Of<IClipboardService>(),
            new CaptureFileAllocator(fileSystem.Object),
            settings.Object,
            Mock.Of<IStorageService>(),
            CreateImmediateTaskEnvironment().Object,
            Mock.Of<ILogService>(),
            new ImageCaptureFileNameGenerator(TestClock.Instance),
            Mock.Of<IRecentCaptureCatalog>(), analysis: new(memory.Object));

        processor.Process(new ImageFile(SourcePath));
        VerifyCaptureMemory(memory, SourcePath, CaptureFileType.Image, DestinationFolder);

        fileSystem.Verify(
            service => service.CopyFile(
                SourcePath,
                It.Is<string>(path => path.StartsWith(DestinationFolder, StringComparison.Ordinal) && path.EndsWith(".png", StringComparison.Ordinal)),
                false),
            Times.Once);
    }

    [TestMethod]
    public void VideoAutoSave_CopiesWithoutOverwrite()
    {
        const string SourcePath = @"C:\Temp\capture.mp4";
        const string DestinationFolder = @"C:\Captures";
        var memory = CreateCaptureMemory();
        var fileSystem = new Mock<IFileSystem>();
        Mock<ISettingsService> settings = CreateSettings(
            CaptureToolSettings.Settings_VideoCapture_AutoSave,
            CaptureToolSettings.Settings_VideoCapture_AutoCopy,
            CaptureToolSettings.Settings_VideoCapture_AutoSaveFolder,
            DestinationFolder);
        VideoCapturePostProcessor processor = new(
            Mock.Of<IClipboardService>(),
            new CaptureFileAllocator(fileSystem.Object),
            settings.Object,
            Mock.Of<IStorageService>(),
            CreateImmediateTaskEnvironment().Object,
            Mock.Of<ILogService>(),
            new VideoCaptureFileNameGenerator(TestClock.Instance),
            Mock.Of<IRecentCaptureCatalog>(), analysis: new(memory.Object));

        processor.Process(new VideoFile(SourcePath));
        VerifyCaptureMemory(memory, SourcePath, CaptureFileType.Video, DestinationFolder);

        fileSystem.Verify(
            service => service.CopyFile(
                SourcePath,
                It.Is<string>(path => path.StartsWith(DestinationFolder, StringComparison.Ordinal) && path.EndsWith(".mp4", StringComparison.Ordinal)),
                false),
            Times.Once);
    }

    [TestMethod]
    public async Task AudioAutoSave_CopiesWithoutOverwrite()
    {
        const string SourcePath = @"C:\Temp\capture.wav";
        const string DestinationFolder = @"C:\Captures";
        var memory = CreateCaptureMemory();
        var fileSystem = new Mock<IFileSystem>();
        Mock<ISettingsService> settings = CreateSettings(
            CaptureToolSettings.Settings_AudioCapture_AutoSave,
            CaptureToolSettings.Settings_AudioCapture_AutoCopy,
            CaptureToolSettings.Settings_AudioCapture_AutoSaveFolder,
            DestinationFolder);
        AudioCapturePostProcessor processor = new(
            Mock.Of<IClipboardService>(),
            new CaptureFileAllocator(fileSystem.Object),
            settings.Object,
            Mock.Of<IStorageService>(),
            CreateImmediateTaskEnvironment().Object,
            Mock.Of<ILogService>(),
            new AudioCaptureFileNameGenerator(TestClock.Instance),
            Mock.Of<IRecentCaptureCatalog>(), analysis: new(memory.Object));

        processor.Process(new AudioFile(SourcePath));
        await processor.PendingAutoSaves;
        VerifyCaptureMemory(memory, SourcePath, CaptureFileType.Audio, DestinationFolder);

        fileSystem.Verify(
            service => service.CopyFile(
                SourcePath,
                It.Is<string>(path => path.StartsWith(DestinationFolder, StringComparison.Ordinal) && path.EndsWith(".wav", StringComparison.Ordinal)),
                false),
            Times.Once);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task AudioAutoSave_BlockedDestinationKeepsRetainedFileAvailableUntilCompletion(bool fail)
    {
        const string source = @"C:\Retained\recording.mp3";
        const string folder = @"C:\Music";
        var settings = CreateSettings(CaptureToolSettings.Settings_AudioCapture_AutoSave,
            CaptureToolSettings.Settings_AudioCapture_AutoCopy, CaptureToolSettings.Settings_AudioCapture_AutoSaveFolder, folder);
        settings.Setup(s => s.Get(CaptureToolSettings.Settings_AudioCapture_AutoCopy)).Returns(true);
        var files = new Mock<IFileSystem>();
        var catalog = new Mock<IRecentCaptureCatalog>();
        var memory = CreateCaptureMemory();
        var notifications = new Mock<IOutputFailureNotifier>();
        var clipboard = new Mock<IClipboardService>();
        using var release = new ManualResetEventSlim();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        files.Setup(f => f.CopyFile(source, It.IsAny<string>(), false)).Callback(() =>
        {
            started.SetResult();
            if (!release.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException();
            if (fail) throw new IOException("Destination unavailable.");
        });
        var processor = new AudioCapturePostProcessor(clipboard.Object, new CaptureFileAllocator(files.Object),
            settings.Object, Mock.Of<IStorageService>(), CreateImmediateTaskEnvironment().Object, Mock.Of<ILogService>(),
            new AudioCaptureFileNameGenerator(TestClock.Instance), catalog.Object,
            analysis: new(memory.Object), outputFailures: notifications.Object);
        var recording = new AudioFile(source);

        try
        {
            processor.Process(recording);
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            catalog.Verify(c => c.RecordCaptured(source, CaptureFileType.Audio), Times.Once);
            clipboard.Verify(c => c.CopyFileAsync(It.Is<ClipboardFile>(file => file.FilePath == source)), Times.Once);
            catalog.Verify(c => c.UpdateAutoSavePath(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
            memory.Verify(m => m.SetPreferredPathAsync(It.IsAny<string>(), It.IsAny<string>(), default), Times.Never);
            recording.FilePath = "changed.mp3";
            // Finishing a later recording cannot hide the first pending save from shutdown.
            processor.Process(new AudioFile(@"C:\Retained\second.mp3"));
            Assert.IsFalse(processor.PendingAutoSaves.IsCompleted);
        }
        finally
        {
            release.Set();
        }

        await processor.PendingAutoSaves.WaitAsync(TimeSpan.FromSeconds(5));
        files.Verify(f => f.DeleteFile(source), Times.Never);
        catalog.Verify(c => c.UpdateAutoSavePath(source, It.IsAny<string>()), fail ? Times.Never() : Times.Once());
        memory.Verify(m => m.SetPreferredPathAsync(source, It.IsAny<string>(), default), fail ? Times.Never() : Times.Once());
        notifications.Verify(n => n.Notify(OutputOperation.AutoSave), fail ? Times.Once() : Times.Never());
    }

    private static Mock<ICaptureMemoryService> CreateCaptureMemory()
    {
        var memory = new Mock<ICaptureMemoryService>();
        return memory;
    }

    private static void VerifyCaptureMemory(Mock<ICaptureMemoryService> memory, string source, CaptureFileType type, string destination)
    {
        memory.Verify(value => value.RegisterCaptureAsync(It.Is<CaptureAsset>(asset => asset.SourcePath == source &&
            asset.MediaType == type && asset.SourceOwnership == CaptureSourceOwnership.Application && !asset.Id.IsEmpty),
            default), Times.Once);
        memory.Verify(value => value.SetPreferredPathAsync(source, It.Is<string>(path => path.StartsWith(destination, StringComparison.Ordinal)), default), Times.Once);
        memory.Verify(value => value.AnalyzeAsync(It.IsAny<string>(), It.IsAny<CaptureTool.Domain.Analysis.AnalysisCapability>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }

    private static Mock<ISettingsService> CreateSettings(
        IBoolSettingDefinition autoSaveSetting,
        IBoolSettingDefinition autoCopySetting,
        IStringSettingDefinition folderSetting,
        string destinationFolder)
    {
        var settings = new Mock<ISettingsService>();
        settings.Setup(service => service.Get(autoSaveSetting)).Returns(true);
        settings.Setup(service => service.Get(autoCopySetting)).Returns(false);
        settings.Setup(service => service.Get(folderSetting)).Returns(destinationFolder);
        return settings;
    }

    private static Mock<ITaskEnvironment> CreateImmediateTaskEnvironment()
    {
        var taskEnvironment = new Mock<ITaskEnvironment>();
        taskEnvironment
            .Setup(environment => environment.TryExecute(It.IsAny<Action>()))
            .Callback<Action>(action => action())
            .Returns(true);
        return taskEnvironment;
    }
}
