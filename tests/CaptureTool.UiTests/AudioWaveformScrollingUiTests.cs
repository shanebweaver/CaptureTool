using FlaUI.Core.AutomationElements;
using FlaUI.UIA3;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.Runtime.InteropServices;

namespace CaptureTool.UiTests;

public sealed partial class ImageEditTextExtractionUiTests
{
    [TestMethod]
    [DataRow("scrolling", 4.8)]
    [DataRow("scrolling-jitter", 4.8)]
    [DataRow("scrolling", 59.5)]
    [TestCategory("UI")]
    public void LiveAudioWaveform_ScrollsSmoothlyBetweenPublications(string fixture, double startAt)
    {
        if (!ShouldRunUiTests()) Assert.Inconclusive("Enable isolated desktop UI tests.");
        using var dpi = new DesktopDpiScope();
        string repo = FindRepositoryRoot();
        string isolated = Path.Combine(repo, "tests", "CaptureTool.UiTests", "TestResults", "artifacts", "waveform-motion", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(isolated);
        using var app = LaunchApp(ResolveAppExecutablePath(repo), string.Empty, Path.Combine(isolated, "data"),
            Path.Combine(isolated, "temp"), "en-US", liveAudioFixture: fixture);
        using var automation = new UIA3Automation();
        var window = WaitForMainWindow(app, automation, AppLaunchTimeout);
        List<(double Time, double X, double RulerX)> samples = [];
        try
        {
            window.SetForeground();
            WaitForElementByName(window, automation, "Audio recording", InteractionTimeout).AsButton().Invoke();
            var timeline = Element("AudioWaveform_Time");
            var position = timeline.Patterns.RangeValue.Pattern;
            window.Patterns.Transform.Pattern.Resize(1100, 760);
            Element("AudioCapture_StartRecordingButton").Patterns.Invoke.Pattern.Invoke();
            WaitFor(() => position.Value.Value >= startAt ? window : null, TimeSpan.FromSeconds(startAt + 10), "stable recorded pulse");
            window.SetForeground();
            var bounds = timeline.BoundingRectangle;
            double scale = GetDpiForWindow(window.Properties.NativeWindowHandle.Value) / 96d;
            double speed = 48 * scale;
            double initial = position.Value.Value;
            double pulseTime = Math.Floor(startAt) - 1;
            double rulerTime = Math.Floor((pulseTime - 1) / 2) * 2;
            double expected = bounds.Width / 2d - (initial - pulseTime) * speed;
            int waveY = (int)(bounds.Height * .4);
            using var frame = new Bitmap(bounds.Width, waveY + 1);
            using var graphics = Graphics.FromImage(frame);
            var timer = Stopwatch.StartNew();
            while (timer.Elapsed.TotalSeconds < 1.2)
            {
                DwmFlush(); // Sample presented pixels, rather than a UI timer or model position.
                // One screen copy observes ruler and waveform in the same frame.
                graphics.CopyFromScreen(bounds.Left, bounds.Top, 0, 0, frame.Size);
                double now = timer.Elapsed.TotalSeconds;
                double estimate = expected - now * speed;
                var pixels = Enumerable.Range(Math.Max(0, (int)estimate - 20), 40)
                    .Where(x => x < frame.Width && IsWavePixel(frame.GetPixel(x, waveY))).ToArray();
                Assert.IsNotEmpty(pixels, "The known, completed pulse stays visible while scrolling.");
                List<int> ink = [];
                double rulerEstimate = estimate - (pulseTime - rulerTime) * speed;
                for (int x = Math.Max(0, (int)rulerEstimate - 30); x < Math.Min(frame.Width, rulerEstimate + 30); x++)
                    for (int y = 0; y < (int)(20 * scale); y++)
                    {
                        Color pixel = frame.GetPixel(x, y);
                        if (pixel.R < 140 && Math.Abs(pixel.R - pixel.G) < 15 && Math.Abs(pixel.G - pixel.B) < 15) ink.Add(x);
                    }
                Assert.IsNotEmpty(ink, "The known ruler label stays visible while scrolling.");
                samples.Add((now, pixels.Average(), ink.Average()));
            }
            Assert.IsGreaterThan(25, samples.Select(sample => sample.X).Distinct().Count(), "Motion must occur between the 20 Hz data publications.");
            double lastMotion = samples[0].Time;
            for (int i = 1; i < samples.Count; i++)
            {
                var previous = samples[i - 1];
                var current = samples[i];
                double step = previous.X - current.X;
                Assert.IsGreaterThanOrEqualTo(-1d, step, "Completed audio must not jump backward.");
                Assert.IsLessThanOrEqualTo(speed * 1.25 * (current.Time - previous.Time) + 2, step,
                    "Pixel motion must follow elapsed time, without jumping between bar columns.");
                if (current.X != previous.X) lastMotion = current.Time;
                Assert.IsLessThan(.075, current.Time - lastMotion, "Steady audio must not produce visible scrolling stalls.");
                Assert.AreEqual(current.X - samples[0].X, current.RulerX - samples[0].RulerX, 2,
                    "Ruler text and waveform peaks must scroll together.");
            }
            double elapsed = samples[^1].Time - samples[0].Time;
            Assert.AreEqual(speed * elapsed, samples[0].X - samples[^1].X, speed * .15, "Steady scrolling retains the recorded-time scale.");

            Element("AudioCapture_PauseButton").Patterns.Invoke.Pattern.Invoke();
            Thread.Sleep(250);
            double paused = position.Value.Value;
            string screenshot = Path.Combine(isolated, "paused.png");
            window.CaptureToFile(screenshot); TestContext.AddResultFile(screenshot);
            AssertLiveHeadAndPulse(screenshot, window, timeline, paused);
            Thread.Sleep(200);
            Assert.AreEqual(paused, position.Value.Value, .00001);
        }
        finally
        {
            string report = Path.Combine(isolated, "motion.csv");
            File.WriteAllLines(report, new[] { "elapsedSeconds,pulseCenterPixels,rulerCenterPixels" }.Concat(samples.Select(sample =>
                string.Create(CultureInfo.InvariantCulture, $"{sample.Time:F6},{sample.X:F3},{sample.RulerX:F3}"))));
            TestContext.AddResultFile(report);
            if (app.IsProcessRunning())
            {
                string screenshot = Path.Combine(isolated, "completed.png");
                window.CaptureToFile(screenshot); TestContext.AddResultFile(screenshot);
            }
        }
        AutomationElement Element(string id) => WaitForElement(window, automation, id, InteractionTimeout);
        static bool IsWavePixel(Color pixel) => pixel.B > pixel.R + 25 && pixel.B > pixel.G + 10;
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmFlush();
}
