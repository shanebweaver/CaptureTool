using CaptureTool.Application.Abstractions.TaskEnvironment;
using CaptureTool.Domain.Audio;
using CaptureTool.Presentation.ViewModels;

namespace CaptureTool.Presentation.Features.Audio;

/// <summary>
/// Aggregates every accepted frame independently of display cadence. Lifecycle and
/// append operations are thread-safe; only immutable publication runs on the UI.
/// </summary>
public sealed class AudioCaptureWaveformSessionViewModel : ViewModelBase
{
    private readonly ITaskEnvironment _tasks;
    private readonly object _sync = new();
    private AudioWaveformCaptureBuffer? _buffer;
    private Guid _sourceId = Guid.NewGuid();
    private AudioWaveformMediaState _phase = AudioWaveformMediaState.Ready;
    private bool _visualizationFailed;
    private bool _hasMissingFrames;
    private bool _dirty;
    private bool _disposed;
    private long _nextPublication;
    private long _pendingPublication;

    public AudioCaptureWaveformSessionViewModel(ITaskEnvironment tasks)
    {
        ArgumentNullException.ThrowIfNull(tasks);
        _tasks = tasks;
        State = new(_sourceId, AudioWaveformMode.Capture, TimeSpan.Zero, TimeSpan.Zero,
            _phase, AudioWaveformAvailability.Unavailable);
    }

    public AudioWaveformState State { get; private set => Set(ref field, value); }
    public bool HasMissingWaveformData { get; private set => Set(ref field, value); }
    public Guid SourceId { get { lock (_sync) return _sourceId; } }

    public void Start(Guid sourceId)
    {
        if (sourceId == Guid.Empty) throw new ArgumentException("A recording identity is required.", nameof(sourceId));
        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            Reset(sourceId, AudioWaveformMediaState.Recording);
        }
        RequestPublication(sourceId);
    }

    /// <summary>No dispatch or display throttle occurs here; CaptureKit already accepted these frames.</summary>
    public bool Append(Guid sourceId, AudioWaveformFrameBlock block)
    {
        lock (_sync)
        {
            if (_disposed || sourceId != _sourceId || !IsActive) return false;
            try
            {
                _buffer ??= new(block.SampleRate);
                _hasMissingFrames |= block.Peak is null || block.FirstFrame > _buffer.FramePosition;
                _buffer.Append(_visualizationFailed
                    ? new(block.FirstFrame, block.FrameCount, block.SampleRate, null) : block);
            }
            catch (ArgumentException)
            {
                // A bad visualization input must not interrupt recording or invent time.
                _visualizationFailed = true;
            }
            _dirty = true;
            return true;
        }
    }

    // A buffer may arrive during native Resume/Stop before the application observes
    // the transition. Acceptance is authoritative even in Paused/Finalizing state.
    private bool IsActive => _phase is AudioWaveformMediaState.Recording or
        AudioWaveformMediaState.Paused or AudioWaveformMediaState.Finalizing;

    /// <summary>A 20 Hz display timer may call this. At most one UI publication is queued.</summary>
    public void RequestPublication(Guid sourceId)
    {
        long ticket;
        lock (_sync)
        {
            if (_disposed || sourceId != _sourceId || !_dirty || _pendingPublication != 0) return;
            ticket = ++_nextPublication;
            _pendingPublication = ticket;
        }
        if (!_tasks.TryExecute(() =>
        {
            lock (_sync)
            {
                if (_disposed || sourceId != _sourceId || _pendingPublication != ticket) return;
                _pendingPublication = 0;
                PublishNow();
            }
        }))
        {
            lock (_sync)
            {
                if (_pendingPublication == ticket) _pendingPublication = 0;
            }
        }
    }

    public bool Pause(Guid sourceId) => Transition(sourceId, AudioWaveformMediaState.Paused, AudioWaveformMediaState.Recording);
    public bool Resume(Guid sourceId) => Transition(sourceId, AudioWaveformMediaState.Recording, AudioWaveformMediaState.Paused);
    public bool BeginFinalization(Guid sourceId) => Transition(sourceId, AudioWaveformMediaState.Finalizing,
        AudioWaveformMediaState.Recording, AudioWaveformMediaState.Paused);

    public void FailCapture(Guid sourceId)
    {
        lock (_sync)
        {
            if (_disposed || sourceId != _sourceId) return;
            Reset(sourceId, AudioWaveformMediaState.Failed);
        }
        RequestPublication(sourceId);
    }

    public void FailVisualization(Guid sourceId)
    {
        lock (_sync)
        {
            if (_disposed || sourceId != _sourceId || !IsActive) return;
            _visualizationFailed = true;
            _dirty = true;
        }
        RequestPublication(sourceId);
    }

    public void Cancel(Guid sourceId)
    {
        Guid nextId;
        lock (_sync)
        {
            if (_disposed || sourceId != _sourceId) return;
            nextId = Guid.NewGuid();
            Reset(nextId, AudioWaveformMediaState.Ready);
        }
        RequestPublication(nextId);
    }

    private bool Transition(Guid sourceId, AudioWaveformMediaState next, params AudioWaveformMediaState[] allowed)
    {
        lock (_sync)
        {
            if (_disposed || sourceId != _sourceId || !allowed.Contains(_phase)) return false;
            _phase = next;
            _dirty = true;
        }
        RequestPublication(sourceId);
        return true;
    }

    private void PublishNow()
    {
        AudioWaveformEnvelope? envelope = _visualizationFailed || _buffer is not { Count: > 0 } ? null : _buffer.CreateSnapshot();
        TimeSpan duration = _buffer?.Duration ?? TimeSpan.Zero;
        AudioWaveformAvailability availability = _visualizationFailed ? AudioWaveformAvailability.Failed
            : envelope is not null ? envelope.IsComplete ? AudioWaveformAvailability.Ready : AudioWaveformAvailability.Partial
            : duration == TimeSpan.Zero && _phase == AudioWaveformMediaState.Recording ? AudioWaveformAvailability.Loading
            : AudioWaveformAvailability.Unavailable;
        _dirty = false;
        HasMissingWaveformData = _visualizationFailed || _hasMissingFrames;
        State = new(_sourceId, AudioWaveformMode.Capture, duration, duration, _phase, availability, envelope);
    }

    private void Reset(Guid sourceId, AudioWaveformMediaState phase)
    {
        _sourceId = sourceId;
        _phase = phase;
        _buffer = null;
        _visualizationFailed = false;
        _hasMissingFrames = false;
        _dirty = true;
        _pendingPublication = 0;
    }

    public override void Dispose()
    {
        lock (_sync)
        {
            if (_disposed) return;
            _disposed = true;
            Reset(Guid.NewGuid(), AudioWaveformMediaState.Unavailable);
        }
        base.Dispose();
    }
}
