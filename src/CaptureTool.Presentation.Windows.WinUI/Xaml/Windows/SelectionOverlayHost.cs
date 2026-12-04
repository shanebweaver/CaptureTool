using CaptureTool.Application.Abstractions.Capture;
using CaptureTool.Application.Abstractions.Telemetry;
using CaptureTool.Domain.Capture;
using CaptureTool.Infrastructure.Capture.Windows;
using CaptureTool.Presentation.Features.SelectionOverlay;
using CaptureTool.Presentation.Navigation;
using CaptureTool.Presentation.Windows.WinUI.Utils;
using Microsoft.UI.Xaml;
using Windows.Win32;

namespace CaptureTool.Presentation.Windows.WinUI.Xaml.Windows;

internal sealed partial class SelectionOverlayHost : ISelectionOverlayHost
{
#if DEBUG
    private static readonly bool SingleMonitorNoWindowWatcher = false;
#endif

    private readonly HashSet<MonitorCaptureResult> _monitors = [];
    private readonly HashSet<SelectionOverlayWindow> _windows = [];
    private readonly HashSet<nint> _windowHandles = [];
    private readonly SelectionOverlayHostLifetime _lifetime;
    private readonly IScreenCapture _screenCapture;
    private readonly OverlayFailureReporter _failures;
    private readonly SelectionOverlayFocusTracker _focus = new();
    private SelectionOverlayHostViewModel? _viewModel;
    private DispatcherTimer? _foregroundTimer;
    private SelectionOverlayWindow? _primaryWindow;

    public SelectionOverlayHost(IScreenCapture screenCapture, OverlayFailureReporter failures)
    {
        _screenCapture = screenCapture;
        _failures = failures;
        _lifetime = new SelectionOverlayHostLifetime(CloseCore);
    }

    public event EventHandler? LostFocus;

    public MonitorCaptureResult[] GetMonitors()
    {
        return [.. _monitors];
    }

    public void UpdateOptions(CaptureOptions options)
    {
        _viewModel?.UpdateOptions(options);
    }

    public void Initialize(CaptureOptions options)
    {
        try { InitializeCore(options); }
        catch (Exception exception)
        {
            Close();
            throw OverlayFailureException.At(OverlaySurface.Selection, _initializationStage, exception);
        }
    }

    private OverlayFailureStage _initializationStage = OverlayFailureStage.Initialize;

    private void InitializeCore(CaptureOptions options)
    {
        if (_viewModel != null)
        {
            return;
        }
        _viewModel = ViewModelLocator.GetViewModel<SelectionOverlayHostViewModel>();
        _viewModel.AllScreensCaptureRequested += OnAllScreensCaptureRequested;

        _initializationStage = OverlayFailureStage.EnumerateWindows;
        var allWindows = WindowInfoHelper.GetAllWindows();
        _initializationStage = OverlayFailureStage.CaptureScreens;
        var monitors = _screenCapture.CaptureAllMonitors();
        if (monitors.Length == 0)
            throw new InvalidOperationException("No displays could be captured for selection.");

        foreach (var monitor in monitors)
        {
#if DEBUG
            if (SingleMonitorNoWindowWatcher && !monitor.IsPrimary)
            {
                continue;
            }
#endif

            _monitors.Add(monitor);

            List<WindowInfo> monitorWindows = [];
            foreach (WindowInfo candidateWindow in allWindows)
            {
                if (SelectionOverlayWindowGeometry.TryProjectToMonitor(candidateWindow, monitor, out WindowInfo projectedWindow))
                {
                    monitorWindows.Add(projectedWindow);
                }
            }

            SelectionOverlayWindowOptions overlayOptions = new(monitor, monitorWindows, options);
            _initializationStage = OverlayFailureStage.CreateWindow;
            SelectionOverlayWindow window = new(overlayOptions);
            _windows.Add(window);

            nint hwnd = window.GetWindowHandle();
            _windowHandles.Add(hwnd);

            if (window.ViewModel != null)
            {
                _viewModel.AddWindowViewModel(window.ViewModel, monitor.IsPrimary);
            }

            if (monitor.IsPrimary)
            {
                _primaryWindow = window;
            }
        }
    }

    private async void OnAllScreensCaptureRequested(object? sender, EventArgs e)
    {
        if (_viewModel == null)
        {
            return;
        }

        await _viewModel.CaptureAllScreensAsync(_monitors.ToArray());
    }

    public void Activate()
    {
        if (_viewModel == null)
        {
            return;
        }

        // Activate non-primary windows first
        foreach (var window in _windows)
        {
            if (window != _primaryWindow)
            {
                window.Activate();
            }
        }

        // Activate primary window (shows it)
        _primaryWindow?.Activate();

        // Now explicitly set the primary window as active and foreground
        // This ensures proper focus order for keyboard navigation
        if (_primaryWindow != null)
        {
            nint primaryHwnd = _primaryWindow.GetWindowHandle();
            if (primaryHwnd != IntPtr.Zero)
            {
                Win32WindowHelpers.SetActiveWindow(primaryHwnd);
                Win32WindowHelpers.SetForegroundWindow(primaryHwnd);

                App.Current.DispatcherQueue.TryEnqueue(() =>
                {
                    _primaryWindow?.FocusContent();
                });
            }
        }

        // Observe actual ownership rather than assuming SetForegroundWindow succeeded.
        _focus.Reset();
        ObserveForegroundWindow();
        StartForegroundWindowWatcher();
    }

    public void SuspendFocusMonitoring() => StopForegroundMonitor();

    public void Close()
    {
        _lifetime.Close();
    }

    private void CloseCore()
    {
        StopForegroundMonitor();

        _primaryWindow = null;

        SelectionOverlayHostViewModel? viewModel = _viewModel;
        _viewModel = null;
        if (viewModel != null)
        {
            try
            {
                viewModel.AllScreensCaptureRequested -= OnAllScreensCaptureRequested;
                viewModel.Dispose();
            }
            catch
            {
                // Continue releasing native overlay resources if view-model teardown fails.
            }
        }

        foreach (SelectionOverlayWindow window in _windows)
        {
            try
            {
                if (!window.IsClosed)
                {
                    window.Close();
                }
            }
            catch (Exception) { }
        }

        _windows.Clear();
        _windowHandles.Clear();
        _monitors.Clear();
    }

    private void StartForegroundWindowWatcher()
    {
#if DEBUG
        if (SingleMonitorNoWindowWatcher)
        {
            return;
        }
#endif

        if (_foregroundTimer != null)
        {
            return;
        }

        _foregroundTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(200)
        };

        _foregroundTimer.Tick += OnForegroundTimerTick;
        _foregroundTimer.Start();
    }

    private void OnForegroundTimerTick(object? sender, object e)
    {
        if (_lifetime.IsClosed || !ReferenceEquals(sender, _foregroundTimer)) return;
        ObserveForegroundWindow();
    }

    private void ObserveForegroundWindow()
    {
        var foregroundHwnd = PInvoke.GetForegroundWindow();
        var change = _focus.Observe(_windowHandles.Contains(foregroundHwnd), foregroundHwnd.IsNull);
        if (change == OverlayFocusChange.AcquisitionFailed)
        {
            _failures.Report(new OverlayFailureException(OverlaySurface.Selection,
                OverlayFailureStage.FocusAcquire, new InvalidOperationException("Selection did not acquire foreground focus."),
                OverlayFailureReason.ForegroundUnavailable), OverlaySurface.Selection, OverlayFailureStage.FocusAcquire);
        }
        else if (change == OverlayFocusChange.Lost)
        {
            // Navigation owns teardown. A queued event may be superseded by a new host.
            SuspendFocusMonitoring();
            LostFocus?.Invoke(this, EventArgs.Empty);
        }
    }

    private void StopForegroundMonitor()
    {
        DispatcherTimer? foregroundTimer = _foregroundTimer;
        _foregroundTimer = null;
        if (foregroundTimer != null)
        {
            try
            {
                foregroundTimer.Tick -= OnForegroundTimerTick;
                foregroundTimer.Stop();
            }
            catch
            {
                // Continue host cleanup even if the dispatcher is already unavailable.
            }
        }
    }

    public void Dispose()
    {
        _lifetime.Dispose();
        GC.SuppressFinalize(this);
    }
}
