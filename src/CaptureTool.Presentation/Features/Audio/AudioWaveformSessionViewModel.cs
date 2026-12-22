using CaptureTool.Application.Abstractions.Audio;
using CaptureTool.Application.Abstractions.Localization;
using CaptureTool.Application.Abstractions.Logging;
using CaptureTool.Application.Abstractions.TaskEnvironment;
using CaptureTool.Domain.Audio;
using CaptureTool.Presentation.ViewModels;
using CommunityToolkit.Mvvm.Input;

namespace CaptureTool.Presentation.Features.Audio;

/// <summary>
/// UI-thread-owned preparation and media projection for one editor. Results are
/// marshaled back and checked at publication, not merely when decoding completes.
/// </summary>
public sealed class AudioWaveformSessionViewModel : ViewModelBase
{
    private readonly IAudioWaveformSource _source;
    private readonly ITaskEnvironment _tasks;
    private readonly ILogService? _log;
    private readonly ILocalizationService? _localization;
    private CancellationTokenSource? _pending;
    private string? _path;
    private long _requestVersion;
    private bool _disposed;

    public AudioWaveformState State
    {
        get;
        private set
        {
            bool availabilityChanged = field.Availability != value.Availability || field.SourceId != value.SourceId;
            if (Set(ref field, value))
            {
                if (!availabilityChanged) return;
                RaisePropertyChanged(nameof(IsPreparing));
                RaisePropertyChanged(nameof(DecodedDuration));
                RaisePropertyChanged(nameof(HasStatus));
                RaisePropertyChanged(nameof(StatusMessage));
                RaisePropertyChanged(nameof(CanRetry));
                RetryCommand.NotifyCanExecuteChanged();
            }
        }
    } = new(Guid.NewGuid(), AudioWaveformMode.Playback, null, TimeSpan.Zero,
        AudioWaveformMediaState.Unavailable, AudioWaveformAvailability.Unavailable);

    public IAsyncRelayCommand RetryCommand { get; }
    public bool IsPreparing => State.Availability == AudioWaveformAvailability.Loading;
    public TimeSpan? DecodedDuration => State.Availability == AudioWaveformAvailability.Ready ? State.Envelope?.Duration : null;
    public bool HasStatus => _path is not null && State.Availability != AudioWaveformAvailability.Ready;
    public bool CanRetry => !_disposed && _path is not null &&
        State.Availability is AudioWaveformAvailability.Failed or AudioWaveformAvailability.Partial or AudioWaveformAvailability.Unavailable;
    public string StatusMessage => State.Availability switch
    {
        AudioWaveformAvailability.Loading => Localize("AudioWaveform_Loading", "Preparing waveform…"),
        AudioWaveformAvailability.Failed => Localize("AudioWaveform_Failed", "The waveform couldn't be prepared. You can still play and seek through the audio."),
        AudioWaveformAvailability.Partial => Localize("AudioWaveform_Partial", "Some waveform data is unavailable. Audio playback is still available."),
        AudioWaveformAvailability.Unavailable => Localize("AudioWaveform_Unavailable", "Waveform data is unavailable. Audio playback is still available."),
        _ => string.Empty
    };

    public AudioWaveformSessionViewModel(IAudioWaveformSource source, ITaskEnvironment tasks,
        ILogService? log = null, ILocalizationService? localization = null)
    {
        _source = source;
        _tasks = tasks;
        _log = log;
        _localization = localization;
        RetryCommand = new AsyncRelayCommand(RetryAsync, () => CanRetry, AsyncRelayCommandOptions.FlowExceptionsToTaskScheduler);
    }

    /// <summary>Always creates a new generation, including reopening the same path.</summary>
    public Task OpenAsync(string audioPath)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(audioPath);
        CancelPending();
        _path = audioPath;
        State = new(Guid.NewGuid(), AudioWaveformMode.Playback, null, TimeSpan.Zero,
            AudioWaveformMediaState.Loading, AudioWaveformAvailability.Loading);
        return StartPreparationAsync();
    }

    public void ReportMedia(Guid sourceId, TimeSpan? duration, TimeSpan position, AudioWaveformMediaState mediaState)
    {
        if (!_disposed && sourceId == State.SourceId)
        {
            State = State.WithMedia(duration, position, mediaState);
        }
    }

    public void SetTrim(AudioTrimRange? trim) => State = State.WithTrim(trim);

    public Task RetryAsync()
    {
        if (!CanRetry) return Task.CompletedTask;
        CancelPending();
        State = State.WithWaveform(AudioWaveformAvailability.Loading);
        return StartPreparationAsync();
    }

    public void CancelPreparation()
    {
        if (_disposed) return;
        CancelPending();
        if (IsPreparing) State = State.WithWaveform(AudioWaveformAvailability.Unavailable);
    }

    private Task StartPreparationAsync()
    {
        var cancellation = new CancellationTokenSource();
        _pending = cancellation;
        return PrepareAsync(_path!, State.SourceId, _requestVersion, cancellation.Token);
    }

    private async Task PrepareAsync(string path, Guid sourceId, long version, CancellationToken token)
    {
        AudioWaveformEnvelope? envelope = null;
        Exception? failure = null;
        try
        {
            envelope = await _source.PrepareAsync(path, token).ConfigureAwait(false);
            if (envelope is null) throw new InvalidDataException("Waveform preparation returned no result.");
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return;
        }
        catch (Exception exception)
        {
            failure = exception;
        }

        _tasks.TryExecute(() =>
        {
            if (_disposed || version != _requestVersion || sourceId != State.SourceId) return;
            _pending?.Dispose();
            _pending = null;
            if (failure is not null)
            {
                _log?.LogException(failure, "Failed to prepare audio waveform.");
                State = State.WithWaveform(AudioWaveformAvailability.Failed);
            }
            else if (envelope is not { Count: > 0 })
            {
                State = State.WithWaveform(AudioWaveformAvailability.Unavailable);
            }
            else
            {
                State = State.WithWaveform(envelope.IsComplete ? AudioWaveformAvailability.Ready : AudioWaveformAvailability.Partial, envelope);
            }
        });
    }

    private void CancelPending()
    {
        _requestVersion++;
        CancellationTokenSource? cancellation = _pending;
        _pending = null;
        if (cancellation is not null)
        {
            cancellation.Cancel();
            cancellation.Dispose();
        }
    }

    private string Localize(string key, string fallback)
    {
        string? value = _localization?.GetString(key);
        return string.IsNullOrWhiteSpace(value) || value == key ? fallback : value;
    }

    public override void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        CancelPending();
        _path = null;
        State = new(Guid.NewGuid(), AudioWaveformMode.Playback, null, TimeSpan.Zero,
            AudioWaveformMediaState.Unavailable, AudioWaveformAvailability.Unavailable);
        base.Dispose();
    }
}
