using CaptureTool.Presentation.Windows.WinUI.UiTests;
using Microsoft.UI.Xaml.Automation;
using System.Drawing;

namespace CaptureTool.Presentation.Windows.WinUI.Xaml.Pages;

public sealed partial class ImageEditPage
{
    private bool _screenshotPrepared;

    private void PrepareScreenshotScene()
    {
        if (!UiTestLaunchOptions.ScreenshotMode || _screenshotPrepared) return;
        _screenshotPrepared = true;

        // The fixture's central card occupies these normalized image coordinates.
        // Use the same commands as the UI so crop history and rendering stay real.
        var size = ViewModel.ImageSize;
        Rectangle previous = ViewModel.CropRect;
        ViewModel.ToggleCropModeCommand.Execute(null);
        ViewModel.UpdateCropRectCommand.Execute(new Rectangle(
            size.Width / 5, size.Height / 5, size.Width * 3 / 5, size.Height * 3 / 5));
        ViewModel.OnCropInteractionComplete(previous);
        if (UiTestLaunchOptions.ScreenshotScene == "edit")
            ViewModel.ToggleCropModeCommand.Execute(null);

        ImageCanvas.FrameRendered += OnScreenshotFrameRendered;
    }

    private void OnScreenshotFrameRendered(object? sender, EventArgs args)
    {
        ImageCanvas.FrameRendered -= OnScreenshotFrameRendered;
        // Publish readiness after Win2D has drawn the prepared scene. The runner
        // additionally waits for stable window pixels before saving the image.
        DispatcherQueue.TryEnqueue(() => AutomationProperties.SetHelpText(DetailsToggle,
            $"screenshot:{UiTestLaunchOptions.ScreenshotScene}:{UiTestLaunchOptions.ScreenshotTheme.ToString().ToLowerInvariant()}"));
    }
}
