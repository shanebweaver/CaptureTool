using CaptureTool.Application.Abstractions.Settings;
using CaptureTool.Application.Abstractions.Telemetry;
using CommunityToolkit.Mvvm.Input;

namespace CaptureTool.Presentation.Features.Settings;

public sealed class PrivacySettingsViewModel : SettingsSectionViewModel
{
    private readonly ISettingsService _settingsService;
    private readonly ITelemetryConsentService? _telemetryConsentService;

    public bool OptionalUsageDataEnabled
    {
        get;
        private set => Set(ref field, value);
    }

    public IAsyncRelayCommand<bool> UpdateOptionalUsageDataEnabledCommand { get; }

    public CaptureMemoryViewModel CaptureMemory { get; }

    public PrivacySettingsViewModel(
        ISettingsService settingsService,
        ITelemetryConsentService? telemetryConsentService,
        CaptureMemoryViewModel captureMemory)
    {
        _settingsService = settingsService;
        _telemetryConsentService = telemetryConsentService;
        CaptureMemory = captureMemory;
        UpdateOptionalUsageDataEnabledCommand = new AsyncRelayCommand<bool>(UpdateOptionalUsageDataEnabledAsync, AsyncRelayCommandOptions.FlowExceptionsToTaskScheduler);
    }

    protected override void RefreshCore()
    {
        OptionalUsageDataEnabled =
            TelemetryConsentSettingValues.Parse(
                _settingsService.Get(CaptureToolSettings.Settings_TelemetryConsent)) ==
            TelemetryConsentState.Granted;
    }

    private async Task UpdateOptionalUsageDataEnabledAsync(bool value)
    {
        TelemetryConsentState state = value
            ? TelemetryConsentState.Granted
            : TelemetryConsentState.Denied;
        SettingsMutationResult result = await _settingsService.TrySetAndSaveAsync(
            CaptureToolSettings.Settings_TelemetryConsent,
            TelemetryConsentSettingValues.Serialize(state),
            CancellationToken.None);
        if (!result.Succeeded)
        {
            OptionalUsageDataEnabled =
                TelemetryConsentSettingValues.Parse(
                    _settingsService.Get(CaptureToolSettings.Settings_TelemetryConsent)) ==
                TelemetryConsentState.Granted;
            return;
        }

        OptionalUsageDataEnabled = value;
        _telemetryConsentService?.SetState(state);
    }
}
