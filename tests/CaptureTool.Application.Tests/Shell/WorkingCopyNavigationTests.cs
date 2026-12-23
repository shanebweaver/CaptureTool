using CaptureTool.Application.Abstractions.Edit.Audio.OpenAudioEditPage;
using CaptureTool.Application.Abstractions.Edit.Image.OpenImageEditPage;
using CaptureTool.Application.Abstractions.Edit.Video.OpenVideoEditPage;
using CaptureTool.Application.Abstractions.EditSessions;
using CaptureTool.Application.Abstractions.Files;
using CaptureTool.Application.Abstractions.Library.RecentCaptures;
using CaptureTool.Application.Abstractions.Library.RecentCaptures.OpenRecentCapture;
using CaptureTool.Application.Abstractions.Navigation;
using CaptureTool.Application.Abstractions.Shell.AppMenu.OpenFile;
using CaptureTool.Application.Abstractions.Storage;
using CaptureTool.Application.Abstractions.UseCases;
using CaptureTool.Application.Library.RecentCaptures.OpenRecentCapture;
using CaptureTool.Application.Shell.AppMenu.OpenFile;
using CaptureTool.Application.Storage;
using CaptureTool.Domain.FileSystem;
using Moq;

namespace CaptureTool.Application.Tests.Shell;

[TestClass]
public sealed class WorkingCopyNavigationTests
{
    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    [DataRow(false, false)]
    [DataRow(false, true)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public async Task Open_YieldsDuringCopyAndReleasesLeaseIfCanceledOrRejected(bool recent, bool cancel)
    {
        const string source = "recording.mp4";
        const string copy = "working.mp4";
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.CancellationToken);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var files = new Mock<IFileSystem>();
        files.Setup(f => f.FileExists(source)).Returns(true);
        files.Setup(f => f.CopyFileAsync(source, copy, cancellation.Token))
            .Returns(() => gate.Task.WaitAsync(cancellation.Token));
        var scratch = new Mock<IScratchArtifactStore>();
        scratch.Setup(s => s.CreateLeasedArtifactPath(It.IsAny<string>(), ".mp4")).Returns(copy);
        var catalog = new Mock<IRecentCaptureCatalog>();
        var picker = new Mock<IFilePickerService>();
        picker.Setup(p => p.PickFileAsync(FilePickerType.CaptureMedia, UserFolder.Pictures))
            .ReturnsAsync(new FileReference(source));
        var navigation = new Mock<INavigationService>();
        navigation.Setup(n => n.NavigateAsync(NavigationRoute.VideoEdit, It.IsAny<VideoFile>(), false, cancellation.Token))
            .ReturnsAsync(NavigationResult.Rejected);
        var coordinator = TestNavigationCoordinator.Create(navigation.Object);
        var video = new Mock<IOpenVideoEditPageUseCase>();
        video.Setup(v => v.ExecuteAsync(It.IsAny<OpenVideoEditPageRequest>(), cancellation.Token))
            .ReturnsAsync(UseCaseResponse<OpenVideoEditPageResponse>.Success(new(false)));

        var workingCopy = new EditorWorkingCopy(files.Object, scratch.Object, Mock.Of<IActiveEditSessionService>(), Mock.Of<IEditSessionGuard>());
        Task opening = recent
            ? new OpenRecentCaptureUseCase(files.Object, workingCopy, catalog.Object,
                Mock.Of<IOpenAudioEditPageUseCase>(), Mock.Of<IOpenImageEditPageUseCase>(), video.Object,
                coordinator, TestUseCaseExecutor.Instance).ExecuteAsync(new OpenRecentCaptureRequest(source), cancellation.Token)
            : new OpenFileUseCase(picker.Object, coordinator, workingCopy, catalog.Object,
                TestUseCaseExecutor.Instance).ExecuteAsync(new OpenFileRequest(), cancellation.Token);

        Assert.IsFalse(opening.IsCompleted);
        files.Verify(f => f.CopyFileAsync(source, copy, cancellation.Token), Times.Once);
        scratch.Verify(s => s.DeleteArtifact(It.IsAny<string>()), Times.Never);
        if (cancel)
        {
            cancellation.Cancel();
            await Assert.ThrowsAsync<OperationCanceledException>(() => opening);
        }
        else
        {
            gate.SetResult();
            await opening;
        }

        video.Verify(v => v.ExecuteAsync(It.IsAny<OpenVideoEditPageRequest>(), It.IsAny<CancellationToken>()),
            recent && !cancel ? Times.Once() : Times.Never());
        navigation.Verify(n => n.NavigateAsync(NavigationRoute.VideoEdit, It.IsAny<VideoFile>(), false, It.IsAny<CancellationToken>()),
            !recent && !cancel ? Times.Once() : Times.Never());
        scratch.Verify(s => s.DeleteArtifact(copy), Times.Once);
        files.Verify(f => f.DeleteFile(source), Times.Never);
        catalog.VerifyNoOtherCalls();
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task EditsMadeDuringCopyRequireANewLeaveDecision(bool edited)
    {
        var token = TestContext.CancellationToken;
        var session = new Mock<IEditableSession>();
        session.SetupGet(s => s.HasUnsavedChanges).Returns(true);
        int revision = 1;
        session.SetupGet(s => s.EditRevision).Returns(() => revision);
        var sessions = Mock.Of<IActiveEditSessionService>(s => s.CurrentSession == session.Object);
        var guard = new Mock<IEditSessionGuard>();
        guard.Setup(g => g.CanLeaveCurrentSessionAsync(token)).ReturnsAsync(false);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var files = new Mock<IFileSystem>();
        files.Setup(f => f.CopyFileAsync("next.mp4", "copy.mp4", token)).Returns(gate.Task);
        var scratch = new Mock<IScratchArtifactStore>();
        scratch.Setup(s => s.CreateLeasedArtifactPath("open", ".mp4")).Returns("copy.mp4");
        var workingCopy = new EditorWorkingCopy(files.Object, scratch.Object, sessions, guard.Object);
        bool navigated = false;

        var opening = workingCopy.OpenAsync("next.mp4", "open", _ => Task.FromResult(navigated = true), token);
        if (edited) revision++;
        gate.SetResult();

        Assert.AreEqual(!edited, await opening);
        Assert.AreEqual(!edited, navigated);
        guard.Verify(g => g.CanLeaveCurrentSessionAsync(token), edited ? Times.Once() : Times.Never());
        scratch.Verify(s => s.DeleteArtifact("copy.mp4"), edited ? Times.Once() : Times.Never());
    }
}
