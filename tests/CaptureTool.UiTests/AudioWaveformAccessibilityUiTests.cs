using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.UIA3;

namespace CaptureTool.UiTests;

public sealed partial class ImageEditTextExtractionUiTests
{
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    [TestCategory("UI")]
    public void LiveAudioWaveform_StatusAndAccessibleTimeDoNotAnnounceEveryTick(bool missingWaveform)
    {
        if (!ShouldRunUiTests()) Assert.Inconclusive("Enable isolated desktop UI tests.");
        using var dpi = new DesktopDpiScope();
        string repo = FindRepositoryRoot();
        string isolated = Path.Combine(repo, "tests", "CaptureTool.UiTests", "TestResults", "artifacts", "waveform-accessibility", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(isolated);
        using var app = LaunchApp(ResolveAppExecutablePath(repo), string.Empty, Path.Combine(isolated, "data"),
            Path.Combine(isolated, "temp"), "en-US", liveAudioFixture: missingWaveform ? "unknown-waveform" : "pulses");
        using var automation = new UIA3Automation();
        var window = WaitForMainWindow(app, automation, AppLaunchTimeout);
        try
        {
            window.SetForeground();
            WaitForElementByName(window, automation, "Audio recording", InteractionTimeout).AsButton().Invoke();
            var timeline = Element("AudioWaveform_Time");
            var progress = timeline.Patterns.RangeValue.Pattern;
            Assert.AreEqual(ControlType.Text, timeline.ControlType);
            Assert.IsTrue(timeline.IsEnabled, "A read-only recording timeline remains available to assistive technology.");
            Assert.IsFalse(timeline.Properties.IsKeyboardFocusable.Value);
            Assert.IsTrue(progress.IsReadOnly.Value);
            Assert.IsEmpty(timeline.FindAllChildren(), "Bars and ruler labels are not separate focus targets.");
            Assert.AreEqual("Ready to record", Element("AudioCapture_Status").Name);
            Assert.AreEqual("Ready to record", timeline.ItemStatus);
            Assert.AreEqual("Recorded 0:00", timeline.Patterns.Value.Pattern.Value.Value);
            Element("AudioCapture_StartRecordingButton").Patterns.Invoke.Pattern.Invoke();
            WaitFor(() => progress.Value.Value > .3 ? window : null, InteractionTimeout, "recorded audio");
            Assert.AreEqual("Recording", Element("AudioCapture_Status").Name);
            if (missingWaveform)
                Assert.AreEqual("The waveform is unavailable. Recorded audio is unaffected.", Element("AudioCapture_WaveformNotice").Name);
            else
                Assert.IsNull(Find("AudioCapture_WaveformNotice"));
            Assert.IsNull(Find("AudioCapture_Error"));
            int announcements = 0;
            using var events = timeline.RegisterPropertyChangedEvent(TreeScope.Element,
                (_, _, _) => Interlocked.Increment(ref announcements), automation.PropertyLibrary.Element.ItemStatus,
                automation.PropertyLibrary.RangeValue.Value, automation.PropertyLibrary.Value.Value);
            double start = progress.Value.Value;
            WaitFor(() => progress.Value.Value > Math.Max(start + .5, 2.5) ? window : null, InteractionTimeout, "silent accessible time updates");
            Assert.AreEqual(0, Volatile.Read(ref announcements), "Recording ticks must not announce time or state repeatedly.");
            Element("AudioCapture_PauseButton").Patterns.Invoke.Pattern.Invoke();
            WaitFor(() => Element("AudioCapture_PauseButton").Name == "Resume recording" ? window : null, InteractionTimeout, "resume action");
            Assert.AreEqual("Recording paused", Element("AudioCapture_Status").Name);
            Assert.AreEqual("Recording paused", timeline.ItemStatus);
            StringAssert.StartsWith(timeline.Patterns.Value.Pattern.Value.Value, "Recorded ");
            WaitFor(() => Volatile.Read(ref announcements) > 0 ? window : null, InteractionTimeout, "accessible pause transition");
            double paused = progress.Value.Value;
            string status = timeline.ItemStatus;
            string time = timeline.Patterns.Value.Pattern.Value.Value;
            foreach (var size in new[] { (500, 374), (720, 540), (1100, 760) })
            {
                window.Patterns.Transform.Pattern.Resize(size.Item1, size.Item2);
                Thread.Sleep(200);
                Assert.AreEqual(paused, progress.Value.Value);
                Assert.AreEqual(status, timeline.ItemStatus);
                Assert.AreEqual(time, timeline.Patterns.Value.Pattern.Value.Value);
                Assert.IsTrue(window.BoundingRectangle.Contains(timeline.BoundingRectangle));
                Assert.IsTrue(window.BoundingRectangle.Contains(Element("AudioCapture_Status").BoundingRectangle));
                if (missingWaveform) Assert.IsTrue(window.BoundingRectangle.Contains(Element("AudioCapture_WaveformNotice").BoundingRectangle));
                string screenshot = Path.Combine(isolated, $"paused-{size.Item1}.png");
                window.CaptureToFile(screenshot); TestContext.AddResultFile(screenshot);
            }
            Element("AudioCapture_StopButton").Patterns.Invoke.Pattern.Invoke();
            Element("AudioEdit_CommandBar");
            var playback = Element("AudioWaveform_Time");
            WaitFor(() => !playback.Patterns.RangeValue.Pattern.IsReadOnly.Value ? window : null, InteractionTimeout, "playable recording despite visualization status");
            Assert.AreEqual(ControlType.Slider, playback.ControlType);
            StringAssert.Contains(playback.Patterns.Value.Pattern.Value.Value, "0:00 of ");
            double target = playback.Patterns.RangeValue.Pattern.Maximum.Value / 2;
            playback.Patterns.RangeValue.Pattern.SetValue(target);
            WaitFor(() => Math.Abs(playback.Patterns.RangeValue.Pattern.Value.Value - target) < .02 ? window : null, InteractionTimeout, "accessible playback seek");
            StringAssert.Contains(playback.Patterns.Value.Pattern.Value.Value, " of ");
            var range = playback.Patterns.RangeValue.Pattern;
            var play = Element("PlayPauseButton");
            range.SetValue(0);
            WaitFor(() => range.Value.Value == 0 ? window : null, InteractionTimeout, "playback reset");
            play.Patterns.Invoke.Pattern.Invoke();
            WaitFor(() => playback.ItemStatus == "Playing" && range.Value.Value > .1 ? window : null, InteractionTimeout, "accessible playing state");
            Thread.Sleep(100);
            int playbackAnnouncements = 0;
            using var playbackEvents = playback.RegisterPropertyChangedEvent(TreeScope.Element,
                (_, _, _) => Interlocked.Increment(ref playbackAnnouncements), automation.PropertyLibrary.Element.ItemStatus,
                automation.PropertyLibrary.RangeValue.Value, automation.PropertyLibrary.Value.Value);
            double playingStart = range.Value.Value;
            WaitFor(() => range.Value.Value > playingStart + .4 ? window : null, InteractionTimeout, "quiet playback clock");
            Assert.AreEqual(0, Volatile.Read(ref playbackAnnouncements), "Playback ticks must not repeatedly announce position.");
            play.Patterns.Invoke.Pattern.Invoke();
            WaitFor(() => playback.ItemStatus == "Paused" && Volatile.Read(ref playbackAnnouncements) > 0 ? window : null,
                InteractionTimeout, "accessible playback pause");
            Thread.Sleep(100);
            Interlocked.Exchange(ref playbackAnnouncements, 0);
            range.SetValue(target);
            WaitFor(() => Math.Abs(range.Value.Value - target) < .02 && Volatile.Read(ref playbackAnnouncements) > 0 ? window : null,
                InteractionTimeout, "explicit seek notification");
        }
        finally
        {
            if (app.IsProcessRunning())
            {
                string screenshot = Path.Combine(isolated, "completed.png");
                window.CaptureToFile(screenshot); TestContext.AddResultFile(screenshot);
            }
        }
        AutomationElement Element(string id) => WaitForElement(window, automation, id, InteractionTimeout);
        AutomationElement? Find(string id) => window.FindAllDescendants(automation.ConditionFactory.ByAutomationId(id)).FirstOrDefault(element => !element.IsOffscreen);
    }
}
