namespace CaptureTool.Application.Abstractions.Telemetry;

public static class TelemetryFailureStages
{
    public const string FirstFrame = "first_frame";
    public const string RecorderStart = "recorder_start";
    public const string Prepare = "prepare";
    public const string PickDestination = "pick_destination";
    public const string Render = "render";
    public const string Write = "write";
    public const string ProviderComplete = "provider_complete";
    public const string ClipboardPrepare = "clipboard_prepare";
    public const string ClipboardPublish = "clipboard_publish";
    public const string ClipboardFlush = "clipboard_flush";
    public const string Metadata = "metadata";
}
