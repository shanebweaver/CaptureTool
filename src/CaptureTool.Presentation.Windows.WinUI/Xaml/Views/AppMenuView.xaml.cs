using CaptureTool.Application.Abstractions.Localization;
using CaptureTool.Application.Abstractions.Logging;
using CaptureTool.Domain.Capture;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Storage;
using Windows.Storage.FileProperties;

namespace CaptureTool.Presentation.Windows.WinUI.Xaml.Views;

public sealed partial class AppMenuView : AppMenuViewBase
{
    private const uint RecentCaptureThumbnailSize = 32;
    private readonly ILogService _logService = App.Current.ServiceProvider.GetService<ILogService>();
    private readonly ILocalizationService _localization = App.Current.ServiceProvider.GetService<ILocalizationService>();

    public AppMenuView()
    {
        InitializeComponent();
        Loaded += AppMenuView_Loaded;
        Unloaded += AppMenuView_Unloaded;
    }

    private void AppMenuView_Unloaded(object sender, RoutedEventArgs e)
    {
        ViewModel.RecentCapturesUpdated -= ViewModel_RecentCapturesUpdated;
    }

    private void ViewModel_RecentCapturesUpdated(object? sender, EventArgs e)
    {
        ReloadRecentCapturesMenu();
    }

    private void AppMenuView_Loaded(object sender, RoutedEventArgs e)
    {
        ViewModel.RecentCapturesUpdated += ViewModel_RecentCapturesUpdated;
        ReloadRecentCapturesMenu();
    }

    private void ReloadRecentCapturesMenu()
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            if (ViewModel.IsLoaded)
            {
                RecentCapturesSubMenu.Items.Clear();

                if (!ViewModel.RecentCaptures.Any())
                {
                    RecentCapturesSubMenu.Items.Add(new MenuFlyoutItem()
                    {
                        Text = _localization.GetString("AppMenu_NoRecentCaptures"),
                        IsEnabled = false
                    });
                    return;
                }

                foreach (var recentCapture in ViewModel.RecentCaptures)
                {
                    MenuFlyoutItem recentCaptureItem = new()
                    {
                        Icon = CreateFallbackIcon(recentCapture.CaptureFileType),
                        Text = recentCapture.FileName,
                        Command = ViewModel.OpenRecentCaptureCommand,
                        CommandParameter = recentCapture
                    };
                    ToolTipService.SetToolTip(recentCaptureItem, recentCapture.FileName);

                    RecentCapturesSubMenu.Items.Add(recentCaptureItem);

                    if (CanLoadRecentCaptureThumbnail(recentCapture.CaptureFileType))
                    {
                        _ = LoadRecentCaptureThumbnailAsync(recentCapture.FilePath, recentCaptureItem);
                    }
                }
            }
        });
    }

    private async Task LoadRecentCaptureThumbnailAsync(
        string filePath,
        MenuFlyoutItem recentCaptureItem)
    {
        // The item already has a fallback. Never touch its XAML after unload.
        try
        {
            StorageFile file = await StorageFile.GetFileFromPathAsync(filePath);
            if (!ViewModel.IsLoaded) return;
            using var thumbnail = await file.GetThumbnailAsync(
                ThumbnailMode.SingleItem,
                RecentCaptureThumbnailSize,
                ThumbnailOptions.UseCurrentScale);

            if (!ViewModel.IsLoaded || thumbnail.Size == 0)
            {
                return;
            }

            BitmapImage thumbnailImage = new();
            await thumbnailImage.SetSourceAsync(thumbnail);
            if (!ViewModel.IsLoaded) return;
            recentCaptureItem.Icon = new ImageIcon
            {
                Width = RecentCaptureThumbnailSize,
                Height = RecentCaptureThumbnailSize,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Source = thumbnailImage
            };
        }
        catch (Exception ex)
        {
            if (!ViewModel.IsLoaded) return;
            _logService.LogException(ex, $"Failed to load recent capture thumbnail for '{filePath}'.");
        }
    }

    private static bool CanLoadRecentCaptureThumbnail(CaptureFileType fileType)
    {
        return fileType is CaptureFileType.Image or CaptureFileType.Video;
    }

    private static FontIcon CreateFallbackIcon(CaptureFileType fileType)
    {
        string iconGlyph = fileType switch
        {
            CaptureFileType.Image => "\uE722", // Image icon
            CaptureFileType.Video => "\uE714", // Video icon
            CaptureFileType.Audio => "\uE720", // Microphone icon
            _ => "\uE7C3" // Generic file icon
        };

        return new FontIcon
        {
            Width = RecentCaptureThumbnailSize,
            Height = RecentCaptureThumbnailSize,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Glyph = iconGlyph
        };
    }
}
