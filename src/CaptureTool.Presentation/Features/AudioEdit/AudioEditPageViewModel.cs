using CaptureTool.Application.Abstractions.Edit.Audio.CopyAudioFile;
using CaptureTool.Application.Abstractions.Edit.Audio.SaveAudioFile;
using CaptureTool.Application.Abstractions.Edit.External;
using CaptureTool.Application.Abstractions.Files;
using CaptureTool.Application.Abstractions.Localization;
using CaptureTool.Application.Abstractions.Settings.OpenAudioFolder;
using CaptureTool.Application.Abstractions.Storage;
using CaptureTool.Application.Abstractions.Telemetry;
using CaptureTool.Application.Abstractions.UseCases;
using CaptureTool.Domain.FileSystem;
using CaptureTool.Domain.Audio;
using CaptureTool.Presentation.Features.Audio;
using CaptureTool.Presentation.Features.Media;
using CaptureTool.Presentation.ViewModels;
using CommunityToolkit.Mvvm.Input;
using System.Collections.ObjectModel;
using System.ComponentModel;

namespace CaptureTool.Presentation.Features.AudioEdit;

public sealed partial class AudioEditPageViewModel : LoadableViewModelBase<AudioFile>
{
    public string? DetailsSourcePath { get; private set => Set(ref field, value); }
    private AudioFile? _loadedFile;

    public void ApplyCaptureRename(CaptureTool.Application.Abstractions.Capture.Assets.CaptureFileRename rename)
    {
        bool Matches(string? path) => string.Equals(path, rename.OldPath, StringComparison.OrdinalIgnoreCase);
        if (_loadedFile != null)
        {
            if (Matches(_loadedFile.FilePath)) _loadedFile.FilePath = rename.NewPath;
            if (Matches(_loadedFile.PersistentFilePath)) _loadedFile.PersistentFilePath = rename.NewPath;
        }
        if (Matches(AudioPath))
        {
            AudioPath = rename.NewPath;
            WaveformPreparation = Waveform.OpenAsync(rename.NewPath);
            BeginMediaLoading();
        }
        if (Matches(DetailsSourcePath)) DetailsSourcePath = rename.NewPath;
    }


    private const double WaveformMinBarHeight = 0;
    private const double WaveformMaxBarHeight = 132;

    public IAsyncRelayCommand SaveCommand { get; }
    public IAsyncRelayCommand CopyCommand { get; }
    public IAsyncRelayCommand OpenInClipchampCommand { get; }
    public IAsyncRelayCommand OpenAudioFolderCommand { get; }
    public IRelayCommand RetryMediaCommand { get; }

    public string? AudioPath
    {
        get;
        private set => Set(ref field, value);
    }

    public bool IsAudioReady
    {
        get;
        private set => Set(ref field, value);
    }

    public MediaLoadState MediaLoadState
    {
        get;
        private set
        {
            if (Set(ref field, value))
            {
                RaisePropertyChanged(nameof(IsMediaLoading));
                RaisePropertyChanged(nameof(IsMediaReady));
                RaisePropertyChanged(nameof(HasMediaFailure));
                RaisePropertyChanged(nameof(CanRetryMedia));
                RetryMediaCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public MediaFailureCategory? MediaFailureCategory
    {
        get;
        private set => Set(ref field, value);
    }

    public string MediaFailureMessage
    {
        get;
        private set => Set(ref field, value);
    }

    public bool IsMediaLoading => MediaLoadState == MediaLoadState.Loading;
    public bool IsMediaReady => MediaLoadState == MediaLoadState.Ready;
    public bool HasMediaFailure => MediaLoadState == MediaLoadState.Failed;
    public bool CanRetryMedia => HasMediaFailure;

    private readonly ISaveAudioFileUseCase _saveAction;
    private readonly ICopyAudioFileUseCase _copyAction;
    private readonly IOpenExternalEditorUseCase _openExternalEditorAction;
    private readonly IOpenAudioFolderUseCase _openAudioFolderAction;
    public AudioWaveformSessionViewModel Waveform { get; }
    public Task WaveformPreparation { get; private set; } = Task.CompletedTask;
    private AudioWaveformEnvelope? _displayedEnvelope;
    private readonly ILocalizationService? _localizationService;
    private readonly ITelemetryService? _telemetryService;
    private readonly IScratchArtifactStore? _scratchArtifactStore;
    private readonly IFileSystem? _fileSystem;

    public ObservableCollection<AudioWaveformBarViewModel> WaveformBars
    {
        get;
        private set => Set(ref field, value);
    }

    public AudioEditPageViewModel(
        ISaveAudioFileUseCase saveAction,
        ICopyAudioFileUseCase copyAction,
        IOpenExternalEditorUseCase openExternalEditorAction,
        IOpenAudioFolderUseCase openAudioFolderAction,
        AudioWaveformSessionViewModel waveform,
        ITelemetryService? telemetryService = null,
        ILocalizationService? localizationService = null,
        IScratchArtifactStore? scratchArtifactStore = null,
        IFileSystem? fileSystem = null)
    {
        _saveAction = saveAction;
        _copyAction = copyAction;
        _openExternalEditorAction = openExternalEditorAction;
        _openAudioFolderAction = openAudioFolderAction;
        Waveform = waveform;
        Waveform.PropertyChanged += Waveform_PropertyChanged;
        _telemetryService = telemetryService;
        _localizationService = localizationService;
        _scratchArtifactStore = scratchArtifactStore;
        _fileSystem = fileSystem;

        SaveCommand = new AsyncRelayCommand(SaveAsync, AsyncRelayCommandOptions.FlowExceptionsToTaskScheduler);
        CopyCommand = new AsyncRelayCommand(CopyAsync, AsyncRelayCommandOptions.FlowExceptionsToTaskScheduler);
        OpenInClipchampCommand = new AsyncRelayCommand(OpenInClipchampAsync, AsyncRelayCommandOptions.FlowExceptionsToTaskScheduler);
        OpenAudioFolderCommand = new AsyncRelayCommand(OpenAudioFolderAsync, AsyncRelayCommandOptions.FlowExceptionsToTaskScheduler);
        RetryMediaCommand = new RelayCommand(RetryMedia, () => CanRetryMedia);

        IsAudioReady = false;
        MediaLoadState = MediaLoadState.Loading;
        MediaFailureMessage = string.Empty;
        WaveformBars = [];
        ResetWaveform();
    }

    public override void Dispose()
    {
        Waveform.PropertyChanged -= Waveform_PropertyChanged;
        Waveform.Dispose();
        if (!string.IsNullOrWhiteSpace(AudioPath))
        {
            _scratchArtifactStore?.DeleteArtifact(AudioPath);
        }

        AudioPath = null;
        base.Dispose();
    }

    public override void Load(AudioFile audio)
    {
        ThrowIfNotReadyToLoad();
        MediaWorkingCopy.RestoreIfMissing(audio, audio.PersistentFilePath, _fileSystem, _scratchArtifactStore);
        _loadedFile = audio;
        StartLoading();

        AudioPath = audio.FilePath;
        DetailsSourcePath = audio.PersistentFilePath ?? audio.FilePath;
        ResetWaveform();
        WaveformPreparation = Waveform.OpenAsync(audio.FilePath);
        IsAudioReady = true;
        BeginMediaLoading();

        base.Load(audio);
        TrackEditorOpened();
    }

    public void ReportMediaOpened(TimeSpan? duration = null, TimeSpan? position = null, bool isPlaying = false)
    {
        Waveform.ReportMedia(Waveform.State.SourceId, duration, position ?? TimeSpan.Zero,
            isPlaying ? AudioWaveformMediaState.Playing : AudioWaveformMediaState.Ready);
        MediaFailureCategory = null;
        MediaFailureMessage = string.Empty;
        MediaLoadState = MediaLoadState.Ready;
    }

    public void ReportMediaFailed(MediaFailureCategory category)
    {
        Waveform.ReportMedia(Waveform.State.SourceId, Waveform.State.Duration, Waveform.State.Position, AudioWaveformMediaState.Failed);
        MediaFailureCategory = category;
        MediaFailureMessage = GetMediaFailureMessage(category);
        MediaLoadState = MediaLoadState.Failed;
    }

    private void RetryMedia()
    {
        if (!CanRetryMedia)
        {
            return;
        }

        BeginMediaLoading();
    }

    private void BeginMediaLoading()
    {
        Waveform.ReportMedia(Waveform.State.SourceId, null, TimeSpan.Zero, AudioWaveformMediaState.Loading);
        MediaFailureCategory = null;
        MediaFailureMessage = string.Empty;
        MediaLoadState = MediaLoadState.Loading;
    }

    private string GetMediaFailureMessage(MediaFailureCategory category)
    {
        string resourceKey = category switch
        {
            global::CaptureTool.Presentation.Features.Media.MediaFailureCategory.FileUnavailable => "MediaFailure_FileUnavailable",
            global::CaptureTool.Presentation.Features.Media.MediaFailureCategory.Unsupported => "MediaFailure_Unsupported",
            _ => "MediaFailure_Playback"
        };

        string? localized = _localizationService?.GetString(resourceKey);
        return string.IsNullOrWhiteSpace(localized) ? resourceKey : localized;
    }

    public void ReloadMedia()
    {
        BeginMediaLoading();
        if (Waveform.CanRetry) WaveformPreparation = Waveform.RetryAsync();
    }

    private void Waveform_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(AudioWaveformSessionViewModel.State) ||
            ReferenceEquals(_displayedEnvelope, Waveform.State.Envelope)) return;
        _displayedEnvelope = Waveform.State.Envelope;
        // Compatibility projection for the existing ItemsRepeater. The shared
        // control will consume the timed envelope directly in the next UI layer.
        SetWaveformLevels(_displayedEnvelope is { } envelope
            ? Enumerable.Range(0, envelope.Count).Select(index => envelope[index].Peak).ToArray()
            : []);
    }

    public void SetWaveformLevels(IReadOnlyList<double> levels)
    {
        ObservableCollection<AudioWaveformBarViewModel> bars = [];

        foreach (double level in levels)
        {
            double clampedLevel = Math.Clamp(level, 0, 1);
            double height = GetWaveformBarHeight(clampedLevel);
            bars.Add(new AudioWaveformBarViewModel(height, level: clampedLevel));
        }

        WaveformBars = bars;
    }

    private static double GetWaveformBarHeight(double level)
    {
        double clampedLevel = Math.Clamp(level, 0, 1);
        return WaveformMinBarHeight + (clampedLevel * (WaveformMaxBarHeight - WaveformMinBarHeight));
    }

    private void ResetWaveform()
    {
        WaveformBars = [];
    }

    private async Task SaveAsync()
    {
        if (string.IsNullOrEmpty(AudioPath))
        {
            return;
        }

        var response = await _saveAction.ExecuteAsync(
            new SaveAudioFileRequest(AudioPath, DetailsSourcePath),
            CancellationToken.None);
        TrackOutput(
            "save",
            response?.Result ?? UseCaseResult.Failed,
            response?.Value?.Saved == true);
    }

    private async Task CopyAsync()
    {
        if (string.IsNullOrEmpty(AudioPath))
        {
            return;
        }

        var response = await _copyAction.ExecuteAsync(
            new CopyAudioFileRequest(AudioPath),
            CancellationToken.None);
        TrackOutput(
            "copy",
            response?.Result ?? UseCaseResult.Failed,
            response?.Value?.Copied == true);
    }

    private async Task OpenAudioFolderAsync()
    {
        await _openAudioFolderAction.ExecuteAsync(new OpenAudioFolderRequest(), CancellationToken.None);
    }

    private async Task OpenInClipchampAsync()
    {
        if (string.IsNullOrEmpty(AudioPath))
        {
            return;
        }

        var response = await _openExternalEditorAction.ExecuteAsync(
            new OpenExternalEditorRequest(AudioPath, ExternalMediaEditor.Clipchamp),
            CancellationToken.None);
        TrackOutput(
            "open_external_editor",
            response?.Result ?? UseCaseResult.Failed,
            response?.Value?.Opened == true);
    }

    private void TrackEditorOpened()
    {
        _telemetryService?.TrackEvent(
            TelemetryEvents.EditorOpened,
            new Dictionary<string, object?>
            {
                [TelemetryProperties.MediaType] = "audio"
            });
    }

    private void TrackOutput(string operation, UseCaseResult result, bool completed)
    {
        _telemetryService?.TrackEvent(
            TelemetryEvents.OutputCompleted,
            new Dictionary<string, object?>
            {
                [TelemetryProperties.Operation] = operation,
                [TelemetryProperties.MediaType] = "audio",
                [TelemetryProperties.Outcome] = result == UseCaseResult.Cancelled
                    ? TelemetryOutcomes.Canceled
                    : result == UseCaseResult.Succeeded && completed
                        ? TelemetryOutcomes.Succeeded
                        : TelemetryOutcomes.Failed,
                [TelemetryProperties.Source] = "audio_editor"
            });
    }
}
