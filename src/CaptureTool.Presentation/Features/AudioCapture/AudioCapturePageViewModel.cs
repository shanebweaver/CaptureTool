using CaptureTool.Application.Abstractions.Audio;
using CaptureTool.Application.Abstractions.Capture;
using CaptureTool.Application.Abstractions.Capture.Audio.CancelAudioCapture;
using CaptureTool.Application.Abstractions.Capture.Audio.MuteAudioCapture;
using CaptureTool.Application.Abstractions.Capture.Audio.PauseAudioCapture;
using CaptureTool.Application.Abstractions.Capture.Audio.SelectAudioCaptureInputSource;
using CaptureTool.Application.Abstractions.Capture.Audio.StartAudioCapture;
using CaptureTool.Application.Abstractions.Capture.Audio.StopAudioCapture;
using CaptureTool.Application.Abstractions.Capture.Audio.ToggleLocalAudioCapture;
using CaptureTool.Application.Abstractions.Localization;
using CaptureTool.Application.Abstractions.TaskEnvironment;
using CaptureTool.Domain.Capture;
using CaptureTool.Presentation.Features.Audio;
using CaptureTool.Presentation.Shared.Commands;
using CaptureTool.Presentation.ViewModels;
using CommunityToolkit.Mvvm.Input;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Timers;
using Timer = System.Timers.Timer;

namespace CaptureTool.Presentation.Features.AudioCapture;

public sealed partial class AudioCapturePageViewModel : ViewModelBase
{
    private const string StopCaptureFailedMessageResourceKey = "AudioCapture_StopCaptureFailedMessage";
    private const string StopCaptureFailedMessageFallback = "Recording couldn't be finalized. Try recording again.";
    private static readonly TimeSpan WaveformUpdateInterval = TimeSpan.FromMilliseconds(50);
    public IRelayCommand StartCommand { get; }
    public IRelayCommand StopCommand { get; }
    public IRelayCommand CancelCommand { get; }
    public IRelayCommand PauseCommand { get; }
    public IRelayCommand MuteCommand { get; }
    public IRelayCommand ToggleDesktopAudioCommand { get; }

    public bool CanStartRecording
    {
        get;
        private set => Set(ref field, value);
    }

    public bool IsRecording
    {
        get;
        private set => Set(ref field, value);
    }

    public bool IsPaused
    {
        get;
        private set => Set(ref field, value);
    }

    public bool IsFinalizing { get; private set => Set(ref field, value); }
    public bool CanControlRecording => IsRecording && !IsFinalizing;
    public AudioCaptureWaveformSessionViewModel Waveform { get; }
    public string CaptureStatusText { get; private set => Set(ref field, value); } = string.Empty;
    public string WaveformNoticeText
    {
        get;
        private set { if (Set(ref field, value)) RaisePropertyChanged(nameof(HasWaveformNotice)); }
    } = string.Empty;
    public bool HasWaveformNotice => WaveformNoticeText.Length > 0;
    public string PauseResumeLabel { get; private set => Set(ref field, value); } = string.Empty;
    public string PauseResumeHelpText { get; private set => Set(ref field, value); } = string.Empty;

    public bool IsMuted
    {
        get;
        private set => Set(ref field, value);
    }

    public bool IsDesktopAudioEnabled
    {
        get;
        private set => Set(ref field, value);
    }

    public string CaptureErrorMessage
    {
        get;
        private set
        {
            if (Set(ref field, value))
            {
                RaisePropertyChanged(nameof(HasCaptureError));
            }
        }
    } = string.Empty;

    public bool HasCaptureError => !string.IsNullOrWhiteSpace(CaptureErrorMessage);

    public TimeSpan CaptureTime => Waveform.State.Position;

    private readonly IAudioCaptureState _audioCaptureState;
    private readonly IAudioInputDetectionService _audioInputDetectionService;
    private readonly IMuteAudioCaptureUseCase _muteCommand;
    private readonly ISelectAudioCaptureInputSourceUseCase _selectAudioInputSourceCommand;
    private readonly ITaskEnvironment _taskEnvironment;
    private readonly ILocalizationService _localizationService;
    private const string DefaultAudioInputSuffix = " (Default)";
    private Timer? _timer;
    private long _stateRevision;
    private volatile bool _disposed;

    public ObservableCollection<AudioInputSource> AudioInputSources { get; }
    public IRelayCommand DismissCaptureErrorCommand { get; }

    public AudioInputSource? SelectedAudioInputSource
    {
        get;
        private set => Set(ref field, value);
    }

    public int SelectedAudioInputSourceIndex
    {
        get;
        private set => Set(ref field, value);
    }

    public bool IsAudioInputSelectionAvailable
    {
        get;
        private set => Set(ref field, value);
    }

    public AudioCapturePageViewModel(
        IAudioCaptureState audioCaptureState,
        IAudioInputDetectionService audioInputDetectionService,
        IStartAudioCaptureUseCase startAction,
        IStopAudioCaptureUseCase stopAction,
        ICancelAudioCaptureUseCase cancelAction,
        IPauseAudioCaptureUseCase pauseAction,
        IMuteAudioCaptureUseCase muteAction,
        ISelectAudioCaptureInputSourceUseCase selectAudioInputSourceAction,
        IToggleLocalAudioCaptureUseCase toggleDesktopAudioAction,
        ITaskEnvironment taskEnvironment,
        ILocalizationService localizationService)
    {
        _audioCaptureState = audioCaptureState;
        _audioInputDetectionService = audioInputDetectionService;
        _muteCommand = muteAction;
        _selectAudioInputSourceCommand = selectAudioInputSourceAction;
        _taskEnvironment = taskEnvironment;
        _localizationService = localizationService;
        Waveform = new(taskEnvironment);
        Waveform.PropertyChanged += OnWaveformChanged;
        RefreshWaveformPresentation();
        SelectedAudioInputSourceIndex = -1;
        AudioInputSources = [];

        StartCommand = startAction.ToRelayCommand(() => new StartAudioCaptureRequest());
        StopCommand = stopAction.ToRelayCommand(() => new StopAudioCaptureRequest());
        CancelCommand = cancelAction.ToRelayCommand(() => new CancelAudioCaptureRequest());
        PauseCommand = pauseAction.ToRelayCommand(() => new PauseAudioCaptureRequest());
        MuteCommand = muteAction.ToRelayCommand(() => new MuteAudioCaptureRequest());
        ToggleDesktopAudioCommand = toggleDesktopAudioAction.ToRelayCommand(() => new ToggleLocalAudioCaptureRequest());
        DismissCaptureErrorCommand = new RelayCommand(DismissCaptureError);

        // Subscribe to service events for state synchronization
        _audioCaptureState.CaptureStateChanged += OnCaptureStateChanged;
        _audioCaptureState.MutedStateChanged += OnMutedStateChanged;
        _audioCaptureState.DesktopAudioStateChanged += OnDesktopAudioStateChanged;
        _audioCaptureState.AudioInputSourceChanged += OnAudioInputSourceChanged;
        _audioCaptureState.AudioFramesCaptured += OnAudioFramesCaptured;
        _audioInputDetectionService.AudioInputSourcesChanged += OnAudioInputSourcesChanged;

        // Initialize state from service
        RefreshAudioCaptureStateProperties();
        if (_audioCaptureState.SessionId is { } sessionId)
            OnCaptureStateChanged(this, new(_audioCaptureState.CaptureState, SessionId: sessionId));
        StartAudioInputDetection();
    }

    private void RefreshAudioCaptureStateProperties()
    {
        CanStartRecording = !_audioCaptureState.IsRecording;
        IsRecording = _audioCaptureState.IsRecording;
        IsPaused = _audioCaptureState.IsPaused;
        IsFinalizing = _audioCaptureState.CaptureState == AudioCaptureState.Finalizing;
        RaisePropertyChanged(nameof(CanControlRecording));
        IsMuted = _audioCaptureState.IsMuted;
        IsDesktopAudioEnabled = _audioCaptureState.IsDesktopAudioEnabled;
    }

    private void OnCaptureStateChanged(object? sender, AudioCaptureStateChange value)
    {
        if (_disposed || value.SessionId == Guid.Empty) return;
        // Establish/transition aggregation synchronously, before Start/Resume can
        // deliver buffers. Only the immutable snapshot and page flags are dispatched.
        switch (value.State)
        {
            case AudioCaptureState.Recording:
                if (Waveform.SourceId != value.SessionId) Waveform.Start(value.SessionId);
                else Waveform.Resume(value.SessionId);
                break;
            case AudioCaptureState.Paused:
                Waveform.Pause(value.SessionId);
                break;
            case AudioCaptureState.Finalizing:
                Waveform.BeginFinalization(value.SessionId);
                break;
            case AudioCaptureState.Stopped:
                if (Waveform.SourceId != value.SessionId) return;
                if (value.Failure is not null) Waveform.FailCapture(value.SessionId);
                else Waveform.Cancel(value.SessionId);
                break;
        }
        long revision = Interlocked.Increment(ref _stateRevision);
        _taskEnvironment.TryExecute(() =>
        {
            if (_disposed || revision != Volatile.Read(ref _stateRevision)) return;
            ApplyCaptureState(value.State);

            if (value.Failure is not null)
            {
                ShowCaptureError();
            }
            else if (value.State == AudioCaptureState.Recording)
            {
                DismissCaptureError();
            }
        });
    }

    private void ShowCaptureError()
    {
        string message;
        try
        {
            message = _localizationService.GetString(StopCaptureFailedMessageResourceKey);
        }
        catch (Exception)
        {
            message = string.Empty;
        }

        CaptureErrorMessage = string.IsNullOrWhiteSpace(message)
            ? StopCaptureFailedMessageFallback
            : message;
    }

    private void DismissCaptureError()
    {
        CaptureErrorMessage = string.Empty;
    }

    private void OnMutedStateChanged(object? sender, bool value)
    {
        _taskEnvironment.TryExecute(() =>
        {
            IsMuted = value;
        });
    }

    private void OnDesktopAudioStateChanged(object? sender, bool value)
    {
        _taskEnvironment.TryExecute(() =>
        {
            IsDesktopAudioEnabled = value;
        });
    }

    private void OnAudioInputSourceChanged(object? sender, string? sourceId)
    {
        _taskEnvironment.TryExecute(() => ApplySelectedAudioInputSource(sourceId));
    }

    private void OnAudioFramesCaptured(object? sender, AudioCaptureFrameBlock block)
        => Waveform.Append(block.SessionId, block.Frames);

    private void OnWaveformChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(AudioCaptureWaveformSessionViewModel.State))
        {
            RaisePropertyChanged(nameof(CaptureTime));
            RefreshWaveformPresentation();
        }
    }

    private void RefreshWaveformPresentation()
    {
        var state = Waveform.State;
        var (key, fallback) = state.MediaState switch
        {
            AudioWaveformMediaState.Recording => ("AudioCapture_StatusRecording", "Recording"),
            AudioWaveformMediaState.Paused => ("AudioCapture_StatusPaused", "Recording paused"),
            AudioWaveformMediaState.Finalizing => ("AudioCapture_StatusFinalizing", "Finalizing recording…"),
            AudioWaveformMediaState.Failed => ("AudioCapture_StatusFailed", "Recording failed"),
            _ => ("AudioCapture_StatusReady", "Ready to record")
        };
        CaptureStatusText = Localize(key, fallback);
        bool active = state.MediaState is AudioWaveformMediaState.Recording or AudioWaveformMediaState.Paused or AudioWaveformMediaState.Finalizing;
        WaveformNoticeText = !active ? string.Empty
            : Waveform.HasMissingWaveformData
                ? state.Availability == AudioWaveformAvailability.Partial
                    ? Localize("AudioCapture_WaveformPartial", "Some waveform data is unavailable. Recorded audio is unaffected.")
                    : Localize("AudioCapture_WaveformUnavailable", "The waveform is unavailable. Recorded audio is unaffected.")
                : state.Availability == AudioWaveformAvailability.Loading
                    ? Localize("AudioWaveform_Loading", "Preparing waveform…") : string.Empty;
        bool paused = state.MediaState == AudioWaveformMediaState.Paused;
        PauseResumeLabel = paused ? Localize("AudioCapture_ResumeAction", "Resume") : Localize("AudioCapture_PauseAction", "Pause");
        PauseResumeHelpText = paused ? Localize("AudioCapture_ResumeActionHelp", "Resume recording") : Localize("AudioCapture_PauseActionHelp", "Pause recording");
    }

    private string Localize(string key, string fallback)
    {
        string? text = _localizationService.GetString(key);
        return string.IsNullOrWhiteSpace(text) ? fallback : text;
    }
    private void OnAudioInputSourcesChanged(object? sender, AudioInputSourcesChangedEventArgs e)
    {
        _taskEnvironment.TryExecute(() =>
        {
            UpdateAudioInputSources(e.Sources);
        });
    }

    private void StartAudioInputDetection()
    {
        try
        {
            _audioInputDetectionService.StartWatching();
            _ = RefreshAudioInputSourcesAsync();
        }
        catch (Exception)
        {
            AudioInputSources.Clear();
            SelectedAudioInputSource = null;
            SelectedAudioInputSourceIndex = -1;
            IsAudioInputSelectionAvailable = false;
        }
    }

    private async Task RefreshAudioInputSourcesAsync()
    {
        IReadOnlyList<AudioInputSource> sources = await _audioInputDetectionService.GetAudioInputSourcesAsync(CancellationToken.None);

        _taskEnvironment.TryExecute(() =>
        {
            UpdateAudioInputSources(sources);
        });
    }

    private void UpdateAudioInputSources(IReadOnlyList<AudioInputSource> sources)
    {
        string? selectedAudioInputSourceId = SelectedAudioInputSource?.Id;
        AudioInputSources.Clear();
        foreach (AudioInputSource source in sources)
        {
            AudioInputSources.Add(GetDisplayAudioInputSource(source));
        }

        IsAudioInputSelectionAvailable = AudioInputSources.Count > 0;

        if (!IsAudioInputSelectionAvailable)
        {
            ApplySelectedAudioInputSource(null);
            _ = RequestAudioInputSourceSelectionAsync(null);
            return;
        }

        ApplySelectedAudioInputSource(_audioCaptureState.SelectedAudioInputSourceId);
        AudioInputSource sourceToSelect = GetAudioInputSourceToSelect(selectedAudioInputSourceId);
        _ = RequestAudioInputSourceSelectionAsync(sourceToSelect.Id);
    }

    private AudioInputSource GetAudioInputSourceToSelect(string? selectedAudioInputSourceId)
    {
        return
            AudioInputSources.FirstOrDefault(source => string.Equals(source.Id, selectedAudioInputSourceId, StringComparison.OrdinalIgnoreCase)) ??
            AudioInputSources.FirstOrDefault(source => source.IsDefault) ??
            AudioInputSources[0];
    }

    private static AudioInputSource GetDisplayAudioInputSource(AudioInputSource source)
    {
        if (!source.IsDefault || source.DisplayName.EndsWith(DefaultAudioInputSuffix, StringComparison.OrdinalIgnoreCase))
        {
            return source;
        }

        return source with { DisplayName = $"{source.DisplayName}{DefaultAudioInputSuffix}" };
    }

    private void SetAudioInputMuted(bool isMuted)
    {
        if (IsMuted == isMuted)
        {
            return;
        }

        _ = _muteCommand.ExecuteAsync(new MuteAudioCaptureRequest(), CancellationToken.None);
    }

    private async Task RequestAudioInputSourceSelectionAsync(string? sourceId)
    {
        await _selectAudioInputSourceCommand.ExecuteAsync(
            new SelectAudioCaptureInputSourceRequest(sourceId),
            CancellationToken.None);
    }

    [RelayCommand]
    private async Task SelectAudioInputSourceAsync(AudioInputSource? source)
    {
        if (source == null)
        {
            return;
        }

        bool isAvailable = AudioInputSources.Any(input => string.Equals(input.Id, source.Id, StringComparison.OrdinalIgnoreCase));
        if (isAvailable)
        {
            await RequestAudioInputSourceSelectionAsync(source.Id);
            return;
        }

        await RefreshAudioInputSourcesAsync();
    }

    private void ApplySelectedAudioInputSource(string? sourceId)
    {
        SelectedAudioInputSource = AudioInputSources.FirstOrDefault(source =>
            string.Equals(source.Id, sourceId, StringComparison.OrdinalIgnoreCase));
        SelectedAudioInputSourceIndex = SelectedAudioInputSource is null
            ? -1
            : AudioInputSources.IndexOf(SelectedAudioInputSource);
    }

    private void ApplyCaptureState(AudioCaptureState value)
    {
        RefreshAudioCaptureStateProperties();
        if (value == AudioCaptureState.Recording) StartTimer();
        else StopTimer();
    }

    private void StartTimer()
    {
        if (_timer is null)
        {
            _timer = new Timer(WaveformUpdateInterval.TotalMilliseconds) { AutoReset = true };
            _timer.Elapsed += Timer_Elapsed;
        }
        _timer.Start();
    }

    private void StopTimer() => _timer?.Stop();

    private void Timer_Elapsed(object? sender, ElapsedEventArgs e)
        => Waveform.RequestPublication(Waveform.SourceId);
    public override void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Waveform.PropertyChanged -= OnWaveformChanged;
        Waveform.Dispose();
        _audioCaptureState.CaptureStateChanged -= OnCaptureStateChanged;
        _audioCaptureState.MutedStateChanged -= OnMutedStateChanged;
        _audioCaptureState.DesktopAudioStateChanged -= OnDesktopAudioStateChanged;
        _audioCaptureState.AudioInputSourceChanged -= OnAudioInputSourceChanged;

        _audioCaptureState.AudioFramesCaptured -= OnAudioFramesCaptured;
        _audioInputDetectionService.AudioInputSourcesChanged -= OnAudioInputSourcesChanged;

        try
        {
            _audioInputDetectionService.StopWatching();
        }
        catch (Exception)
        {
            // The page can still close if the platform watcher is already gone.
        }

        StopTimer();
        if (_timer != null)
        {
            _timer.Elapsed -= Timer_Elapsed;
            _timer.Dispose();
            _timer = null;
        }

        base.Dispose();
    }
}
