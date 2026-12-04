namespace CaptureTool.Application.Abstractions.Telemetry;

public static class OverlayTelemetry
{
    public const string Failed = "overlay.failed";

    // Validate these independently of other events' failure dimension vocabularies.
    public static bool IsAllowedDimension(string dimension, string value) => dimension switch
    {
        TelemetryProperties.Surface => IsNamedValue<OverlaySurface>(value),
        TelemetryProperties.FailureStage => IsNamedValue<OverlayFailureStage>(value),
        TelemetryProperties.FailureReason => IsNamedValue<OverlayFailureReason>(value),
        _ => false
    };

    private static bool IsNamedValue<T>(string value) where T : struct, Enum =>
        Enum.TryParse(value, out T parsed) && Enum.IsDefined(parsed) && parsed.ToString() == value;
}
