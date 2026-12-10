using CaptureTool.Presentation.Features.Settings;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Xaml.Controls;

namespace CaptureTool.Presentation.Windows.WinUI.Xaml.Views.Settings;

internal static class SettingsControlHandlers
{
    public static async Task UpdateToggleAsync(
        ToggleSwitch toggle,
        SettingsSectionViewModel viewModel,
        Func<bool> committedValue,
        IAsyncRelayCommand<bool> command)
    {
        if (!toggle.IsLoaded || viewModel.IsRefreshing || !toggle.IsEnabled || toggle.IsOn == committedValue())
        {
            return;
        }

        toggle.IsEnabled = false;
        try
        {
            await command.ExecuteAsync(toggle.IsOn);
        }
        finally
        {
            // A failed save may leave the view-model value unchanged, so explicitly
            // reconcile the control even when no PropertyChanged event was raised.
            toggle.IsOn = committedValue();
            toggle.IsEnabled = true;
        }
    }
}
