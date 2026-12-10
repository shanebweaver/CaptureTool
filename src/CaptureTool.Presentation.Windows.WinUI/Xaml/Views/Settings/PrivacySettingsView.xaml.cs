using CaptureTool.Presentation.Features.Settings;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace CaptureTool.Presentation.Windows.WinUI.Xaml.Views.Settings;

public sealed partial class PrivacySettingsView : UserControl
{
    public PrivacySettingsViewModel ViewModel { get; }

    public PrivacySettingsView(PrivacySettingsViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
    }

    private async void OptionalUsageDataToggleSwitch_Toggled(object sender, RoutedEventArgs e)
    {
        if (sender is ToggleSwitch toggle)
        {
            await SettingsControlHandlers.UpdateToggleAsync(toggle, ViewModel,
                () => ViewModel.OptionalUsageDataEnabled, ViewModel.UpdateOptionalUsageDataEnabledCommand);
        }
    }

    private async void CaptureMemoryConsent_Click(object sender, RoutedEventArgs e)
    {
        if (sender is CheckBox checkbox)
        {
            checkbox.IsEnabled = false;
            try
            {
                await ViewModel.CaptureMemory.SetConsentCommand.ExecuteAsync(checkbox.IsChecked == true);
            }
            finally
            {
                checkbox.IsChecked = ViewModel.CaptureMemory.ConsentGranted;
                checkbox.IsEnabled = true;
            }
        }
    }
}
