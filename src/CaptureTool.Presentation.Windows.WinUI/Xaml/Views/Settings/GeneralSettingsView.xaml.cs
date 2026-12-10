using CaptureTool.Presentation.Features.Settings;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace CaptureTool.Presentation.Windows.WinUI.Xaml.Views.Settings;

public sealed partial class GeneralSettingsView : UserControl
{
    public GeneralSettingsViewModel ViewModel { get; }

    public GeneralSettingsView(GeneralSettingsViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
    }

    private async void CaptureWarnBeforeDiscardToggleSwitch_Toggled(object sender, RoutedEventArgs e)
    {
        if (sender is ToggleSwitch toggle)
        {
            await SettingsControlHandlers.UpdateToggleAsync(toggle, ViewModel,
                () => ViewModel.CaptureWarnBeforeDiscard, ViewModel.UpdateCaptureWarnBeforeDiscardCommand);
        }
    }

    private async void EditWarnBeforeDiscardToggleSwitch_Toggled(object sender, RoutedEventArgs e)
    {
        if (sender is ToggleSwitch toggle)
        {
            await SettingsControlHandlers.UpdateToggleAsync(toggle, ViewModel,
                () => ViewModel.EditWarnBeforeDiscard, ViewModel.UpdateEditWarnBeforeDiscardCommand);
        }
    }

    private async void StoreReviewRemindersToggleSwitch_Toggled(object sender, RoutedEventArgs e)
    {
        if (sender is ToggleSwitch toggle)
        {
            await SettingsControlHandlers.UpdateToggleAsync(toggle, ViewModel,
                () => ViewModel.StoreReviewRemindersEnabled, ViewModel.UpdateStoreReviewRemindersEnabledCommand);
        }
    }

    private async void CaptureTypePreferenceComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (IsLoaded && sender is ComboBox control && !ViewModel.IsRefreshing && control.IsEnabled &&
            control.SelectedIndex >= 0 && control.SelectedIndex != ViewModel.SelectedCaptureTypePreferenceIndex)
        {
            control.IsEnabled = false;
            try
            {
                await ViewModel.UpdateCaptureTypePreferenceCommand.ExecuteAsync(control.SelectedIndex);
            }
            finally
            {
                control.SelectedIndex = ViewModel.SelectedCaptureTypePreferenceIndex;
                control.IsEnabled = true;
            }
        }
    }
}
