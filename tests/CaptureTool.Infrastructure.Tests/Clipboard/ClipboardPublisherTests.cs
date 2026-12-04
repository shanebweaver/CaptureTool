using CaptureTool.Application.Abstractions.Outputs;
using CaptureTool.Application.Abstractions.TaskEnvironment;
using CaptureTool.Application.Abstractions.Telemetry;
using CaptureTool.Application.Abstractions.Windowing;
using CaptureTool.Infrastructure.Clipboard;
using Moq;

namespace CaptureTool.Infrastructure.Tests.Clipboard;

[TestClass]
public sealed class ClipboardPublisherTests
{
    [TestMethod]
    public async Task WaitsForActivationAndPublishesOnUiThread()
    {
        var active = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var activation = new Mock<IMainWindowActivationService>();
        activation.Setup(x => x.WaitUntilActivatedAsync(It.IsAny<CancellationToken>())).Returns(active.Task);
        bool onUi = false;
        var ui = new Mock<ITaskEnvironment>();
        ui.Setup(x => x.TryExecute(It.IsAny<Action>())).Returns((Action action) =>
        {
            onUi = true; action(); onUi = false; return true;
        });
        var publisher = new ClipboardPublisher(activation.Object, ui.Object);
        int publications = 0;
        Task task = publisher.PublishAsync(publisher.BeginRequest(), () =>
        {
            Assert.IsTrue(onUi); publications++; return true;
        }, () => Assert.IsTrue(onUi), _ => Assert.Fail());
        Assert.AreEqual(0, publications);
        active.SetResult();
        await task;
        Assert.AreEqual(1, publications);
    }

    [TestMethod]
    public async Task RetriesTransientContentionAndFlushesOnlyAfterSuccess()
    {
        var publisher = CreatePublisher();
        int attempts = 0, flushes = 0;
        await publisher.PublishAsync(publisher.BeginRequest(), () => ++attempts == 3, () => flushes++, _ => Assert.Fail());
        Assert.AreEqual(3, attempts);
        Assert.AreEqual(1, flushes);
    }

    [TestMethod]
    public async Task PersistentContentionStopsAfterFourAttempts()
    {
        var publisher = CreatePublisher();
        int attempts = 0;
        var failure = await Assert.ThrowsExactlyAsync<OutputOperationException>(() =>
            publisher.PublishAsync(publisher.BeginRequest(), () => { attempts++; return false; }, () => Assert.Fail(), _ => Assert.Fail()));
        Assert.AreEqual(4, attempts);
        Assert.AreEqual(TelemetryFailureReasons.ClipboardBusy, failure.Failure.Reason);
    }

    [TestMethod]
    public async Task PermanentFailureDoesNotRetry()
    {
        var publisher = CreatePublisher();
        int attempts = 0;
        var original = new InvalidOperationException("local diagnostic detail");
        var failure = await Assert.ThrowsExactlyAsync<OutputOperationException>(() => publisher.PublishAsync(
            publisher.BeginRequest(), () => { attempts++; throw original; }, () => Assert.Fail(), _ => Assert.Fail()));
        Assert.AreEqual(1, attempts);
        Assert.AreSame(original, failure.InnerException);
    }

    [TestMethod]
    public async Task SupersededRequestCannotOverwriteNewerClipboardContent()
    {
        var publisher = CreatePublisher();
        long older = publisher.BeginRequest();
        long newer = publisher.BeginRequest();
        int publications = 0;
        await publisher.PublishAsync(newer, () => { publications++; return true; }, () => { }, _ => Assert.Fail());
        await Assert.ThrowsExactlyAsync<OperationCanceledException>(() => publisher.PublishAsync(
            older, () => { publications++; return true; }, () => { }, _ => Assert.Fail()));
        Assert.AreEqual(1, publications);
    }

    [TestMethod]
    public async Task FlushFailureReportsWarningWithoutRepublishingOrFailingCopy()
    {
        var publisher = CreatePublisher();
        int publications = 0;
        Exception? reported = null;
        var original = new IOException("flush failed");
        await publisher.PublishAsync(publisher.BeginRequest(), () => { publications++; return true; },
            () => throw original, exception => reported = exception);
        Assert.AreEqual(1, publications);
        Assert.AreSame(original, reported);
    }

    [TestMethod]
    public async Task ActivationWaitHasATimeout()
    {
        var activation = new Mock<IMainWindowActivationService>();
        activation.Setup(x => x.WaitUntilActivatedAsync(It.IsAny<CancellationToken>()))
            .Returns((CancellationToken token) => Task.Delay(Timeout.Infinite, token));
        var publisher = CreatePublisher(activation.Object);
        var failure = await Assert.ThrowsExactlyAsync<OutputOperationException>(() => publisher.PublishAsync(
            publisher.BeginRequest(), () => throw new AssertFailedException(), () => Assert.Fail(), _ => Assert.Fail()));
        Assert.AreEqual(TelemetryFailureReasons.FocusUnavailable, failure.Failure.Reason);
    }

    private static ClipboardPublisher CreatePublisher(IMainWindowActivationService? activation = null)
    {
        var ui = new Mock<ITaskEnvironment>();
        ui.Setup(x => x.TryExecute(It.IsAny<Action>())).Returns((Action action) => { action(); return true; });
        return new(activation ?? Mock.Of<IMainWindowActivationService>(), ui.Object);
    }

    [TestMethod]
    public async Task TimeoutCannotAbandonAnAlreadyPublishedPayload()
    {
        using var releaseFlush = new ManualResetEventSlim();
        var flushStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var ui = new Mock<ITaskEnvironment>();
        ui.Setup(x => x.TryExecute(It.IsAny<Action>())).Returns((Action action) => { _ = Task.Run(action); return true; });
        var publisher = new ClipboardPublisher(Mock.Of<IMainWindowActivationService>(), ui.Object);
        Task copy = publisher.PublishAsync(publisher.BeginRequest(), () => true,
            () => { flushStarted.SetResult(); releaseFlush.Wait(TimeSpan.FromSeconds(10)); }, _ => Assert.Fail());
        try
        {
            await flushStarted.Task;
            await Task.Delay(TimeSpan.FromMilliseconds(2200));
            Assert.IsFalse(copy.IsCompleted, "The timeout must not report failure after content was accepted.");
        }
        finally { releaseFlush.Set(); }
        await copy;
    }
}
