using Microsoft.UI.Xaml;
using System.Windows.Input;

namespace CaptureTool.Presentation.Windows.WinUI.Xaml.Controls;

public sealed partial class AudioTrimToolbar : UserControlBase
{
    public static readonly DependencyProperty ResetTrimCommandProperty = DependencyProperty.Register(
        nameof(ResetTrimCommand),
        typeof(ICommand),
        typeof(AudioTrimToolbar),
        new PropertyMetadata(null, OnResetTrimCommandChanged));

    public AudioTrimToolbar()
    {
        InitializeComponent();
    }

    public ICommand? ResetTrimCommand
    {
        get => Get<ICommand?>(ResetTrimCommandProperty);
        set => Set(ResetTrimCommandProperty, value);
    }

    private static void OnResetTrimCommandChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
    {
        ((AudioTrimToolbar)sender).RaisePropertyChanged(nameof(ResetTrimCommand));
    }
}
