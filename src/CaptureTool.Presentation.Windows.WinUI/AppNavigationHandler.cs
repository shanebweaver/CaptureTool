using CaptureTool.Application.Abstractions.Capture;
using CaptureTool.Application.Abstractions.Capture.Video.CancelVideoCapture;
using CaptureTool.Application.Abstractions.Logging;
using CaptureTool.Application.Abstractions.Navigation;
using CaptureTool.Application.Abstractions.Shutdown;
using CaptureTool.Application.Abstractions.Telemetry;
using CaptureTool.Application.Abstractions.Windowing.ShowMainWindow;
using CaptureTool.Presentation.Navigation;
using CaptureTool.Presentation.Windows.WinUI.Xaml.Windows;

namespace CaptureTool.Presentation.Windows.WinUI;

internal sealed class AppNavigationHandler : WindowNavigationHandler
{
    public AppNavigationHandler(IShutdownHandler shutdownHandler,
        ICancelVideoCaptureUseCase cancelVideoCapture, IShowMainWindowUseCase showMainWindow,
        IScreenCapture screenCapture, INavigationCoordinator navigation, ILogService log, ITelemetryService telemetry)
        : base(shutdownHandler, cancelVideoCapture, showMainWindow, navigation, new MainWindowHost(),
            new OverlayHostFactory(screenCapture, new OverlayFailureReporter(log, telemetry)),
            new OverlayFailureReporter(log, telemetry))
    {
    }
}
