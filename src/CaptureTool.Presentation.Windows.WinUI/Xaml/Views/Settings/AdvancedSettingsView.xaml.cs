using CaptureTool.Presentation.Features.Settings;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace CaptureTool.Presentation.Windows.WinUI.Xaml.Views.Settings;

public sealed partial class AdvancedSettingsView : UserControl
{
    public AdvancedSettingsViewModel ViewModel { get; }

    public AdvancedSettingsView(AdvancedSettingsViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
    }
}
