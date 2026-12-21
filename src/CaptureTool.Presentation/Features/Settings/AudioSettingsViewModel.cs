using CaptureTool.Application.Abstractions.Settings;
using CaptureTool.Application.Abstractions.Settings.ChangeAudioFolder;
using CaptureTool.Application.Abstractions.Settings.OpenAudioFolder;
using CaptureTool.Application.Abstractions.Settings.UpdateAudioCaptureAutoCopy;
using CaptureTool.Application.Abstractions.Settings.UpdateAudioCaptureAutoSave;
using CaptureTool.Application.Abstractions.Settings.UpdateAudioCaptureDefaultFormat;
using CaptureTool.Application.Abstractions.Settings.UpdateAudioCaptureDefaultLocalAudio;
using CaptureTool.Application.Abstractions.Storage;
using CaptureTool.Domain.Capture;
using CommunityToolkit.Mvvm.Input;

namespace CaptureTool.Presentation.Features.Settings;

public sealed class AudioSettingsViewModel : SettingsSectionViewModel
{
    private readonly IUpdateAudioCaptureAutoCopyUseCase _updateAudioCaptureAutoCopyAction;
    private readonly IUpdateAudioCaptureAutoSaveUseCase _updateAudioCaptureAutoSaveAction;
    private readonly IUpdateAudioCaptureDefaultFormatUseCase _updateAudioFormatAction;
    private readonly IUpdateAudioCaptureDefaultLocalAudioUseCase _updateAudioCaptureDefaultLocalAudioAction;
    private readonly IChangeAudioFolderUseCase _changeAudioFolderAction;
    private readonly IOpenAudioFolderUseCase _openAudioFolderAction;
    private readonly ISettingsService _settingsService;
    private readonly IStorageService _storageService;

    public int SelectedAudioFormatIndex
    {
        get;
        private set => Set(ref field, value);
    }

    public bool AudioCaptureAutoCopy
    {
        get;
        private set => Set(ref field, value);
    }

    public bool AudioCaptureAutoSave
    {
        get;
        private set => Set(ref field, value);
    }

    public bool AudioCaptureDefaultLocalAudio
    {
        get;
        private set => Set(ref field, value);
    }

    public string AudioFolderPath
    {
        get;
        private set => Set(ref field, value);
    }

    public IAsyncRelayCommand<bool> UpdateAudioCaptureAutoCopyCommand { get; }
    public IAsyncRelayCommand<bool> UpdateAudioCaptureAutoSaveCommand { get; }
    public IAsyncRelayCommand<int> UpdateAudioFormatCommand { get; }
    public IAsyncRelayCommand<bool> UpdateAudioCaptureDefaultLocalAudioCommand { get; }
    public IAsyncRelayCommand ChangeAudioFolderCommand { get; }
    public IAsyncRelayCommand OpenAudioFolderCommand { get; }

    public AudioSettingsViewModel(
        IUpdateAudioCaptureAutoCopyUseCase updateAudioCaptureAutoCopyAction,
        IUpdateAudioCaptureAutoSaveUseCase updateAudioCaptureAutoSaveAction,
        IUpdateAudioCaptureDefaultFormatUseCase updateAudioFormatAction,
        IUpdateAudioCaptureDefaultLocalAudioUseCase updateAudioCaptureDefaultLocalAudioAction,
        IChangeAudioFolderUseCase changeAudioFolderAction,
        IOpenAudioFolderUseCase openAudioFolderAction,
        ISettingsService settingsService,
        IStorageService storageService)
    {
        _updateAudioCaptureAutoCopyAction = updateAudioCaptureAutoCopyAction;
        _updateAudioCaptureAutoSaveAction = updateAudioCaptureAutoSaveAction;
        _updateAudioFormatAction = updateAudioFormatAction;
        _updateAudioCaptureDefaultLocalAudioAction = updateAudioCaptureDefaultLocalAudioAction;
        _changeAudioFolderAction = changeAudioFolderAction;
        _openAudioFolderAction = openAudioFolderAction;
        _settingsService = settingsService;
        _storageService = storageService;
        AudioFolderPath = string.Empty;
        ChangeAudioFolderCommand = new AsyncRelayCommand(ChangeAudioFolderAsync, AsyncRelayCommandOptions.FlowExceptionsToTaskScheduler);
        OpenAudioFolderCommand = new AsyncRelayCommand(OpenAudioFolderAsync, AsyncRelayCommandOptions.FlowExceptionsToTaskScheduler);
        UpdateAudioCaptureAutoCopyCommand = new AsyncRelayCommand<bool>(UpdateAudioCaptureAutoCopyAsync, AsyncRelayCommandOptions.FlowExceptionsToTaskScheduler);
        UpdateAudioCaptureAutoSaveCommand = new AsyncRelayCommand<bool>(UpdateAudioCaptureAutoSaveAsync, AsyncRelayCommandOptions.FlowExceptionsToTaskScheduler);
        UpdateAudioFormatCommand = new AsyncRelayCommand<int>(UpdateAudioFormatAsync, AsyncRelayCommandOptions.FlowExceptionsToTaskScheduler);
        UpdateAudioCaptureDefaultLocalAudioCommand = new AsyncRelayCommand<bool>(UpdateAudioCaptureDefaultLocalAudioAsync, AsyncRelayCommandOptions.FlowExceptionsToTaskScheduler);
    }

    protected override void RefreshCore()
    {
        AudioCaptureAutoCopy = _settingsService.Get(CaptureToolSettings.Settings_AudioCapture_AutoCopy);
        AudioCaptureAutoSave = _settingsService.Get(CaptureToolSettings.Settings_AudioCapture_AutoSave);
        SelectedAudioFormatIndex = GetCommittedAudioFormatIndex();
        AudioCaptureDefaultLocalAudio = _settingsService.Get(CaptureToolSettings.Settings_AudioCapture_DefaultLocalAudioEnabled);
        string folder = _settingsService.Get(CaptureToolSettings.Settings_AudioCapture_AutoSaveFolder);
        AudioFolderPath = string.IsNullOrWhiteSpace(folder)
            ? _storageService.GetSystemDefaultMusicFolderPath()
            : folder;
    }

    private async Task UpdateAudioCaptureAutoCopyAsync(bool value)
    {
        var response = await _updateAudioCaptureAutoCopyAction.ExecuteAsync(
            new UpdateAudioCaptureAutoCopyRequest(value),
            CancellationToken.None);
        AudioCaptureAutoCopy = response.Value?.Succeeded == true
            ? value
            : _settingsService.Get(CaptureToolSettings.Settings_AudioCapture_AutoCopy);
    }

    private int GetCommittedAudioFormatIndex()
        => _settingsService.GetDefaultAudioFormat() == AudioFileFormat.Mp3 ? 1 : 0;

    private async Task UpdateAudioFormatAsync(int index)
    {
        if (index is not (0 or 1) || index == SelectedAudioFormatIndex)
        {
            return;
        }

        var format = index == 1 ? AudioFileFormat.Mp3 : AudioFileFormat.Wav;
        var response = await _updateAudioFormatAction.ExecuteAsync(new(format), CancellationToken.None);
        SelectedAudioFormatIndex = response.Value?.Succeeded == true ? index : GetCommittedAudioFormatIndex();
    }

    private async Task UpdateAudioCaptureAutoSaveAsync(bool value)
    {
        var response = await _updateAudioCaptureAutoSaveAction.ExecuteAsync(
            new UpdateAudioCaptureAutoSaveRequest(value),
            CancellationToken.None);
        AudioCaptureAutoSave = response.Value?.Succeeded == true
            ? value
            : _settingsService.Get(CaptureToolSettings.Settings_AudioCapture_AutoSave);
    }

    private async Task UpdateAudioCaptureDefaultLocalAudioAsync(bool value)
    {
        var response = await _updateAudioCaptureDefaultLocalAudioAction.ExecuteAsync(
            new UpdateAudioCaptureDefaultLocalAudioRequest(value),
            CancellationToken.None);
        AudioCaptureDefaultLocalAudio = response.Value?.Succeeded == true
            ? value
            : _settingsService.Get(CaptureToolSettings.Settings_AudioCapture_DefaultLocalAudioEnabled);
    }

    private async Task ChangeAudioFolderAsync()
    {
        var response = await _changeAudioFolderAction.ExecuteAsync(new ChangeAudioFolderRequest(), CancellationToken.None);
        if (response.Value?.Changed != true)
        {
            return;
        }

        string audioFolder = _settingsService.Get(CaptureToolSettings.Settings_AudioCapture_AutoSaveFolder);
        if (string.IsNullOrWhiteSpace(audioFolder))
        {
            audioFolder = _storageService.GetSystemDefaultMusicFolderPath();
        }
        AudioFolderPath = audioFolder;
    }

    private async Task OpenAudioFolderAsync()
    {
        await _openAudioFolderAction.ExecuteAsync(new OpenAudioFolderRequest(), CancellationToken.None);
    }
}
