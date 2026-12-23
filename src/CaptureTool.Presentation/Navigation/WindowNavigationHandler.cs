using CaptureTool.Application.Abstractions.Capture.Video.CancelVideoCapture;
using CaptureTool.Application.Abstractions.Navigation;
using CaptureTool.Application.Abstractions.Shutdown;
using CaptureTool.Application.Abstractions.Telemetry;
using CaptureTool.Application.Abstractions.Windowing;
using CaptureTool.Application.Abstractions.Windowing.ShowMainWindow;
using CaptureTool.Domain.Capture;

namespace CaptureTool.Presentation.Navigation;

/// <summary>Commits a host change only after its replacement has opened successfully.</summary>
internal class WindowNavigationHandler(
    IShutdownHandler shutdownHandler,
    ICancelVideoCaptureUseCase cancelVideoCapture,
    IShowMainWindowUseCase showMainWindow,
    INavigationCoordinator navigation,
    IMainWindowHost mainWindow,
    IOverlayHostFactory factory,
    OverlayFailureReporter failures) : INavigationHandler, IWindowHandleProvider
{
    private enum Host { None, Main, Selection, Capture }
    private readonly SemaphoreSlim _navigationGate = new(1, 1);
    private ISelectionOverlayHost? _selection;
    private ICaptureOverlayHost? _capture;
    private Host _active;
    private int _selectionFocusVersion;

    public async Task<NavigationResult> HandleNavigationRequestAsync(
        INavigationRequest request, CancellationToken cancellationToken = default)
    {
        await _navigationGate.WaitAsync(cancellationToken);
        try
        {
            if (CaptureToolNavigationRouteHelper.IsMainWindowRoute(request.Route))
                return await OpenMainAsync(request, cancellationToken);
            if (Equals(request.Route, NavigationRoute.SelectionOverlay))
            {
                if (request.Parameter is not CaptureOptions options)
                    throw new InvalidOperationException("Image capture cannot be started without options.");
                return await OpenSelectionAsync(options, cancellationToken);
            }
            if (Equals(request.Route, NavigationRoute.CaptureOverlay))
            {
                if (request.Parameter is not NewCaptureArgs args)
                    throw new InvalidOperationException("Video capture cannot be started without arguments.");
                return await OpenCaptureAsync(args, cancellationToken);
            }
            throw new ArgumentOutOfRangeException(nameof(request), $"No handler found for route: {request.Route}");
        }
        finally { _navigationGate.Release(); }
    }

    private async Task<NavigationResult> OpenMainAsync(INavigationRequest request, CancellationToken token)
    {
        if (_active == Host.Capture && !await TryCancelVideoCaptureAsync(token))
            return NavigationResult.Rejected;
        SuspendSelectionFocus();
        try
        {
            var result = await mainWindow.HandleNavigationRequestAsync(request, token);
            if (result == NavigationResult.Rejected)
            {
                RestorePreviousHost();
                return result;
            }
            mainWindow.ExcludeWindowFromCapture(false);
            mainWindow.Show();
            _active = Host.Main;
            DisposeSelection();
            DisposeCapture();
            return NavigationResult.Accepted;
        }
        catch
        {
            RestorePreviousHost();
            throw;
        }
    }

    private async Task<NavigationResult> OpenSelectionAsync(CaptureOptions options, CancellationToken token)
    {
        if (_active == Host.Selection && _selection is not null)
        {
            try
            {
                _selection.UpdateOptions(options);
                _selectionFocusVersion++;
                _selection.Activate();
                return NavigationResult.Accepted;
            }
            catch (Exception exception)
            {
                failures.Report(exception, OverlaySurface.Selection, OverlayFailureStage.Activate);
                RestorePreviousHost();
                throw;
            }
        }
        if (_active == Host.Capture && !await TryCancelVideoCaptureAsync(token))
            return NavigationResult.Rejected;

        ISelectionOverlayHost? candidate = null;
        var stage = OverlayFailureStage.Initialize;
        try
        {
            await HideMainForCaptureAsync(token);
            candidate = factory.CreateSelection(options);
            stage = OverlayFailureStage.Activate;
            candidate.Activate();
            token.ThrowIfCancellationRequested();
            DisposeSelection();
            _selection = candidate;
            _selectionFocusVersion++;
            candidate = null;
            _selection.LostFocus += OnSelectionLostFocus;
            _active = Host.Selection;
            DisposeCapture();
            return NavigationResult.Accepted;
        }
        catch (Exception exception)
        {
            DisposeHost(candidate);
            failures.Report(exception, OverlaySurface.Selection, stage);
            RestorePreviousHost();
            throw;
        }
    }

    private async Task<NavigationResult> OpenCaptureAsync(NewCaptureArgs args, CancellationToken token)
    {
        if (_active == Host.Capture) return NavigationResult.Rejected;
        ICaptureOverlayHost? candidate = null;
        var stage = OverlayFailureStage.Initialize;
        SuspendSelectionFocus();
        try
        {
            await HideMainForCaptureAsync(token);
            candidate = factory.CreateCapture(args);
            stage = OverlayFailureStage.Activate;
            candidate.Activate();
            await candidate.WaitUntilReadyAsync(token);
            token.ThrowIfCancellationRequested();
            _capture = candidate;
            candidate = null;
            _active = Host.Capture;
            // Keep selection alive until construction AND activation succeed. A failure
            // can then resume the same host without invalidating navigation history.
            DisposeSelection();
            return NavigationResult.Accepted;
        }
        catch (Exception exception)
        {
            DisposeHost(candidate);
            failures.Report(exception, OverlaySurface.Capture, stage);
            RestorePreviousHost();
            throw;
        }
    }

    private async Task HideMainForCaptureAsync(CancellationToken token)
    {
        if (_active != Host.Main) return;
        mainWindow.ExcludeWindowFromCapture(true);
        mainWindow.Hide();
        await Task.Delay(200, token);
    }

    private void RestorePreviousHost()
    {
        try
        {
            switch (_active)
            {
                case Host.Main:
                    mainWindow.ExcludeWindowFromCapture(false);
                    mainWindow.Show();
                    mainWindow.ResumeMediaPlayback();
                    break;
                case Host.Selection:
                    _selectionFocusVersion++;
                    _selection?.Activate();
                    break;
                case Host.Capture:
                    _capture?.Activate();
                    break;
            }
        }
        catch (Exception exception)
        {
            // Retain the original launch exception; report restoration separately.
            failures.Report(exception, _active == Host.Selection ? OverlaySurface.Selection : OverlaySurface.Capture,
                OverlayFailureStage.RestorePrevious);
        }
    }

    private async Task<bool> TryCancelVideoCaptureAsync(CancellationToken token) =>
        (await cancelVideoCapture.ExecuteAsync(new CancelVideoCaptureRequest(), token)).Value?.Succeeded == true;

    private async void OnSelectionLostFocus(object? sender, EventArgs e)
    {
        if (sender is ISelectionOverlayHost host) await HandleSelectionLostFocusAsync(host);
    }

    internal async Task HandleSelectionLostFocusAsync(ISelectionOverlayHost host)
    {
        if (!ReferenceEquals(host, _selection)) return;
        int focusVersion = _selectionFocusVersion;
        try
        {
            // Recheck after acquiring the application transition gate: an event from
            // the old selection must never close a toolbar or a newer selection.
            await navigation.ExecuteTransitionAsync(async _ =>
            {
                if (_active != Host.Selection || !ReferenceEquals(host, _selection) ||
                    focusVersion != _selectionFocusVersion) return true;
                var response = await showMainWindow.ExecuteAsync(new ShowMainWindowRequest(CreateIfUnavailable: false));
                if (response.Value?.Succeeded != true) shutdownHandler.Shutdown();
                return true;
            });
        }
        catch (Exception exception)
        {
            failures.Report(exception, OverlaySurface.Selection, OverlayFailureStage.Activate);
        }
        finally
        {
            if (_active == Host.Selection && ReferenceEquals(host, _selection) &&
                focusVersion == _selectionFocusVersion) RestorePreviousHost();
        }
    }

    private void SuspendSelectionFocus()
    {
        _selectionFocusVersion++;
        _selection?.SuspendFocusMonitoring();
    }

    private void DisposeSelection()
    {
        var previous = _selection;
        _selection = null;
        if (previous is not null) previous.LostFocus -= OnSelectionLostFocus;
        DisposeHost(previous);
    }

    private void DisposeCapture()
    {
        var previous = _capture;
        _capture = null;
        DisposeHost(previous);
    }

    private static void DisposeHost(IDisposable? host)
    {
        try { host?.Dispose(); }
        catch { /* Native cleanup is best effort after a replacement has opened. */ }
    }

    public nint GetMainWindowHandle() => mainWindow.Handle;
    internal Task PrepareForShutdownAsync()
    {
        // Protocol-only launches have no main window. Release their native hosts
        // and XAML islands while the dispatcher is still running, before Exit.
        // Invalidate queued focus callbacks so they cannot restore the selection.
        _active = Host.None;
        SuspendSelectionFocus();
        DisposeSelection();
        DisposeCapture();
        return mainWindow.PrepareForShutdownAsync();
    }
}
