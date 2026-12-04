using CaptureTool.Presentation.Features.SelectionOverlay;

namespace CaptureTool.Presentation.Tests.Features;

[TestClass]
public sealed class SelectionOverlayFocusTrackerTests
{
    [TestMethod]
    public void DeniedActivation_DoesNotDismiss_AndReportsOnlyOnce()
    {
        var time = new Clock();
        var focus = new SelectionOverlayFocusTracker(time);
        focus.Reset();
        time.Advance(200);
        Assert.AreEqual(OverlayFocusChange.None, focus.Observe(false, false));
        time.Advance(1800);
        Assert.AreEqual(OverlayFocusChange.AcquisitionFailed, focus.Observe(false, false));
        time.Advance(10000);
        Assert.AreEqual(OverlayFocusChange.None, focus.Observe(false, false));
        Assert.AreEqual(OverlayFocusChange.None, focus.Observe(true, false));
        Assert.AreEqual(OverlayFocusChange.None, focus.Observe(false, false));
        time.Advance(400);
        Assert.AreEqual(OverlayFocusChange.Lost, focus.Observe(false, false));
    }

    [TestMethod]
    public void NullForegroundAfterAcquisition_DoesNotDismissOrCountTowardDeparture()
    {
        var time = new Clock();
        var focus = new SelectionOverlayFocusTracker(time);
        focus.Reset();
        focus.Observe(true, false);
        focus.Observe(false, false);
        time.Advance(200);
        Assert.AreEqual(OverlayFocusChange.None, focus.Observe(false, true));
        time.Advance(5000);
        Assert.AreEqual(OverlayFocusChange.None, focus.Observe(false, true));
        Assert.AreEqual(OverlayFocusChange.None, focus.Observe(false, false));
        time.Advance(400);
        Assert.AreEqual(OverlayFocusChange.Lost, focus.Observe(false, false));
    }

    [TestMethod]
    public void BriefDepartureOrSwitchBetweenOverlayWindows_DoesNotDismiss()
    {
        var time = new Clock();
        var focus = new SelectionOverlayFocusTracker(time);
        focus.Reset();
        focus.Observe(true, false);
        focus.Observe(false, false);
        time.Advance(200);
        focus.Observe(true, false);
        time.Advance(500);
        Assert.AreEqual(OverlayFocusChange.None, focus.Observe(true, false));
        Assert.AreEqual(OverlayFocusChange.None, focus.Observe(false, false));
        time.Advance(400);
        Assert.AreEqual(OverlayFocusChange.Lost, focus.Observe(false, false));
        Assert.AreEqual(OverlayFocusChange.None, focus.Observe(false, false));
    }

    [TestMethod]
    public void ResumeAfterFailedTransition_RequiresFreshFocusAcquisition()
    {
        var time = new Clock();
        var focus = new SelectionOverlayFocusTracker(time);
        focus.Reset();
        focus.Observe(true, false);
        focus.Observe(false, false);
        time.Advance(400);
        focus.Reset();
        Assert.AreEqual(OverlayFocusChange.None, focus.Observe(false, false));
        focus.Observe(true, false);
        focus.Observe(false, false);
        time.Advance(400);
        Assert.AreEqual(OverlayFocusChange.Lost, focus.Observe(false, false));
    }

    private sealed class Clock : TimeProvider
    {
        private long _milliseconds;
        public override long TimestampFrequency => 1000;
        public override long GetTimestamp() => _milliseconds;
        public void Advance(long milliseconds) => _milliseconds += milliseconds;
    }
}
