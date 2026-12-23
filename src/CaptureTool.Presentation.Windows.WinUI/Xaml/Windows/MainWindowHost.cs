using CaptureTool.Application.Abstractions.Navigation;
using CaptureTool.Presentation.Navigation;
using CaptureTool.Presentation.Windows.WinUI.Utils;

namespace CaptureTool.Presentation.Windows.WinUI.Xaml.Windows;

internal sealed partial class MainWindowHost : IMainWindowHost, IDisposable
{
    private MainWindow? _mainWindow;

    public nint Handle => _mainWindow?.GetWindowHandle() ?? IntPtr.Zero;

    private void Initialize()
    {
        if (_mainWindow != null)
        {
            return;
        }

        var window = App.Current.ServiceProvider.GetService<MainWindow>();
        window.InitializeContent();
        _mainWindow = window;
    }

    public void ExcludeWindowFromCapture(bool exclude)
    {
        if (exclude)
        {
            _mainWindow?.ExcludeFromScreenCapture();
        }
        else
        {
            _mainWindow?.IncludeInScreenCapture();
        }
    }

    public void Show()
    {
        Initialize();

        if (_mainWindow == null)
        {
            return;
        }

        // Only restore if the window is actually minimized
        // Otherwise, SW_RESTORE will unsnap a snapped window
        if (_mainWindow.IsMinimized())
        {
            _mainWindow.Restore();
        }
        _mainWindow.Activate();
        _mainWindow.SetForegroundWindow();
        _mainWindow.NotifyShown();
    }

    public void ResumeMediaPlayback() => _mainWindow?.ResumeMediaPlayback();

    public void Hide()
    {
        if (_mainWindow == null) return;
        // Navigation runs on the UI thread. Do not leave a queued Hide that can
        // execute after a canceled/failed launch has restored the main window.
        _mainWindow.NotifyHidden();
        _mainWindow.SuspendMediaPlayback();
        _mainWindow.AppWindow.Hide();
    }

    public void Dispose()
    {
        _mainWindow = null;
    }

    public Task PrepareForShutdownAsync() => _mainWindow?.PrepareForShutdownAsync() ?? Task.CompletedTask;

    public Task<NavigationResult> HandleNavigationRequestAsync(
        INavigationRequest request,
        CancellationToken cancellationToken = default)
    {
        Initialize();
        return _mainWindow!.HandleNavigationRequestAsync(request, cancellationToken);
    }
}
