using CaptureTool.Application.Abstractions.Capture.Assets;
using CaptureTool.Application.Abstractions.Clipboard;
using CaptureTool.Application.Abstractions.Edit.Audio.CopyAudioFile;
using CaptureTool.Application.Abstractions.Edit.Audio.OpenAudioEditPage;
using CaptureTool.Application.Abstractions.Edit.Audio.SaveAudioFile;
using CaptureTool.Application.Abstractions.Edit.External;
using CaptureTool.Application.Abstractions.Edit.Video.CopyVideoFile;
using CaptureTool.Application.Abstractions.Edit.Video.OpenVideoEditPage;
using CaptureTool.Application.Abstractions.Edit.Video.SaveVideoFile;
using CaptureTool.Application.Abstractions.Logging;
using CaptureTool.Application.Abstractions.Media;
using CaptureTool.Application.Abstractions.Navigation;
using CaptureTool.Application.Abstractions.Outputs;
using CaptureTool.Application.Abstractions.Storage;
using CaptureTool.Application.Capture.Audio;
using CaptureTool.Application.Edit.Audio.CopyAudioFile;
using CaptureTool.Application.Edit.Audio.OpenAudioEditPage;
using CaptureTool.Application.Edit.Audio.SaveAudioFile;
using CaptureTool.Application.Edit.External;
using CaptureTool.Application.Edit.Video.CopyVideoFile;
using CaptureTool.Application.Edit.Video.OpenVideoEditPage;
using CaptureTool.Application.Edit.Video.SaveVideoFile;
using CaptureTool.Domain.Audio;
using CaptureTool.Domain.Capture;
using CaptureTool.Domain.FileSystem;
using FluentAssertions;
using Moq;

namespace CaptureTool.Application.Tests.Edit;

[TestClass]
public sealed class MediaEditUseCaseTests
{
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task SaveUsesTheCaptureNameForItsOriginalIdentity(bool video)
    {
        string source = await CreateTempFileAsync(video ? "working.mp4" : "working.wav", "media");
        string original = Path.Combine(CreateTestFolder(), "original");
        var names = new Mock<ICaptureNamingService>();
        names.Setup(service => service.GetNameAsync(original, It.IsAny<CancellationToken>())).ReturnsAsync(new CaptureName("Plan: résumé"));
        var picker = new Mock<IFilePickerService>();
        if (video)
        {
            picker.Setup(x => x.PickSaveFileAsync(FilePickerType.Video, UserFolder.Videos, "Plan_ résumé")).ReturnsAsync(new FileReference(source));
            var useCase = new SaveVideoFileUseCase(picker.Object, Mock.Of<IVideoFileTrimmer>(), TestFileSystem.Instance, TestUseCaseExecutor.Instance, CreateFileWriter(), names.Object);
            await useCase.ExecuteAsync(new(source, SourcePath: original), TestContext.CancellationToken);
            picker.Verify(service => service.PickSaveFileAsync(FilePickerType.Video, UserFolder.Videos, "Plan_ résumé"), Times.Once);
        }
        else
        {
            var audioPicker = new Mock<IAudioSavePicker>();
            var useCase = new SaveAudioFileUseCase(audioPicker.Object, Mock.Of<IAudioExportService>(),
                TestFileSystem.Instance, TestUseCaseExecutor.Instance, names.Object);
            await Assert.ThrowsAsync<OperationCanceledException>(() =>
                useCase.ExecuteAsync(new(source, original), TestContext.CancellationToken));
            audioPicker.Verify(service => service.Pick(AudioFileFormat.Wav, "Plan_ résumé"), Times.Once);
        }
    }

    [TestMethod]
    [DataRow(true, true)]
    [DataRow(true, false)]
    [DataRow(false, true)]
    [DataRow(false, false)]
    public async Task WholeWorkingCopyUsesIndependentClipboardLease(bool audio, bool succeeds)
    {
        var token = TestContext.CancellationToken;
        var source = await CreateTempFileAsync(audio ? "working.wav" : "working.mp4", "media");
        string copy = "clipboard" + Path.GetExtension(source);
        var clipboard = new Mock<IClipboardService>();
        var scratch = new Mock<IScratchArtifactStore>();
        scratch.Setup(s => s.CreateClipboardCopyAsync(source, token)).ReturnsAsync(copy);
        clipboard.Setup(c => c.CopyFileAsync(It.IsAny<ClipboardFile>()))
            .Returns(succeeds ? Task.CompletedTask : Task.FromException(new IOException()));
        Task Publish() => audio
            ? CreateAudioCopy(clipboard.Object, scratch: scratch.Object).ExecuteAsync(new(source), token)
            : new CopyVideoFileUseCase(clipboard.Object, scratch.Object, Mock.Of<IVideoFileTrimmer>(),
                TestFileSystem.Instance, TestUseCaseExecutor.Instance).ExecuteAsync(new(source), token);
        if (succeeds) await Publish();
        else await Assert.ThrowsAsync<IOException>(Publish);
        clipboard.Verify(c => c.CopyFileAsync(It.Is<ClipboardFile>(f => f.FilePath == copy)), Times.Once);
        scratch.Verify(s => s.RelinquishArtifact(copy), succeeds ? Times.Once : Times.Never);
        scratch.Verify(s => s.DeleteArtifact(copy), succeeds ? Times.Never : Times.Once);
    }

    [TestMethod]
    public async Task CopyAudioFileUseCase_WithExistingFile_CopiesToClipboard()
    {
        string audioPath = await CreateTempFileAsync("audio.wav", "audio");
        var clipboard = new Mock<IClipboardService>();
        var useCase = CreateAudioCopy(clipboard.Object);

        Assert.IsTrue(useCase.CanExecute(new CopyAudioFileRequest(audioPath)));
        CopyAudioFileResponse response = (await useCase.ExecuteAsync(new CopyAudioFileRequest(audioPath), TestContext.CancellationToken)).Value!;

        Assert.IsTrue(response.Copied);
        clipboard.Verify(service => service.CopyFileAsync(It.Is<ClipboardFile>(file => file.FilePath == audioPath)), Times.Once);
    }

    [TestMethod]
    public async Task CopyAudioFileUseCase_WithMissingFile_ReturnsNotCopied()
    {
        var clipboard = new Mock<IClipboardService>();
        var useCase = CreateAudioCopy(clipboard.Object);

        Assert.IsFalse(useCase.CanExecute(new CopyAudioFileRequest(@"C:\missing.wav")));
        CopyAudioFileResponse response = (await useCase.ExecuteAsync(new CopyAudioFileRequest(@"C:\missing.wav"), TestContext.CancellationToken)).Value!;

        Assert.IsFalse(response.Copied);
        clipboard.Verify(service => service.CopyFileAsync(It.IsAny<ClipboardFile>()), Times.Never);
    }

    [TestMethod]
    [DataRow(AudioFileFormat.Wav, true)]
    [DataRow(AudioFileFormat.Mp3, true)]
    [DataRow(AudioFileFormat.Mp3, false)]
    public async Task TrimmedCopyPublishesOnlyTheRenderedFileAndReleasesItsLease(AudioFileFormat format, bool publish)
    {
        var token = TestContext.CancellationToken;
        string source = await CreateTempFileAsync("source" + format.GetExtension(), "original");
        var range = new AudioTrimRange(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(3));
        string path = "selection" + format.GetExtension();
        var scratch = new Mock<IScratchArtifactStore>();
        scratch.Setup(x => x.CreateLeasedArtifactPath("clipboard-audio-trim", format.GetExtension())).Returns(path);
        var exporter = new Mock<IAudioExportService>();
        var clipboard = new Mock<IClipboardService>();
        var progress = new Progress<int>();
        var useCase = CreateAudioCopy(clipboard.Object, exporter.Object, scratch.Object);
        var request = new CopyAudioFileRequest(source, range, progress);
        if (publish)
        {
            var result = await useCase.ExecuteAsync(request, token);
            result.Value.Should().Be(new CopyAudioFileResponse());
        }
        else
        {
            clipboard.Setup(x => x.CopyFileAsync(It.IsAny<ClipboardFile>())).ThrowsAsync(new IOException());
            Func<Task> copy = () => useCase.ExecuteAsync(request, token);
            await copy.Should().ThrowAsync<IOException>();
        }

        exporter.Verify(x => x.ExportAsync(source, null, new AudioSaveTarget(path, format), progress, token, range), Times.Once);
        clipboard.Verify(x => x.CopyFileAsync(It.Is<ClipboardFile>(file => file.FilePath == path)), Times.Once);
        clipboard.VerifyNoOtherCalls();
        scratch.Verify(x => x.RelinquishArtifact(path), publish ? Times.Once : Times.Never);
        scratch.Verify(x => x.DeleteArtifact(path), publish ? Times.Never : Times.Once);
    }

    private static CopyAudioFileUseCase CreateAudioCopy(IClipboardService clipboard,
        IAudioExportService? exporter = null, IScratchArtifactStore? scratch = null) =>
        new(clipboard, TestFileSystem.Instance, TestUseCaseExecutor.Instance,
            exporter ?? Mock.Of<IAudioExportService>(), scratch ?? Mock.Of<IScratchArtifactStore>(), Mock.Of<ILogService>());

    [TestMethod]
    [DataRow(".wav", AudioFileFormat.Wav, AudioFileFormat.Mp3)]
    [DataRow(".Mp3", AudioFileFormat.Mp3, AudioFileFormat.Wav)]
    [DataRow(".MP3", AudioFileFormat.Mp3, AudioFileFormat.Mp3)]
    [DataRow(".wav", AudioFileFormat.Wav, AudioFileFormat.Wav)]
    public async Task SaveAudio_UsesSourceAsDefaultAndExportsTheSelectedFormat(
        string extension, AudioFileFormat source, AudioFileFormat selected)
    {
        string working = await CreateTempFileAsync("working" + extension, "audio");
        string original = "original" + extension;
        var picker = new Mock<IAudioSavePicker>();
        var exporter = new Mock<IAudioExportService>();
        var target = new AudioSaveTarget("destination" + selected.GetExtension(), selected);
        picker.Setup(x => x.Pick(source, null)).Returns(target);
        var useCase = new SaveAudioFileUseCase(picker.Object, exporter.Object, TestFileSystem.Instance, TestUseCaseExecutor.Instance);
        var progress = new Progress<int>();
        var token = TestContext.CancellationToken;

        var trim = new AudioTrimRange(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(3));
        foreach (var range in new AudioTrimRange?[] { null, trim })
        {
            var response = await useCase.ExecuteAsync(new(working, original, progress, range), token);
            response.Value.Should().Be(new SaveAudioFileResponse());
            exporter.Verify(x => x.ExportAsync(working, original, target, progress, token, range), Times.Once);
        }
        picker.Verify(x => x.Pick(source, null), Times.Exactly(2));
    }

    [TestMethod]
    public async Task SaveAudio_DismissalAndMismatchedExtensionNeverStartExport()
    {
        string source = await CreateTempFileAsync("source.mp3", "audio");
        var picker = new Mock<IAudioSavePicker>();
        var exporter = new Mock<IAudioExportService>();
        var useCase = new SaveAudioFileUseCase(picker.Object, exporter.Object, TestFileSystem.Instance, TestUseCaseExecutor.Instance);
        var token = TestContext.CancellationToken;
        await Assert.ThrowsAsync<OperationCanceledException>(() => useCase.ExecuteAsync(new(source), token));

        picker.Setup(p => p.Pick(AudioFileFormat.Mp3, null)).Returns(new AudioSaveTarget("wrong.wav", AudioFileFormat.Mp3));
        await Assert.ThrowsExactlyAsync<OutputOperationException>(() => useCase.ExecuteAsync(new(source), token));
        await Assert.ThrowsAsync<OperationCanceledException>(() => useCase.ExecuteAsync(new(source), new(true)));
        exporter.VerifyNoOtherCalls();
    }

    [TestMethod]
    public async Task OpenAudioAndVideoEditPageUseCases_NavigateToEditRoutes()
    {
        string audioPath = await CreateTempFileAsync("source.wav", "audio");
        var audioFile = new AudioFile(audioPath);
        var videoFile = new VideoFile(@"C:\capture.mp4");
        var navigation = new Mock<INavigationService>();
        TestNavigationService.AcceptAll(navigation);
        var audioCaptureNavigationGuard = new AllowAudioCaptureNavigationGuard();
        INavigationCoordinator coordinator = TestNavigationCoordinator.Create(
            navigation.Object,
            audioCaptureNavigationGuard: audioCaptureNavigationGuard);

        var audioUseCase = new OpenAudioEditPageUseCase(
            coordinator,
            TestFileSystem.Instance,
            TestUseCaseExecutor.Instance);
        var videoUseCase = new OpenVideoEditPageUseCase(
            coordinator,
            TestUseCaseExecutor.Instance);

        Assert.IsTrue(audioUseCase.CanExecute(new OpenAudioEditPageRequest(audioFile)));
        await audioUseCase.ExecuteAsync(new OpenAudioEditPageRequest(audioFile), TestContext.CancellationToken);
        await videoUseCase.ExecuteAsync(new OpenVideoEditPageRequest(videoFile), TestContext.CancellationToken);

        navigation.Verify(service => service.NavigateAsync(NavigationRoute.AudioEdit, audioFile, false, It.IsAny<CancellationToken>()), Times.Once);
        navigation.Verify(service => service.NavigateAsync(NavigationRoute.VideoEdit, videoFile, false, It.IsAny<CancellationToken>()), Times.Once);
    }

    [TestMethod]
    public async Task OpenExternalEditorUseCase_WithExistingFile_LaunchesRequestedEditor()
    {
        string imagePath = await CreateTempFileAsync("source.png", "image");
        var launcher = new Mock<IExternalMediaEditorLauncher>();
        launcher
            .Setup(service => service.TryOpenFileAsync(imagePath, ExternalMediaEditor.Paint, It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        var useCase = new OpenExternalEditorUseCase(launcher.Object, TestFileSystem.Instance, TestUseCaseExecutor.Instance);

        OpenExternalEditorResponse response = (await useCase.ExecuteAsync(
            new OpenExternalEditorRequest(imagePath, ExternalMediaEditor.Paint),
            TestContext.CancellationToken)).Value!;

        Assert.IsTrue(response.Opened);
        launcher.Verify(service => service.TryOpenFileAsync(imagePath, ExternalMediaEditor.Paint, TestContext.CancellationToken), Times.Once);
    }

    [TestMethod]
    public async Task OpenExternalEditorUseCase_WithMissingFile_ReturnsNotOpened()
    {
        var launcher = new Mock<IExternalMediaEditorLauncher>();
        var useCase = new OpenExternalEditorUseCase(launcher.Object, TestFileSystem.Instance, TestUseCaseExecutor.Instance);

        OpenExternalEditorResponse response = (await useCase.ExecuteAsync(
            new OpenExternalEditorRequest(@"C:\missing.png", ExternalMediaEditor.Paint),
            TestContext.CancellationToken)).Value!;

        Assert.IsFalse(response.Opened);
        launcher.Verify(service => service.TryOpenFileAsync(It.IsAny<string>(), It.IsAny<ExternalMediaEditor>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [TestMethod]
    [DataRow(3, 3)]
    [DataRow(3, 1)]
    [DataRow(-1, 3)]
    [DataRow(1, null)]
    [DataRow(null, 3)]
    public async Task InvalidVideoRangeCannotPublishTheWholeSource(int? from, int? to)
    {
        string path = await CreateTempFileAsync("source.mp4", "video");
        var clipboard = new Mock<IClipboardService>();
        var picker = new Mock<IFilePickerService>();
        var trimmer = Mock.Of<IVideoFileTrimmer>();
        var copy = new CopyVideoFileUseCase(clipboard.Object, Mock.Of<IScratchArtifactStore>(), trimmer,
            TestFileSystem.Instance, TestUseCaseExecutor.Instance);
        var save = new SaveVideoFileUseCase(picker.Object, trimmer, TestFileSystem.Instance,
            TestUseCaseExecutor.Instance, CreateFileWriter());
        TimeSpan? start = from.HasValue ? TimeSpan.FromSeconds(from.Value) : null;
        TimeSpan? end = to.HasValue ? TimeSpan.FromSeconds(to.Value) : null;
        var token = TestContext.CancellationToken;
        await Assert.ThrowsAsync<InvalidDataException>(() => copy.ExecuteAsync(new(path, start, end), token));
        await Assert.ThrowsAsync<OutputOperationException>(() => save.ExecuteAsync(new(path, start, end), token));
        picker.VerifyNoOtherCalls();
        clipboard.VerifyNoOtherCalls();
    }

    [TestMethod]
    public async Task CopyVideoFileUseCase_WithoutTrim_CopiesOriginalVideoToClipboard()
    {
        string videoPath = await CreateTempFileAsync("source.mp4", "video");
        var clipboard = new Mock<IClipboardService>();
        var useCase = new CopyVideoFileUseCase(
            clipboard.Object,
            Mock.Of<IScratchArtifactStore>(),
            Mock.Of<IVideoFileTrimmer>(),
            TestFileSystem.Instance,
            TestUseCaseExecutor.Instance);

        CopyVideoFileResponse response = (await useCase.ExecuteAsync(new CopyVideoFileRequest(videoPath), TestContext.CancellationToken)).Value!;

        Assert.IsTrue(response.Copied);
        clipboard.Verify(service => service.CopyFileAsync(It.Is<ClipboardFile>(file => file.FilePath == videoPath)), Times.Once);
    }

    [TestMethod]
    public async Task CopyVideoFileUseCase_WithTrim_TrimsToTemporaryFileBeforeCopying()
    {
        string videoPath = await CreateTempFileAsync("source.mp4", "video");
        string tempFolder = CreateTestFolder();
        var clipboard = new Mock<IClipboardService>();
        var scratchArtifactStore = new Mock<IScratchArtifactStore>();
        var trimmer = new Mock<IVideoFileTrimmer>();
        string expectedTrimmedPath = Path.Combine(tempFolder, "trim.mp4");
        scratchArtifactStore
            .Setup(service => service.CreateLeasedArtifactPath("clipboard-video-trim", ".mp4"))
            .Returns(expectedTrimmedPath);
        var useCase = new CopyVideoFileUseCase(clipboard.Object, scratchArtifactStore.Object, trimmer.Object, TestFileSystem.Instance, TestUseCaseExecutor.Instance);
        var request = new CopyVideoFileRequest(videoPath, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(3));

        CopyVideoFileResponse response = (await useCase.ExecuteAsync(request, TestContext.CancellationToken)).Value!;

        Assert.IsTrue(response.Copied);
        trimmer.Verify(service => service.TrimAsync(videoPath, expectedTrimmedPath, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(3), TestContext.CancellationToken), Times.Once);
        clipboard.Verify(service => service.CopyFileAsync(It.Is<ClipboardFile>(file => file.FilePath == expectedTrimmedPath)), Times.Once);
        scratchArtifactStore.Verify(service => service.RelinquishArtifact(expectedTrimmedPath), Times.Once);
    }

    [TestMethod]
    public async Task SaveVideoFileUseCase_WithTrim_UsesVideoTrimmer()
    {
        string videoPath = await CreateTempFileAsync("source.mp4", "video");
        string destinationPath = Path.Combine(CreateTestFolder(), "destination.mp4");
        var picker = new Mock<IFilePickerService>();
        var trimmer = new Mock<IVideoFileTrimmer>();
        picker
            .Setup(service => service.PickSaveFileAsync(FilePickerType.Video, UserFolder.Videos))
            .ReturnsAsync(new FileReference(destinationPath));
        var useCase = new SaveVideoFileUseCase(picker.Object, trimmer.Object, TestFileSystem.Instance, TestUseCaseExecutor.Instance, CreateFileWriter());
        var request = new SaveVideoFileRequest(videoPath, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4));

        SaveVideoFileResponse response = (await useCase.ExecuteAsync(request, TestContext.CancellationToken)).Value!;

        Assert.IsTrue(response.Saved);
        trimmer.Verify(service => service.TrimAsync(videoPath, destinationPath, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4), TestContext.CancellationToken), Times.Once);
    }

    [TestMethod]
    [DataRow(".wmv")]
    [DataRow(".avi")]
    [DataRow(".MOV")]
    public async Task SavingAnotherContainerAsMp4RendersTheEntireVideo(string extension)
    {
        string source = await CreateTempFileAsync("source" + extension, "video");
        string destination = Path.Combine(CreateTestFolder(), "saved.mp4");
        var picker = new Mock<IFilePickerService>();
        picker.Setup(p => p.PickSaveFileAsync(FilePickerType.Video, UserFolder.Videos))
            .ReturnsAsync(new FileReference(destination));
        var renderer = new Mock<IVideoFileTrimmer>();
        var writer = new Mock<IOutputFileWriter>();
        var useCase = new SaveVideoFileUseCase(picker.Object, renderer.Object, TestFileSystem.Instance,
            TestUseCaseExecutor.Instance, writer.Object);
        await useCase.ExecuteAsync(new(source), TestContext.CancellationToken);
        renderer.Verify(r => r.RenderMp4Async(source, destination, TestContext.CancellationToken), Times.Once);
        writer.VerifyNoOtherCalls();
    }

    [TestMethod]
    public async Task SaveVideoFileUseCase_WithoutTrim_CopiesFile()
    {
        string videoPath = await CreateTempFileAsync("source.mp4", "video");
        string destinationPath = Path.Combine(CreateTestFolder(), "destination.mp4");
        var picker = new Mock<IFilePickerService>();
        var trimmer = new Mock<IVideoFileTrimmer>();
        picker
            .Setup(service => service.PickSaveFileAsync(FilePickerType.Video, UserFolder.Videos))
            .ReturnsAsync(new FileReference(destinationPath));
        var useCase = new SaveVideoFileUseCase(picker.Object, trimmer.Object, TestFileSystem.Instance, TestUseCaseExecutor.Instance, CreateFileWriter());

        SaveVideoFileResponse response = (await useCase.ExecuteAsync(new SaveVideoFileRequest(videoPath), TestContext.CancellationToken)).Value!;

        Assert.IsTrue(response.Saved);
        Assert.AreEqual("video", await File.ReadAllTextAsync(destinationPath, TestContext.CancellationToken));
        trimmer.Verify(service => service.TrimAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<TimeSpan>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    private static IOutputFileWriter CreateFileWriter()
    {
        var writer = new Mock<IOutputFileWriter>();
        writer.Setup(value => value.WriteAsync(It.IsAny<string>(), It.IsAny<Stream>(), It.IsAny<CancellationToken>()))
            .Returns(async (string path, Stream stream, CancellationToken token) =>
            {
                using var destination = File.Create(path);
                await stream.CopyToAsync(destination, token);
                return path;
            });
        return writer.Object;
    }

    private static async Task<string> CreateTempFileAsync(string fileName, string contents)
    {
        string folder = CreateTestFolder();
        string path = Path.Combine(folder, fileName);
        await File.WriteAllTextAsync(path, contents);
        return path;
    }

    private static string CreateTestFolder()
    {
        string path = Path.Combine(Path.GetTempPath(), "CaptureToolTests", Guid.NewGuid().ToString());
        Directory.CreateDirectory(path);
        return path;
    }

    public TestContext TestContext { get; set; } = null!;
}
