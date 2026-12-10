using CaptureTool.Presentation.Features.Settings;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace CaptureTool.Presentation.Windows.WinUI.Xaml.Views.Settings;

public sealed partial class VideoSettingsView : UserControl
{
    public VideoSettingsViewModel ViewModel { get; }

    public VideoSettingsView(VideoSettingsViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
    }

    private async void VideoDefaultLocalAudioToggleSwitch_Toggled(object sender, RoutedEventArgs e)
    {
        if (sender is ToggleSwitch toggle)
        {
            await SettingsControlHandlers.UpdateToggleAsync(toggle, ViewModel,
                () => ViewModel.VideoCaptureDefaultLocalAudio, ViewModel.UpdateVideoCaptureDefaultLocalAudioCommand);
        }
    }

    private async void VideoAutoCopyToggleSwitch_Toggled(object sender, RoutedEventArgs e)
    {
        if (sender is ToggleSwitch toggle)
        {
            await SettingsControlHandlers.UpdateToggleAsync(toggle, ViewModel,
                () => ViewModel.VideoCaptureAutoCopy, ViewModel.UpdateVideoCaptureAutoCopyCommand);
        }
    }

    private async void VideoAutoSaveToggleSwitch_Toggled(object sender, RoutedEventArgs e)
    {
        if (sender is ToggleSwitch toggle)
        {
            await SettingsControlHandlers.UpdateToggleAsync(toggle, ViewModel,
                () => ViewModel.VideoCaptureAutoSave, ViewModel.UpdateVideoCaptureAutoSaveCommand);
        }
    }
}
