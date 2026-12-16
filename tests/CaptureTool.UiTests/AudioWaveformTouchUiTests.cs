using FlaUI.Core.AutomationElements;
using FlaUI.UIA3;
using System.Drawing;
using System.Globalization;

namespace CaptureTool.UiTests;

public sealed partial class ImageEditTextExtractionUiTests
{
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    [TestCategory("UI")]
    public void AudioWaveform_TouchTapDragResizeCancelAndSecondContact(bool playing)
        => RunWaveformScenario(false, touchPlaying: playing);

    private void VerifyTouchWaveformNavigation(Window window, UIA3Automation automation, AutomationElement timeline, bool playing, string artifacts)
    {
        var progress = timeline.Patterns.RangeValue.Pattern;
        var play = WaitForElement(window, automation, "PlayPauseButton", InteractionTimeout);
        var readout = WaitForElement(window, automation, "AudioWaveform_PositionText", InteractionTimeout);
        window.Patterns.Transform.Pattern.Resize(1100, 760);
        using var touch = new TouchInput();
        try
        {
            Start();
            touch.Down(1, PointAt(.05)); touch.Up(1);
            At(.5, playing); // Leading silence is a touch target too.

            Start();
            touch.Down(1, PointAt(.3));
            WaitFor(() => play.Name == "Play" ? window : null, InteractionTimeout, "touch pauses playback");
            double original = progress.Value.Value;
            touch.Move(1, PointAt(.8)); PreviewAt(8);
            Thread.Sleep(200);
            Assert.AreEqual(original, progress.Value.Value, .02, "Touch motion only changes the preview.");
            window.Patterns.Transform.Pattern.Resize(800, 760);
            Thread.Sleep(250);
            PreviewAt(8);
            Assert.AreEqual(original, progress.Value.Value, .02, "Resize cannot seek while a finger is held still.");
            Snapshot("touch-resized-preview");
            touch.Up(1);
            At(8, playing); // Releasing without movement commits the preserved preview.

            Start();
            touch.Down(1, PointAt(.3));
            WaitFor(() => play.Name == "Play" ? window : null, InteractionTimeout, "first contact preview");
            double firstContactPosition = progress.Value.Value;
            touch.Move(1, PointAt(.8)); PreviewAt(8);
            touch.Down(2, PointAt(.15));
            touch.Move(2, PointAt(.4)); touch.Up(2);
            Thread.Sleep(200);
            PreviewAt(8);
            Assert.AreEqual(firstContactPosition, progress.Value.Value, .02, "A second finger cannot seek or complete the first gesture.");
            touch.Up(1); At(8, playing);

            Start();
            touch.Down(1, PointAt(.4));
            WaitFor(() => play.Name == "Play" ? window : null, InteractionTimeout, "cancelable touch preview");
            double cancelPosition = progress.Value.Value;
            touch.Move(1, PointAt(.65)); PreviewAt(6.5);
            touch.Cancel(1);
            At(cancelPosition, playing);

            Start();
            touch.Down(1, PointAt(.4));
            WaitFor(() => play.Name == "Play" ? window : null, InteractionTimeout, "focus cancellation preview");
            double focusPosition = progress.Value.Value;
            touch.Move(1, PointAt(.7)); PreviewAt(7);
            play.Focus();
            At(focusPosition, playing);
            touch.Up(1);
            At(focusPosition, playing);

            Pause();
            foreach (double edge in new[] { -.02, 1.02 })
            {
                touch.Down(1, PointAt(.4));
                touch.Move(1, PointAt(edge));
                touch.Up(1);
                At(edge < 0 ? 0 : 10, false);
            }
            Snapshot("touch-completed");
        }
        catch
        {
            Snapshot("touch-failure");
            TestContext.WriteLine($"Confirmed time: {progress.Value.Value}; preview: {readout.Name}; transport: {play.Name}");
            throw;
        }

        Point PointAt(double fraction)
        {
            var bounds = timeline.BoundingRectangle;
            return new((int)Math.Round(bounds.Left + bounds.Width * fraction), bounds.Top + bounds.Height / 2);
        }
        void PreviewAt(double expected) => WaitFor(() => Math.Abs(ParseTime(readout.Name) - expected) < .03 ? window : null,
            InteractionTimeout, $"touch preview at {expected}");
        void At(double expected, bool shouldPlay) => WaitFor(() => Math.Abs(progress.Value.Value - expected) < (shouldPlay ? .5 : .03)
            && play.Name == (shouldPlay ? "Pause" : "Play") ? window : null, InteractionTimeout, $"confirmed time {expected}, playing={shouldPlay}");
        void Pause()
        {
            if (play.Name == "Pause") play.Patterns.Invoke.Pattern.Invoke();
            WaitFor(() => play.Name == "Play" ? window : null, InteractionTimeout, "paused touch setup");
        }
        void Start()
        {
            Pause(); progress.SetValue(2); At(2, false);
            if (playing)
            {
                play.Patterns.Invoke.Pattern.Invoke();
                WaitFor(() => progress.Value.Value > 2.1 ? window : null, InteractionTimeout, "playing touch setup");
            }
        }
        void Snapshot(string name)
        {
            string path = Path.Combine(artifacts, name + ".png");
            window.CaptureToFile(path); TestContext.AddResultFile(path);
        }
        static double ParseTime(string text)
        {
            string[] parts = text.Split(':');
            return double.Parse(parts[0], CultureInfo.InvariantCulture) * 60 + double.Parse(parts[1], CultureInfo.InvariantCulture);
        }
    }
}
