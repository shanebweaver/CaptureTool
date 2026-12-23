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
    [DataRow(true)]
    [DataRow(false)]
    public async Task Mp3_TrimEndsAtLastDecodedSampleRegardlessOfLoadOrder(bool waveformFirst)
    {
        var completion = new TaskCompletionSource<AudioWaveformEnvelope>();
        var source = new Mock<IAudioWaveformSource>();
        source.Setup(value => value.PrepareAsync("sample.MP3", It.IsAny<CancellationToken>())).Returns(completion.Task);
        var tasks = new Mock<ITaskEnvironment>();
        tasks.Setup(value => value.TryExecute(It.IsAny<Action>())).Callback<Action>(action => action()).Returns(true);
        using var viewModel = CreateViewModel(waveform: new(source.Object, tasks.Object));
        viewModel.Load(new AudioFile("sample.MP3"));
        var mediaEnd = TimeSpan.FromMilliseconds(10031);
        var decodedEnd = TimeSpan.FromMilliseconds(10019);
        var position = TimeSpan.FromSeconds(4);
        if (!waveformFirst)
        {
            viewModel.ReportMediaOpened(mediaEnd, position, isPlaying: true);
            viewModel.AudioDuration.Should().Be(mediaEnd);
        }

        completion.SetResult(new(decodedEnd, [new(TimeSpan.Zero, decodedEnd, .5)]));
        await viewModel.WaveformPreparation;
        if (waveformFirst)
        {
            viewModel.CanTrim.Should().BeFalse();
            viewModel.ReportMediaOpened(mediaEnd, position, isPlaying: true);
        }

        viewModel.Waveform.State.Position.Should().Be(position);
        viewModel.Waveform.State.IsPlaying.Should().BeTrue();
        viewModel.Waveform.State.Duration.Should().Be(decodedEnd);
        viewModel.AudioDuration.Should().Be(decodedEnd);
        viewModel.UpdateTrimStart(mediaEnd);
        viewModel.TrimStart.Should().Be(decodedEnd - TimeSpan.FromMilliseconds(10));
        viewModel.TrimEnd.Should().Be(decodedEnd);
    }

    [TestMethod]
    [DataRow(10019, false)]
    [DataRow(10019, true)]
    [DataRow(5, false)]
    [DataRow(5, true)]
    public async Task LateMp3DurationKeepsTailOrRequiresExplicitReset(int decodedMs, bool reopening)
    {
        var pending = new TaskCompletionSource<AudioWaveformEnvelope>();
        var source = new Mock<IAudioWaveformSource>();
        source.Setup(s => s.PrepareAsync("tail.mp3", It.IsAny<CancellationToken>())).Returns(pending.Task);
        var tasks = new Mock<ITaskEnvironment>();
        tasks.Setup(t => t.TryExecute(It.IsAny<Action>())).Callback<Action>(a => a()).Returns(true);
        var copy = new Mock<ICopyAudioFileUseCase>();
        var save = new Mock<ISaveAudioFileUseCase>();
        using var editor = CreateViewModel(waveform: new(source.Object, tasks.Object), copy: copy.Object, save: save.Object);
        editor.Load(new AudioFile("tail.mp3"));
        editor.ReportMediaOpened(TimeSpan.FromMilliseconds(10031));
        editor.UpdateTrimStart(editor.AudioDuration);
        if (reopening) editor.ReloadMedia();
        var end = TimeSpan.FromMilliseconds(decodedMs);
        pending.SetResult(new(end, [new(TimeSpan.Zero, end, .5)]));
        await editor.WaveformPreparation;
        if (reopening) editor.ReportMediaOpened(TimeSpan.FromMilliseconds(10031));
        editor.HasUnsavedChanges.Should().BeTrue();
        if (decodedMs < 10)
        {
            editor.IsInTrimMode.Should().BeTrue();
            editor.ToggleTrimModeCommand.Execute(null);
            editor.IsInTrimMode.Should().BeFalse();
            editor.ToggleTrimModeCommand.CanExecute(null).Should().BeTrue();
            editor.ToggleTrimModeCommand.Execute(null);
            editor.IsInTrimMode.Should().BeTrue();
            editor.CanTrim.Should().BeFalse();
            editor.CopyCommand.CanExecute(null).Should().BeFalse();
            editor.SaveCommand.CanExecute(null).Should().BeFalse();
            editor.ResetTrimCommand.CanExecute(null).Should().BeTrue();
            editor.ResetTrimCommand.Execute(null);
            editor.CanSave.Should().BeTrue();
            return;
        }
        var expected = new AudioTrimRange(end - TimeSpan.FromMilliseconds(10), end);
        editor.Trim.Should().Be(expected);
        await editor.CopyCommand.ExecuteAsync(null);
        await editor.SaveAsync();
        copy.Verify(c => c.ExecuteAsync(It.Is<CopyAudioFileRequest>(r => r.Trim == expected), It.IsAny<CancellationToken>()), Times.Once);
        save.Verify(c => c.ExecuteAsync(It.Is<SaveAudioFileRequest>(r => r.Trim == expected), It.IsAny<CancellationToken>()), Times.Once);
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
    public async Task LoadAsync_AfterPreviousEditorDisposed_ShouldRecreateWorkingCopy(string extension)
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
        await previous.LoadAsync(navigationFile, CancellationToken.None);
        files.Verify(service => service.CopyFileAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        previous.Dispose();

        var reopened = CreateViewModel(scratchArtifactStore: scratchArtifactStore.Object, fileSystem: files.Object);
        await reopened.LoadAsync(navigationFile, CancellationToken.None);

        reopened.AudioPath.Should().Be("scratch\\restored" + extension);
        reopened.DetailsSourcePath.Should().Be("recordings\\source" + extension);
        navigationFile.FilePath.Should().Be("scratch\\restored" + extension);
        files.Verify(service => service.CopyFileAsync("recordings\\source" + extension, "scratch\\restored" + extension, It.IsAny<CancellationToken>()), Times.Once);
        reopened.Dispose();
        scratchArtifactStore.Verify(store => store.DeleteArtifact("scratch\\working" + extension), Times.Once);
        scratchArtifactStore.Verify(store => store.DeleteArtifact("scratch\\restored" + extension), Times.Once);
        scratchArtifactStore.Verify(store => store.DeleteArtifact("recordings\\source" + extension), Times.Never);
    }

    [TestMethod]
    public async Task LoadAsync_WhenRestoringWorkingCopyFails_ShouldReleaseIncompleteCopy()
    {
        var files = new Mock<IFileSystem>();
        files.Setup(service => service.FileExists("recordings\\source.wav")).Returns(true);
        files.Setup(service => service.CopyFileAsync("recordings\\source.wav", "scratch\\restored.wav", It.IsAny<CancellationToken>()))
            .Throws(new IOException("Copy failed."));
        var scratchArtifactStore = new Mock<IScratchArtifactStore>();
        scratchArtifactStore.Setup(store => store.CreateLeasedArtifactPath(It.IsAny<string>(), ".wav"))
            .Returns("scratch\\restored.wav");
        var navigationFile = new AudioFile("scratch\\working.wav", "recordings\\source.wav");
        using var viewModel = CreateViewModel(scratchArtifactStore: scratchArtifactStore.Object, fileSystem: files.Object);

        Func<Task> load = () => viewModel.LoadAsync(navigationFile, CancellationToken.None);

        await load.Should().ThrowAsync<IOException>().WithMessage("Copy failed.");
        navigationFile.FilePath.Should().Be("scratch\\working.wav");
        scratchArtifactStore.Verify(store => store.DeleteArtifact("scratch\\restored.wav"), Times.Once);
    }

    [TestMethod]
    public async Task LoadAsync_NavigatingAwayDuringRestore_ReleasesLateCopyWithoutChangingHistory()
    {
        using var cancellation = new CancellationTokenSource();
        var copied = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var files = new Mock<IFileSystem>();
        files.Setup(service => service.FileExists("recording.wav")).Returns(true);
        files.Setup(service => service.CopyFileAsync("recording.wav", "new.wav", cancellation.Token))
            .Returns(copied.Task);
        var scratch = new Mock<IScratchArtifactStore>();
        scratch.Setup(store => store.CreateLeasedArtifactPath(It.IsAny<string>(), ".wav")).Returns("new.wav");
        var entry = new AudioFile("missing.wav", "recording.wav");
        using var editor = CreateViewModel(scratchArtifactStore: scratch.Object, fileSystem: files.Object);

        Task loading = editor.LoadAsync(entry, cancellation.Token);
        loading.IsCompleted.Should().BeFalse();
        cancellation.Cancel();
        copied.SetResult();

        await Assert.ThrowsAsync<OperationCanceledException>(() => loading);
        entry.FilePath.Should().Be("missing.wav");
        scratch.Verify(store => store.DeleteArtifact("new.wav"), Times.Once);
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

    [TestMethod]
    public void Trim_ConstrainsBothHandlesAndWaveformNavigationUntilReset()
    {
        using var editor = CreateViewModel();
        editor.Load(new AudioFile("working.wav"));
        editor.ToggleTrimModeCommand.CanExecute(null).Should().BeFalse();
        editor.ReportMediaOpened(TimeSpan.FromSeconds(10));
        editor.ToggleTrimModeCommand.Execute(null);
        editor.HasUnsavedChanges.Should().BeFalse();
        editor.UpdateTrimEnd(TimeSpan.FromSeconds(7));
        editor.UpdateTrimStart(TimeSpan.FromSeconds(8));
        editor.TrimStart.Should().Be(TimeSpan.FromMilliseconds(6990));
        editor.UpdateTrimStart(TimeSpan.FromSeconds(2));
        editor.UpdateTrimEnd(TimeSpan.Zero);
        editor.TrimEnd.Should().Be(TimeSpan.FromMilliseconds(2010));
        editor.UpdateTrimEnd(TimeSpan.FromSeconds(7));
        editor.ToggleTrimModeCommand.Execute(null);
        editor.IsInTrimMode.Should().BeFalse();
        editor.HasUnsavedChanges.Should().BeTrue();
        editor.ReloadMedia();
        editor.ReportMediaOpened(TimeSpan.FromSeconds(10));

        var interaction = new AudioWaveformInteraction(editor.Waveform.State);
        interaction.DisplayPosition.Should().Be(TimeSpan.FromSeconds(2));
        (interaction.Navigate(AudioWaveformNavigationKey.End)?.Position).Should().Be(TimeSpan.FromSeconds(7));
        interaction.BeginDrag(TimeSpan.Zero);
        interaction.DisplayPosition.Should().Be(TimeSpan.FromSeconds(2));
        interaction.MoveDrag(TimeSpan.FromSeconds(10));
        (interaction.CommitDrag()?.Position).Should().Be(TimeSpan.FromSeconds(7));

        editor.ResetTrimCommand.Execute(null);
        editor.Trim.Should().BeNull();
        editor.Waveform.State.Trim.Should().BeNull();
        editor.HasUnsavedChanges.Should().BeFalse();
        editor.TrimEnd.Should().Be(TimeSpan.FromSeconds(10));
    }

    [TestMethod]
    [DataRow(9010, 9000)]
    [DataRow(9005, 0)]
    [DataRow(9000, 0)]
    [DataRow(5, 0)]
    [DataRow(0, 0)]
    public void Reload_ShorterMediaRetainsOnlyAValidSelection(int durationMs, int expectedStartMs)
    {
        using var editor = CreateViewModel();
        editor.Load(new AudioFile("working.wav"));
        editor.ReportMediaOpened(TimeSpan.FromSeconds(10));
        editor.ToggleTrimModeCommand.Execute(null);
        editor.UpdateTrimStart(TimeSpan.FromSeconds(9));
        editor.ReloadMedia();
        var duration = TimeSpan.FromMilliseconds(durationMs);
        editor.ReportMediaOpened(duration);

        editor.TrimStart.Should().Be(TimeSpan.FromMilliseconds(expectedStartMs));
        editor.TrimEnd.Should().Be(duration);
        editor.Waveform.State.Trim.Should().Be(editor.Trim);
        editor.HasUnsavedChanges.Should().Be(expectedStartMs != 0);
        editor.IsInTrimMode.Should().Be(durationMs > 10);
        editor.UpdateTrimEnd(TimeSpan.Zero);
        editor.TrimEnd.Should().Be(TimeSpan.FromMilliseconds(Math.Min(durationMs, expectedStartMs + 10)));
    }

    [TestMethod]
    public async Task Trim_CopyAndSaveUseTheSelectionAndOnlySuccessfulSaveChangesTheSavedRange()
    {
        var copy = new Mock<ICopyAudioFileUseCase>();
        var save = new Mock<ISaveAudioFileUseCase>();
        var trim = new AudioTrimRange(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(7));
        copy.Setup(x => x.ExecuteAsync(It.Is<CopyAudioFileRequest>(r => r.Trim == trim && r.AudioPath == "working.mp3"),
            It.IsAny<CancellationToken>())).ReturnsAsync(UseCaseResponse<CopyAudioFileResponse>.Success(new()));
        save.SetupSequence(x => x.ExecuteAsync(It.Is<SaveAudioFileRequest>(r => r.Trim == trim),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(UseCaseResponse<SaveAudioFileResponse>.Cancelled())
            .ReturnsAsync(UseCaseResponse<SaveAudioFileResponse>.Failure())
            .ReturnsAsync(UseCaseResponse<SaveAudioFileResponse>.Success(new()));
        using var editor = CreateViewModel(save: save.Object, copy: copy.Object);
        editor.Load(new AudioFile("working.mp3"));
        editor.ReportMediaOpened(TimeSpan.FromSeconds(10));
        editor.UpdateTrimStart(trim.Start);
        editor.UpdateTrimEnd(trim.End);
        await editor.CopyCommand.ExecuteAsync(null);
        copy.VerifyAll();
        editor.HasUnsavedChanges.Should().BeTrue();
        (await editor.SaveAsync()).Should().BeFalse();
        editor.HasUnsavedChanges.Should().BeTrue();
        (await editor.SaveAsync()).Should().BeFalse();
        editor.HasUnsavedChanges.Should().BeTrue();
        (await editor.SaveAsync()).Should().BeTrue();
        editor.HasUnsavedChanges.Should().BeFalse();
        editor.ResetTrimCommand.Execute(null);
        editor.HasUnsavedChanges.Should().BeTrue();
        editor.UpdateTrimStart(trim.Start);
        editor.UpdateTrimEnd(trim.End);
        editor.HasUnsavedChanges.Should().BeFalse();
    }

    private static AudioEditPageViewModel CreateViewModel(
        IOpenExternalEditorUseCase? openExternalEditorAction = null,
        IOpenAudioFolderUseCase? openAudioFolderAction = null,
        IScratchArtifactStore? scratchArtifactStore = null,
        IFileSystem? fileSystem = null,
        AudioWaveformSessionViewModel? waveform = null,
        ISaveAudioFileUseCase? save = null,
        ICopyAudioFileUseCase? copy = null,
        IOutputFailureNotifier? outputFailures = null)
    {
        return new AudioEditPageViewModel(
            save ?? Mock.Of<ISaveAudioFileUseCase>(),
            copy ?? Mock.Of<ICopyAudioFileUseCase>(),
            openExternalEditorAction ?? Mock.Of<IOpenExternalEditorUseCase>(),
            openAudioFolderAction ?? Mock.Of<IOpenAudioFolderUseCase>(),
            waveform ?? new AudioWaveformSessionViewModel(Mock.Of<IAudioWaveformSource>(), Mock.Of<ITaskEnvironment>()),
            scratchArtifactStore: scratchArtifactStore,
            fileSystem: fileSystem,
            outputFailures: outputFailures);
    }
}
