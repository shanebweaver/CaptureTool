using CaptureTool.Application.Abstractions.Settings.ClearTempFiles;
using CaptureTool.Application.Abstractions.Settings.OpenTempFolder;
using CaptureTool.Application.Abstractions.Settings.RestoreDefaults;
using CaptureTool.Application.Abstractions.Storage;
using CommunityToolkit.Mvvm.Input;

namespace CaptureTool.Presentation.Features.Settings;

public sealed class AdvancedSettingsViewModel : SettingsSectionViewModel
{
    private readonly IOpenTempFolderUseCase _openTempFolderAction;
    private readonly IClearTempFilesUseCase _clearTempFilesAction;
    private readonly IRestoreDefaultsUseCase _restoreDefaultsAction;
    private readonly IStorageService _storageService;

    public string TemporaryFilesFolderPath
    {
        get;
        private set => Set(ref field, value);
    }

    public IAsyncRelayCommand OpenTemporaryFilesFolderCommand { get; }
    public IAsyncRelayCommand ClearTemporaryFilesCommand { get; }
    public IAsyncRelayCommand RestoreDefaultSettingsCommand { get; }

    public event EventHandler? DefaultsRestored;

    public AdvancedSettingsViewModel(
        IOpenTempFolderUseCase openTempFolderAction,
        IClearTempFilesUseCase clearTempFilesAction,
        IRestoreDefaultsUseCase restoreDefaultsAction,
        IStorageService storageService)
    {
        _openTempFolderAction = openTempFolderAction;
        _clearTempFilesAction = clearTempFilesAction;
        _restoreDefaultsAction = restoreDefaultsAction;
        _storageService = storageService;
        TemporaryFilesFolderPath = string.Empty;
        OpenTemporaryFilesFolderCommand = new AsyncRelayCommand(OpenTemporaryFilesFolderAsync, AsyncRelayCommandOptions.FlowExceptionsToTaskScheduler);
        ClearTemporaryFilesCommand = new AsyncRelayCommand(ClearTemporaryFilesAsync, AsyncRelayCommandOptions.FlowExceptionsToTaskScheduler);
        RestoreDefaultSettingsCommand = new AsyncRelayCommand(RestoreDefaultSettingsAsync, AsyncRelayCommandOptions.FlowExceptionsToTaskScheduler);
    }

    protected override void RefreshCore()
    {
        TemporaryFilesFolderPath = _storageService.GetApplicationScratchFolderPath();
    }

    private async Task OpenTemporaryFilesFolderAsync()
    {
        await _openTempFolderAction.ExecuteAsync(new OpenTempFolderRequest(), CancellationToken.None);
    }

    private async Task ClearTemporaryFilesAsync()
    {
        await _clearTempFilesAction.ExecuteAsync(new ClearTempFilesRequest(), CancellationToken.None);
    }

    private async Task RestoreDefaultSettingsAsync()
    {
        var response = await _restoreDefaultsAction.ExecuteAsync(
            new RestoreDefaultsRequest(), CancellationToken.None);
        if (response.Value?.Succeeded == true)
        {
            DefaultsRestored?.Invoke(this, EventArgs.Empty);
        }
    }
}
