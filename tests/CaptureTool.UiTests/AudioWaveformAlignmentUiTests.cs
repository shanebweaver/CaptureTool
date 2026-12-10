using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.UIA3;
using System.Drawing;
using System.Text.Json;

namespace CaptureTool.UiTests;

public sealed partial class ImageEditTextExtractionUiTests
{
    [TestMethod]
    [TestCategory("UI")]
    public void AudioWaveform_KnownPulsesAlignWithPlaybackPosition() => RunWaveformScenario(malformedRiffLength: false);

    [TestMethod]
    [TestCategory("UI")]
    public void AudioWaveform_FailureAndRetryPreserveMediaPosition() => RunWaveformScenario(malformedRiffLength: true);

    private void RunWaveformScenario(bool malformedRiffLength)
    {
        if (!ShouldRunUiTests()) Assert.Inconclusive("Enable isolated desktop UI tests.");
        using var dpi = new DesktopDpiScope();
        string repo = FindRepositoryRoot();
        string isolated = Path.Combine(repo, "tests", "CaptureTool.UiTests", "TestResults", "artifacts", "audio-waveform", Guid.NewGuid().ToString("N"));
        string data = Path.Combine(isolated, "data");
        Directory.CreateDirectory(data);
        string image = Path.Combine(isolated, "startup.png");
        CreateOcrFixtureImage(image);
        string recording = Path.Combine(isolated, "pulses.wav");
        using (var writer = new BinaryWriter(File.Create(recording)))
        {
            const int rate = 48000, frames = rate * 10;
            writer.Write("RIFF"u8); writer.Write(36 + frames * 2); writer.Write("WAVEfmt "u8);
            writer.Write(16); writer.Write((short)1); writer.Write((short)1); writer.Write(rate);
            writer.Write(rate * 2); writer.Write((short)2); writer.Write((short)16);
            writer.Write("data"u8); writer.Write(frames * 2);
            for (int frame = 0; frame < frames; frame++)
            {
                double seconds = frame / (double)rate;
                bool pulse = seconds >= .95 && seconds < 9.05 && Math.Abs(seconds - Math.Round(seconds)) < .05;
                writer.Write(pulse ? (short)(22000 * Math.Sin(2 * Math.PI * 440 * seconds)) : (short)0);
            }
        }
        if (malformedRiffLength)
        {
            // Windows can play the intact data chunk, while waveform preparation
            // rejects the truncated RIFF container. Exercise waveform-only failure
            // using an actual file rather than replacing the playback engine.
            using var stream = new FileStream(recording, FileMode.Open, FileAccess.Write);
            stream.Position = 4;
            using var writer = new BinaryWriter(stream);
            writer.Write((uint)(stream.Length + 128));
        }
        using (var stream = File.Create(Path.Combine(data, "RecentCaptures.json")))
        using (var json = new Utf8JsonWriter(stream))
        {
            json.WriteStartArray(); json.WriteStartObject(); json.WriteString("FilePath", recording);
            json.WriteNumber("CaptureFileType", 2); json.WriteNumber("Origin", 0);
            json.WriteString("LastActivityUtc", DateTime.UtcNow); json.WriteEndObject(); json.WriteEndArray();
        }

        using var app = LaunchApp(ResolveAppExecutablePath(repo), image, data, Path.Combine(isolated, "temp"), "en-US");
        using var automation = new UIA3Automation();
        var window = WaitForMainWindow(app, automation, AppLaunchTimeout);
        Element("ImageEdit_CommandBar");
        WaitForElementByName(window, automation, "File", InteractionTimeout).Click();
        Element("AppMenu_HomeItem").Patterns.Invoke.Pattern.Invoke();
        var captures = Element("Home_RecentCaptures");
        WaitFor(() => captures.FindFirstDescendant(automation.ConditionFactory.ByControlType(ControlType.ListItem)), InteractionTimeout, "pulse recording").DoubleClick();
        Element("AudioEdit_CommandBar");
        var progress = Element("ProgressSlider").Patterns.RangeValue.Pattern;
        if (malformedRiffLength)
        {
            var retry = Element("AudioWaveform_Retry");
            Assert.IsTrue(retry.IsEnabled);
            double target = progress.Minimum.Value + (progress.Maximum.Value - progress.Minimum.Value) * .5;
            progress.SetValue(target);
            retry.Patterns.Invoke.Pattern.Invoke();
            WaitFor(() => Element("AudioWaveform_Retry").IsEnabled ? window : null, InteractionTimeout, "waveform retry completes");
            Assert.AreEqual(target, progress.Value.Value, .01, "Retrying a waveform does not reset media position.");
            string screenshot = Path.Combine(isolated, "waveform-only-failure.png");
            window.CaptureToFile(screenshot);
            TestContext.AddResultFile(screenshot);
            return;
        }
        List<string> misaligned = [];
        List<string> measurements = [];
        foreach (int width in new[] { 1100, 800, 1400 })
        {
            window.Patterns.Transform.Pattern.Resize(width, 760);
            progress.SetValue(progress.Minimum.Value + (progress.Maximum.Value - progress.Minimum.Value) * .5);
            Thread.Sleep(700);
            string screenshot = Path.Combine(isolated, $"pulses-{width}.png");
            window.CaptureToFile(screenshot);
            TestContext.AddResultFile(screenshot);
            using var bitmap = new Bitmap(screenshot);
            // Find the neutral head and colored pulses independently in the rendered
            // image, so this does not repeat the app's layout formula. Comparing
            // against the background supports both light and dark desktop themes.
            int scanY = (int)(bitmap.Height * .45);
            Color background = bitmap.GetPixel(20, scanY);
            var headPixels = Enumerable.Range(20, bitmap.Width - 40).Where(x =>
            {
                Color pixel = bitmap.GetPixel(x, scanY);
                int chroma = Math.Max(pixel.R, Math.Max(pixel.G, pixel.B)) - Math.Min(pixel.R, Math.Min(pixel.G, pixel.B));
                int contrast = Math.Abs(pixel.R - background.R) + Math.Abs(pixel.G - background.G) + Math.Abs(pixel.B - background.B);
                return chroma < 25 && contrast > 150;
            }).ToArray();
            Assert.IsTrue(headPixels.Length is >= 1 and <= 5, "Expected one narrow playhead in the waveform.");
            double head = headPixels.Average();
            var pulsePixels = Enumerable.Range(20, bitmap.Width - 40).Where(x =>
            {
                Color pixel = bitmap.GetPixel(x, scanY);
                return Math.Max(pixel.R, Math.Max(pixel.G, pixel.B)) - Math.Min(pixel.R, Math.Min(pixel.G, pixel.B)) > 80;
            }).ToArray();
            List<double> pulses = [];
            for (int i = 0; i < pulsePixels.Length;)
            {
                int first = pulsePixels[i], last = first;
                while (++i < pulsePixels.Length && pulsePixels[i] - last <= 6) last = pulsePixels[i];
                pulses.Add((first + last) / 2d);
            }
            Assert.IsGreaterThanOrEqualTo(5, pulses.Count, "Expected at least five visible pulse groups.");
            double error = Math.Abs(pulses[4] - head);
            measurements.Add($"Width {width}: fifth pulse={pulses[4]:F1}, head={head:F1}, error={error:F1} px");
            if (error > 4) misaligned.Add($"{width}px window: {error:F1}px error");
        }
        string report = Path.Combine(isolated, "alignment.txt");
        File.WriteAllLines(report, measurements);
        TestContext.AddResultFile(report);
        TestContext.WriteLine(string.Join(Environment.NewLine, measurements));
        Assert.IsEmpty(misaligned, string.Join(Environment.NewLine, misaligned));

        AutomationElement Element(string id) => WaitForElement(window, automation, id, InteractionTimeout);
    }
}
