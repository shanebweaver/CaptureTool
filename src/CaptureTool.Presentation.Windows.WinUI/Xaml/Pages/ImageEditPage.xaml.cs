using CaptureTool.Application.Abstractions.Localization;
using CaptureTool.Domain.Edit.Drawable;
using CaptureTool.Domain.Edit.Operations;
using CaptureTool.Presentation.Loading;
using CaptureTool.Presentation.Windows.WinUI.Xaml.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using System.ComponentModel;
using System.Drawing;
using Point = global::Windows.Foundation.Point;

namespace CaptureTool.Presentation.Windows.WinUI.Xaml.Pages;

public sealed partial class ImageEditPage : ImageEditPageBase
{
    private MenuFlyout? _imageContextMenu;
    private MenuFlyout? _shapeContextMenu;
    private MenuFlyoutItem? _saveMenuItem;
    private MenuFlyoutItem? _copyMenuItem;
    private MenuFlyoutItem? _shareMenuItem;
    private MenuFlyoutItem? _undoMenuItem;
    private MenuFlyoutItem? _redoMenuItem;
    private readonly Dictionary<FrameworkElement, Storyboard> _toolbarAnimations = [];

    private const int ToolbarFadeDurationMilliseconds = 130;
    private const int ToolbarSlideDurationMilliseconds = 160;
    private const double ToolbarHiddenOffset = -8;

    public override async Task PrepareForShutdownAsync()
    {
        DetachEventHandlers();
        Bindings.StopTracking();
        foreach (Storyboard animation in _toolbarAnimations.Values) animation.Stop();
        _toolbarAnimations.Clear();
        // Cancellation alone does not mean inference has finished. Keep the UI
        // dispatcher alive until every editor operation has left its finally.
        try
        {
            await ViewModel.StopOperationsAsync();
        }
        finally
        {
            try
            {
                await base.PrepareForShutdownAsync();
            }
            finally
            {
                await ImageCanvas.PrepareForShutdownAsync();
            }
        }
    }

    public ImageEditPage()
    {
        InitializeComponent();
        DetailsHost.ToggleControl = DetailsToggle;
        DetailsHost.ActivateMode = ViewModel.ExitEditMode;
        DetailsHost.EditorText = ViewModel.EditorText;
        DetailsHost.FileRenamed = ViewModel.ApplyCaptureRename;
        DetailsHost.Navigate = passage => ViewModel.IsLoaded &&
            ImageCanvas.ShowCapturePassage(passage);
        DetailsHost.ClearLocation = () => ImageCanvas.ShowCapturePassage(null);
        DetailsHost.TextOverlayChanged = ImageCanvas.SetCaptureTextOverlay;
        ImageCanvas.TextOverlayVisibilityChanged += visible => TextOverlayMarker.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        InitializeContextMenus();
        InitializeToolbarHosts();
        ViewModel.LoadStateChanged += ViewModel_LoadStateChanged;
        ViewModel.InvalidateCanvasRequested += ViewModel_InvalidateCanvasRequested;
        ViewModel.RedrawCanvasRequested += ViewModel_RedrawCanvasRequested;
        ViewModel.ReloadCanvasResourcesRequested += ViewModel_ReloadCanvasResourcesRequested;
        ViewModel.ForceZoomAndCenterRequested += ViewModel_ForceZoomAndCenterRequested;
        ViewModel.PropertyChanged += ViewModel_PropertyChanged;
        ImageCanvas.ZoomFactorChanged += ImageCanvas_ZoomFactorChanged;
        ImageCanvas.ImageContextMenuRequested += ImageCanvas_ImageContextMenuRequested;
        ImageCanvas.ShapeContextMenuRequested += ImageCanvas_ShapeContextMenuRequested;
    }

    protected override void OnNavigatedFrom(Microsoft.UI.Xaml.Navigation.NavigationEventArgs e)
    {
        DetachEventHandlers();
        base.OnNavigatedFrom(e);
    }

    private void DetachEventHandlers()
    {
        ViewModel.LoadStateChanged -= ViewModel_LoadStateChanged;
        ViewModel.InvalidateCanvasRequested -= ViewModel_InvalidateCanvasRequested;
        ViewModel.RedrawCanvasRequested -= ViewModel_RedrawCanvasRequested;
        ViewModel.ReloadCanvasResourcesRequested -= ViewModel_ReloadCanvasResourcesRequested;
        ViewModel.ForceZoomAndCenterRequested -= ViewModel_ForceZoomAndCenterRequested;
        ViewModel.PropertyChanged -= ViewModel_PropertyChanged;
        ImageCanvas.ZoomFactorChanged -= ImageCanvas_ZoomFactorChanged;
        ImageCanvas.ShapeDrawn -= ImageCanvas_ShapeDrawn;
        ImageCanvas.ShapeDeleted -= ImageCanvas_ShapeDeleted;
        ImageCanvas.ShapeModified -= ImageCanvas_ShapeModified;
        ImageCanvas.ImageContextMenuRequested -= ImageCanvas_ImageContextMenuRequested;
        ImageCanvas.ShapeContextMenuRequested -= ImageCanvas_ShapeContextMenuRequested;
        ImageCanvas.ForegroundExtractionRequested -= ImageCanvas_ForegroundExtractionRequested;
        ImageCanvas.ObjectEraseRequested -= ImageCanvas_ObjectEraseRequested;
        ImageCanvas.ObjectExtractionRequested -= ImageCanvas_ObjectExtractionRequested;
    }

    private void InitializeContextMenus()
    {
        var localization = App.Current.ServiceProvider.GetService<ILocalizationService>();
        _imageContextMenu = new MenuFlyout();
        _saveMenuItem = CreateMenuItem(
            localization.GetString("ImageEdit_SaveAsButton/Label"),
            new SymbolIcon(Symbol.Save),
            ViewModel.SaveCommand);
        _copyMenuItem = CreateMenuItem(
            localization.GetString("ImageEdit_CopyButton/Label"),
            new SymbolIcon(Symbol.Copy),
            ViewModel.CopyCommand);
        _shareMenuItem = CreateMenuItem(
            localization.GetString("ImageEdit_ShareButton/Label"),
            new SymbolIcon(Symbol.Share),
            ViewModel.ShareCommand);
        _undoMenuItem = CreateMenuItem(
            localization.GetString("ImageEdit_UndoButton/Label"),
            new SymbolIcon(Symbol.Undo),
            ViewModel.UndoCommand);
        _redoMenuItem = CreateMenuItem(
            localization.GetString("ImageEdit_RedoButton/Label"),
            new SymbolIcon(Symbol.Redo),
            ViewModel.RedoCommand);

        _imageContextMenu.Items.Add(_saveMenuItem!);
        _imageContextMenu.Items.Add(_copyMenuItem!);
        _imageContextMenu.Items.Add(_shareMenuItem!);
        _imageContextMenu.Items.Add(new MenuFlyoutSeparator());
        _imageContextMenu.Items.Add(_undoMenuItem!);
        _imageContextMenu.Items.Add(_redoMenuItem!);

        _shapeContextMenu = new MenuFlyout();
        var deleteMenuItem = new MenuFlyoutItem
        {
            Text = localization.GetString("ImageEdit_DeleteShape"),
            Icon = new SymbolIcon(Symbol.Delete)
        };
        deleteMenuItem.Click += (_, _) => ImageCanvas.DeleteSelectedShape();
        _shapeContextMenu.Items.Add(deleteMenuItem);
    }

    private void InitializeToolbarHosts()
    {
        SetToolbarHostState(ChromaKeyToolbarHost, ViewModel.IsChromaKeyModeActive);
        SetToolbarHostState(ShapeToolbarHost, ViewModel.IsShapesModeActive);
        SetToolbarHostState(TextToolbarHost, ViewModel.IsTextModeActive);
        SetToolbarHostState(ColorPickerToolbarHost, ViewModel.IsColorPickerModeActive);
        SetToolbarHostState(TextExtractionToolbarHost, ViewModel.IsTextExtractionModeActive);
        SetToolbarHostState(ImageDescriptionToolbarHost, ViewModel.IsImageDescriptionModeActive);
        SetToolbarHostState(ForegroundExtractionToolbarHost, ViewModel.IsForegroundExtractionModeActive);
        SetToolbarHostState(ObjectEraseToolbarHost, ViewModel.IsObjectEraseModeActive);
        SetToolbarHostState(ObjectExtractionToolbarHost, ViewModel.IsObjectExtractionModeActive);
    }

    private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ViewModel.HasActiveEditMode) && ViewModel.HasActiveEditMode)
            DetailsHost.IsPaneOpen = false;
        switch (e.PropertyName)
        {
            case nameof(ViewModel.IsChromaKeyModeActive):
                AnimateToolbarHost(ChromaKeyToolbarHost, ViewModel.IsChromaKeyModeActive);
                break;
            case nameof(ViewModel.IsShapesModeActive):
                AnimateToolbarHost(ShapeToolbarHost, ViewModel.IsShapesModeActive);
                break;
            case nameof(ViewModel.IsTextModeActive):
                AnimateToolbarHost(TextToolbarHost, ViewModel.IsTextModeActive);
                break;
            case nameof(ViewModel.IsColorPickerModeActive):
                AnimateToolbarHost(ColorPickerToolbarHost, ViewModel.IsColorPickerModeActive);
                break;
            case nameof(ViewModel.IsTextExtractionModeActive):
                AnimateToolbarHost(TextExtractionToolbarHost, ViewModel.IsTextExtractionModeActive);
                break;
            case nameof(ViewModel.IsImageDescriptionModeActive):
                AnimateToolbarHost(ImageDescriptionToolbarHost, ViewModel.IsImageDescriptionModeActive);
                break;
            case nameof(ViewModel.IsForegroundExtractionModeActive):
                AnimateToolbarHost(ForegroundExtractionToolbarHost, ViewModel.IsForegroundExtractionModeActive);
                break;
            case nameof(ViewModel.IsObjectEraseModeActive):
                AnimateToolbarHost(ObjectEraseToolbarHost, ViewModel.IsObjectEraseModeActive);
                break;
            case nameof(ViewModel.IsObjectExtractionModeActive):
                AnimateToolbarHost(ObjectExtractionToolbarHost, ViewModel.IsObjectExtractionModeActive);
                break;
        }
    }

    private void SetToolbarHostState(FrameworkElement host, bool isVisible)
    {
        StopToolbarAnimation(host);
        host.Visibility = isVisible ? Visibility.Visible : Visibility.Collapsed;
        host.Opacity = isVisible ? 1 : 0;
        GetToolbarTranslateTransform(host).Y = isVisible ? 0 : ToolbarHiddenOffset;
    }

    private void AnimateToolbarHost(FrameworkElement host, bool show)
    {
        if (show)
        {
            AnimateToolbarIn(host);
        }
        else
        {
            AnimateToolbarOut(host);
        }
    }

    private void AnimateToolbarIn(FrameworkElement host)
    {
        StopToolbarAnimation(host);

        host.Visibility = Visibility.Visible;
        host.Opacity = 0;
        TranslateTransform translate = GetToolbarTranslateTransform(host);
        translate.Y = ToolbarHiddenOffset;

        Storyboard storyboard = CreateToolbarStoryboard(
            host,
            translate,
            0,
            1,
            ToolbarHiddenOffset,
            0,
            EasingMode.EaseOut);

        _toolbarAnimations[host] = storyboard;
        storyboard.Completed += (_, _) =>
        {
            if (_toolbarAnimations.TryGetValue(host, out Storyboard? active) && active == storyboard)
            {
                _toolbarAnimations.Remove(host);
                host.Opacity = 1;
                translate.Y = 0;
            }
        };
        storyboard.Begin();
    }

    private void AnimateToolbarOut(FrameworkElement host)
    {
        StopToolbarAnimation(host);

        if (host.Visibility != Visibility.Visible)
        {
            SetToolbarHostState(host, false);
            return;
        }

        TranslateTransform translate = GetToolbarTranslateTransform(host);
        Storyboard storyboard = CreateToolbarStoryboard(
            host,
            translate,
            host.Opacity,
            0,
            translate.Y,
            ToolbarHiddenOffset,
            EasingMode.EaseIn);

        _toolbarAnimations[host] = storyboard;
        storyboard.Completed += (_, _) =>
        {
            if (_toolbarAnimations.TryGetValue(host, out Storyboard? active) && active == storyboard)
            {
                _toolbarAnimations.Remove(host);
                SetToolbarHostState(host, false);
            }
        };
        storyboard.Begin();
    }

    private void StopToolbarAnimation(FrameworkElement host)
    {
        if (_toolbarAnimations.Remove(host, out Storyboard? storyboard))
        {
            storyboard.Stop();
        }
    }

    private static TranslateTransform GetToolbarTranslateTransform(FrameworkElement host)
    {
        if (host.RenderTransform is TranslateTransform translate)
        {
            return translate;
        }

        translate = new TranslateTransform();
        host.RenderTransform = translate;
        return translate;
    }

    private static Storyboard CreateToolbarStoryboard(
        FrameworkElement host,
        TranslateTransform translate,
        double fromOpacity,
        double toOpacity,
        double fromY,
        double toY,
        EasingMode easingMode)
    {
        var storyboard = new Storyboard();
        AddDoubleAnimation(
            storyboard,
            host,
            nameof(UIElement.Opacity),
            fromOpacity,
            toOpacity,
            ToolbarFadeDurationMilliseconds,
            new SineEase { EasingMode = easingMode });

        AddDoubleAnimation(
            storyboard,
            translate,
            nameof(TranslateTransform.Y),
            fromY,
            toY,
            ToolbarSlideDurationMilliseconds,
            new SineEase { EasingMode = easingMode });

        return storyboard;
    }

    private static void AddDoubleAnimation(
        Storyboard storyboard,
        DependencyObject target,
        string targetProperty,
        double from,
        double to,
        int durationMilliseconds,
        EasingFunctionBase easingFunction)
    {
        var animation = new DoubleAnimation
        {
            From = from,
            To = to,
            Duration = TimeSpan.FromMilliseconds(durationMilliseconds),
            EasingFunction = easingFunction,
            EnableDependentAnimation = true
        };

        Storyboard.SetTarget(animation, target);
        Storyboard.SetTargetProperty(animation, targetProperty);
        storyboard.Children.Add(animation);
    }

    private void UpdateImageContextMenuState()
    {
        _saveMenuItem?.IsEnabled = ViewModel.IsLoaded;

        _copyMenuItem?.IsEnabled = ViewModel.IsLoaded;

        _shareMenuItem?.IsEnabled = ViewModel.IsLoaded;

        _undoMenuItem?.IsEnabled = ViewModel.HasUndoStack;

        _redoMenuItem?.IsEnabled = ViewModel.HasRedoStack;
    }

    private static MenuFlyoutItem CreateMenuItem(string text, IconElement icon, System.Windows.Input.ICommand command)
    {
        return new()
        {
            Text = text,
            Icon = icon,
            Command = command
        };
    }

    private string FormatZoomPercentage(int zoomPercentage)
    {
        return $"{zoomPercentage}%";
    }

    // Conversion utilities
    private static double PercentageToFactor(int percentage) => percentage / 100.0;
    private static int FactorToPercentage(double factor)
    {
        return (int)Math.Round(factor * 100);
    }
    private static int ClampPercentage(int value) => Math.Clamp(value, 1, 200);

    private void ViewModel_LoadStateChanged(object? sender, LoadState e)
    {
        if (ViewModel.IsLoaded)
        {
            PrepareScreenshotScene();
            ImageCanvas.ForceCanvasRedrawWithResources();
        }
    }

    private void ViewModel_InvalidateCanvasRequested(object? _, EventArgs __)
    {
        ImageCanvas.InvalidateCanvas();
    }

    private void ViewModel_RedrawCanvasRequested(object? _, EventArgs __)
    {
        ImageCanvas.RedrawCanvas();
    }

    private void ViewModel_ReloadCanvasResourcesRequested(object? _, EventArgs __)
    {
        ImageCanvas.ForceCanvasRedrawWithResources();
    }

    private void ViewModel_ForceZoomAndCenterRequested(object? _, EventArgs __)
    {
        ImageCanvas.ForceZoomAndCenter();
    }

    private void ImageCanvas_ZoomFactorChanged(object? _, (double ZoomFactor, ZoomUpdateSource Source) args)
    {
        // State machine: Handle zoom factor changes based on source
        switch (args.Source)
        {
            case ZoomUpdateSource.Slider:
                // Slider initiated the change, no propagation needed
                break;

            case ZoomUpdateSource.CanvasGesture:
            case ZoomUpdateSource.ZoomAndCenter:
            case ZoomUpdateSource.Programmatic:
                // Update ViewModel, which will update slider via binding
                int percentage = ClampPercentage(FactorToPercentage(args.ZoomFactor));
                ViewModel.UpdateZoomPercentageCommand.Execute(percentage);
                break;
        }
    }

    private void ImageCanvas_InteractionComplete(object _, Rectangle e)
    {
        ViewModel.OnCropInteractionComplete(e);
    }

    private void ImageCanvas_CropRectChanged(object _, Rectangle e)
    {
        ViewModel.UpdateCropRectCommand.Execute(e);
    }

    private void ImageCanvas_ShapeDrawn(object? _, (System.Numerics.Vector2 Start, System.Numerics.Vector2 End) e)
    {
        ViewModel.OnShapeDrawn(e.Start, e.End);
    }

    private void ImageCanvas_ShapeDeleted(object? _, int shapeIndex)
    {
        ViewModel.OnShapeDeleted(shapeIndex);
    }

    private void ImageCanvas_ShapeDrawableSelected(object? _, IDrawable e)
    {
        ViewModel.ShapeTool.ApplyDrawable(e);
    }

    private void ImageCanvas_ShapeModified(object? _, (int ShapeIndex, ShapeState OldState, ShapeState NewState) e)
    {
        ViewModel.OnShapeModified(e.ShapeIndex, e.OldState, e.NewState);
    }

    private void ImageCanvas_TextBoxDrawn(object? _, (System.Numerics.Vector2 Start, System.Numerics.Vector2 End) e)
    {
        ViewModel.OnTextBoxDrawn(e.Start, e.End);
    }

    private void ImageCanvas_TextDrawableSelected(object? _, TextDrawable e)
    {
        ViewModel.TextTool.ApplyDrawable(e);
    }

    private void ImageCanvas_ColorPickerColorHovered(object? _, Color color)
    {
        ViewModel.OnColorPickerColorHovered(color);
    }

    private async void ImageCanvas_ColorPickerColorPicked(object? _, Color color)
    {
        await ViewModel.OnColorPickerColorPickedAsync(color);
    }

    private async void ImageCanvas_ForegroundExtractionRequested(object? _, System.Numerics.Vector2 point)
    {
        await ViewModel.OnForegroundExtractionRequestedAsync(point);
    }

    private async void ImageCanvas_ObjectEraseRequested(object? _, System.Numerics.Vector2 point)
    {
        await ViewModel.OnObjectEraseRequestedAsync(point);
    }

    private async void ImageCanvas_ObjectExtractionRequested(object? _, System.Numerics.Vector2 point)
    {
        await ViewModel.OnObjectExtractionRequestedAsync(point);
    }

    private void ImageCanvas_ImageContextMenuRequested(object? _, Point position)
    {
        UpdateImageContextMenuState();
        _imageContextMenu?.ShowAt(ImageCanvas, new FlyoutShowOptions { Position = position });
    }

    private void ImageCanvas_ShapeContextMenuRequested(object? _, Point position)
    {
        _shapeContextMenu?.ShowAt(ImageCanvas, new FlyoutShowOptions { Position = position });
    }

    private void ChromaKeyAppBarToggleButton_IsCheckedChanged(object sender, RoutedEventArgs _)
    {
        if (sender is AppBarToggleButton toggleButton)
        {
            ViewModel.SetChromaKeyModeActiveCommand.Execute(toggleButton.IsChecked ?? false);
        }
    }

    private void ChromaKeyToolbar_DesaturationChanged(object _, int e)
    {
        ViewModel.ChromaKeyTool.UpdateDesaturationCommand.Execute(e);
    }

    private void ChromaKeyToolbar_ToleranceChanged(object _, int e)
    {
        ViewModel.ChromaKeyTool.UpdateToleranceCommand.Execute(e);
    }

    private void ChromaKeyToolbar_SelectedColorOptionIndexChanged(object _, int e)
    {
        ViewModel.ChromaKeyTool.UpdateSelectedColorOptionIndexCommand.Execute(e);
    }

    private void ChromaKeyToolbar_ChromaKeyInteractionStarted(object? sender, EventArgs e)
    {
        ViewModel.ChromaKeyTool.BeginInteraction();
    }

    private void ChromaKeyToolbar_ChromaKeyInteractionCompleted(object? sender, EventArgs e)
    {
        ViewModel.ChromaKeyTool.CompleteInteraction();
    }

    private void ShapeToolbar_SelectedShapeTypeIndexChanged(object _, int e)
    {
        if (Enum.IsDefined(typeof(CaptureTool.Domain.Edit.ShapeType), e))
        {
            ImageCanvas.ClearShapeSelection();
            var shapeType = (CaptureTool.Domain.Edit.ShapeType)e;
            ViewModel.ShapeTool.UpdateSelectedShapeTypeCommand.Execute(shapeType);
        }
    }

    private void ShapeToolbar_StrokeColorChanged(object _, Color e)
    {
        ViewModel.ShapeTool.UpdateShapeStrokeColorCommand.Execute(e);
    }

    private void ShapeToolbar_FillColorChanged(object _, Color e)
    {
        ViewModel.ShapeTool.UpdateShapeFillColorCommand.Execute(e);
    }

    private void ShapeToolbar_StrokeWidthChanged(object _, int e)
    {
        ViewModel.ShapeTool.UpdateShapeStrokeWidthCommand.Execute(e);
    }

    private void ShapeToolbar_StrokeOpacityChanged(object _, int e)
    {
        ViewModel.ShapeTool.UpdateShapeStrokeOpacityCommand.Execute(e);
    }

    private void ShapeToolbar_FillOpacityChanged(object _, int e)
    {
        ViewModel.ShapeTool.UpdateShapeFillOpacityCommand.Execute(e);
    }

    private void Toolbar_StyleInteractionStarted(object? sender, EventArgs e)
    {
        ImageCanvas.BeginSelectedDrawableStyleInteraction();
    }

    private void Toolbar_StyleInteractionCompleted(object? sender, EventArgs e)
    {
        ImageCanvas.CompleteSelectedDrawableStyleInteraction();
    }

    private void TextToolbar_FontColorChanged(object _, Color e)
    {
        ViewModel.TextTool.UpdateTextFontColorCommand.Execute(e);
    }

    private void TextToolbar_FontColorOpacityChanged(object _, int e)
    {
        ViewModel.TextTool.UpdateTextFontColorOpacityCommand.Execute(e);
    }

    private void TextToolbar_BackgroundColorChanged(object _, Color e)
    {
        ViewModel.TextTool.UpdateTextBackgroundColorCommand.Execute(e);
    }

    private void TextToolbar_BackgroundColorOpacityChanged(object _, int e)
    {
        ViewModel.TextTool.UpdateTextBackgroundColorOpacityCommand.Execute(e);
    }

    private void TextToolbar_FontFamilyChanged(object _, string e)
    {
        ViewModel.TextTool.UpdateTextFontFamilyCommand.Execute(e);
    }

    private void TextToolbar_FontSizeChanged(object _, int e)
    {
        ViewModel.TextTool.UpdateTextFontSizeCommand.Execute(e);
    }

    private void ColorPickerToolbar_SelectedColorTypeIndexChanged(object _, int e)
    {
        ViewModel.ColorPickerTool.UpdateSelectedColorTypeIndexCommand.Execute(e);
    }

    private async void ZoomSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        int newPercentage = (int)e.NewValue;

        double zoomFactor = PercentageToFactor(newPercentage);
        ImageCanvas.SetZoom(zoomFactor, ZoomUpdateSource.Slider);

        ViewModel.UpdateZoomPercentageCommand.Execute(newPercentage);
    }

    private void AutoZoomLockToggle_IsCheckedChanged(object sender, RoutedEventArgs _)
    {
        if (sender is ToggleButton toggleButton)
        {
            ViewModel.UpdateAutoZoomLockCommand.Execute(toggleButton.IsChecked ?? false);
        }
    }
}
