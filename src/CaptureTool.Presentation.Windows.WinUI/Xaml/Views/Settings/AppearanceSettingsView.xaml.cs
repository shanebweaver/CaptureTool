using CaptureTool.Presentation.Features.Settings;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace CaptureTool.Presentation.Windows.WinUI.Xaml.Views.Settings;

public sealed partial class AppearanceSettingsView : UserControl
{
    public AppearanceSettingsViewModel ViewModel { get; }

    public AppearanceSettingsView(AppearanceSettingsViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
#if DEBUG
        LocalizationSection.Visibility = Visibility.Visible;
#endif
    }

    private async void AppThemeRadioButtons_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (IsLoaded && sender is RadioButtons control && !ViewModel.IsRefreshing && control.IsEnabled &&
            control.SelectedIndex >= 0 && control.SelectedIndex != ViewModel.SelectedAppThemeIndex)
        {
            control.IsEnabled = false;
            try
            {
                await ViewModel.UpdateAppThemeCommand.ExecuteAsync(control.SelectedIndex);
            }
            finally
            {
                control.SelectedIndex = ViewModel.SelectedAppThemeIndex;
                control.IsEnabled = true;
            }
        }
    }

    private async void AppLanguageRadioButtons_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (IsLoaded && sender is RadioButtons control && !ViewModel.IsRefreshing && control.IsEnabled &&
            control.SelectedIndex >= 0 && control.SelectedIndex != ViewModel.SelectedAppLanguageIndex)
        {
            control.IsEnabled = false;
            try
            {
                await ViewModel.UpdateAppLanguageCommand.ExecuteAsync(control.SelectedIndex);
            }
            finally
            {
                control.SelectedIndex = ViewModel.SelectedAppLanguageIndex;
                control.IsEnabled = true;
            }
        }
    }
}
