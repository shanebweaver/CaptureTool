using CaptureTool.Presentation.Features.Settings;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Xaml.Controls;

namespace CaptureTool.Presentation.Windows.WinUI.Xaml.Views.Settings;

internal static class SettingsControlHandlers
{
    public static async Task UpdateSelectionAsync(
        ComboBox control,
        SettingsSectionViewModel viewModel,
        Func<int> committedIndex,
        IAsyncRelayCommand<int> command)
    {
        int selected = control.SelectedIndex;
        if (!control.IsLoaded || viewModel.IsRefreshing || !control.IsEnabled ||
            selected < 0 || selected == committedIndex())
        {
            return;
        }

        control.IsEnabled = false;
        try
        {
            await command.ExecuteAsync(selected);
        }
        finally
        {
            // A rejected edit does not raise PropertyChanged when the saved index is unchanged.
            control.SelectedIndex = committedIndex();
            control.IsEnabled = true;
        }
    }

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
