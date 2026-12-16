using FlaUI.Core.AutomationElements;
using FlaUI.Core.Input;
using FlaUI.UIA3;
using System.Drawing;

namespace CaptureTool.UiTests;

public sealed partial class ImageEditTextExtractionUiTests
{
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    [TestCategory("UI")]
    public void LiveAudioWaveform_PauseResizeCancelRestartAndFinalize(bool failStop)
    {
        if (!ShouldRunUiTests()) Assert.Inconclusive("Enable isolated desktop UI tests.");
        using var dpi = new DesktopDpiScope();
        string repo = FindRepositoryRoot();
        string isolated = Path.Combine(repo, "tests", "CaptureTool.UiTests", "TestResults", "artifacts", "live-audio", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(isolated);
        string data = Path.Combine(isolated, "data");
        using var app = LaunchApp(ResolveAppExecutablePath(repo), string.Empty, data, Path.Combine(isolated, "temp"),
            "en-US", liveAudioFixture: failStop ? "stop-failure" : "pulses");
        using var automation = new UIA3Automation();
        var window = WaitForMainWindow(app, automation, AppLaunchTimeout);
        try
        {
            window.SetForeground();
            WaitForElementByName(window, automation, "Audio recording", InteractionTimeout).AsButton().Invoke();
            var record = Element("AudioCapture_StartRecordingButton");
            var timeline = Element("AudioWaveform_Time");
            var position = timeline.Patterns.RangeValue.Pattern;
            Assert.IsTrue(position.IsReadOnly.Value);
            Assert.AreEqual(0, position.Value.Value);
            Thread.Sleep(200);
            Assert.AreEqual(0, position.Value.Value, "Monitoring must not start the recording timeline.");
            record.Patterns.Invoke.Pattern.Invoke();
            WaitFor(() => position.Value.Value >= (failStop ? .5 : 9.5) ? window : null, InteractionTimeout, "recorded frames");
            Element("AudioCapture_PauseButton").Patterns.Invoke.Pattern.Invoke();
            Thread.Sleep(150);
            double paused = position.Value.Value;
            Thread.Sleep(350);
            Assert.AreEqual(paused, position.Value.Value, .00001, "Pause must freeze frame time.");

            if (!failStop)
            {
                foreach (int width in new[] { 720, 1100, 1400 })
                {
                    window.Patterns.Transform.Pattern.Resize(width, 760);
                    Thread.Sleep(200);
                    Assert.AreEqual(paused, position.Value.Value, .00001, "Resize cannot change recording time.");
                    var bounds = timeline.BoundingRectangle;
                    Mouse.Click(new Point(bounds.Left + bounds.Width / 4, bounds.Top + bounds.Height / 2));
                    Assert.AreEqual(paused, position.Value.Value, .00001, "Capture waveform clicks cannot seek.");
                    using (var touch = new TouchInput())
                    {
                        touch.Down(1, new Point(bounds.Left + bounds.Width / 4, bounds.Top + bounds.Height / 2));
                        touch.Up(1);
                        touch.Down(1, new Point(bounds.Left + bounds.Width / 4, bounds.Top + bounds.Height / 2));
                        touch.Move(1, new Point(bounds.Left + bounds.Width * 3 / 4, bounds.Top + bounds.Height / 2));
                        touch.Up(1);
                    }
                    Thread.Sleep(100);
                    Assert.AreEqual(paused, position.Value.Value, .00001, "Capture waveform touch taps and drags cannot seek or resume recording.");
                    string screenshot = Path.Combine(isolated, $"paused-{width}.png");
                    window.CaptureToFile(screenshot); TestContext.AddResultFile(screenshot);
                    AssertLiveHeadAndPulse(screenshot, window, timeline, paused);
                }

                Element("AudioCapture_PauseButton").Patterns.Invoke.Pattern.Invoke();
                WaitFor(() => position.Value.Value > paused + .2 ? window : null, InteractionTimeout, "resumed frames");
                Element("AudioCapture_CancelButton").Patterns.Invoke.Pattern.Invoke();
                WaitForElementByName(window, automation, "Discard recording", InteractionTimeout).AsButton().Invoke();
                WaitFor(() => record.IsEnabled && position.Value.Value == 0 ? window : null, InteractionTimeout, "cleared canceled waveform");
                Assert.IsFalse(Directory.EnumerateFiles(data, "*.wav", SearchOption.AllDirectories).Any(), "Cancel removes the temporary recording.");
                record.Patterns.Invoke.Pattern.Invoke();
                WaitFor(() => position.Value.Value > .2 && position.Value.Value < 2 ? window : null, InteractionTimeout, "new recording clock");
            }

            Element("AudioCapture_StopButton").Patterns.Invoke.Pattern.Invoke();
            if (failStop)
            {
                Element("AudioCapture_Error");
                WaitFor(() => record.IsEnabled && position.Value.Value == 0 ? window : null, InteractionTimeout, "recoverable capture failure");
            }
            else
            {
                Element("AudioEdit_CommandBar");
                var playback = Element("AudioWaveform_Time").Patterns.RangeValue.Pattern;
                WaitFor(() => !playback.IsReadOnly.Value && playback.Maximum.Value > 0 ? window : null, InteractionTimeout, "finalized file waveform");
                string file = Directory.EnumerateFiles(data, "*.wav", SearchOption.AllDirectories).Single();
                long frames = (new FileInfo(file).Length - 46) / 4;
                Assert.AreEqual(frames / 48000d, playback.Maximum.Value, .002, "Playback duration comes from the finalized WAV.");
            }
        }
        finally
        {
            if (app.IsProcessRunning())
            {
                string screenshot = Path.Combine(isolated, "completed.png");
                window.CaptureToFile(screenshot); TestContext.AddResultFile(screenshot);
            }
            string log = Path.Combine(isolated, "temp", "capturetool.log");
            if (File.Exists(log)) TestContext.AddResultFile(log);
        }
        AutomationElement Element(string id) => WaitForElement(window, automation, id, InteractionTimeout);
    }

    private static void AssertLiveHeadAndPulse(string screenshot, Window window, AutomationElement timeline, double seconds)
    {
        using var bitmap = new Bitmap(screenshot);
        var bounds = timeline.BoundingRectangle;
        var windowBounds = window.BoundingRectangle;
        int left = bounds.Left - windowBounds.Left;
        int top = bounds.Top - windowBounds.Top;
        int y = top + (int)(bounds.Height * .4);
        var head = Enumerable.Range(left, bounds.Width).Where(x =>
        {
            Color pixel = bitmap.GetPixel(x, y);
            return pixel.R > 100 && pixel.R > pixel.G + 40 && pixel.R > pixel.B + 30;
        }).ToArray();
        Assert.IsTrue(head.Length is >= 1 and <= 6, "One red capture head must be visible.");
        Assert.AreEqual(left + bounds.Width / 2d, head.Average(), 2, "The capture head remains centered.");
        // The desktop DPI helper keeps screenshot and UIA geometry in the same physical-pixel space.
        double scale = GetDpiForWindow(window.Properties.NativeWindowHandle.Value) / 96d;
        double pulseTime = Math.Floor(seconds - .2);
        double expected = left + bounds.Width / 2d - (seconds - pulseTime) * 48 * scale;
        var pulse = Enumerable.Range((int)Math.Floor(expected) - 9, 19).Where(x =>
        {
            Color pixel = bitmap.GetPixel(x, y);
            return pixel.B > pixel.R + 25 && pixel.B > pixel.G + 10;
        }).ToArray();
        Assert.IsNotEmpty(pulse, "The pulse must use saved-frame time at the fixed capture scale.");
        Assert.AreEqual(expected, pulse.Average(), 5);
    }
}
