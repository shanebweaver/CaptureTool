using CaptureTool.Presentation.Features.Settings;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace CaptureTool.Presentation.Windows.WinUI.Xaml.Views.Settings;

public sealed partial class ScreenshotSettingsView : UserControl
{
    public ScreenshotSettingsViewModel ViewModel { get; }

    public ScreenshotSettingsView(ScreenshotSettingsViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
    }

    private async void ImageCaptureCursorToggleSwitch_Toggled(object sender, RoutedEventArgs e)
    {
        if (sender is ToggleSwitch toggle)
        {
            await SettingsControlHandlers.UpdateToggleAsync(toggle, ViewModel,
                () => ViewModel.ImageCaptureIncludeCursor, ViewModel.UpdateImageCaptureCursorCommand);
        }
    }

    private async void ImageAutoCopyToggleSwitch_Toggled(object sender, RoutedEventArgs e)
    {
        if (sender is ToggleSwitch toggle)
        {
            await SettingsControlHandlers.UpdateToggleAsync(toggle, ViewModel,
                () => ViewModel.ImageCaptureAutoCopy, ViewModel.UpdateImageCaptureAutoCopyCommand);
        }
    }

    private async void ImageAutoSaveToggleSwitch_Toggled(object sender, RoutedEventArgs e)
    {
        if (sender is ToggleSwitch toggle)
        {
            await SettingsControlHandlers.UpdateToggleAsync(toggle, ViewModel,
                () => ViewModel.ImageCaptureAutoSave, ViewModel.UpdateImageCaptureAutoSaveCommand);
        }
    }
}
