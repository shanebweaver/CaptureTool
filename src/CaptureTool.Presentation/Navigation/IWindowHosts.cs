using CaptureTool.Application.Abstractions.Navigation;
using CaptureTool.Domain.Capture;

namespace CaptureTool.Presentation.Navigation;

internal interface IMainWindowHost : INavigationHandler
{
    nint Handle { get; }
    void Show();
    void Hide();
    void ResumeMediaPlayback();
    void ExcludeWindowFromCapture(bool exclude);
    Task PrepareForShutdownAsync();
}

internal interface ISelectionOverlayHost : IDisposable
{
    event EventHandler? LostFocus;
    void UpdateOptions(CaptureOptions options);
    void Activate();
    void SuspendFocusMonitoring();
}

internal interface ICaptureOverlayHost : IDisposable
{
    void Activate();
    Task WaitUntilReadyAsync(CancellationToken cancellationToken);
}

internal interface IOverlayHostFactory
{
    ISelectionOverlayHost CreateSelection(CaptureOptions options);
    ICaptureOverlayHost CreateCapture(NewCaptureArgs args);
}
