using CaptureTool.Application.Abstractions.Analysis;
using CaptureTool.Application.Abstractions.Cancellation;
using CaptureTool.Application.Abstractions.Logging;
using CaptureTool.Application.Abstractions.Shutdown;
using CaptureTool.Application.Abstractions.Telemetry;

namespace CaptureTool.Infrastructure.Windows.Shutdown;

public sealed partial class WindowsShutdownHandler : IShutdownHandler
{
    private readonly ICancellationService _cancellationService;
    private readonly ILogService _logService;
    private readonly IWindowsAppRestartService _restartService;
    private readonly ITelemetryService? _telemetryService;
    private readonly ICaptureMemoryService? _captureMemory;
    private readonly Action _exitApplication;
    private readonly Func<Task>? _prepareForShutdown;
    private readonly Func<Task>? _finishAudioSaves;

    public bool IsShuttingDown { get; private set; }
    internal Task ShutdownCompletion { get; private set; } = Task.CompletedTask;

    public WindowsShutdownHandler(
        ILogService logService,
        ICancellationService cancellationService,
        ITelemetryService? telemetryService = null,
        ICaptureMemoryService? captureMemory = null,
        Action? exitApplication = null,
        Func<Task>? prepareForShutdown = null,
        Func<Task>? finishAudioSaves = null)
        : this(
            logService,
            cancellationService,
            new WindowsAppRestartService(),
            telemetryService, captureMemory, exitApplication, prepareForShutdown, finishAudioSaves)
    {
    }

    internal WindowsShutdownHandler(
        ILogService logService,
        ICancellationService cancellationService,
        IWindowsAppRestartService restartService,
        ITelemetryService? telemetryService = null,
        ICaptureMemoryService? captureMemory = null,
        Action? exitApplication = null,
        Func<Task>? prepareForShutdown = null,
        Func<Task>? finishAudioSaves = null)
    {
        _logService = logService;
        _cancellationService = cancellationService;
        _restartService = restartService;
        _telemetryService = telemetryService;
        _captureMemory = captureMemory;
        _exitApplication = exitApplication ?? (() => Microsoft.UI.Xaml.Application.Current.Exit());
        _prepareForShutdown = prepareForShutdown;
        _finishAudioSaves = finishAudioSaves;
    }

    public async Task<bool> TryRestartAsync(CancellationToken cancellationToken)
    {
        // Windows ends this process on a successful restart without going through ShutdownCoreAsync.
        while (!IsShuttingDown && _finishAudioSaves?.Invoke() is { IsCompleted: false } pending)
        {
            await pending.WaitAsync(cancellationToken);
        }
        if (IsShuttingDown) return false;
        cancellationToken.ThrowIfCancellationRequested();

        TrackShutdownRequested("restart");
        global::Windows.ApplicationModel.Core.AppRestartFailureReason restartError =
            _restartService.Restart(string.Empty);

        switch (restartError)
        {
            case global::Windows.ApplicationModel.Core.AppRestartFailureReason.NotInForeground:
                _logService.LogWarning("The app is not in the foreground.");
                break;
            case global::Windows.ApplicationModel.Core.AppRestartFailureReason.RestartPending:
                _logService.LogWarning("Another restart is currently pending.");
                break;
            case global::Windows.ApplicationModel.Core.AppRestartFailureReason.InvalidUser:
                _logService.LogWarning("Current user is not signed in or not a valid user.");
                break;
            case global::Windows.ApplicationModel.Core.AppRestartFailureReason.Other:
                _logService.LogWarning("Failure restarting.");
                break;
        }

        return false;
    }

    public void Shutdown()
    {
        if (IsShuttingDown)
        {
            return;
        }

        // Cancellation and window closure can re-enter Shutdown. Claim the
        // transition before invoking telemetry or application cleanup.
        IsShuttingDown = true;
        ShutdownCompletion = ShutdownCoreAsync();
    }

    private async Task ShutdownCoreAsync()
    {
        try
        {
            await RunCleanupAsync(() =>
            {
                TrackShutdownRequested("exit");
                return Task.CompletedTask;
            });
            await RunCleanupAsync(_cancellationService.CancelAllAsync);
            // Auto-save still needs the retained recording and capture memory to publish its saved path.
            await RunCleanupAsync(() => _finishAudioSaves?.Invoke() ?? Task.CompletedTask);
            // Both operations may need the UI dispatcher to finish cancellation.
            // Never synchronously block it with GetAwaiter().GetResult().
            await Task.WhenAll(
                RunCleanupAsync(() => _prepareForShutdown?.Invoke() ?? Task.CompletedTask),
                RunCleanupAsync(() => _captureMemory?.StopAsync() ?? Task.CompletedTask));
        }
        finally
        {
            // Let WinUI unwind the window callback and shut down its dispatcher.
            // Environment.Exit tears down FrameworkUdk/CoreMessaging from inside
            // Window.Closed and can fail-fast during endpoint revocation.
            _exitApplication();
        }
    }

    private async Task RunCleanupAsync(Func<Task> cleanup)
    {
        try
        {
            await cleanup();
        }
        catch (OperationCanceledException)
        {
            // Cancellation is an expected outcome while stopping work.
        }
        catch (Exception exception)
        {
            _logService.LogException(exception, "Error during shutdown.");
        }
    }

    private void TrackShutdownRequested(string source)
    {
        _telemetryService?.TrackEvent(
            TelemetryEvents.AppShutdownRequested,
            new Dictionary<string, object?>
            {
                [TelemetryProperties.Source] = source
            });
    }
}
