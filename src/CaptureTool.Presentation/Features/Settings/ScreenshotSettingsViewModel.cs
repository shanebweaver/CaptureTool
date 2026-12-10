using CaptureTool.Application.Abstractions.Settings;
using CaptureTool.Application.Abstractions.Settings.ChangeScreenshotsFolder;
using CaptureTool.Application.Abstractions.Settings.OpenScreenshotsFolder;
using CaptureTool.Application.Abstractions.Settings.UpdateImageAutoCopy;
using CaptureTool.Application.Abstractions.Settings.UpdateImageAutoSave;
using CaptureTool.Application.Abstractions.Settings.UpdateImageCaptureCursor;
using CaptureTool.Application.Abstractions.Storage;
using CommunityToolkit.Mvvm.Input;

namespace CaptureTool.Presentation.Features.Settings;

public sealed class ScreenshotSettingsViewModel : SettingsSectionViewModel
{
    private readonly IUpdateImageAutoCopyUseCase _updateImageAutoCopyAction;
    private readonly IUpdateImageAutoSaveUseCase _updateImageAutoSaveAction;
    private readonly IUpdateImageCaptureCursorUseCase _updateImageCaptureCursorAction;
    private readonly IChangeScreenshotsFolderUseCase _changeScreenshotsFolderAction;
    private readonly IOpenScreenshotsFolderUseCase _openScreenshotsFolderAction;
    private readonly ISettingsService _settingsService;
    private readonly IStorageService _storageService;

    public bool ImageCaptureAutoCopy
    {
        get;
        private set => Set(ref field, value);
    }

    public bool ImageCaptureAutoSave
    {
        get;
        private set => Set(ref field, value);
    }

    public bool ImageCaptureIncludeCursor
    {
        get;
        private set => Set(ref field, value);
    }

    public string ScreenshotsFolderPath
    {
        get;
        private set => Set(ref field, value);
    }

    public IAsyncRelayCommand<bool> UpdateImageCaptureAutoCopyCommand { get; }
    public IAsyncRelayCommand<bool> UpdateImageCaptureAutoSaveCommand { get; }
    public IAsyncRelayCommand<bool> UpdateImageCaptureCursorCommand { get; }
    public IAsyncRelayCommand ChangeScreenshotsFolderCommand { get; }
    public IAsyncRelayCommand OpenScreenshotsFolderCommand { get; }

    public ScreenshotSettingsViewModel(
        IUpdateImageAutoCopyUseCase updateImageAutoCopyAction,
        IUpdateImageAutoSaveUseCase updateImageAutoSaveAction,
        IUpdateImageCaptureCursorUseCase updateImageCaptureCursorAction,
        IChangeScreenshotsFolderUseCase changeScreenshotsFolderAction,
        IOpenScreenshotsFolderUseCase openScreenshotsFolderAction,
        ISettingsService settingsService,
        IStorageService storageService)
    {
        _updateImageAutoCopyAction = updateImageAutoCopyAction;
        _updateImageAutoSaveAction = updateImageAutoSaveAction;
        _updateImageCaptureCursorAction = updateImageCaptureCursorAction;
        _changeScreenshotsFolderAction = changeScreenshotsFolderAction;
        _openScreenshotsFolderAction = openScreenshotsFolderAction;
        _settingsService = settingsService;
        _storageService = storageService;
        ScreenshotsFolderPath = string.Empty;
        ChangeScreenshotsFolderCommand = new AsyncRelayCommand(ChangeScreenshotsFolderAsync, AsyncRelayCommandOptions.FlowExceptionsToTaskScheduler);
        OpenScreenshotsFolderCommand = new AsyncRelayCommand(OpenScreenshotsFolderAsync, AsyncRelayCommandOptions.FlowExceptionsToTaskScheduler);
        UpdateImageCaptureAutoCopyCommand = new AsyncRelayCommand<bool>(UpdateImageCaptureAutoCopyAsync, AsyncRelayCommandOptions.FlowExceptionsToTaskScheduler);
        UpdateImageCaptureAutoSaveCommand = new AsyncRelayCommand<bool>(UpdateImageCaptureAutoSaveAsync, AsyncRelayCommandOptions.FlowExceptionsToTaskScheduler);
        UpdateImageCaptureCursorCommand = new AsyncRelayCommand<bool>(UpdateImageCaptureCursorAsync, AsyncRelayCommandOptions.FlowExceptionsToTaskScheduler);
    }

    protected override void RefreshCore()
    {
        ImageCaptureAutoCopy = _settingsService.Get(CaptureToolSettings.Settings_ImageCapture_AutoCopy);
        ImageCaptureAutoSave = _settingsService.Get(CaptureToolSettings.Settings_ImageCapture_AutoSave);
        ImageCaptureIncludeCursor = _settingsService.Get(CaptureToolSettings.Settings_ImageCapture_IncludeCursor);
        string folder = _settingsService.Get(CaptureToolSettings.Settings_ImageCapture_AutoSaveFolder);
        ScreenshotsFolderPath = string.IsNullOrWhiteSpace(folder)
            ? _storageService.GetSystemDefaultScreenshotsFolderPath()
            : folder;
    }

    private async Task UpdateImageCaptureAutoCopyAsync(bool value)
    {
        var response = await _updateImageAutoCopyAction.ExecuteAsync(
            new UpdateImageAutoCopyRequest(value),
            CancellationToken.None);
        ImageCaptureAutoCopy = response.Value?.Succeeded == true
            ? value
            : _settingsService.Get(CaptureToolSettings.Settings_ImageCapture_AutoCopy);
    }

    private async Task UpdateImageCaptureAutoSaveAsync(bool value)
    {
        var response = await _updateImageAutoSaveAction.ExecuteAsync(
            new UpdateImageAutoSaveRequest(value),
            CancellationToken.None);
        ImageCaptureAutoSave = response.Value?.Succeeded == true
            ? value
            : _settingsService.Get(CaptureToolSettings.Settings_ImageCapture_AutoSave);
    }

    private async Task UpdateImageCaptureCursorAsync(bool value)
    {
        var response = await _updateImageCaptureCursorAction.ExecuteAsync(
            new UpdateImageCaptureCursorRequest(value),
            CancellationToken.None);
        ImageCaptureIncludeCursor = response.Value?.Succeeded == true
            ? value
            : _settingsService.Get(CaptureToolSettings.Settings_ImageCapture_IncludeCursor);
    }

    private async Task ChangeScreenshotsFolderAsync()
    {
        var response = await _changeScreenshotsFolderAction.ExecuteAsync(new ChangeScreenshotsFolderRequest(), CancellationToken.None);
        if (response.Value?.Changed != true)
        {
            return;
        }

        var screenshotsFolder = _settingsService.Get(CaptureToolSettings.Settings_ImageCapture_AutoSaveFolder);
        if (string.IsNullOrWhiteSpace(screenshotsFolder))
        {
            screenshotsFolder = _storageService.GetSystemDefaultScreenshotsFolderPath();
        }
        ScreenshotsFolderPath = screenshotsFolder;
    }

    private async Task OpenScreenshotsFolderAsync()
    {
        await _openScreenshotsFolderAction.ExecuteAsync(new OpenScreenshotsFolderRequest(), CancellationToken.None);
    }
}
