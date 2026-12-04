using CaptureTool.Application.Abstractions.Logging;
using CaptureTool.Application.Abstractions.Telemetry;

namespace CaptureTool.Presentation.Navigation;

internal sealed class OverlayFailureReporter(ILogService log, ITelemetryService telemetry)
{
    public void Report(Exception exception, OverlaySurface surface, OverlayFailureStage stage)
    {
        if (exception is OperationCanceledException) return;
        var failure = exception as OverlayFailureException ?? new(surface, stage, exception);
        try { log.LogException(failure, $"Overlay failure: {failure.Surface}/{failure.Stage}/{failure.Reason}"); }
        catch { /* Diagnostics must not interrupt host recovery. */ }
        try { telemetry.TrackEvent(OverlayTelemetry.Failed, new Dictionary<string, object?>
        {
            [TelemetryProperties.Surface] = failure.Surface.ToString(),
            [TelemetryProperties.FailureStage] = failure.Stage.ToString(),
            [TelemetryProperties.FailureReason] = failure.Reason.ToString()
        }); }
        catch { /* Diagnostics must not interrupt host recovery. */ }
    }
}
