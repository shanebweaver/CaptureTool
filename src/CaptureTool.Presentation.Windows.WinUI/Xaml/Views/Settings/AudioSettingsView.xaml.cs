using CaptureTool.Presentation.Features.Settings;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace CaptureTool.Presentation.Windows.WinUI.Xaml.Views.Settings;

public sealed partial class AudioSettingsView : UserControl
{
    public AudioSettingsViewModel ViewModel { get; }

    public AudioSettingsView(AudioSettingsViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
    }

    private async void AudioFormatComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is ComboBox control)
        {
            await SettingsControlHandlers.UpdateSelectionAsync(control, ViewModel,
                () => ViewModel.SelectedAudioFormatIndex, ViewModel.UpdateAudioFormatCommand);
        }
    }

    private async void AudioDefaultLocalAudioToggleSwitch_Toggled(object sender, RoutedEventArgs e)
    {
        if (sender is ToggleSwitch toggle)
        {
            await SettingsControlHandlers.UpdateToggleAsync(toggle, ViewModel,
                () => ViewModel.AudioCaptureDefaultLocalAudio, ViewModel.UpdateAudioCaptureDefaultLocalAudioCommand);
        }
    }

    private async void AudioAutoCopyToggleSwitch_Toggled(object sender, RoutedEventArgs e)
    {
        if (sender is ToggleSwitch toggle)
        {
            await SettingsControlHandlers.UpdateToggleAsync(toggle, ViewModel,
                () => ViewModel.AudioCaptureAutoCopy, ViewModel.UpdateAudioCaptureAutoCopyCommand);
        }
    }

    private async void AudioAutoSaveToggleSwitch_Toggled(object sender, RoutedEventArgs e)
    {
        if (sender is ToggleSwitch toggle)
        {
            await SettingsControlHandlers.UpdateToggleAsync(toggle, ViewModel,
                () => ViewModel.AudioCaptureAutoSave, ViewModel.UpdateAudioCaptureAutoSaveCommand);
        }
    }
}
