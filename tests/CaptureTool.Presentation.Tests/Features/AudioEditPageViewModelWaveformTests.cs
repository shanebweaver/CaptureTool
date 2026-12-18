using CaptureTool.Application.Abstractions.Edit.Audio.CopyAudioFile;
using CaptureTool.Application.Abstractions.Edit.Audio.SaveAudioFile;
using CaptureTool.Application.Abstractions.Edit.External;
using CaptureTool.Application.Abstractions.Files;
using CaptureTool.Application.Abstractions.Outputs;
using CaptureTool.Application.Abstractions.Settings.OpenAudioFolder;
using CaptureTool.Application.Abstractions.Storage;
using CaptureTool.Application.Abstractions.UseCases;
using CaptureTool.Domain.FileSystem;
using CaptureTool.Domain.Audio;
using CaptureTool.Application.Abstractions.Audio;
using CaptureTool.Application.Abstractions.TaskEnvironment;
using CaptureTool.Presentation.Features.Audio;
using CaptureTool.Presentation.Features.AudioEdit;
using FluentAssertions;
using Moq;

namespace CaptureTool.Presentation.Tests.Features;

[TestClass]
public sealed class AudioEditPageViewModelWaveformTests
{
    [TestMethod]
    public async Task Load_PreparesTimedFileDataWithoutBlockingPlayableMedia()
    {
        var completion = new TaskCompletionSource<AudioWaveformEnvelope>();
        var source = new Mock<IAudioWaveformSource>();
        source.Setup(value => value.PrepareAsync("sample.wav", It.IsAny<CancellationToken>())).Returns(completion.Task);
        var tasks = new Mock<ITaskEnvironment>();
        tasks.Setup(value => value.TryExecute(It.IsAny<Action>())).Callback<Action>(action => action()).Returns(true);
        using var viewModel = CreateViewModel(waveform: new(source.Object, tasks.Object));
        viewModel.Load(new AudioFile("sample.wav"));
        viewModel.ReportMediaOpened(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(1), isPlaying: true);

        viewModel.IsMediaReady.Should().BeTrue();
        viewModel.Waveform.IsPreparing.Should().BeTrue();
        viewModel.Waveform.State.CanSeek.Should().BeTrue();
        completion.SetResult(new(TimeSpan.FromSeconds(2),
            [new(TimeSpan.Zero, TimeSpan.FromSeconds(1), 0), new(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), .3)]));
        await viewModel.WaveformPreparation;

        viewModel.Waveform.State.Envelope![0].Peak.Should().Be(0);
        viewModel.Waveform.State.Envelope![1].Start.Should().Be(TimeSpan.FromSeconds(1));
        viewModel.Waveform.State.Position.Should().Be(TimeSpan.FromSeconds(1));
        viewModel.Waveform.State.IsPlaying.Should().BeTrue();
    }

    [TestMethod]
    public async Task WaveformOnlyFailure_DoesNotFailMediaOrDisableTimeline()
    {
        var source = new Mock<IAudioWaveformSource>();
        source.Setup(value => value.PrepareAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new IOException("Unreadable waveform"));
        var tasks = new Mock<ITaskEnvironment>();
        tasks.Setup(value => value.TryExecute(It.IsAny<Action>())).Callback<Action>(action => action()).Returns(true);
        using var viewModel = CreateViewModel(waveform: new(source.Object, tasks.Object));
        viewModel.Load(new AudioFile("sample.wav"));
        viewModel.ReportMediaOpened(TimeSpan.FromSeconds(2));
        await viewModel.WaveformPreparation;

        viewModel.HasMediaFailure.Should().BeFalse();
        viewModel.IsMediaReady.Should().BeTrue();
        viewModel.Waveform.CanRetry.Should().BeTrue();
        viewModel.Waveform.State.CanSeek.Should().BeTrue();
        viewModel.Waveform.State.Envelope.Should().BeNull();
    }

    [TestMethod]
    public async Task OpenInClipchampCommand_ShouldOpenCurrentAudioInClipchamp()
    {
        var externalEditor = new Mock<IOpenExternalEditorUseCase>();
        AudioEditPageViewModel viewModel = CreateViewModel(openExternalEditorAction: externalEditor.Object);
        viewModel.Load(new AudioFile("test.wav"));

        await viewModel.OpenInClipchampCommand.ExecuteAsync(null);

        externalEditor.Verify(service =>
            service.ExecuteAsync(
                It.Is<OpenExternalEditorRequest>(request =>
                    request.MediaPath == "test.wav" &&
                    request.Editor == ExternalMediaEditor.Clipchamp),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [TestMethod]
    public async Task OpenAudioFolderCommand_ShouldOpenAudioFolder()
    {
        var openAudioFolder = new Mock<IOpenAudioFolderUseCase>();
        openAudioFolder
            .Setup(service => service.ExecuteAsync(It.IsAny<OpenAudioFolderRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(UseCaseResponse<OpenAudioFolderResponse>.Success(new OpenAudioFolderResponse()));
        AudioEditPageViewModel viewModel = CreateViewModel(openAudioFolderAction: openAudioFolder.Object);

        await viewModel.OpenAudioFolderCommand.ExecuteAsync(null);

        openAudioFolder.Verify(
            service => service.ExecuteAsync(It.IsAny<OpenAudioFolderRequest>(), It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [TestMethod]
    public void Dispose_ShouldReleaseOwnedWorkingCopy()
    {
        var scratchArtifactStore = new Mock<IScratchArtifactStore>();
        AudioEditPageViewModel viewModel = CreateViewModel(scratchArtifactStore: scratchArtifactStore.Object);
        viewModel.Load(new AudioFile("scratch\\working.wav"));

        viewModel.Dispose();

        scratchArtifactStore.Verify(
            store => store.DeleteArtifact("scratch\\working.wav"),
            Times.Once);
    }

    [TestMethod]
    [DataRow(".wav")]
    [DataRow(".MP3")]
    public void Load_AfterPreviousEditorDisposed_ShouldRecreateWorkingCopy(string extension)
    {
        var existingFiles = new HashSet<string> { "scratch\\working" + extension, "recordings\\source" + extension };
        var files = new Mock<IFileSystem>();
        files.Setup(service => service.FileExists(It.IsAny<string>()))
            .Returns<string>(existingFiles.Contains);
        var scratchArtifactStore = new Mock<IScratchArtifactStore>();
        scratchArtifactStore.Setup(store => store.DeleteArtifact(It.IsAny<string>()))
            .Callback<string>(path => existingFiles.Remove(path));
        scratchArtifactStore.Setup(store => store.CreateLeasedArtifactPath(It.IsAny<string>(), extension))
            .Returns("scratch\\restored" + extension);
        var navigationFile = new AudioFile("scratch\\working" + extension, "recordings\\source" + extension);
        var previous = CreateViewModel(scratchArtifactStore: scratchArtifactStore.Object, fileSystem: files.Object);
        previous.Load(navigationFile);
        files.Verify(service => service.CopyFile(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>()), Times.Never);
        previous.Dispose();

        var reopened = CreateViewModel(scratchArtifactStore: scratchArtifactStore.Object, fileSystem: files.Object);
        reopened.Load(navigationFile);

        reopened.AudioPath.Should().Be("scratch\\restored" + extension);
        reopened.DetailsSourcePath.Should().Be("recordings\\source" + extension);
        navigationFile.FilePath.Should().Be("scratch\\restored" + extension);
        files.Verify(service => service.CopyFile("recordings\\source" + extension, "scratch\\restored" + extension, true), Times.Once);
        reopened.Dispose();
        scratchArtifactStore.Verify(store => store.DeleteArtifact("scratch\\working" + extension), Times.Once);
        scratchArtifactStore.Verify(store => store.DeleteArtifact("scratch\\restored" + extension), Times.Once);
        scratchArtifactStore.Verify(store => store.DeleteArtifact("recordings\\source" + extension), Times.Never);
    }

    [TestMethod]
    public void Load_WhenRestoringWorkingCopyFails_ShouldReleaseIncompleteCopy()
    {
        var files = new Mock<IFileSystem>();
        files.Setup(service => service.FileExists("recordings\\source.wav")).Returns(true);
        files.Setup(service => service.CopyFile("recordings\\source.wav", "scratch\\restored.wav", true))
            .Throws(new IOException("Copy failed."));
        var scratchArtifactStore = new Mock<IScratchArtifactStore>();
        scratchArtifactStore.Setup(store => store.CreateLeasedArtifactPath(It.IsAny<string>(), ".wav"))
            .Returns("scratch\\restored.wav");
        var navigationFile = new AudioFile("scratch\\working.wav", "recordings\\source.wav");
        using var viewModel = CreateViewModel(scratchArtifactStore: scratchArtifactStore.Object, fileSystem: files.Object);

        Action load = () => viewModel.Load(navigationFile);

        load.Should().Throw<IOException>().WithMessage("Copy failed.");
        navigationFile.FilePath.Should().Be("scratch\\working.wav");
        scratchArtifactStore.Verify(store => store.DeleteArtifact("scratch\\restored.wav"), Times.Once);
    }

    [TestMethod]
    public async Task Save_BlocksDuplicateCommandsAndCanCancelWithoutClosingTheDocument()
    {
        var completion = new TaskCompletionSource<UseCaseResponse<SaveAudioFileResponse>>();
        var save = new Mock<ISaveAudioFileUseCase>();
        var errors = new Mock<IOutputFailureNotifier>();
        CancellationToken token = default;
        save.Setup(x => x.ExecuteAsync(It.IsAny<SaveAudioFileRequest>(), It.IsAny<CancellationToken>()))
            .Callback<SaveAudioFileRequest, CancellationToken>((_, cancellation) => token = cancellation)
            .Returns(completion.Task);
        using var editor = CreateViewModel(save: save.Object, outputFailures: errors.Object);
        editor.Load(new AudioFile("working.mp3", "original.mp3"));
        editor.ReportMediaOpened(TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(3));

        Task pending = editor.SaveCommand.ExecuteAsync(null);
        editor.IsSaving.Should().BeTrue();
        editor.SaveCommand.CanExecute(null).Should().BeFalse();
        await editor.SaveCommand.ExecuteAsync(null);
        save.Verify(x => x.ExecuteAsync(It.Is<SaveAudioFileRequest>(r =>
            r.AudioFilePath == "working.mp3" && r.SourcePath == "original.mp3" && r.Progress != null),
            It.IsAny<CancellationToken>()), Times.Once);
        editor.CancelSaveCommand.CanExecute(null).Should().BeTrue();
        editor.CancelSaveCommand.Execute(null);
        token.IsCancellationRequested.Should().BeTrue();
        editor.CancelSaveCommand.CanExecute(null).Should().BeFalse();
        completion.SetResult(UseCaseResponse<SaveAudioFileResponse>.Cancelled());
        await pending;

        editor.SaveCommand.CanExecute(null).Should().BeTrue();
        editor.IsSaving.Should().BeFalse();
        editor.AudioPath.Should().Be("working.mp3");
        editor.Waveform.State.Position.Should().Be(TimeSpan.FromSeconds(3));
        errors.VerifyNoOtherCalls();
    }

    [TestMethod]
    public async Task Save_FailureReportsOnceAndRetryKeepsTheOriginalDocument()
    {
        var save = new Mock<ISaveAudioFileUseCase>();
        var errors = new Mock<IOutputFailureNotifier>();
        save.SetupSequence(x => x.ExecuteAsync(It.IsAny<SaveAudioFileRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(UseCaseResponse<SaveAudioFileResponse>.Failure())
            .ReturnsAsync(UseCaseResponse<SaveAudioFileResponse>.Success(new()));
        using var editor = CreateViewModel(save: save.Object, outputFailures: errors.Object);
        editor.Load(new AudioFile("working.wav", "original.wav"));
        editor.ReportMediaOpened(TimeSpan.FromSeconds(5));
        await editor.SaveCommand.ExecuteAsync(null);
        editor.CanSave.Should().BeTrue();
        await editor.SaveCommand.ExecuteAsync(null);
        errors.Verify(x => x.Notify(OutputOperation.Save), Times.Once);
        editor.SaveProgress.Should().Be(100);
        editor.AudioPath.Should().Be("working.wav");
        editor.DetailsSourcePath.Should().Be("original.wav");
        editor.IsMediaReady.Should().BeTrue();
    }

    [TestMethod]
    public async Task Dispose_DelaysScratchCleanupUntilExportStops()
    {
        var completion = new TaskCompletionSource<UseCaseResponse<SaveAudioFileResponse>>();
        var save = new Mock<ISaveAudioFileUseCase>();
        var store = new Mock<IScratchArtifactStore>();
        save.Setup(x => x.ExecuteAsync(It.IsAny<SaveAudioFileRequest>(), It.IsAny<CancellationToken>()))
            .Returns(completion.Task);
        var editor = CreateViewModel(save: save.Object, scratchArtifactStore: store.Object);
        editor.Load(new AudioFile("working.wav", "original.wav"));
        editor.ReportMediaOpened(TimeSpan.FromSeconds(2));
        Task pending = editor.SaveCommand.ExecuteAsync(null);
        editor.Dispose();
        store.Verify(x => x.DeleteArtifact(It.IsAny<string>()), Times.Never);
        completion.SetResult(UseCaseResponse<SaveAudioFileResponse>.Cancelled());
        await pending;
        store.Verify(x => x.DeleteArtifact("working.wav"), Times.Once);
    }

    private static AudioEditPageViewModel CreateViewModel(
        IOpenExternalEditorUseCase? openExternalEditorAction = null,
        IOpenAudioFolderUseCase? openAudioFolderAction = null,
        IScratchArtifactStore? scratchArtifactStore = null,
        IFileSystem? fileSystem = null,
        AudioWaveformSessionViewModel? waveform = null,
        ISaveAudioFileUseCase? save = null,
        IOutputFailureNotifier? outputFailures = null)
    {
        return new AudioEditPageViewModel(
            save ?? Mock.Of<ISaveAudioFileUseCase>(),
            Mock.Of<ICopyAudioFileUseCase>(),
            openExternalEditorAction ?? Mock.Of<IOpenExternalEditorUseCase>(),
            openAudioFolderAction ?? Mock.Of<IOpenAudioFolderUseCase>(),
            waveform ?? new AudioWaveformSessionViewModel(Mock.Of<IAudioWaveformSource>(), Mock.Of<ITaskEnvironment>()),
            scratchArtifactStore: scratchArtifactStore,
            fileSystem: fileSystem,
            outputFailures: outputFailures);
    }
}
