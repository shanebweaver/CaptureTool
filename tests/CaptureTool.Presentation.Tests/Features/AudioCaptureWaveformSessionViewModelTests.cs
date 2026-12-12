using CaptureTool.Application.Abstractions.TaskEnvironment;
using CaptureTool.Presentation.Features.Audio;
using FluentAssertions;

namespace CaptureTool.Presentation.Tests.Features;

[TestClass]
public sealed class AudioCaptureWaveformSessionViewModelTests
{
    [TestMethod]
    public void EveryFrameIsAggregatedBeforeOneCoalescedUiPublication()
    {
        var tasks = new QueuedTasks();
        using var session = new AudioCaptureWaveformSessionViewModel(tasks);
        Guid id = Guid.NewGuid();
        session.Start(id);
        for (int frame = 0; frame < 1000; frame++)
        {
            session.Append(id, new(frame, 1, 1000, frame == 17 ? .8 : .1));
            session.RequestPublication(id);
        }
        tasks.Count.Should().Be(1);
        session.State.Position.Should().Be(TimeSpan.Zero);
        tasks.Drain();
        session.State.Position.Should().Be(TimeSpan.FromSeconds(1));
        session.State.Envelope![0].Peak.Should().Be(.8);
        session.State.Envelope.Count.Should().Be(20);
        session.State.CanSeek.Should().BeFalse();
    }

    [TestMethod]
    public void PauseFreezesDisplayAndResumeUsesAcceptedFramesWithoutWallTime()
    {
        var tasks = new QueuedTasks();
        using var session = new AudioCaptureWaveformSessionViewModel(tasks);
        Guid id = Guid.NewGuid();
        session.Start(id);
        session.Append(id, new(0, 1000, 1000, .2));
        session.Pause(id);
        tasks.Drain();
        var paused = session.State;
        for (int tick = 0; tick < 100; tick++) session.RequestPublication(id);
        tasks.Drain();
        session.State.Should().BeSameAs(paused);
        session.State.MediaState.Should().Be(AudioWaveformMediaState.Paused);
        // A callback inside native Resume can precede the application state notification.
        session.Append(id, new(1000, 50, 1000, .7));
        session.Resume(id);
        tasks.Drain();
        session.State.Position.Should().Be(TimeSpan.FromMilliseconds(1050));
        session.State.Envelope![20].Peak.Should().Be(.7);
    }

    [TestMethod]
    public void FinalizingRetainsLastViewAndAcceptsTheLastInFlightBuffer()
    {
        var tasks = new QueuedTasks();
        using var session = new AudioCaptureWaveformSessionViewModel(tasks);
        Guid id = Guid.NewGuid();
        session.Start(id);
        session.Append(id, new(0, 100, 1000, .25));
        session.BeginFinalization(id);
        tasks.Drain();
        session.State.Envelope!.Count.Should().Be(2);
        session.State.MediaState.Should().Be(AudioWaveformMediaState.Finalizing);
        session.Append(id, new(100, 25, 1000, .5));
        session.RequestPublication(id);
        tasks.Drain();
        session.State.Position.Should().Be(TimeSpan.FromMilliseconds(125));
        session.FailCapture(id);
        tasks.Drain();
        session.State.Envelope.Should().BeNull();
        session.State.Position.Should().Be(TimeSpan.Zero);
        session.State.MediaState.Should().Be(AudioWaveformMediaState.Failed);
    }

    [TestMethod]
    public void CancelAndRestartRejectQueuedSnapshotsAndLateFrames()
    {
        var tasks = new QueuedTasks();
        using var session = new AudioCaptureWaveformSessionViewModel(tasks);
        Guid old = Guid.NewGuid(), current = Guid.NewGuid();
        session.Start(old);
        session.Append(old, new(0, 100, 1000, 1));
        session.Cancel(old);
        session.Start(current);
        session.Append(old, new(100, 100, 1000, 1)).Should().BeFalse();
        session.FailCapture(old);
        session.Append(current, new(0, 50, 1000, .2));
        tasks.Drain();
        session.State.SourceId.Should().Be(current);
        session.State.Position.Should().Be(TimeSpan.FromMilliseconds(50));
        session.State.Envelope!.Count.Should().Be(1);
        session.State.Envelope[0].Peak.Should().Be(.2);
    }

    [TestMethod]
    public void UnknownAudioAndMeasuredSilenceRemainDistinct()
    {
        var tasks = new QueuedTasks();
        using var session = new AudioCaptureWaveformSessionViewModel(tasks);
        Guid id = Guid.NewGuid();
        session.Start(id);
        session.Append(id, new(0, 50, 1000, null));
        tasks.Drain();
        session.State.Position.Should().Be(TimeSpan.FromMilliseconds(50));
        session.State.Availability.Should().Be(AudioWaveformAvailability.Unavailable);
        session.Append(id, new(50, 50, 1000, 0));
        session.RequestPublication(id);
        tasks.Drain();
        session.State.Availability.Should().Be(AudioWaveformAvailability.Partial);
        session.State.Envelope![0].Peak.Should().Be(0);
        session.State.Envelope[0].Start.Should().Be(TimeSpan.FromMilliseconds(50));
    }

    [TestMethod]
    public void VisualizationFailureDoesNotStopTheRecordedClock()
    {
        var tasks = new QueuedTasks();
        using var session = new AudioCaptureWaveformSessionViewModel(tasks);
        Guid id = Guid.NewGuid();
        session.Start(id);
        session.Append(id, new(0, 50, 1000, .3));
        session.FailVisualization(id);
        session.Append(id, new(50, 50, 1000, .8));
        tasks.Drain();
        session.State.Position.Should().Be(TimeSpan.FromMilliseconds(100));
        session.State.MediaState.Should().Be(AudioWaveformMediaState.Recording);
        session.State.Availability.Should().Be(AudioWaveformAvailability.Failed);
        session.State.Envelope.Should().BeNull();
    }

    [TestMethod]
    public void RejectedDispatchCanRetryAndDisposalRejectsPendingWork()
    {
        var tasks = new QueuedTasks { Accept = false };
        var session = new AudioCaptureWaveformSessionViewModel(tasks);
        Guid id = Guid.NewGuid();
        session.Start(id);
        session.Append(id, new(0, 50, 1000, .3));
        tasks.Accept = true;
        session.RequestPublication(id);
        tasks.Drain();
        session.State.Position.Should().Be(TimeSpan.FromMilliseconds(50));
        session.Append(id, new(50, 50, 1000, 1));
        session.RequestPublication(id);
        var published = session.State;
        session.Dispose();
        tasks.Drain();
        session.State.Should().BeSameAs(published);
        session.Append(id, new(100, 50, 1000, 1)).Should().BeFalse();
    }

    private sealed class QueuedTasks : ITaskEnvironment
    {
        private readonly Queue<Action> _queue = new();
        public bool Accept { get; set; } = true;
        public int Count => _queue.Count;
        public bool TryExecute(Action action) { if (!Accept) return false; _queue.Enqueue(action); return true; }
        public void Drain() { while (_queue.TryDequeue(out var action)) action(); }
    }
}
