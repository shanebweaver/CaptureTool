using CaptureTool.Domain.Capture;

namespace CaptureTool.Application.Abstractions.Settings;

public static class CaptureTypeSettingValues
{
    public const string Remember = "remember";
    public const string Rectangle = "rectangle";
    public const string Window = "window";
    public const string Monitor = "monitor";

    public static CaptureType Resolve(string? preference, string? lastCaptureType)
        => Parse(preference) ?? Parse(lastCaptureType) ?? CaptureType.Rectangle;

    public static CaptureType? Parse(string? value) => value switch
    {
        Rectangle => CaptureType.Rectangle,
        Window => CaptureType.Window,
        Monitor => CaptureType.FullScreen,
        _ => null,
    };

    public static string? Serialize(CaptureType captureType) => captureType switch
    {
        CaptureType.Rectangle => Rectangle,
        CaptureType.Window => Window,
        CaptureType.FullScreen => Monitor,
        _ => null,
    };
}
