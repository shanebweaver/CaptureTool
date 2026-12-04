using CaptureTool.Application.Abstractions.Capture;
using CaptureTool.Domain.Capture;
using CaptureTool.Presentation.Navigation;

namespace CaptureTool.Presentation.Windows.WinUI.Xaml.Windows;

internal sealed class OverlayHostFactory(IScreenCapture screenCapture, OverlayFailureReporter failures) : IOverlayHostFactory
{
    public ISelectionOverlayHost CreateSelection(CaptureOptions options)
    {
        var host = new SelectionOverlayHost(screenCapture, failures);
        try { host.Initialize(options); return host; }
        catch { host.Dispose(); throw; }
    }

    public ICaptureOverlayHost CreateCapture(NewCaptureArgs args)
    {
        var host = new CaptureOverlayHost();
        try { host.Initialize(args); return host; }
        catch { host.Dispose(); throw; }
    }
}
