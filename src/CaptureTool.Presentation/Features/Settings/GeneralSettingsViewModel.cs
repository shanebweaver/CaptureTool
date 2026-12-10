using CaptureTool.Application.Abstractions.Localization;
using CaptureTool.Application.Abstractions.Metrics;
using CaptureTool.Application.Abstractions.Settings;
using CaptureTool.Application.Abstractions.Settings.UpdateCaptureWarnBeforeDiscard;
using CaptureTool.Application.Abstractions.Settings.UpdateEditWarnBeforeDiscard;
using CaptureTool.Application.Abstractions.Store;
using CommunityToolkit.Mvvm.Input;

namespace CaptureTool.Presentation.Features.Settings;

public sealed class GeneralSettingsViewModel : SettingsSectionViewModel
{
    private readonly IUpdateCaptureWarnBeforeDiscardUseCase _updateCaptureWarnBeforeDiscardAction;
    private readonly IUpdateEditWarnBeforeDiscardUseCase _updateEditWarnBeforeDiscardAction;
    private readonly ISettingsService _settingsService;
    private readonly IAppMetricsService _appMetricsService;
    private readonly IStoreService _storeService;
    private static readonly string[] CaptureTypePreferences = [
        CaptureTypeSettingValues.Remember,
        CaptureTypeSettingValues.Rectangle,
        CaptureTypeSettingValues.Window,
        CaptureTypeSettingValues.Monitor,
    ];

    public string[] CaptureTypePreferenceLabels { get; }

    public int SelectedCaptureTypePreferenceIndex
    {
        get;
        private set => Set(ref field, value);
    }

    public IAsyncRelayCommand<int> UpdateCaptureTypePreferenceCommand { get; }

    public bool CaptureWarnBeforeDiscard
    {
        get;
        private set => Set(ref field, value);
    }

    public bool EditWarnBeforeDiscard
    {
        get;
        private set => Set(ref field, value);
    }

    public bool StoreReviewRemindersEnabled
    {
        get;
        private set => Set(ref field, value);
    }

    public IAsyncRelayCommand<bool> UpdateCaptureWarnBeforeDiscardCommand { get; }
    public IAsyncRelayCommand<bool> UpdateEditWarnBeforeDiscardCommand { get; }
    public IAsyncRelayCommand<bool> UpdateStoreReviewRemindersEnabledCommand { get; }
    public IAsyncRelayCommand OpenStoreReviewCommand { get; }

    public GeneralSettingsViewModel(
        IUpdateCaptureWarnBeforeDiscardUseCase updateCaptureWarnBeforeDiscardAction,
        IUpdateEditWarnBeforeDiscardUseCase updateEditWarnBeforeDiscardAction,
        ISettingsService settingsService,
        IAppMetricsService appMetricsService,
        IStoreService storeService,
        ILocalizationService localizationService)
    {
        _updateCaptureWarnBeforeDiscardAction = updateCaptureWarnBeforeDiscardAction;
        _updateEditWarnBeforeDiscardAction = updateEditWarnBeforeDiscardAction;
        _settingsService = settingsService;
        _appMetricsService = appMetricsService;
        _storeService = storeService;
        CaptureTypePreferenceLabels = [
            localizationService.GetString("Settings_CaptureType_Remember"),
            localizationService.GetString("CaptureType_Rectangle"),
            localizationService.GetString("CaptureType_Window"),
            localizationService.GetString("Settings_CaptureType_Monitor"),
        ];
        UpdateCaptureTypePreferenceCommand = new AsyncRelayCommand<int>(UpdateCaptureTypePreferenceAsync, AsyncRelayCommandOptions.FlowExceptionsToTaskScheduler);
        UpdateCaptureWarnBeforeDiscardCommand = new AsyncRelayCommand<bool>(UpdateCaptureWarnBeforeDiscardAsync, AsyncRelayCommandOptions.FlowExceptionsToTaskScheduler);
        UpdateEditWarnBeforeDiscardCommand = new AsyncRelayCommand<bool>(UpdateEditWarnBeforeDiscardAsync, AsyncRelayCommandOptions.FlowExceptionsToTaskScheduler);
        OpenStoreReviewCommand = new AsyncRelayCommand(OpenStoreReviewAsync, AsyncRelayCommandOptions.FlowExceptionsToTaskScheduler);
        UpdateStoreReviewRemindersEnabledCommand = new AsyncRelayCommand<bool>(UpdateStoreReviewRemindersEnabledAsync, AsyncRelayCommandOptions.FlowExceptionsToTaskScheduler);
    }

    protected override void RefreshCore()
    {
        CaptureWarnBeforeDiscard = _settingsService.Get(CaptureToolSettings.Settings_Capture_WarnBeforeDiscard);
        EditWarnBeforeDiscard = _settingsService.Get(CaptureToolSettings.Settings_Edit_WarnBeforeDiscard);
        SelectedCaptureTypePreferenceIndex = GetCommittedCaptureTypePreferenceIndex();
        StoreReviewRemindersEnabled = _appMetricsService.StoreReviewRemindersEnabled;
    }

    private int GetCommittedCaptureTypePreferenceIndex()
        => Math.Max(0, Array.IndexOf(CaptureTypePreferences, _settingsService.Get(CaptureToolSettings.Settings_Capture_DefaultType)));

    private async Task UpdateCaptureTypePreferenceAsync(int index)
    {
        if (index < 0 || index >= CaptureTypePreferences.Length || index == SelectedCaptureTypePreferenceIndex)
        {
            return;
        }

        SettingsMutationResult result = await _settingsService.TrySetAndSaveAsync(
            CaptureToolSettings.Settings_Capture_DefaultType,
            CaptureTypePreferences[index],
            CancellationToken.None);
        SelectedCaptureTypePreferenceIndex = result.Succeeded ? index : GetCommittedCaptureTypePreferenceIndex();
    }

    private async Task UpdateCaptureWarnBeforeDiscardAsync(bool value)
    {
        var response = await _updateCaptureWarnBeforeDiscardAction.ExecuteAsync(
            new UpdateCaptureWarnBeforeDiscardRequest(value),
            CancellationToken.None);
        CaptureWarnBeforeDiscard = response.Value?.Succeeded == true
            ? value
            : _settingsService.Get(CaptureToolSettings.Settings_Capture_WarnBeforeDiscard);
    }

    private async Task UpdateEditWarnBeforeDiscardAsync(bool value)
    {
        var response = await _updateEditWarnBeforeDiscardAction.ExecuteAsync(
            new UpdateEditWarnBeforeDiscardRequest(value),
            CancellationToken.None);
        EditWarnBeforeDiscard = response.Value?.Succeeded == true
            ? value
            : _settingsService.Get(CaptureToolSettings.Settings_Edit_WarnBeforeDiscard);
    }

    private async Task UpdateStoreReviewRemindersEnabledAsync(bool value)
    {
        StoreReviewRemindersEnabled = value;
        await _appMetricsService.SetStoreReviewRemindersEnabledAsync(value, CancellationToken.None);
    }

    private async Task OpenStoreReviewAsync()
    {
        await _storeService.LaunchAppReviewAsync(CancellationToken.None);
    }
}
