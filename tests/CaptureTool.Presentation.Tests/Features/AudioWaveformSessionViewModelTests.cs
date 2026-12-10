using CaptureTool.Application.Abstractions.Audio;
using CaptureTool.Application.Abstractions.TaskEnvironment;
using CaptureTool.Domain.Audio;
using CaptureTool.Presentation.Features.Audio;
using FluentAssertions;

namespace CaptureTool.Presentation.Tests.Features;

[TestClass]
public sealed class AudioWaveformSessionViewModelTests
{
    [TestMethod]
    public async Task OpeningAnotherSource_CancelsReadAndRejectsItsLateResult()
    {
        var source = new ControlledSource();
        var tasks = new QueuedTasks();
        using var viewModel = new AudioWaveformSessionViewModel(source, tasks);
        Task first = viewModel.OpenAsync("first.wav");
        Guid originalId = viewModel.State.SourceId;
        Task second = viewModel.OpenAsync("second.wav");
        source.Requests[0].Token.IsCancellationRequested.Should().BeTrue();
        viewModel.State.SourceId.Should().NotBe(originalId);
        source.Requests[1].Completion.SetResult(Envelope(.25));
        await second;
        tasks.Drain();
        source.Requests[0].Completion.SetResult(Envelope(.9)); // A provider may ignore cancellation.
        await first;
        tasks.Drain();
        viewModel.State.Envelope![0].Peak.Should().Be(.25);
    }

    [TestMethod]
    public async Task ReopeningSamePath_RejectsResultsAlreadyQueuedForPublication()
    {
        var source = new ControlledSource();
        var tasks = new QueuedTasks();
        using var session = new AudioWaveformSessionViewModel(source, tasks);
        Task first = session.OpenAsync("same.wav");
        Guid originalId = session.State.SourceId;
        source.Requests[0].Completion.SetResult(Envelope(.9));
        await first;
        Task second = session.OpenAsync("same.wav");
        tasks.Drain();
        session.State.SourceId.Should().NotBe(originalId);
        session.State.Envelope.Should().BeNull();
        session.IsPreparing.Should().BeTrue();
        source.Requests[1].Completion.SetResult(Envelope(.2));
        await second;
        tasks.Drain();
        session.State.Envelope![0].Peak.Should().Be(.2);
    }

    [TestMethod]
    public async Task WaveformFailureAndRetry_PreservePlayableMediaAndConfirmedTime()
    {
        var source = new ControlledSource();
        var tasks = new QueuedTasks();
        using var session = new AudioWaveformSessionViewModel(source, tasks);
        Task load = session.OpenAsync("audio.mp3"); // Coordination has no file-format assumptions.
        Guid id = session.State.SourceId;
        session.ReportMedia(id, TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(2), AudioWaveformMediaState.Playing);
        session.State.CanSeek.Should().BeTrue();
        source.Requests[0].Completion.SetException(new IOException("Decoder failure"));
        await load;
        tasks.Drain();
        session.State.Availability.Should().Be(AudioWaveformAvailability.Failed);
        session.State.CanSeek.Should().BeTrue();
        session.CanRetry.Should().BeTrue();
        Task retry = session.RetryAsync();
        session.State.SourceId.Should().Be(id);
        session.State.Position.Should().Be(TimeSpan.FromSeconds(2));
        session.State.IsPlaying.Should().BeTrue();
        source.Requests[1].Completion.SetResult(Envelope(0));
        await retry;
        tasks.Drain();
        session.State.Availability.Should().Be(AudioWaveformAvailability.Ready);
        session.CanRetry.Should().BeFalse();
        session.State.Position.Should().Be(TimeSpan.FromSeconds(2));
    }

    [TestMethod]
    public async Task EmptyPartialAndSilentResults_HaveDistinctAvailability()
    {
        foreach (var (envelope, expected) in new[]
        {
            (new AudioWaveformEnvelope(TimeSpan.FromSeconds(4), []), AudioWaveformAvailability.Unavailable),
            (new AudioWaveformEnvelope(TimeSpan.FromSeconds(4), [new(TimeSpan.Zero, TimeSpan.FromSeconds(1), .1)]), AudioWaveformAvailability.Partial),
            (Envelope(0), AudioWaveformAvailability.Ready)
        })
        {
            var source = new ControlledSource();
            var tasks = new QueuedTasks();
            using var session = new AudioWaveformSessionViewModel(source, tasks);
            Task load = session.OpenAsync("test.wav");
            source.Requests[0].Completion.SetResult(envelope);
            await load;
            tasks.Drain();
            session.State.Availability.Should().Be(expected);
            session.State.Duration.Should().BeNull("decoded waveform duration is not a confirmed playable timeline");
        }
    }

    [TestMethod]
    public async Task Cancellation_DoesNotBecomeWaveformOrMediaFailure()
    {
        var source = new ControlledSource();
        var tasks = new QueuedTasks();
        using var session = new AudioWaveformSessionViewModel(source, tasks);
        Task load = session.OpenAsync("test.wav");
        session.ReportMedia(session.State.SourceId, TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(1), AudioWaveformMediaState.Paused);
        session.CancelPreparation();
        source.Requests[0].Completion.SetCanceled(source.Requests[0].Token);
        await load;
        tasks.Drain();
        session.State.Availability.Should().Be(AudioWaveformAvailability.Unavailable);
        session.State.MediaState.Should().Be(AudioWaveformMediaState.Paused);
        session.CanRetry.Should().BeTrue();
    }

    [TestMethod]
    public async Task Dispose_CancelsWorkAndRejectsQueuedUpdatesAndOldMediaEvents()
    {
        var source = new ControlledSource();
        var tasks = new QueuedTasks();
        var session = new AudioWaveformSessionViewModel(source, tasks);
        Task load = session.OpenAsync("test.wav");
        Guid id = session.State.SourceId;
        source.Requests[0].Completion.SetResult(Envelope(.4));
        await load;
        session.Dispose();
        source.Requests[0].Token.IsCancellationRequested.Should().BeTrue();
        tasks.Drain();
        session.ReportMedia(id, TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(2), AudioWaveformMediaState.Playing);
        session.State.Envelope.Should().BeNull();
        session.State.CanSeek.Should().BeFalse();
        session.HasStatus.Should().BeFalse();
        session.CanRetry.Should().BeFalse();
        session.Dispose();
    }

    [TestMethod]
    public async Task PreparationCompletion_DoesNotOverwriteNewerMediaPositionOrFailure()
    {
        var source = new ControlledSource();
        var tasks = new QueuedTasks();
        using var session = new AudioWaveformSessionViewModel(source, tasks);
        Task load = session.OpenAsync("test.wav");
        Guid id = session.State.SourceId;
        session.ReportMedia(id, TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(2), AudioWaveformMediaState.Playing);
        source.Requests[0].Completion.SetResult(Envelope(.4));
        await load;
        session.ReportMedia(id, TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(3), AudioWaveformMediaState.Failed);
        tasks.Drain();
        session.State.Availability.Should().Be(AudioWaveformAvailability.Ready);
        session.State.Position.Should().Be(TimeSpan.FromSeconds(3));
        session.State.MediaState.Should().Be(AudioWaveformMediaState.Failed);
        session.State.CanSeek.Should().BeFalse();
    }

    private static AudioWaveformEnvelope Envelope(double peak)
        => new(TimeSpan.FromSeconds(4), [new(TimeSpan.Zero, TimeSpan.FromSeconds(4), peak)]);

    private sealed class ControlledSource : IAudioWaveformSource
    {
        public List<(CancellationToken Token, TaskCompletionSource<AudioWaveformEnvelope> Completion)> Requests { get; } = [];
        public Task<AudioWaveformEnvelope> PrepareAsync(string audioPath, CancellationToken cancellationToken)
        {
            var completion = new TaskCompletionSource<AudioWaveformEnvelope>(TaskCreationOptions.RunContinuationsAsynchronously);
            Requests.Add((cancellationToken, completion));
            return completion.Task;
        }
    }

    private sealed class QueuedTasks : ITaskEnvironment
    {
        private readonly System.Collections.Concurrent.ConcurrentQueue<Action> _queue = new();
        public bool TryExecute(Action action) { _queue.Enqueue(action); return true; }
        public void Drain() { while (_queue.TryDequeue(out var action)) action(); }
    }
}
