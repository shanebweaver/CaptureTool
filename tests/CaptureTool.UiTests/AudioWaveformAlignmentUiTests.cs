using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;
using FlaUI.UIA3;
using System.Drawing;
using System.Text.Json;

namespace CaptureTool.UiTests;

public sealed partial class ImageEditTextExtractionUiTests
{
    [TestMethod]
    [TestCategory("UI")]
    public void AudioWaveform_KnownPulsesAlignWithPlaybackPosition() => RunWaveformScenario(malformedFile: false);

    [TestMethod]
    [TestCategory("UI")]
    public void AudioWaveform_TaggedMp3OpensFromRecentsAndAlignsWithPlayback() => RunWaveformScenario(false, mp3: true);

    [TestMethod]
    [TestCategory("UI")]
    [DataRow(false)]
    [DataRow(true)]
    public void AudioExport_ConvertsAndKeepsOriginalDocument(bool mp3) => RunWaveformScenario(false, mp3: mp3, export: true);

    [TestMethod]
    [TestCategory("UI")]
    public void AudioExport_CancelConversionPreservesConfirmedDestination() =>
        RunWaveformScenario(false, durationSeconds: 1800, export: true);

    [TestMethod]
    [TestCategory("UI")]
    public void AudioWaveform_TruncatedMp3ShowsMediaFailure() => RunWaveformScenario(malformedFile: true, mp3: true);

    [TestMethod]
    [TestCategory("UI")]
    public void AudioWaveform_FailureAndRetryPreserveMediaPosition() => RunWaveformScenario(malformedFile: true);

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    [TestCategory("UI")]
    public void AudioWaveform_KeyboardDragCancelAndResize(bool playing) => RunWaveformScenario(false, navigationPlaying: playing);

    [TestMethod]
    [DataRow(.01)]
    [DataRow(19.14)]
    [DataRow(7200d)]
    [TestCategory("UI")]
    public void AudioWaveform_FullDurationFitsAvailableWidth(double seconds) => RunWaveformScenario(false, durationSeconds: seconds);

    private void RunWaveformScenario(bool malformedFile, bool? navigationPlaying = null, double durationSeconds = 10,
        bool? touchPlaying = null, bool mp3 = false, bool export = false, bool trim = false)
    {
        if (!ShouldRunUiTests()) Assert.Inconclusive("Enable isolated desktop UI tests.");
        using var dpi = new DesktopDpiScope();
        string repo = FindRepositoryRoot();
        string isolated = Path.Combine(repo, "tests", "CaptureTool.UiTests", "TestResults", "artifacts", "audio-waveform", Guid.NewGuid().ToString("N"));
        string data = Path.Combine(isolated, "data");
        Directory.CreateDirectory(data);
        string image = Path.Combine(isolated, "startup.png");
        CreateOcrFixtureImage(image);
        string recording = Path.Combine(isolated, mp3 ? "pulses.MP3" : "pulses.wav");
        if (mp3)
        {
            File.Copy(Path.Combine(repo, "tests", "CaptureTool.Infrastructure.Edit.Windows.Tests", "Audio", "stereo-vbr.mp3"), recording);
        }
        else using (var writer = new BinaryWriter(File.Create(recording)))
        {
            int rate = durationSeconds > 60 ? 8000 : 48000;
            int frames = (int)Math.Round(rate * durationSeconds);
            writer.Write("RIFF"u8); writer.Write(36 + frames * 2); writer.Write("WAVEfmt "u8);
            writer.Write(16); writer.Write((short)1); writer.Write((short)1); writer.Write(rate);
            writer.Write(rate * 2); writer.Write((short)2); writer.Write((short)16);
            writer.Write("data"u8); writer.Write(frames * 2);
            if (durationSeconds > 60)
            {
                // Stream a real two-hour silent WAV without a huge managed fixture.
                byte[] silence = new byte[rate * 2];
                for (int second = 0; second < (int)durationSeconds; second++) writer.Write(silence);
            }
            else for (int frame = 0; frame < frames; frame++)
            {
                double seconds = frame / (double)rate;
                bool pulse = seconds >= .95 && seconds < 9.05 && Math.Abs(seconds - Math.Round(seconds)) < .05;
                writer.Write(pulse ? (short)(22000 * Math.Sin(2 * Math.PI * 440 * seconds)) : (short)0);
            }
        }
        if (malformedFile && mp3)
        {
            using var stream = File.OpenWrite(recording);
            stream.SetLength(16); // Only the start of the ID3 tag survives.
        }
        else if (malformedFile)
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
        window.SetForeground();
        var fileMenu = WaitForElementByName(window, automation, "File", InteractionTimeout);
        fileMenu.Patterns.ExpandCollapse.Pattern.Expand();
        Element("AppMenu_HomeItem").Patterns.Invoke.Pattern.Invoke();
        var captures = Element("Home_RecentCaptures");
        WaitFor(() => captures.FindFirstDescendant(automation.ConditionFactory.ByControlType(ControlType.ListItem)), InteractionTimeout, "pulse recording").Click();
        Element("AudioEdit_CommandBar");
        if (malformedFile && mp3)
        {
            WaitForElementByName(window, automation, "This media format or codec isn't supported.", InteractionTimeout);
            var retry = WaitForElementByName(window, automation, "Try again", InteractionTimeout);
            Assert.IsTrue(retry.IsEnabled);
            Assert.IsFalse(window.FindAllDescendants(automation.ConditionFactory.ByAutomationId("AudioWaveform_Time"))
                .Any(control => !control.IsOffscreen), "An unreadable MP3 must not show a playable timeline.");
            return;
        }
        var timeline = Element("AudioWaveform_Time");
        var progress = timeline.Patterns.RangeValue.Pattern;
        double tolerance = mp3 ? .08 : .0001; // Encoder delay and padding are included in the media duration.
        WaitFor(() => timeline.IsEnabled && Math.Abs(progress.Maximum.Value - durationSeconds) < tolerance ? window : null, InteractionTimeout, "confirmed audio duration");
        Assert.IsFalse(window.FindAllDescendants(automation.ConditionFactory.ByAutomationId("ProgressSlider"))
            .Any(slider => !slider.IsOffscreen), "The waveform replaces the transport seek slider.");
        if (trim)
        {
            if (mp3) VerifyMp3TailTrim(window, automation, timeline, recording);
            else VerifyAudioTrim(window, automation, app.ProcessId, timeline, recording);
            return;
        }
        if (export)
        {
            VerifyAudioExport(window, automation, app.ProcessId, timeline, recording, mp3, cancel: durationSeconds > 60);
            return;
        }
        if (touchPlaying is { } touch)
        {
            VerifyTouchWaveformNavigation(window, automation, timeline, touch, isolated);
            return;
        }
        if (navigationPlaying is { } playing)
        {
            VerifyWaveformNavigation(window, automation, timeline, playing, isolated);
            return;
        }
        if (durationSeconds != 10)
        {
            WaitFor(() => window.FindFirstDescendant(automation.ConditionFactory.ByAutomationId("AudioWaveform_Status")) is not { IsOffscreen: false } ? window : null,
                TimeSpan.FromSeconds(45), "completed waveform preparation");
            progress.SetValue(durationSeconds / 2);
            double confirmed = durationSeconds / 2;
            if (durationSeconds < .02)
            {
                // Media Foundation rounds a seek within a 10 ms WAV back to its
                // first frame. The head must follow confirmation, not the request.
                Thread.Sleep(200);
                confirmed = progress.Value.Value;
                Assert.IsTrue(confirmed >= 0 && confirmed <= durationSeconds);
            }
            else try
            {
                WaitFor(() => Math.Abs(progress.Value.Value - durationSeconds / 2) < .001 ? window : null, InteractionTimeout, "half-duration seek");
            }
            catch
            {
                TestContext.WriteLine($"Requested {durationSeconds / 2}, confirmed {progress.Value.Value}");
                throw;
            }
            foreach (int width in new[] { 720, 1100, 1400 })
            {
                window.Patterns.Transform.Pattern.Resize(width, 760);
                Thread.Sleep(250);
                Assert.AreEqual(confirmed, progress.Value.Value, .001, "Resize must not seek.");
                Assert.IsLessThan(window.BoundingRectangle.Width, timeline.BoundingRectangle.Width);
                string overview = Path.Combine(isolated, $"overview-{durationSeconds}-{width}.png");
                window.CaptureToFile(overview); TestContext.AddResultFile(overview);
                AssertWaveformHead(overview, window, timeline, confirmed / durationSeconds);
            }
            return;
        }
        if (malformedFile)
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
                // Unplayed bars are translucent. Include both halves of the pulse
                // under the head, while excluding the neutral head and background.
                return Math.Max(pixel.R, Math.Max(pixel.G, pixel.B)) - Math.Min(pixel.R, Math.Min(pixel.G, pixel.B)) > 35;
            }).ToArray();
            List<double> pulses = [];
            for (int i = 0; i < pulsePixels.Length;)
            {
                int first = pulsePixels[i], last = first;
                while (++i < pulsePixels.Length && pulsePixels[i] - last <= 6) last = pulsePixels[i];
                pulses.Add((first + last) / 2d);
            }
            Assert.HasCount(9, pulses, "Expected all nine pulses, including the unplayed ones.");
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

    private void VerifyWaveformNavigation(Window window, UIA3Automation automation, AutomationElement timeline, bool playing, string artifacts)
    {
        var progress = timeline.Patterns.RangeValue.Pattern;
        var play = WaitForElement(window, automation, "PlayPauseButton", InteractionTimeout);
        Assert.AreEqual("Playback position", timeline.Name);
        Assert.IsTrue(timeline.Properties.IsKeyboardFocusable.Value);
        Assert.IsEmpty(timeline.FindAllChildren(), "Individual bars and ruler labels are not accessibility children.");
        Assert.AreEqual(1, window.FindAllDescendants(automation.ConditionFactory.ByControlType(ControlType.Slider)).Count(item => !item.IsOffscreen));
        progress.SetValue(2.3); At(2.3);
        Assert.AreEqual("0:02.30", WaitForElement(window, automation, "AudioWaveform_PositionText", InteractionTimeout).Name,
            "Fractional readouts retain the trailing zero.");
        progress.SetValue(2); At(2);
        timeline.Focus();
        Keyboard.Type(VirtualKeyShort.RIGHT); At(3);
        ShiftArrow(VirtualKeyShort.RIGHT, 10);
        Keyboard.Type(VirtualKeyShort.HOME); At(0);
        VerifyEndpoint(0);
        Keyboard.Type(VirtualKeyShort.END); At(10);
        Keyboard.Type(VirtualKeyShort.LEFT); At(9);
        ShiftArrow(VirtualKeyShort.LEFT, 0);

        Start();
        MovePointer(PointAt(.3)); Mouse.Down(MouseButton.Left);
        try
        {
            WaitFor(() => play.Name == "Play" ? window : null, InteractionTimeout, "silent preview pauses playback");
            double original = progress.Value.Value;
            MovePointer(PointAt(.8)); Thread.Sleep(250);
            Assert.AreEqual(original, progress.Value.Value, .02, "Dragging must not seek the media clock.");
            string previewTime = WaitForElement(window, automation, "AudioWaveform_PositionText", InteractionTimeout).Name;
            string[] parts = previewTime.Split(':');
            double previewSeconds = double.Parse(parts[0], System.Globalization.CultureInfo.InvariantCulture) * 60 +
                double.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture);
            Assert.AreEqual(8, previewSeconds, .03, "The transport readout shows the uncommitted target during a drag.");
            string preview = Path.Combine(artifacts, "drag-preview.png");
            window.CaptureToFile(preview); TestContext.AddResultFile(preview);
            AssertWaveformHead(preview, window, timeline, .8);
            window.Patterns.Transform.Pattern.Resize(800, 760);
            Thread.Sleep(200);
            Assert.AreEqual(original, progress.Value.Value, .02, "Resize during drag must not seek.");
            MovePointer(PointAt(.65));
            Keyboard.Type(VirtualKeyShort.ESCAPE);
            if (playing)
                WaitFor(() => play.Name == "Pause" && progress.Value.Value > original ? window : null, InteractionTimeout, "cancel restores playing state");
            else At(original);
            Assert.IsLessThan(original + 1, progress.Value.Value, "Cancel returns to the original time, not the preview target.");
        }
        finally { Mouse.Up(MouseButton.Left); }

        Start();
        MovePointer(PointAt(.3)); Mouse.Down(MouseButton.Left);
        try
        {
            WaitFor(() => play.Name == "Play" ? window : null, InteractionTimeout, "second preview pauses playback");
            MovePointer(PointAt(.75));
            Thread.Sleep(200);
            double original = progress.Value.Value;
            window.Patterns.Transform.Pattern.Resize(1100, 760);
            Thread.Sleep(200);
            Assert.AreEqual(original, progress.Value.Value, .02, "Resize must preserve the confirmed clock until release.");
        }
        finally { Mouse.Up(MouseButton.Left); }
        WaitFor(() => Math.Abs(progress.Value.Value - 7.5) < .5 && play.Name == (playing ? "Pause" : "Play") ? window : null,
            InteractionTimeout, "release after resize commits the preserved preview and restores transport state");

        MovePointer(PointAt(.05)); Mouse.Click(); // Leading silence is a time-bearing target.
        WaitFor(() => Math.Abs(progress.Value.Value - .5) < .5 && play.Name == (playing ? "Pause" : "Play") ? window : null,
            InteractionTimeout, "clicking silence preserves transport state");
        Pause();
        foreach (double edge in new[] { -1d, 2d })
        {
            MovePointer(PointAt(.4)); Mouse.Down(MouseButton.Left);
            try { MovePointer(PointAt(edge)); }
            finally { Mouse.Up(MouseButton.Left); }
            At(edge < 0 ? 0 : 10);
        }
        progress.SetValue(5); At(5);
        var details = WaitForElement(window, automation, "Editor_DetailsToggle", InteractionTimeout);
        details.Patterns.Toggle.Pattern.Toggle();
        WaitForElement(window, automation, "CaptureDetailsPane", InteractionTimeout);
        At(5);
        details.Patterns.Toggle.Pattern.Toggle();
        WaitForElementRemoved(window, automation, "CaptureDetailsPane", InteractionTimeout);
        At(5);
        progress.SetValue(9.75); At(9.75);
        play.Patterns.Invoke.Pattern.Invoke();
        WaitFor(() => play.Name == "Play" && Math.Abs(progress.Value.Value - 10) < .0001 ? window : null,
            InteractionTimeout, "natural playback end retains the exact endpoint");
        VerifyEndpoint(1);
        play.Patterns.Invoke.Pattern.Invoke();
        WaitFor(() => play.Name == "Pause" && progress.Value.Value < 1 ? window : null, InteractionTimeout, "replay starts at the beginning");
        Pause();

        void VerifyEndpoint(double fraction)
        {
            Thread.Sleep(200); // Allow the compositor to present the confirmed seek.
            string screenshot = Path.Combine(artifacts, fraction == 0 ? "head-start.png" : "head-end.png");
            window.CaptureToFile(screenshot); TestContext.AddResultFile(screenshot);
            AssertWaveformHead(screenshot, window, timeline, fraction);
            AssertWaveformHeadTriangle(screenshot, window, timeline, fraction);
        }

        Point PointAt(double fraction)
        {
            var bounds = timeline.BoundingRectangle;
            return new Point((int)(bounds.Left + bounds.Width * fraction), (int)(bounds.Top + bounds.Height * .35));
        }
        void ShiftArrow(VirtualKeyShort key, double expected)
        {
            // Cursor arrows are extended keys. Without that flag Windows treats
            // the input as keypad navigation and synthesizes Shift-up messages.
            INPUT[] inputs =
            [
                INPUT.KeyboardInput(new KEYBDINPUT { wVk = (ushort)VirtualKeyShort.LSHIFT }),
                INPUT.KeyboardInput(new KEYBDINPUT { wVk = (ushort)key, dwFlags = KeyEventFlags.KEYEVENTF_EXTENDEDKEY }),
                INPUT.KeyboardInput(new KEYBDINPUT { wVk = (ushort)key, dwFlags = KeyEventFlags.KEYEVENTF_KEYUP | KeyEventFlags.KEYEVENTF_EXTENDEDKEY }),
                INPUT.KeyboardInput(new KEYBDINPUT { wVk = (ushort)VirtualKeyShort.LSHIFT, dwFlags = KeyEventFlags.KEYEVENTF_KEYUP })
            ];
            Assert.AreEqual((uint)inputs.Length, User32.SendInput((uint)inputs.Length, inputs, INPUT.Size));
            At(expected);
        }
        void At(double seconds)
        {
            try { WaitFor(() => Math.Abs(progress.Value.Value - seconds) < .025 ? window : null, InteractionTimeout, $"media position {seconds}"); }
            catch
            {
                string failure = Path.Combine(artifacts, "navigation-failure.png");
                window.CaptureToFile(failure); TestContext.AddResultFile(failure);
                TestContext.WriteLine($"Requested {seconds}, confirmed {progress.Value.Value}, transport {play.Name}");
                throw;
            }
        }
        void Pause()
        {
            if (play.Name == "Pause") play.Patterns.Invoke.Pattern.Invoke();
            WaitFor(() => play.Name == "Play" ? window : null, InteractionTimeout, "paused transport");
        }
        void Start()
        {
            Pause(); progress.SetValue(2); At(2);
            if (playing)
            {
                play.Patterns.Invoke.Pattern.Invoke();
                WaitFor(() => play.Name == "Pause" && progress.Value.Value > 2.1 ? window : null, InteractionTimeout, "playing transport");
            }
        }
    }

    private static void MovePointer(Point point)
    {
        // Cursor teleporting does not update WinUI's captured pointer data.
        // Inject an actual absolute movement across the virtual desktop.
        int left = User32.GetSystemMetrics(SystemMetric.SM_XVIRTUALSCREEN);
        int top = User32.GetSystemMetrics(SystemMetric.SM_YVIRTUALSCREEN);
        int width = User32.GetSystemMetrics(SystemMetric.SM_CXVIRTUALSCREEN);
        int height = User32.GetSystemMetrics(SystemMetric.SM_CYVIRTUALSCREEN);
        INPUT[] inputs = [INPUT.MouseInput(new MOUSEINPUT
        {
            dx = (int)Math.Round(Math.Clamp(point.X - left, 0, width - 1) * 65535d / (width - 1)),
            dy = (int)Math.Round(Math.Clamp(point.Y - top, 0, height - 1) * 65535d / (height - 1)),
            dwFlags = MouseEventFlags.MOUSEEVENTF_MOVE | MouseEventFlags.MOUSEEVENTF_ABSOLUTE | MouseEventFlags.MOUSEEVENTF_VIRTUALDESK
        })];
        Assert.AreEqual(1u, User32.SendInput(1, inputs, INPUT.Size));
    }

    private static void AssertWaveformHead(string screenshot, Window window, AutomationElement timeline, double fraction)
    {
        using var bitmap = new Bitmap(screenshot);
        var windowBounds = window.BoundingRectangle;
        var bounds = timeline.BoundingRectangle;
        int left = Math.Max(0, bounds.Left - windowBounds.Left);
        int right = Math.Min(bitmap.Width, bounds.Right - windowBounds.Left);
        int scanY = bounds.Top - windowBounds.Top + (int)(bounds.Height * .4);
        Color background = bitmap.GetPixel(Math.Min(right - 1, left + 10), scanY);
        var pixels = Enumerable.Range(left, right - left).Where(x =>
        {
            Color pixel = bitmap.GetPixel(x, scanY);
            int chroma = Math.Max(pixel.R, Math.Max(pixel.G, pixel.B)) - Math.Min(pixel.R, Math.Min(pixel.G, pixel.B));
            int contrast = Math.Abs(pixel.R - background.R) + Math.Abs(pixel.G - background.G) + Math.Abs(pixel.B - background.B);
            return chroma < 25 && contrast > 150;
        }).ToArray();
        Assert.IsTrue(pixels.Length is >= 1 and <= 5, "One visible head must represent the whole duration.");
        Assert.AreEqual(left + bounds.Width * fraction, pixels.Average(), 2, "Rendered head uses the same full-duration time mapping.");
    }

    private static void AssertWaveformHeadTriangle(string screenshot, Window window, AutomationElement timeline, double fraction)
    {
        using var bitmap = new Bitmap(screenshot);
        var bounds = timeline.BoundingRectangle;
        var windowBounds = window.BoundingRectangle;
        int anchor = (int)Math.Round(bounds.Left - windowBounds.Left + bounds.Width * fraction);
        int bodyY = bounds.Top - windowBounds.Top + (int)(bounds.Height * .4);
        Color background = bitmap.GetPixel(anchor + (fraction == 0 ? 20 : -20), bodyY);
        bool IsHead(int x, int y)
        {
            Color pixel = bitmap.GetPixel(x, y);
            int chroma = Math.Max(pixel.R, Math.Max(pixel.G, pixel.B)) - Math.Min(pixel.R, Math.Min(pixel.G, pixel.B));
            int contrast = Math.Abs(pixel.R - background.R) + Math.Abs(pixel.G - background.G) + Math.Abs(pixel.B - background.B);
            return chroma < 25 && contrast > 150;
        }
        int top = bounds.Top - windowBounds.Top;
        // At either endpoint only the triangle extends to both sides of the
        // anchor. This also tolerates antialiasing between its tip and the stem.
        Assert.IsTrue(Enumerable.Range(top, bodyY - top).Any(y => IsHead(anchor - 3, y) && IsHead(anchor + 3, y)),
            "The full triangle must extend to both sides of the endpoint.");
    }
}
