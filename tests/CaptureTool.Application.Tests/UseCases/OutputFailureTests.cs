using CaptureTool.Application.Abstractions.Outputs;
using CaptureTool.Application.Abstractions.Telemetry;

namespace CaptureTool.Application.Tests.UseCases;

[TestClass]
public sealed class OutputFailureTests
{
    [TestMethod]
    [DataRow(unchecked((int)0x80070070), TelemetryFailureReasons.DiskFull)]
    [DataRow(unchecked((int)0x80070020), TelemetryFailureReasons.FileBusy)]
    [DataRow(unchecked((int)0x80070005), TelemetryFailureReasons.AccessDenied)]
    [DataRow(unchecked((int)0x800401D0), TelemetryFailureReasons.ClipboardBusy)]
    public void NativeErrorsAreClassifiedWithoutMessages(int hresult, string reason)
    {
        var exception = new IOException(@"C:\private\capture.png", hresult);
        var failure = OutputFailure.FromException(exception, TelemetryFailureStages.Write);
        Assert.AreEqual(reason, failure.Reason);
        Assert.AreEqual(TelemetryFailureStages.Write, failure.Stage);
    }

    [TestMethod]
    public void WrappingKeepsTheOriginalStageAndNativeException()
    {
        var original = new IOException("private", unchecked((int)0x80070070));
        var wrapped = OutputOperationException.Wrap(original, TelemetryFailureStages.ProviderComplete);
        var outer = OutputOperationException.Wrap(wrapped, TelemetryFailureStages.Write);
        Assert.AreSame(wrapped, outer);
        Assert.AreSame(original, outer.InnerException);
        Assert.AreEqual(original.HResult, outer.HResult);
        Assert.AreEqual(TelemetryFailureStages.ProviderComplete, outer.Failure.Stage);
    }
}
