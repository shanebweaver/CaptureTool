using CaptureTool.Presentation.Features.Settings;
using CaptureTool.Presentation.Windows.WinUI.Xaml.Views.Settings;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace CaptureTool.Presentation.Windows.WinUI.Xaml.Pages;

public sealed partial class SettingsPage : SettingsPageBase
{
    private readonly Dictionary<SettingsSection, FrameworkElement> _sectionViews = [];

    public SettingsPage()
    {
        InitializeComponent();
        Loaded += SettingsPage_Loaded;
        Unloaded += SettingsPage_Unloaded;
    }

    private async void SettingsPage_Loaded(object sender, RoutedEventArgs e)
    {
        SettingsNavigation.Header = (SettingsNavigation.SelectedItem as NavigationViewItem)?.Content;
        ShowSection(ViewModel.SelectedSection);
        SettingsAmbientMotionStoryboard.Begin();
        await ViewModel.Privacy.CaptureMemory.RefreshAsync();
    }

    private void SettingsPage_Unloaded(object sender, RoutedEventArgs e)
    {
        SettingsAmbientMotionStoryboard.Stop();
    }

    private void SettingsNavigation_ItemInvoked(NavigationView sender, NavigationViewItemInvokedEventArgs args)
    {
        // Invoking the current item also dismisses an overlaid pane.
        if (sender.DisplayMode != NavigationViewDisplayMode.Expanded)
        {
            sender.IsPaneOpen = false;
        }
    }

    private void SettingsNavigation_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (args.SelectedItem is NavigationViewItem { Tag: string tag } item &&
            Enum.TryParse(tag, out SettingsSection section))
        {
            // Minimal mode places the menu button in the header row. Supplying
            // a header keeps it out of the section's scrollable content.
            sender.Header = item.Content;
            ViewModel.SelectedSection = section;
            if (IsLoaded)
            {
                ShowSection(section);
            }
        }
    }

    private void ShowSection(SettingsSection section)
    {
        if (!_sectionViews.TryGetValue(section, out FrameworkElement? view))
        {
            view = section switch
            {
                SettingsSection.General => new GeneralSettingsView(ViewModel.General),
                SettingsSection.Screenshots => new ScreenshotSettingsView(ViewModel.Screenshots),
                SettingsSection.Video => new VideoSettingsView(ViewModel.Video),
                SettingsSection.Audio => new AudioSettingsView(ViewModel.Audio),
                SettingsSection.Appearance => new AppearanceSettingsView(ViewModel.Appearance),
                SettingsSection.Privacy => new PrivacySettingsView(ViewModel.Privacy),
                SettingsSection.Advanced => new AdvancedSettingsView(ViewModel.Advanced),
                _ => throw new ArgumentOutOfRangeException(nameof(section)),
            };
            _sectionViews.Add(section, view);
        }

        SectionContent.Content = view;
        if (SettingsNavigation.DisplayMode != NavigationViewDisplayMode.Expanded)
        {
            SettingsNavigation.IsPaneOpen = false;
        }
    }
}
