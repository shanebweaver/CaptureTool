using CaptureTool.Application.Abstractions.Logging;
using CaptureTool.Domain.Capture;
using CaptureTool.Presentation.Features.RecentCaptures;
using CaptureTool.Presentation.Windows.WinUI.Utils;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using System.Globalization;
using Windows.Storage;
using Windows.Storage.FileProperties;
using Windows.System;

namespace CaptureTool.Presentation.Windows.WinUI.Xaml.Pages;

public sealed partial class HomePage : HomePageBase
{
    private const uint RecentCaptureThumbnailSize = 720;
    private const double RecentCaptureMinimumCompactSlotWidth = 136;
    private const double RecentCaptureMinimumSlotWidth = 176;
    private const double RecentCaptureMinimumSlotHeight = 176;
    private const int RecentCaptureMaximumColumns = 4;

    private readonly ILogService _logService = App.Current.ServiceProvider.GetService<ILogService>();
    private readonly MainWindowDialogCoordinator _dialogs = App.Current.ServiceProvider.GetService<MainWindowDialogCoordinator>();
    private readonly Dictionary<string, BitmapImage> _thumbnailCache = new(StringComparer.OrdinalIgnoreCase);
    private ContentDialog? _activeStoreReviewDialog;
    private bool _storeReviewPromptPending;
    private int _storeReviewPromptGeneration;
    private Microsoft.Windows.ApplicationModel.Resources.ResourceLoader? _resourceLoader;
    private CancellationTokenSource? _clearHistoryPrompt;

    public HomePage()
    {
        InitializeComponent();
        Loaded += HomePage_Loaded;
        Unloaded += (_, _) => SuppressDialogs();
        ViewModel.StoreReviewPromptRequested += ViewModel_StoreReviewPromptRequested;
    }

    private void HomePage_Loaded(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
    {
        if (!UiTests.UiTestLaunchOptions.ScreenshotMode)
            AmbientMotionStoryboard.Begin();
        DispatcherQueue.TryEnqueue(() => UpdateRecentCaptureGridItemSize(RecentCapturesGridView.ActualWidth));

        if (!_storeReviewPromptPending)
        {
            return;
        }

        _storeReviewPromptPending = false;
        _ = ShowStoreReviewPromptAsync();
    }

    private void ViewModel_StoreReviewPromptRequested(object? sender, EventArgs e)
    {
        if (!IsLoaded)
        {
            _storeReviewPromptPending = true;
            return;
        }

        _ = ShowStoreReviewPromptAsync();
    }

    internal void SuppressDialogs()
    {
        _clearHistoryPrompt?.Cancel();
        _storeReviewPromptPending = false;
        _storeReviewPromptGeneration++;

        try
        {
            _activeStoreReviewDialog?.Hide();
        }
        catch (InvalidOperationException)
        {
            // The dialog can finish closing between the null check and Hide.
        }
    }

    public override async Task PrepareForShutdownAsync()
    {
        SuppressDialogs();
        await base.PrepareForShutdownAsync();
    }

    private bool CanClearRecentHistory(bool isLoading) => !isLoading;

    private async void ClearRecentHistoryButton_Click(object sender, RoutedEventArgs e)
    {
        if (_clearHistoryPrompt is not null || !ViewModel.ClearRecentCapturesCommand.CanExecute(null))
        {
            return;
        }

        using var lifetime = new CancellationTokenSource();
        _clearHistoryPrompt = lifetime;
        try
        {
            ContentDialogResult result = await _dialogs.ShowAsync(() => ClearRecentHistoryDialog, lifetime.Token);
            if (result == ContentDialogResult.Primary && !lifetime.IsCancellationRequested &&
                IsLoaded && ViewModel.ClearRecentCapturesCommand.CanExecute(null))
            {
                await ViewModel.ClearRecentCapturesCommand.ExecuteAsync(null);
            }
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception ex)
        {
            _logService.LogException(ex, "Failed to clear recent history.");
        }
        finally
        {
            _clearHistoryPrompt = null;
        }
    }

    private void HomeScrollViewer_ViewChanged(object? sender, ScrollViewerViewChangedEventArgs e)
    {
        const double LoadMoreThreshold = 520;

        if (e.IsIntermediate || HomeScrollViewer.ScrollableHeight <= 0)
        {
            return;
        }

        double distanceToBottom = HomeScrollViewer.ScrollableHeight - HomeScrollViewer.VerticalOffset;
        if (distanceToBottom <= LoadMoreThreshold && ViewModel.LoadMoreRecentCapturesCommand.CanExecute(null))
        {
            _ = ViewModel.LoadMoreRecentCapturesCommand.ExecuteAsync(null);
        }
    }

    private void RecentCapturesGridView_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateRecentCaptureGridItemSize(e.NewSize.Width);
    }

    private bool IsSelectedOption(int selectedIndex, int optionIndex) => selectedIndex == optionIndex;

    private Symbol GetFilterSymbol(int selectedIndex) => selectedIndex switch
    {
        1 => Symbol.Camera,
        2 => Symbol.Video,
        3 => Symbol.Microphone,
        _ => Symbol.Filter,
    };

    private string GetSortToolTip(int selectedIndex)
    {
        (string key, string fallback) = selectedIndex switch
        {
            1 => ("HomePage_SortDateOldest/Text", "Date captured (oldest first)"),
            2 => ("HomePage_SortNameAscending/Text", "File name (A–Z)"),
            3 => ("HomePage_SortNameDescending/Text", "File name (Z–A)"),
            _ => ("HomePage_SortDateNewest/Text", "Date captured (newest first)"),
        };
        string format = WinUIResourceLoader.GetString(ref _resourceLoader, "HomePage_SortCapturesToolTipFormat", "Sort by: {0}");
        return string.Format(CultureInfo.CurrentCulture, format, WinUIResourceLoader.GetString(ref _resourceLoader, key, fallback));
    }

    private string GetFilterToolTip(int selectedIndex)
    {
        (string key, string fallback) = selectedIndex switch
        {
            1 => ("HomePage_FilterImages/Text", "Images"),
            2 => ("HomePage_FilterVideo/Text", "Video"),
            3 => ("HomePage_FilterAudio/Text", "Audio"),
            _ => ("HomePage_FilterAll/Text", "All media"),
        };
        string format = WinUIResourceLoader.GetString(ref _resourceLoader, "HomePage_FilterCapturesToolTipFormat", "Media type: {0}");
        return string.Format(CultureInfo.CurrentCulture, format, WinUIResourceLoader.GetString(ref _resourceLoader, key, fallback));
    }

    private void RecentCaptureSortItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is RadioMenuFlyoutItem { Tag: string tag } && int.TryParse(tag, out int index))
        {
            ViewModel.SelectedSortOrderIndex = index;
        }
    }

    private void RecentCaptureFilterItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is RadioMenuFlyoutItem { Tag: string tag } && int.TryParse(tag, out int index))
        {
            ViewModel.SelectedMediaTypeIndex = index;
        }
    }

    private void UpdateRecentCaptureGridItemSize(double availableWidth)
    {
        if (availableWidth <= 0 || RecentCapturesGridView.ItemsPanelRoot is not ItemsWrapGrid itemsWrapGrid)
        {
            return;
        }

        double usableWidth = Math.Floor(availableWidth);
        int columnCount = Math.Max(1, (int)Math.Floor(usableWidth / RecentCaptureMinimumSlotWidth));
        columnCount = Math.Min(columnCount, RecentCaptureMaximumColumns);

        double itemWidth = Math.Floor(usableWidth / columnCount);
        if (usableWidth < RecentCaptureMinimumCompactSlotWidth)
        {
            itemWidth = usableWidth;
        }
        else
        {
            itemWidth = Math.Max(itemWidth, RecentCaptureMinimumCompactSlotWidth);
        }

        double itemHeight = Math.Max(itemWidth * .94, RecentCaptureMinimumSlotHeight);

        itemsWrapGrid.ItemWidth = itemWidth;
        itemsWrapGrid.ItemHeight = itemHeight;
    }

    private void RecentCapturesGridView_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is RecentCaptureViewModel recentCapture)
        {
            _ = ViewModel.OpenRecentCaptureCommand.ExecuteAsync(recentCapture);
        }
    }

    private void OpenRecentCaptureMenuItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuFlyoutItem { CommandParameter: RecentCaptureViewModel recentCapture })
        {
            _ = ViewModel.OpenRecentCaptureCommand.ExecuteAsync(recentCapture);
        }
    }

    private void RemoveRecentCaptureMenuItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuFlyoutItem { CommandParameter: RecentCaptureViewModel recentCapture })
        {
            _ = ViewModel.RemoveRecentCaptureCommand.ExecuteAsync(recentCapture);
        }
    }

    private void RecentCapturesGridView_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        bool contextMenu = e.Key == VirtualKey.Application || e.Key == VirtualKey.F10 &&
            (Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift) &
                global::Windows.UI.Core.CoreVirtualKeyStates.Down) != 0;
        if (e.Key != VirtualKey.Delete && !contextMenu)
        {
            return;
        }

        DependencyObject? focusedElement = FocusManager.GetFocusedElement(XamlRoot) as DependencyObject;
        while (focusedElement != null && focusedElement != RecentCapturesGridView)
        {
            if (focusedElement is SelectorItem itemContainer
                && RecentCapturesGridView.ItemFromContainer(itemContainer) is RecentCaptureViewModel recentCapture)
            {
                e.Handled = true;
                if (contextMenu)
                {
                    Grid? card = FindDescendant<Grid>(itemContainer, "RecentCaptureCard");
                    if (card != null) card.ContextFlyout?.ShowAt(card);
                }
                else _ = ViewModel.RemoveRecentCaptureCommand.ExecuteAsync(recentCapture);
                return;
            }

            focusedElement = VisualTreeHelper.GetParent(focusedElement);
        }
    }

    private void RecentCapturesGridView_ContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (args.Item is not RecentCaptureViewModel recentCapture || args.ItemContainer is not SelectorItem itemContainer)
        {
            return;
        }

        DispatcherQueue.TryEnqueue(() => _ = LoadRecentCaptureThumbnailAsync(itemContainer, recentCapture));
    }

    private async Task LoadRecentCaptureThumbnailAsync(SelectorItem itemContainer, RecentCaptureViewModel recentCapture)
    {
        Image? previewImage = FindDescendant<Image>(itemContainer, "RecentCapturePreviewImage");
        Grid? fallback = FindDescendant<Grid>(itemContainer, "RecentCaptureFallback");

        if (previewImage == null || fallback == null)
        {
            return;
        }

        previewImage.Opacity = 0;
        previewImage.Source = null;
        fallback.Visibility = Visibility.Visible;
        if (UiTests.UiTestLaunchOptions.ScreenshotMode)
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetHelpText(itemContainer, string.Empty);

        if (!recentCapture.CanLoadThumbnail)
        {
            return;
        }

        try
        {
            BitmapImage? thumbnail = await GetThumbnailImageAsync(
                recentCapture.FilePath,
                recentCapture.CaptureFileType);
            if (thumbnail == null || RecentCapturesGridView.ItemFromContainer(itemContainer) != recentCapture)
            {
                return;
            }

            previewImage.Source = thumbnail;
            previewImage.Opacity = 1;
            fallback.Visibility = Visibility.Collapsed;
            if (UiTests.UiTestLaunchOptions.ScreenshotMode)
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetHelpText(itemContainer, "screenshot:thumbnail-ready");
        }
        catch (Exception ex)
        {
            _logService.LogException(ex, $"Failed to load recent capture thumbnail for '{recentCapture.FilePath}'.");
        }
    }

    private async Task<BitmapImage?> GetThumbnailImageAsync(
        string filePath,
        CaptureFileType captureFileType)
    {
        if (_thumbnailCache.TryGetValue(filePath, out BitmapImage? cachedThumbnail))
        {
            return cachedThumbnail;
        }

        StorageFile file = await StorageFile.GetFileFromPathAsync(filePath);
        BitmapImage? thumbnailImage = captureFileType == CaptureFileType.Image
            ? await LoadImagePreviewAsync(file)
            : await LoadStorageThumbnailAsync(file);

        if (thumbnailImage != null)
        {
            _thumbnailCache[filePath] = thumbnailImage;
        }

        return thumbnailImage;
    }

    private static async Task<BitmapImage> LoadImagePreviewAsync(StorageFile file)
    {
        using var stream = await file.OpenReadAsync();
        BitmapImage previewImage = new()
        {
            DecodePixelWidth = (int)RecentCaptureThumbnailSize
        };
        await previewImage.SetSourceAsync(stream);
        return previewImage;
    }

    private static async Task<BitmapImage?> LoadStorageThumbnailAsync(StorageFile file)
    {
        using var thumbnail = await file.GetThumbnailAsync(
            ThumbnailMode.SingleItem,
            RecentCaptureThumbnailSize,
            ThumbnailOptions.UseCurrentScale);

        if (thumbnail.Size == 0)
        {
            return null;
        }

        BitmapImage thumbnailImage = new();
        await thumbnailImage.SetSourceAsync(thumbnail);
        return thumbnailImage;
    }

    private static T? FindDescendant<T>(DependencyObject parent, string name)
        where T : FrameworkElement
    {
        int childCount = VisualTreeHelper.GetChildrenCount(parent);
        for (int index = 0; index < childCount; index++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(parent, index);
            if (child is T element && element.Name == name)
            {
                return element;
            }

            T? descendant = FindDescendant<T>(child, name);
            if (descendant != null)
            {
                return descendant;
            }
        }

        return null;
    }

    private async Task ShowStoreReviewPromptAsync()
    {
        if (_activeStoreReviewDialog is not null)
        {
            return;
        }

        int promptGeneration = _storeReviewPromptGeneration;
        Microsoft.Windows.ApplicationModel.Resources.ResourceLoader resourceLoader = new();
        Microsoft.UI.Xaml.Controls.ContentDialog dialog = new()
        {
            XamlRoot = XamlRoot,
            Title = resourceLoader.GetString("StoreReviewPrompt_Title"),
            Content = new Microsoft.UI.Xaml.Controls.TextBlock
            {
                Text = resourceLoader.GetString("StoreReviewPrompt_Content"),
                TextWrapping = Microsoft.UI.Xaml.TextWrapping.WrapWholeWords
            },
            PrimaryButtonText = resourceLoader.GetString("StoreReviewPrompt_ReviewButton"),
            SecondaryButtonText = resourceLoader.GetString("StoreReviewPrompt_DontShowAgainButton"),
            CloseButtonText = resourceLoader.GetString("StoreReviewPrompt_RemindLaterButton"),
            Style = Microsoft.UI.Xaml.Application.Current.Resources["DefaultContentDialogStyle"] as Microsoft.UI.Xaml.Style,
            DefaultButton = Microsoft.UI.Xaml.Controls.ContentDialogButton.Primary
        };
        _activeStoreReviewDialog = dialog;

        try
        {
            Microsoft.UI.Xaml.Controls.ContentDialogResult result = await dialog.ShowAsync();
            if (promptGeneration != _storeReviewPromptGeneration)
            {
                return;
            }

            switch (result)
            {
                case Microsoft.UI.Xaml.Controls.ContentDialogResult.Primary:
                    await ViewModel.LeaveStoreReviewCommand.ExecuteAsync(null);
                    break;

                case Microsoft.UI.Xaml.Controls.ContentDialogResult.Secondary:
                    await ViewModel.DisableStoreReviewRemindersCommand.ExecuteAsync(null);
                    break;

                default:
                    await ViewModel.RemindStoreReviewLaterCommand.ExecuteAsync(null);
                    break;
            }
        }
        finally
        {
            _activeStoreReviewDialog = null;
        }
    }
}
