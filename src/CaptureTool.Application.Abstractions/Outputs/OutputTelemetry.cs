using CaptureTool.Application.Abstractions.Telemetry;

namespace CaptureTool.Application.Abstractions.Outputs;

public static class OutputTelemetry
{
    public static void TrackFailure(ITelemetryService? telemetry, string mediaType, string operation, OutputFailure failure)
    {
        telemetry?.TrackEvent(TelemetryEvents.OutputDiagnostic, new Dictionary<string, object?>
        {
            [TelemetryProperties.MediaType] = mediaType,
            [TelemetryProperties.Operation] = operation,
            [TelemetryProperties.FailureStage] = failure.Stage,
            [TelemetryProperties.FailureReason] = failure.Reason
        });
    }
}
