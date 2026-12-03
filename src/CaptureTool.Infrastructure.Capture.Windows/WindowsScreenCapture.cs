using CaptureKit.Abstractions;
using CaptureTool.Application.Abstractions.Capture;
using CaptureTool.Application.Abstractions.Settings;
using CaptureTool.Domain.Capture;
using System.Drawing;
using System.Drawing.Imaging;

namespace CaptureTool.Infrastructure.Capture.Windows;

public class WindowsScreenCapture : IScreenCapture
{
    private readonly IDisplayCaptureService _displayCaptureService;
    private readonly ISettingsService _settingsService;
    private readonly Func<IScreenshotCursor?> _captureCursor;

    public WindowsScreenCapture(IDisplayCaptureService displayCaptureService, ISettingsService settingsService)
        : this(displayCaptureService, settingsService, WindowsScreenshotCursor.Capture)
    {
    }

    internal WindowsScreenCapture(IDisplayCaptureService displayCaptureService, ISettingsService settingsService,
        Func<IScreenshotCursor?> captureCursor)
    {
        _displayCaptureService = displayCaptureService;
        _settingsService = settingsService;
        _captureCursor = captureCursor;
    }

    public Bitmap CombineMonitors(IList<MonitorCaptureResult> monitors)
    {
        if (monitors.Count == 0)
        {
            throw new ArgumentException("At least one monitor must be provided.", nameof(monitors));
        }

        return _displayCaptureService.CombineDisplays([.. monitors.Select(ToDisplayCapture)]);
    }

    public MonitorCaptureResult[] CaptureAllMonitors()
    {
        // Freeze the pointer before capturing the desktop or opening selection
        // overlays. Crops and combined-monitor images then use the same pixels.
        using IScreenshotCursor? cursor = _settingsService.Get(CaptureToolSettings.Settings_ImageCapture_IncludeCursor)
            ? _captureCursor()
            : null;
        MonitorCaptureResult[] monitors = [.. _displayCaptureService.CaptureDisplays().Select(ToMonitorCaptureResult)];
        if (cursor is not null)
        {
            foreach (MonitorCaptureResult monitor in monitors)
            {
                cursor.Draw(monitor);
            }
        }

        return monitors;
    }

    public void SaveImageToFile(Image image, string filePath)
    {
        image.Save(filePath, ImageFormat.Png);
    }

    public Bitmap CreateBitmapFromMonitorCaptureResult(MonitorCaptureResult monitor)
        => _displayCaptureService.CreateBitmap(ToDisplayCapture(monitor));

    public Bitmap CreateCroppedBitmap(Bitmap image, Rectangle area, float scale)
        => _displayCaptureService.CreateCroppedBitmap(image, area, scale);

    private static MonitorCaptureResult ToMonitorCaptureResult(DisplayCapture display)
        => new(
            display.MonitorHandle,
            display.PixelBuffer,
            display.DpiX,
            display.Bounds,
            display.WorkAreaBounds,
            display.IsPrimary);

    private static DisplayCapture ToDisplayCapture(MonitorCaptureResult monitor)
        => new(
            monitor.HMonitor,
            monitor.PixelBuffer,
            monitor.Dpi,
            monitor.Dpi,
            monitor.MonitorBounds,
            monitor.WorkAreaBounds,
            monitor.IsPrimary);
}
