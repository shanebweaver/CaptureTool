using CaptureTool.Application.Abstractions.Capture.Video.CancelVideoCapture;
using CaptureTool.Application.Abstractions.Logging;
using CaptureTool.Application.Abstractions.Navigation;
using CaptureTool.Application.Abstractions.Shutdown;
using CaptureTool.Application.Abstractions.Telemetry;
using CaptureTool.Application.Abstractions.UseCases;
using CaptureTool.Application.Abstractions.Windowing.ShowMainWindow;
using CaptureTool.Domain.Capture;
using CaptureTool.Infrastructure.Navigation;
using CaptureTool.Presentation.Navigation;
using Moq;

namespace CaptureTool.Presentation.Tests.Features;

[TestClass]
public sealed class WindowNavigationHandlerTests
{
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task Shutdown_DisposesOverlayBeforeWaitingForMainCleanup_WithoutCreatingMain(bool capture)
    {
        var f = new Fixture();
        if (capture) await f.OpenCapture();
        else await f.OpenSelection();
        var mainStopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        f.Main.Setup(x => x.PrepareForShutdownAsync()).Returns(mainStopped.Task);

        Task shutdown = f.Handler.PrepareForShutdownAsync();

        Assert.IsFalse(shutdown.IsCompleted);
        if (capture) f.Capture.Verify(x => x.Dispose(), Times.Once);
        else
        {
            f.Selection.Verify(x => x.SuspendFocusMonitoring(), Times.Once);
            f.Selection.VerifyRemove(x => x.LostFocus -= It.IsAny<EventHandler>(), Times.Once);
            f.Selection.Verify(x => x.Dispose(), Times.Once);
        }
        f.Main.Verify(x => x.Show(), Times.Never);
        f.Main.Verify(x => x.HandleNavigationRequestAsync(It.IsAny<INavigationRequest>(), It.IsAny<CancellationToken>()), Times.Never);

        mainStopped.SetResult();
        await shutdown;
        await f.Handler.PrepareForShutdownAsync();
        if (capture) f.Capture.Verify(x => x.Dispose(), Times.Once);
        else f.Selection.Verify(x => x.Dispose(), Times.Once);
    }

    [TestMethod]
    public async Task Shutdown_InvalidatesQueuedSelectionFocusLoss()
    {
        var f = new Fixture();
        await f.OpenSelection();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        f.Coordinator.Setup(x => x.ExecuteTransitionAsync(It.IsAny<Func<CancellationToken, Task<bool>>>(), It.IsAny<CancellationToken>()))
            .Returns<Func<CancellationToken, Task<bool>>, CancellationToken>(async (transition, token) =>
            {
                await release.Task;
                return await transition(token);
            });
        Task staleFocus = f.Handler.HandleSelectionLostFocusAsync(f.Selection.Object);

        await f.Handler.PrepareForShutdownAsync();
        release.SetResult();
        await staleFocus;

        f.Selection.Verify(x => x.Activate(), Times.Once);
        f.ShowMain.Verify(x => x.ExecuteAsync(It.IsAny<ShowMainWindowRequest>(), It.IsAny<CancellationToken>()), Times.Never);
        f.Shutdown.Verify(x => x.Shutdown(), Times.Never);
    }

    [TestMethod]
    public async Task Shutdown_WhenOverlayDisposalFails_StillPreparesMain()
    {
        var f = new Fixture();
        await f.OpenSelection();
        f.Selection.Setup(x => x.Dispose()).Throws(new InvalidOperationException("native cleanup failed"));

        await f.Handler.PrepareForShutdownAsync();

        f.Selection.Verify(x => x.Dispose(), Times.Once);
        f.Main.Verify(x => x.PrepareForShutdownAsync(), Times.Once);
    }

    [TestMethod]
    public async Task CaptureConstructionFailure_KeepsSelectionAndNavigationUsableForRetry()
    {
        var f = new Fixture();
        await f.OpenSelection();
        var error = new OverlayFailureException(OverlaySurface.Toolbar, OverlayFailureStage.InitializeXaml,
            new System.Runtime.InteropServices.COMException("private native details", unchecked((int)0x8001010E)));
        f.Factory.Setup(x => x.CreateCapture(It.IsAny<NewCaptureArgs>())).Throws(error);

        var actual = await Assert.ThrowsExactlyAsync<OverlayFailureException>(f.OpenCapture);
        Assert.AreSame(error, actual);
        f.Selection.Verify(x => x.Dispose(), Times.Never);
        f.Selection.Verify(x => x.Activate(), Times.Exactly(2));
        Assert.AreEqual(NavigationRoute.SelectionOverlay, f.Service.CurrentRequest?.Route);
        Assert.AreEqual(NavigationResult.NoChange, await f.OpenSelection());
        Assert.AreEqual(NavigationResult.Accepted, await f.Service.NavigateAsync(NavigationRoute.SelectionOverlay, CaptureOptions.ImageDefault));
        f.Selection.Verify(x => x.UpdateOptions(CaptureOptions.ImageDefault), Times.Once);
        f.Factory.Setup(x => x.CreateCapture(It.IsAny<NewCaptureArgs>())).Returns(f.Capture.Object);
        Assert.AreEqual(NavigationResult.Accepted, await f.OpenCapture());
        f.Selection.Verify(x => x.Dispose(), Times.Once);
        Assert.AreEqual(NavigationRoute.CaptureOverlay, f.Service.CurrentRequest?.Route);
        f.AssertFailure(OverlaySurface.Toolbar, OverlayFailureStage.InitializeXaml, OverlayFailureReason.WrongThread);
    }

    [TestMethod]
    public async Task DeferredXamlFailure_DisposesCandidateAndResumesSelection()
    {
        var f = new Fixture();
        await f.OpenSelection();
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        f.Capture.Setup(x => x.WaitUntilReadyAsync(It.IsAny<CancellationToken>())).Returns(ready.Task);
        Task<NavigationResult> opening = f.OpenCapture();
        f.Selection.Verify(x => x.SuspendFocusMonitoring(), Times.Once);
        f.Selection.Verify(x => x.Dispose(), Times.Never);
        Assert.AreEqual(NavigationRoute.SelectionOverlay, f.Service.CurrentRequest?.Route);
        ready.SetException(new OverlayFailureException(OverlaySurface.Toolbar, OverlayFailureStage.LoadView,
            new InvalidOperationException("view binding failed")));
        await Assert.ThrowsExactlyAsync<OverlayFailureException>(() => opening);
        f.Capture.Verify(x => x.Dispose(), Times.Once);
        f.Selection.Verify(x => x.Dispose(), Times.Never);
        f.Selection.Verify(x => x.Activate(), Times.Exactly(2));
        f.AssertFailure(OverlaySurface.Toolbar, OverlayFailureStage.LoadView, OverlayFailureReason.Unexpected);
    }

    [TestMethod]
    public async Task PendingToolbar_DoesNotCommitOrDestroySelectionUntilVisible()
    {
        var f = new Fixture();
        await f.OpenSelection();
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        f.Capture.Setup(x => x.WaitUntilReadyAsync(It.IsAny<CancellationToken>())).Returns(ready.Task);
        Task<NavigationResult> opening = f.OpenCapture();
        Assert.IsFalse(opening.IsCompleted);
        f.Selection.Verify(x => x.Dispose(), Times.Never);
        ready.SetResult();
        Assert.AreEqual(NavigationResult.Accepted, await opening);
        f.Selection.Verify(x => x.Dispose(), Times.Once);
    }

    [TestMethod]
    public async Task SelectionFailureAfterHidingMain_RestoresMainAndAllowsRetry()
    {
        var f = new Fixture();
        await f.Service.NavigateAsync(NavigationRoute.Home);
        f.Factory.Setup(x => x.CreateSelection(It.IsAny<CaptureOptions>())).Throws(new InvalidOperationException("capture failed"));
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(f.OpenSelection);
        Assert.IsTrue(f.MainVisible);
        Assert.IsFalse(f.MainExcluded);
        f.Main.Verify(x => x.ResumeMediaPlayback(), Times.Once);
        Assert.AreEqual(NavigationRoute.Home, f.Service.CurrentRequest?.Route);
        f.Factory.Setup(x => x.CreateSelection(It.IsAny<CaptureOptions>())).Returns(f.Selection.Object);
        Assert.AreEqual(NavigationResult.Accepted, await f.OpenSelection());
        f.AssertFailure(OverlaySurface.Selection, OverlayFailureStage.Initialize, OverlayFailureReason.Unexpected);
    }

    [TestMethod]
    public async Task SelectionActivationFailure_DisposesNewHostAndRetainsCaptureToolbar()
    {
        var f = new Fixture();
        await f.OpenCapture();
        f.Selection.Setup(x => x.Activate()).Throws(new InvalidOperationException("activation failed"));
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(f.OpenSelection);
        f.Selection.Verify(x => x.Dispose(), Times.Once);
        f.Capture.Verify(x => x.Dispose(), Times.Never);
        f.Capture.Verify(x => x.Activate(), Times.Exactly(2));
        Assert.AreEqual(NavigationRoute.CaptureOverlay, f.Service.CurrentRequest?.Route);
    }

    [TestMethod]
    public async Task CancellationDuringHide_RestoresMainWithoutFailureTelemetry()
    {
        var f = new Fixture();
        await f.Service.NavigateAsync(NavigationRoute.Home);
        using var cancellation = new CancellationTokenSource();
        f.Main.Setup(x => x.Hide()).Callback(() => { f.MainVisible = false; cancellation.Cancel(); });
        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            f.Service.NavigateAsync(NavigationRoute.SelectionOverlay, CaptureOptions.VideoDefault, cancellationToken: cancellation.Token));
        Assert.IsTrue(f.MainVisible);
        Assert.IsFalse(f.MainExcluded);
        f.Main.Verify(x => x.ResumeMediaPlayback(), Times.Once);
        f.Factory.Verify(x => x.CreateSelection(It.IsAny<CaptureOptions>()), Times.Never);
        f.Telemetry.Verify(x => x.TrackEvent(OverlayTelemetry.Failed, It.IsAny<IReadOnlyDictionary<string, object?>?>()), Times.Never);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task QueuedFocusLoss_DoesNotAffectNewToolbarOrRestoredSelection(bool failCapture)
    {
        var f = new Fixture();
        await f.OpenSelection();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        f.Coordinator.Setup(x => x.ExecuteTransitionAsync(It.IsAny<Func<CancellationToken, Task<bool>>>(), It.IsAny<CancellationToken>()))
            .Returns<Func<CancellationToken, Task<bool>>, CancellationToken>(async (transition, token) =>
            {
                await release.Task;
                return await transition(token);
            });
        Task staleFocus = f.Handler.HandleSelectionLostFocusAsync(f.Selection.Object);
        if (failCapture)
        {
            f.Factory.Setup(x => x.CreateCapture(It.IsAny<NewCaptureArgs>())).Throws(new InvalidOperationException("failed"));
            await Assert.ThrowsExactlyAsync<InvalidOperationException>(f.OpenCapture);
        }
        else await f.OpenCapture();
        release.SetResult();
        await staleFocus;
        f.ShowMain.Verify(x => x.ExecuteAsync(It.IsAny<ShowMainWindowRequest>(), It.IsAny<CancellationToken>()), Times.Never);
        f.Shutdown.Verify(x => x.Shutdown(), Times.Never);
    }

    [TestMethod]
    public async Task QueuedFocusLoss_DoesNotCloseSelectionReactivatedWithNewOptions()
    {
        var f = new Fixture();
        await f.OpenSelection();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        f.Coordinator.Setup(x => x.ExecuteTransitionAsync(It.IsAny<Func<CancellationToken, Task<bool>>>(), It.IsAny<CancellationToken>()))
            .Returns<Func<CancellationToken, Task<bool>>, CancellationToken>(async (transition, token) =>
            {
                await release.Task;
                return await transition(token);
            });
        Task staleFocus = f.Handler.HandleSelectionLostFocusAsync(f.Selection.Object);
        await f.Service.NavigateAsync(NavigationRoute.SelectionOverlay, CaptureOptions.ImageDefault);
        release.SetResult();
        await staleFocus;
        f.Selection.Verify(x => x.Activate(), Times.Exactly(2));
        f.ShowMain.Verify(x => x.ExecuteAsync(It.IsAny<ShowMainWindowRequest>(), It.IsAny<CancellationToken>()), Times.Never);
        f.Shutdown.Verify(x => x.Shutdown(), Times.Never);
    }

    [TestMethod]
    public async Task CanceledToolbarReadiness_ResumesSelectionWithoutFailureTelemetry()
    {
        var f = new Fixture();
        await f.OpenSelection();
        using var cancellation = new CancellationTokenSource();
        f.Capture.Setup(x => x.WaitUntilReadyAsync(It.IsAny<CancellationToken>()))
            .Returns<CancellationToken>(token => Task.Delay(Timeout.Infinite, token));
        Task<NavigationResult> opening = f.Service.NavigateAsync(NavigationRoute.CaptureOverlay,
            new NewCaptureArgs(), cancellationToken: cancellation.Token);
        cancellation.Cancel();
        await Assert.ThrowsAsync<OperationCanceledException>(() => opening);
        f.Capture.Verify(x => x.Dispose(), Times.Once);
        f.Selection.Verify(x => x.Dispose(), Times.Never);
        f.Selection.Verify(x => x.Activate(), Times.Exactly(2));
        f.Telemetry.Verify(x => x.TrackEvent(OverlayTelemetry.Failed, It.IsAny<IReadOnlyDictionary<string, object?>?>()), Times.Never);
    }

    [TestMethod]
    public async Task FailedTelemetry_DoesNotMaskLaunchExceptionOrPreventRecovery()
    {
        var f = new Fixture();
        await f.OpenSelection();
        var original = new InvalidOperationException("original failure");
        f.Factory.Setup(x => x.CreateCapture(It.IsAny<NewCaptureArgs>())).Throws(original);
        f.Telemetry.Setup(x => x.TrackEvent(It.IsAny<string>(), It.IsAny<IReadOnlyDictionary<string, object?>?>()))
            .Throws(new InvalidOperationException("telemetry unavailable"));
        Assert.AreSame(original, await Assert.ThrowsExactlyAsync<InvalidOperationException>(f.OpenCapture));
        f.Selection.Verify(x => x.Activate(), Times.Exactly(2));
        f.Selection.Verify(x => x.Dispose(), Times.Never);
    }

    private sealed class Fixture
    {
        public Mock<IMainWindowHost> Main { get; } = new();
        public Mock<ISelectionOverlayHost> Selection { get; } = new();
        public Mock<ICaptureOverlayHost> Capture { get; } = new();
        public Mock<IOverlayHostFactory> Factory { get; } = new();
        public Mock<INavigationCoordinator> Coordinator { get; } = new();
        public Mock<IShowMainWindowUseCase> ShowMain { get; } = new();
        public Mock<IShutdownHandler> Shutdown { get; } = new();
        public Mock<ITelemetryService> Telemetry { get; } = new();
        public NavigationService Service { get; } = new();
        public WindowNavigationHandler Handler { get; }
        public bool MainVisible;
        public bool MainExcluded;

        public Fixture()
        {
            Main.Setup(x => x.HandleNavigationRequestAsync(It.IsAny<INavigationRequest>(), It.IsAny<CancellationToken>())).ReturnsAsync(NavigationResult.Accepted);
            Main.Setup(x => x.Show()).Callback(() => MainVisible = true);
            Main.Setup(x => x.Hide()).Callback(() => MainVisible = false);
            Main.Setup(x => x.ExcludeWindowFromCapture(It.IsAny<bool>())).Callback<bool>(value => MainExcluded = value);
            Factory.Setup(x => x.CreateSelection(It.IsAny<CaptureOptions>())).Returns(Selection.Object);
            Factory.Setup(x => x.CreateCapture(It.IsAny<NewCaptureArgs>())).Returns(Capture.Object);
            Capture.Setup(x => x.WaitUntilReadyAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
            var cancel = new Mock<ICancelVideoCaptureUseCase>();
            cancel.Setup(x => x.ExecuteAsync(It.IsAny<CancelVideoCaptureRequest>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(UseCaseResponse<CancelVideoCaptureResponse>.Success(new(true)));
            Handler = new(Shutdown.Object, cancel.Object, ShowMain.Object, Coordinator.Object,
                Main.Object, Factory.Object, new OverlayFailureReporter(Mock.Of<ILogService>(), Telemetry.Object));
            Service.SetNavigationHandler(Handler);
        }

        public Task<NavigationResult> OpenSelection() => Service.NavigateAsync(NavigationRoute.SelectionOverlay, CaptureOptions.VideoDefault);
        public Task<NavigationResult> OpenCapture() => Service.NavigateAsync(NavigationRoute.CaptureOverlay, new NewCaptureArgs());
        public void AssertFailure(OverlaySurface surface, OverlayFailureStage stage, OverlayFailureReason reason) =>
            Telemetry.Verify(x => x.TrackEvent(OverlayTelemetry.Failed,
                It.Is<IReadOnlyDictionary<string, object?>?>(p => p != null && p.Count == 3 &&
                    Equals(p[TelemetryProperties.Surface], surface.ToString()) &&
                    Equals(p[TelemetryProperties.FailureStage], stage.ToString()) &&
                    Equals(p[TelemetryProperties.FailureReason], reason.ToString()))), Times.Once);
    }
}
