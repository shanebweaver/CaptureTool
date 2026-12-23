using CaptureTool.Application.Abstractions.Edit.External;
using CaptureTool.Application.Abstractions.Edit.Video.CopyVideoFile;
using CaptureTool.Application.Abstractions.Edit.Video.ExportVideoAudio;
using CaptureTool.Application.Abstractions.Edit.Video.SaveVideoFile;
using CaptureTool.Application.Abstractions.Edit.Video.SaveVideoFrame;
using CaptureTool.Application.Abstractions.Logging;
using CaptureTool.Application.Abstractions.Media;
using CaptureTool.Application.Abstractions.Settings.OpenVideosFolder;
using CaptureTool.Application.Abstractions.Storage;
using CaptureTool.Application.Abstractions.UseCases;
using CaptureTool.Domain.FileSystem;
using CaptureTool.Presentation.Features.VideoEdit;
using CaptureTool.Presentation.Notifications;
using FluentAssertions;
using Moq;

namespace CaptureTool.Presentation.Tests.Features;

[TestClass]
public class VideoEditPageViewModelTrimTests
{
    [TestMethod]
    public void MovingHandlesPastEachOtherKeepsANonemptyTrim()
    {
        using var editor = CreateViewModel();
        editor.SetVideoDuration(TimeSpan.FromSeconds(10));
        editor.UpdateTrimStart(3);
        editor.UpdateTrimEnd(1);
        editor.TrimEndSeconds.Should().BeApproximately(3.01, .000001);
        editor.UpdateTrimEnd(5);
        editor.UpdateTrimStart(8);
        editor.TrimStartSeconds.Should().BeApproximately(4.99, .000001);
        editor.SetVideoDuration(TimeSpan.FromMilliseconds(5));
        editor.UpdateTrimEnd(0);
        editor.TrimEndSeconds.Should().Be(.005);
    }

    [TestMethod]
    public void UpdateTrimEnd_ShouldMovePlayhead_WhenRangeShrinksBeforePlayhead()
    {
        var viewModel = CreateViewModel();
        viewModel.SetVideoDuration(TimeSpan.FromSeconds(10));
        viewModel.UpdatePlayhead(8);

        viewModel.UpdateTrimEnd(5);

        Assert.AreEqual(5, viewModel.PlayheadSeconds);
    }

    [TestMethod]
    public void UpdateTrimStart_ShouldMovePlayhead_WhenRangeShrinksAfterPlayhead()
    {
        var viewModel = CreateViewModel();
        viewModel.SetVideoDuration(TimeSpan.FromSeconds(10));
        viewModel.UpdatePlayhead(1);

        viewModel.UpdateTrimStart(3);

        Assert.AreEqual(3, viewModel.PlayheadSeconds);
    }

    [TestMethod]
    public void UpdatePlayhead_ShouldClampToTrimRange()
    {
        var viewModel = CreateViewModel();
        viewModel.SetVideoDuration(TimeSpan.FromSeconds(10));
        viewModel.UpdateTrimStart(2);
        viewModel.UpdateTrimEnd(7);

        viewModel.UpdatePlayhead(0);
        Assert.AreEqual(2, viewModel.PlayheadSeconds);

        viewModel.UpdatePlayhead(9);
        Assert.AreEqual(7, viewModel.PlayheadSeconds);
    }

    [TestMethod]
    public void ToggleTrimModeCommand_ShouldToggleTrimMode()
    {
        var viewModel = CreateViewModel();

        viewModel.ToggleTrimModeCommand.Execute(null);

        Assert.IsTrue(viewModel.IsInTrimMode);
    }

    [TestMethod]
    public async Task SaveCommand_ShouldIncludeTrimRange_WhenVideoIsTrimmed()
    {
        var trimmer = new Mock<IVideoFileTrimmer>();
        var viewModel = CreateViewModel(saveAction: CreateSaveUseCase(trimmer));
        viewModel.Load(new VideoFile("test.mp4"));
        viewModel.SetVideoDuration(TimeSpan.FromSeconds(10));
        viewModel.UpdateTrimStart(2);
        viewModel.UpdateTrimEnd(7);

        await viewModel.SaveCommand.ExecuteAsync(null);

        trimmer.Verify(
            service => service.TrimAsync(
                "test.mp4",
                It.IsAny<string>(),
                TimeSpan.FromSeconds(2),
                TimeSpan.FromSeconds(7),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task CopyCommand_KeepsWorkingFileUntilPublicationFinishes(bool trimmed)
    {
        var pending = new TaskCompletionSource<UseCaseResponse<CopyVideoFileResponse>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var copy = new Mock<ICopyVideoFileUseCase>();
        copy.Setup(c => c.ExecuteAsync(It.IsAny<CopyVideoFileRequest>(), It.IsAny<CancellationToken>())).Returns(pending.Task);
        var scratch = new Mock<IScratchArtifactStore>();
        var editor = CreateViewModel(copyAction: copy.Object, scratch: scratch.Object);
        editor.Load(new VideoFile("working.mp4"));
        editor.SetVideoDuration(TimeSpan.FromSeconds(10));
        if (trimmed) editor.UpdateTrimStart(2);

        var publishing = editor.CopyCommand.ExecuteAsync(null);
        editor.Dispose();
        scratch.Verify(s => s.DeleteArtifact("working.mp4"), Times.Never);

        pending.SetResult(UseCaseResponse<CopyVideoFileResponse>.Success(new()));
        await publishing;
        scratch.Verify(s => s.DeleteArtifact("working.mp4"), Times.Once);
    }

    [TestMethod]
    public async Task CopyCommand_ShouldIncludeTrimRange_WhenVideoIsTrimmed()
    {
        var trimmer = new Mock<IVideoFileTrimmer>();
        var viewModel = CreateViewModel(copyAction: CreateCopyUseCase(trimmer));
        viewModel.Load(new VideoFile("test.mp4"));
        viewModel.SetVideoDuration(TimeSpan.FromSeconds(10));
        viewModel.UpdateTrimStart(1);
        viewModel.UpdateTrimEnd(6);

        await viewModel.CopyCommand.ExecuteAsync(null);

        trimmer.Verify(
            service => service.TrimAsync(
                "test.mp4",
                It.IsAny<string>(),
                TimeSpan.FromSeconds(1),
                TimeSpan.FromSeconds(6),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [TestMethod]
    public async Task SaveCommand_ShouldNotIncludeTrimRange_WhenTrimRestoredToFullDuration()
    {
        var sourcePath = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid()}.mp4");
        var destinationPath = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid()}.mp4");
        await File.WriteAllTextAsync(sourcePath, "video", TestContext.CancellationToken);

        var trimmer = new Mock<IVideoFileTrimmer>();
        var viewModel = CreateViewModel(saveAction: CreateSaveUseCase(trimmer, destinationPath));
        viewModel.Load(new VideoFile(sourcePath));
        viewModel.SetVideoDuration(TimeSpan.FromSeconds(10));
        viewModel.UpdateTrimStart(2);
        viewModel.UpdateTrimEnd(7);
        viewModel.UpdateTrimStart(0);
        viewModel.UpdateTrimEnd(10);

        await viewModel.SaveCommand.ExecuteAsync(null);

        trimmer.Verify(
            service => service.TrimAsync(
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<TimeSpan>(),
                It.IsAny<TimeSpan>(),
                It.IsAny<CancellationToken>()),
            Times.Never);

        File.Delete(sourcePath);
        File.Delete(destinationPath);
    }

    [TestMethod]
    public async Task EditInClipchampCommand_ShouldOpenCurrentVideoInClipchamp()
    {
        var externalEditor = new Mock<IOpenExternalEditorUseCase>();
        var viewModel = CreateViewModel(openExternalEditorAction: externalEditor.Object);
        viewModel.Load(new VideoFile("test.mp4"));

        await viewModel.EditInClipchampCommand.ExecuteAsync(null);

        externalEditor.Verify(service =>
            service.ExecuteAsync(
                It.Is<OpenExternalEditorRequest>(request =>
                    request.MediaPath == "test.mp4" &&
                    request.Editor == ExternalMediaEditor.Clipchamp),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [TestMethod]
    public async Task OpenVideosFolderCommand_ShouldOpenVideosFolder()
    {
        var openVideosFolder = new Mock<IOpenVideosFolderUseCase>();
        openVideosFolder
            .Setup(service => service.ExecuteAsync(It.IsAny<OpenVideosFolderRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(UseCaseResponse<OpenVideosFolderResponse>.Success(new OpenVideosFolderResponse()));
        var viewModel = CreateViewModel(openVideosFolderAction: openVideosFolder.Object);

        await viewModel.OpenVideosFolderCommand.ExecuteAsync(null);

        openVideosFolder.Verify(
            service => service.ExecuteAsync(It.IsAny<OpenVideosFolderRequest>(), It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [TestMethod]
    public void EditRevisionChangesForNewCutsEvenWhenAlreadyDirtyButIgnoresPlayback()
    {
        using var editor = CreateViewModel();
        editor.Load(new VideoFile("working.mp4"));
        editor.SetVideoDuration(TimeSpan.FromSeconds(10));
        editor.UpdateTrimStart(1);
        int revision = editor.EditRevision;
        editor.UpdatePlayhead(4);
        editor.UpdateTrimStart(1);
        editor.EditRevision.Should().Be(revision);
        editor.UpdateTrimEnd(7);
        editor.EditRevision.Should().BeGreaterThan(revision);
    }

    [TestMethod]
    public void UpdateTrimRange_ShouldMarkSessionDirty()
    {
        var viewModel = CreateViewModel();
        viewModel.Load(new VideoFile("test.mp4"));
        viewModel.SetVideoDuration(TimeSpan.FromSeconds(10));

        viewModel.UpdateTrimStart(2);

        Assert.IsTrue(viewModel.HasUnsavedChanges);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void ReloadMedia_PreservesPlayheadAndEditState(bool trimmed)
    {
        var viewModel = CreateViewModel();
        viewModel.Load(new VideoFile("test.mp4"));
        viewModel.SetVideoDuration(TimeSpan.FromSeconds(10));
        viewModel.ReportMediaOpened();
        if (trimmed)
        {
            viewModel.UpdateTrimStart(2);
            viewModel.UpdateTrimEnd(8);
        }
        viewModel.UpdatePlayhead(5);

        viewModel.ReloadMedia();
        Assert.IsTrue(viewModel.IsMediaLoading);
        viewModel.ReportMediaOpened();

        Assert.AreEqual(5, viewModel.PlayheadSeconds);
        Assert.AreEqual(trimmed ? 2 : 0, viewModel.TrimStartSeconds);
        Assert.AreEqual(trimmed ? 8 : 10, viewModel.TrimEndSeconds);
        Assert.AreEqual(trimmed, viewModel.HasUnsavedChanges);
    }

    [TestMethod]
    public void SetVideoDuration_AfterLoad_ShouldKeepFullRangeSessionClean()
    {
        var viewModel = CreateViewModel();
        viewModel.Load(new VideoFile("test.mp4"));

        viewModel.SetVideoDuration(TimeSpan.FromSeconds(10));

        Assert.IsFalse(viewModel.HasUnsavedChanges);
    }

    [TestMethod]
    public async Task SaveTrimmedRange_ThenRestoreFullRange_ShouldMarkSessionDirty()
    {
        var viewModel = CreateViewModel();
        viewModel.Load(new VideoFile("test.mp4"));
        viewModel.SetVideoDuration(TimeSpan.FromSeconds(10));
        viewModel.UpdateTrimStart(2);
        viewModel.UpdateTrimEnd(8);

        Assert.IsTrue(await viewModel.SaveAsync(TestContext.CancellationToken));
        Assert.IsFalse(viewModel.HasUnsavedChanges);

        viewModel.UpdateTrimStart(0);
        viewModel.UpdateTrimEnd(10);

        Assert.IsTrue(viewModel.HasUnsavedChanges);
    }

    [TestMethod]
    public async Task SaveTrimmedRange_ThenReturnToSavedRange_ShouldClearDirtyState()
    {
        var viewModel = CreateViewModel();
        viewModel.Load(new VideoFile("test.mp4"));
        viewModel.SetVideoDuration(TimeSpan.FromSeconds(10));
        viewModel.UpdateTrimStart(2);
        viewModel.UpdateTrimEnd(8);
        Assert.IsTrue(await viewModel.SaveAsync(TestContext.CancellationToken));

        viewModel.UpdateTrimStart(3);
        viewModel.UpdateTrimEnd(7);
        Assert.IsTrue(viewModel.HasUnsavedChanges);

        viewModel.UpdateTrimStart(2);
        viewModel.UpdateTrimEnd(8);

        Assert.IsFalse(viewModel.HasUnsavedChanges);
    }

    [TestMethod]
    public async Task SavedTrimRange_WithinComparisonTolerance_ShouldRemainClean()
    {
        var viewModel = CreateViewModel();
        viewModel.Load(new VideoFile("test.mp4"));
        viewModel.SetVideoDuration(TimeSpan.FromSeconds(10));
        viewModel.UpdateTrimStart(2);
        viewModel.UpdateTrimEnd(8);
        Assert.IsTrue(await viewModel.SaveAsync(TestContext.CancellationToken));

        viewModel.UpdateTrimStart(2.005);
        viewModel.UpdateTrimEnd(8.005);

        Assert.IsFalse(viewModel.HasUnsavedChanges);
    }

    [TestMethod]
    public async Task SaveCompletingAfterAnotherEditKeepsTheSubmittedSnapshot()
    {
        var pending = new TaskCompletionSource<UseCaseResponse<SaveVideoFileResponse>>();
        var save = new Mock<ISaveVideoFileUseCase>();
        save.Setup(s => s.ExecuteAsync(It.Is<SaveVideoFileRequest>(r =>
                r.TrimStart == TimeSpan.FromSeconds(3) && r.TrimEnd == TimeSpan.FromSeconds(8)),
                It.IsAny<CancellationToken>())).Returns(pending.Task);
        using var editor = CreateViewModel(save.Object);
        editor.Load(new VideoFile("video.mp4"));
        editor.SetVideoDuration(TimeSpan.FromSeconds(10));
        editor.UpdateTrimStart(3);
        editor.UpdateTrimEnd(8);
        var saving = editor.SaveAsync(TestContext.CancellationToken);
        editor.UpdateTrimEnd(6);
        pending.SetResult(UseCaseResponse<SaveVideoFileResponse>.Success(new()));
        (await saving).Should().BeTrue();
        editor.HasUnsavedChanges.Should().BeTrue();
        editor.UpdateTrimEnd(8);
        editor.HasUnsavedChanges.Should().BeFalse();
    }

    [TestMethod]
    public async Task FailedSave_ShouldRetainLoadedBaseline()
    {
        var saveAction = new Mock<ISaveVideoFileUseCase>();
        saveAction
            .Setup(service => service.ExecuteAsync(
                It.IsAny<SaveVideoFileRequest>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(UseCaseResponse<SaveVideoFileResponse>.Success(new SaveVideoFileResponse(false)));
        var viewModel = CreateViewModel(saveAction: saveAction.Object);
        viewModel.Load(new VideoFile("test.mp4"));
        viewModel.SetVideoDuration(TimeSpan.FromSeconds(10));
        viewModel.UpdateTrimStart(2);

        Assert.IsFalse(await viewModel.SaveAsync(TestContext.CancellationToken));
        Assert.IsTrue(viewModel.HasUnsavedChanges);

        viewModel.UpdateTrimStart(0);

        Assert.IsFalse(viewModel.HasUnsavedChanges);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task UnsuccessfulSaveKeepsEditsAndOnlyNotifiesForFailure(bool canceled)
    {
        var save = new Mock<ISaveVideoFileUseCase>();
        save.Setup(x => x.ExecuteAsync(It.IsAny<SaveVideoFileRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(canceled ? UseCaseResponse<SaveVideoFileResponse>.Cancelled() : UseCaseResponse<SaveVideoFileResponse>.Failure());
        var notifications = new AppNotificationService();
        var viewModel = CreateViewModel(saveAction: save.Object, notifications: notifications);
        viewModel.Load(new VideoFile("test.mp4"));
        viewModel.SetVideoDuration(TimeSpan.FromSeconds(10));
        viewModel.UpdateTrimStart(2);

        Assert.IsFalse(await viewModel.SaveAsync(TestContext.CancellationToken));
        Assert.IsTrue(viewModel.HasUnsavedChanges);
        Assert.AreEqual(!canceled, notifications.HasNotification);
    }

    [TestMethod]
    public async Task FailedCopyOffersRetryWithoutDiscardingTrimEdits()
    {
        var copy = new Mock<ICopyVideoFileUseCase>();
        copy.Setup(x => x.ExecuteAsync(It.IsAny<CopyVideoFileRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(UseCaseResponse<CopyVideoFileResponse>.Failure());
        var notifications = new AppNotificationService();
        var viewModel = CreateViewModel(copyAction: copy.Object, notifications: notifications);
        viewModel.Load(new VideoFile("test.mp4"));
        viewModel.SetVideoDuration(TimeSpan.FromSeconds(10));
        viewModel.UpdateTrimStart(2);

        await viewModel.CopyCommand.ExecuteAsync(null);

        Assert.IsTrue(viewModel.HasUnsavedChanges);
        Assert.IsTrue(notifications.HasNotification);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task ExportAudioUsesCurrentRangeAndLeavesTheEditSnapshotAlone(bool trimmed)
    {
        var export = new Mock<IExportVideoAudioUseCase>();
        export.Setup(x => x.ExecuteAsync(It.IsAny<ExportVideoAudioRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(UseCaseResponse<ExportVideoAudioResponse>.Success(ExportVideoAudioResponse.Exported));
        using var vm = CreateViewModel(exportAudio: export.Object);
        vm.Load(new VideoFile("working.mp4", "Demo.v2.mov"));
        Assert.IsFalse(vm.ExportAudioCommand.CanExecute(null));
        vm.ReportMediaOpened();
        vm.SetVideoDuration(TimeSpan.FromSeconds(10));
        if (trimmed)
        {
            vm.ToggleTrimModeCommand.Execute(null);
            vm.UpdateTrimStart(2);
            vm.UpdateTrimEnd(7);
            vm.ToggleTrimModeCommand.Execute(null);
        }
        vm.UpdatePlayhead(4);
        Assert.IsTrue(vm.ExportAudioCommand.CanExecute(null));
        await vm.ExportAudioCommand.ExecuteAsync(null);
        export.Verify(x => x.ExecuteAsync(It.Is<ExportVideoAudioRequest>(r =>
            r.VideoPath == "working.mp4" && r.SourcePath == "Demo.v2.mov" &&
            r.TrimStart == (trimmed ? TimeSpan.FromSeconds(2) : null) &&
            r.TrimEnd == (trimmed ? TimeSpan.FromSeconds(7) : null)), It.IsAny<CancellationToken>()), Times.Once);
        Assert.AreEqual(trimmed, vm.HasUnsavedChanges);
        Assert.AreEqual(4d, vm.PlayheadSeconds);
        Assert.AreEqual("working.mp4", vm.VideoPath);
    }

    [TestMethod]
    public async Task ExportAudioDistinguishesMissingTrackCancellationAndFailure()
    {
        var export = new Mock<IExportVideoAudioUseCase>();
        export.SetupSequence(x => x.ExecuteAsync(It.IsAny<ExportVideoAudioRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(UseCaseResponse<ExportVideoAudioResponse>.Success(ExportVideoAudioResponse.NoAudioTrack))
            .ReturnsAsync(UseCaseResponse<ExportVideoAudioResponse>.Cancelled())
            .ReturnsAsync(UseCaseResponse<ExportVideoAudioResponse>.Failure());
        var notifications = new AppNotificationService();
        using var vm = CreateViewModel(exportAudio: export.Object, notifications: notifications);
        vm.Load(new VideoFile("working.mp4"));
        vm.ReportMediaOpened();
        await vm.ExportAudioCommand.ExecuteAsync(null);
        Assert.AreEqual("VideoEdit_NoAudioTrack", notifications.CurrentNotification?.Message);
        notifications.DismissCurrent();
        await vm.ExportAudioCommand.ExecuteAsync(null);
        Assert.IsFalse(notifications.HasNotification);
        await vm.ExportAudioCommand.ExecuteAsync(null);
        Assert.AreEqual("VideoEdit_AudioExportFailed", notifications.CurrentNotification?.Message);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task SaveFrameUsesAbsolutePlayheadAndPreservesEdits(bool inTrimMode)
    {
        var save = new Mock<ISaveVideoFrameUseCase>();
        var request = new SaveVideoFrameRequest("working.mp4", TimeSpan.FromMilliseconds(4125), "Demo.v2.mov");
        save.Setup(x => x.ExecuteAsync(request, It.IsAny<CancellationToken>()))
            .ReturnsAsync(UseCaseResponse<SaveVideoFrameResponse>.Success(new("frame.png")));
        using var vm = CreateViewModel(saveFrame: save.Object);
        vm.Load(new VideoFile("working.mp4", "Demo.v2.mov"));
        vm.SaveFrameCommand.CanExecute(null).Should().BeFalse();
        vm.SetVideoDuration(TimeSpan.FromSeconds(10));
        vm.ReportMediaOpened();
        vm.ToggleTrimModeCommand.Execute(null);
        vm.UpdateTrimStart(2);
        vm.UpdateTrimEnd(7);
        if (!inTrimMode) vm.ToggleTrimModeCommand.Execute(null);
        vm.UpdatePlayhead(4.125);

        vm.SaveFrameCommand.CanExecute(null).Should().BeTrue();
        await vm.SaveFrameCommand.ExecuteAsync(null);

        save.Verify(x => x.ExecuteAsync(request, It.IsAny<CancellationToken>()), Times.Once);
        vm.Should().BeEquivalentTo(new
        {
            VideoPath = "working.mp4", PlayheadSeconds = 4.125, TrimStartSeconds = 2d, TrimEndSeconds = 7d,
            IsInTrimMode = inTrimMode, HasUnsavedChanges = true
        });
    }

    [TestMethod]
    public async Task SaveFrameOnlyNotifiesOnFailureAndKeepsCleanSessionClean()
    {
        var save = new Mock<ISaveVideoFrameUseCase>();
        save.SetupSequence(x => x.ExecuteAsync(It.IsAny<SaveVideoFrameRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(UseCaseResponse<SaveVideoFrameResponse>.Cancelled())
            .ReturnsAsync(UseCaseResponse<SaveVideoFrameResponse>.Failure());
        var notifications = new AppNotificationService();
        using var vm = CreateViewModel(saveFrame: save.Object, notifications: notifications);
        vm.Load(new VideoFile("working.mp4"));
        vm.ReportMediaOpened();

        await vm.SaveFrameCommand.ExecuteAsync(null);
        notifications.CurrentNotification.Should().BeNull();
        await vm.SaveFrameCommand.ExecuteAsync(null);
        (notifications.CurrentNotification?.Message).Should().Be("VideoEdit_SaveFrameFailed");
        vm.HasUnsavedChanges.Should().BeFalse();
    }

    private static VideoEditPageViewModel CreateViewModel(
        ISaveVideoFileUseCase? saveAction = null,
        ICopyVideoFileUseCase? copyAction = null,
        IOpenExternalEditorUseCase? openExternalEditorAction = null,
        IOpenVideosFolderUseCase? openVideosFolderAction = null,
        ILogService? logService = null,
        IAppNotificationService? notifications = null,
        IExportVideoAudioUseCase? exportAudio = null,
        ISaveVideoFrameUseCase? saveFrame = null,
        IScratchArtifactStore? scratch = null)
    {
        return new(
            saveAction ?? CreateSaveUseCase(),
            copyAction ?? CreateCopyUseCase(),
            exportAudio ?? Mock.Of<IExportVideoAudioUseCase>(),
            saveFrame ?? Mock.Of<ISaveVideoFrameUseCase>(),
            openExternalEditorAction ?? Mock.Of<IOpenExternalEditorUseCase>(),
            openVideosFolderAction ?? Mock.Of<IOpenVideosFolderUseCase>(),
            logService ?? Mock.Of<ILogService>(),
            notificationService: notifications,
            scratchArtifactStore: scratch);
    }

    private static ISaveVideoFileUseCase CreateSaveUseCase(
        Mock<IVideoFileTrimmer>? trimmer = null,
        string? destinationPath = null)
    {
        destinationPath ??= Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid()}.mp4");
        var filePicker = new Mock<IFilePickerService>();
        filePicker
            .Setup(service => service.PickSaveFileAsync(FilePickerType.Video, UserFolder.Videos))
            .ReturnsAsync(new FileReference(destinationPath));

        var videoTrimmer = trimmer ?? new Mock<IVideoFileTrimmer>();
        var useCase = new Mock<ISaveVideoFileUseCase>();
        useCase
            .Setup(service => service.ExecuteAsync(It.IsAny<SaveVideoFileRequest>(), It.IsAny<CancellationToken>()))
            .Returns<SaveVideoFileRequest, CancellationToken>(async (request, cancellationToken) =>
            {
                if (request.TrimStart.HasValue && request.TrimEnd.HasValue)
                {
                    await videoTrimmer.Object.TrimAsync(request.VideoPath, destinationPath, request.TrimStart.Value, request.TrimEnd.Value, cancellationToken);
                }
                return UseCaseResponse<SaveVideoFileResponse>.Success(new SaveVideoFileResponse());
            });

        return useCase.Object;
    }

    private static ICopyVideoFileUseCase CreateCopyUseCase(Mock<IVideoFileTrimmer>? trimmer = null)
    {
        var storage = new Mock<IStorageService>();
        storage.Setup(service => service.GetApplicationScratchFolderPath()).Returns(Path.GetTempPath());
        storage.Setup(service => service.GetTemporaryFileName()).Returns($"{Guid.NewGuid()}.tmp");

        var videoTrimmer = trimmer ?? new Mock<IVideoFileTrimmer>();
        var useCase = new Mock<ICopyVideoFileUseCase>();
        useCase
            .Setup(service => service.ExecuteAsync(It.IsAny<CopyVideoFileRequest>(), It.IsAny<CancellationToken>()))
            .Returns<CopyVideoFileRequest, CancellationToken>(async (request, cancellationToken) =>
            {
                if (request.TrimStart.HasValue && request.TrimEnd.HasValue)
                {
                    string destinationPath = Path.Combine(storage.Object.GetApplicationScratchFolderPath(), storage.Object.GetTemporaryFileName());
                    await videoTrimmer.Object.TrimAsync(request.VideoPath, destinationPath, request.TrimStart.Value, request.TrimEnd.Value, cancellationToken);
                }
                return UseCaseResponse<CopyVideoFileResponse>.Success(new CopyVideoFileResponse());
            });

        return useCase.Object;
    }

    public TestContext TestContext { get; set; } = null!;
}
