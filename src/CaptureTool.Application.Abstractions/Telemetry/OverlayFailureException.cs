using System.ComponentModel;

namespace CaptureTool.Application.Abstractions.Telemetry;

public enum OverlaySurface { Selection, Capture, Toolbar, Border, Shadow }
public enum OverlayFailureStage
{
    Initialize, EnumerateWindows, CaptureScreens, CreateWindow, DisplayAffinity,
    InitializeXaml, CreateView, LoadView, Activate, FocusAcquire, RestorePrevious
}
public enum OverlayFailureReason
{
    AccessDenied, ResourceExhausted, WrongThread, Closed, InvalidArgument,
    TargetUnavailable, Timeout, ForegroundUnavailable, NativeFailure, Unexpected
}

/// <summary>Preserves the original exception locally and exposes only bounded diagnostic categories.</summary>
public sealed class OverlayFailureException : Exception
{
    public OverlaySurface Surface { get; }
    public OverlayFailureStage Stage { get; }
    public OverlayFailureReason Reason { get; }

    public OverlayFailureException(OverlaySurface surface, OverlayFailureStage stage, Exception innerException,
        OverlayFailureReason? reason = null)
        : base($"Overlay startup failed at {surface}/{stage}.", innerException)
    {
        Surface = surface;
        Stage = stage;
        Reason = reason ?? Classify(innerException);
        HResult = innerException.HResult;
    }

    public static Exception At(OverlaySurface surface, OverlayFailureStage stage, Exception exception) =>
        exception is OverlayFailureException or OperationCanceledException
            ? exception
            : new OverlayFailureException(surface, stage, exception);

    private static OverlayFailureReason Classify(Exception exception)
    {
        int code = exception is Win32Exception win32 ? win32.NativeErrorCode : exception.HResult;
        return code switch
        {
            5 or unchecked((int)0x80070005) => OverlayFailureReason.AccessDenied,
            8 or 14 or unchecked((int)0x8007000E) => OverlayFailureReason.ResourceExhausted,
            unchecked((int)0x8001010E) => OverlayFailureReason.WrongThread,
            unchecked((int)0x80000013) => OverlayFailureReason.Closed,
            87 or unchecked((int)0x80070057) => OverlayFailureReason.InvalidArgument,
            1400 or unchecked((int)0x80070578) => OverlayFailureReason.TargetUnavailable,
            _ when exception is TimeoutException => OverlayFailureReason.Timeout,
            _ when exception is OutOfMemoryException => OverlayFailureReason.ResourceExhausted,
            _ when exception is UnauthorizedAccessException => OverlayFailureReason.AccessDenied,
            _ when exception is ObjectDisposedException => OverlayFailureReason.Closed,
            _ when exception is ArgumentException => OverlayFailureReason.InvalidArgument,
            _ when exception is Win32Exception or System.Runtime.InteropServices.COMException => OverlayFailureReason.NativeFailure,
            _ => OverlayFailureReason.Unexpected
        };
    }
}
