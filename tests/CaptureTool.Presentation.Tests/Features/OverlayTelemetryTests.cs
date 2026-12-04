using CaptureTool.Application.Abstractions.Telemetry;
using CaptureTool.Infrastructure.Telemetry;
using System.ComponentModel;
using System.Runtime.InteropServices;

namespace CaptureTool.Presentation.Tests.Features;

[TestClass]
public sealed class OverlayTelemetryTests
{
    [TestMethod]
    public void OverlayFailure_ContainsReadableStageAndReason()
    {
        string name = PartnerCenterTelemetryEventNameFormatter.Format(OverlayTelemetry.Failed, new Dictionary<string, object?>
        {
            [TelemetryProperties.Surface] = OverlaySurface.Toolbar,
            [TelemetryProperties.FailureStage] = OverlayFailureStage.InitializeXaml,
            [TelemetryProperties.FailureReason] = OverlayFailureReason.WrongThread,
            ["exception"] = "private path and window title"
        });
        Assert.AreEqual("ct1_overlay_failed_toolbar_initialize_xaml_wrong_thread", name);
    }

    [TestMethod]
    public void OverlayFailure_RejectsUnreviewedDimensionsAndNumericEnumValues()
    {
        foreach (string value in new[] { @"C:\private\capture.png", "123", "0" })
        {
            string name = PartnerCenterTelemetryEventNameFormatter.Format(OverlayTelemetry.Failed, new Dictionary<string, object?>
            {
                [TelemetryProperties.Surface] = value,
                [TelemetryProperties.FailureStage] = value,
                [TelemetryProperties.FailureReason] = value
            });
            Assert.AreEqual("ct1_overlay_failed", name);
        }
    }

    [TestMethod]
    public void OverlayFailure_AllAllowedCombinationsFitWithoutHashing()
    {
        foreach (var surface in Enum.GetValues<OverlaySurface>())
        foreach (var stage in Enum.GetValues<OverlayFailureStage>())
        foreach (var reason in Enum.GetValues<OverlayFailureReason>())
        {
            string name = PartnerCenterTelemetryEventNameFormatter.Format(OverlayTelemetry.Failed, new Dictionary<string, object?>
            {
                [TelemetryProperties.Surface] = surface,
                [TelemetryProperties.FailureStage] = stage,
                [TelemetryProperties.FailureReason] = reason
            });
            Assert.IsLessThan(96, name.Length, name);
        }
    }

    [TestMethod]
    [DataRow(unchecked((int)0x8001010E), OverlayFailureReason.WrongThread)]
    [DataRow(unchecked((int)0x80000013), OverlayFailureReason.Closed)]
    [DataRow(unchecked((int)0x80070005), OverlayFailureReason.AccessDenied)]
    [DataRow(unchecked((int)0x8007000E), OverlayFailureReason.ResourceExhausted)]
    public void NativeFailure_PreservesExceptionLocallyAndClassifiesHResult(int hresult, OverlayFailureReason reason)
    {
        var original = new COMException("private native details", hresult);
        var failure = new OverlayFailureException(OverlaySurface.Border, OverlayFailureStage.InitializeXaml, original);
        Assert.AreSame(original, failure.InnerException);
        Assert.AreEqual(hresult, failure.HResult);
        Assert.AreEqual(reason, failure.Reason);
        Assert.AreSame(failure, OverlayFailureException.At(OverlaySurface.Capture, OverlayFailureStage.Initialize, failure));
    }

    [TestMethod]
    public void Win32Failure_UsesNativeErrorCode_AndCancellationIsNotWrapped()
    {
        var failure = new OverlayFailureException(OverlaySurface.Toolbar, OverlayFailureStage.CreateWindow, new Win32Exception(1400));
        Assert.AreEqual(OverlayFailureReason.TargetUnavailable, failure.Reason);
        var canceled = new OperationCanceledException();
        Assert.AreSame(canceled, OverlayFailureException.At(OverlaySurface.Selection, OverlayFailureStage.Initialize, canceled));
    }

    [TestMethod]
    public void LegacyUseCaseFailureEvent_RemainsUnchanged() => Assert.AreEqual(
        "ct1_use_case_completed_open_capture_overlay_failed",
        PartnerCenterTelemetryEventNameFormatter.Format(TelemetryEvents.UseCaseCompleted, new Dictionary<string, object?>
        {
            [TelemetryProperties.Action] = "OpenCaptureOverlay",
            [TelemetryProperties.Outcome] = TelemetryOutcomes.Failed
        }));
}
