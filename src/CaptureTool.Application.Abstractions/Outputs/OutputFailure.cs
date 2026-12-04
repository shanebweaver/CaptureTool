using CaptureTool.Application.Abstractions.Telemetry;

namespace CaptureTool.Application.Abstractions.Outputs;

/// <summary>Bounded diagnostic categories. Exception messages and paths stay in local logs.</summary>
public sealed record OutputFailure(string Stage, string Reason)
{
    public static OutputFailure FromException(Exception exception, string stage)
    {
        if (exception is OutputOperationException output) return output.Failure;
        if (exception.InnerException is not null)
        {
            OutputFailure inner = FromException(exception.InnerException, stage);
            if (inner.Reason != TelemetryFailureReasons.Unknown) return inner;
        }

        string reason = exception.HResult switch
        {
            unchecked((int)0x80070070) or unchecked((int)0x80070027) => TelemetryFailureReasons.DiskFull,
            unchecked((int)0x80070020) or unchecked((int)0x80070021) => TelemetryFailureReasons.FileBusy,
            unchecked((int)0x80070002) or unchecked((int)0x80070003) => TelemetryFailureReasons.FileMissing,
            unchecked((int)0x800700CE) or unchecked((int)0x8007007B) => TelemetryFailureReasons.InvalidPath,
            unchecked((int)0x80070005) => TelemetryFailureReasons.AccessDenied,
            unchecked((int)0x800401D0) => TelemetryFailureReasons.ClipboardBusy,
            _ => exception switch
            {
                UnauthorizedAccessException => TelemetryFailureReasons.AccessDenied,
                FileNotFoundException or DirectoryNotFoundException => TelemetryFailureReasons.FileMissing,
                PathTooLongException or ArgumentException => TelemetryFailureReasons.InvalidPath,
                OutOfMemoryException => TelemetryFailureReasons.ResourceExhausted,
                IOException => TelemetryFailureReasons.OutputUnavailable,
                _ => TelemetryFailureReasons.Unknown
            }
        };
        return new(stage, reason);
    }
}
