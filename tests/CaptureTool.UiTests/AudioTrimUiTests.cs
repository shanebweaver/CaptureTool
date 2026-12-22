using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;
using FlaUI.UIA3;
using System.Drawing;

namespace CaptureTool.UiTests;

public sealed partial class ImageEditTextExtractionUiTests
{
    [TestMethod]
    [TestCategory("UI")]
    public void AudioTrim_DragAdjustPreviewSaveAndReset() => RunWaveformScenario(false, trim: true);

    [TestMethod]
    [TestCategory("UI")]
    public void AudioTrim_VariableBitRateMp3LastTenMilliseconds() => RunWaveformScenario(false, mp3: true, trim: true);

    private static string[] Previews(string folder)
    {
        var scratch = Path.Combine(folder, "temp", "Scratch");
        return Directory.EnumerateDirectories(scratch, "audio-trim-preview-*")
            .SelectMany(path => Directory.EnumerateFiles(path, "*.wav"))
            .Where(path => !Path.GetFileName(path).StartsWith(".CaptureTool-", StringComparison.Ordinal))
            .ToArray();
    }

    private void VerifyMp3TailTrim(Window window, UIA3Automation automation, AutomationElement timeline, string recording)
    {
        WaitForElementRemoved(window, automation, "AudioWaveform_Status", InteractionTimeout);
        var folder = Path.GetDirectoryName(recording)!;
        var range = timeline.Patterns.RangeValue.Pattern;
        WaitForElement(window, automation, "AudioEdit_TrimButton", InteractionTimeout).Patterns.Toggle.Pattern.Toggle();
        WaitForElement(window, automation, "AudioEdit_TrimStart", InteractionTimeout).Focus();
        Keyboard.Type(VirtualKeyShort.END);
        WaitFor(() => Math.Abs(range.Maximum.Value - range.Minimum.Value - .01) < .0001 ? window : null,
            InteractionTimeout, "last 10 ms of MP3");
        // The MP3 container ends after its last decoded sample. The last possible
        // selection still needs to have all 441 stereo frames at 44.1 kHz.
        WaitFor(() => Previews(folder) is [var path] && new FileInfo(path).Length == 44 + 441 * 2 * sizeof(short) ? window : null,
            InteractionTimeout, "MP3 tail preview");
        var play = WaitForElement(window, automation, "PlayPauseButton", InteractionTimeout);
        WaitFor(() => play.IsEnabled ? window : null, InteractionTimeout, "MP3 tail ready");
        play.Patterns.Invoke.Pattern.Invoke();
        WaitFor(() => play.Name == "Play" && Math.Abs(range.Value.Value - range.Maximum.Value) < .0001 ? window : null,
            InteractionTimeout, "playback reaches the last decoded MP3 frame");
    }

    private void VerifyAudioTrim(Window window, UIA3Automation automation, int processId,
        AutomationElement timeline, string recording)
    {
        AutomationElement Element(string id) => WaitForElement(window, automation, id, InteractionTimeout);
        var range = timeline.Patterns.RangeValue.Pattern;
        var trim = Element("AudioEdit_TrimButton");
        var toggle = trim.Patterns.Toggle.Pattern;
        var trimBounds = trim.BoundingRectangle;
        var saveBounds = Element("AudioEdit_Save").BoundingRectangle;
        var folder = Path.GetDirectoryName(recording)!;
        var original = File.ReadAllBytes(recording);
        toggle.Toggle();
        var start = Element("AudioEdit_TrimStart");
        var end = Element("AudioEdit_TrimEnd");
        var reset = Element("AudioEdit_ResetTrim");
        Assert.IsFalse(reset.IsEnabled);
        Assert.AreEqual("Reset trim", reset.Name);
        var bounds = start.BoundingRectangle;
        var center = new Point(bounds.Left + bounds.Width / 2, bounds.Top + bounds.Height / 2);
        MovePointer(center);
        Mouse.Down(MouseButton.Left);
        try { MovePointer(new Point(center.X + timeline.BoundingRectangle.Width / 5, center.Y)); }
        finally { Mouse.Up(MouseButton.Left); }
        WaitFor(() => Math.Abs(range.Minimum.Value - 2) < .03 ? window : null, InteractionTimeout, "start handle drag");
        end.Focus();
        Keyboard.Type(VirtualKeyShort.HOME);
        WaitFor(() => Math.Abs(range.Maximum.Value - range.Minimum.Value - .01) < .0001 ? window : null,
            InteractionTimeout, "minimum selection");
        // Even when the selection is shorter than one display tick, the player
        // must have only those 480 mono frames available.
        WaitFor(() => Previews(folder) is [var path] && new FileInfo(path).Length == 44 + 480 * sizeof(short) ? window : null,
            InteractionTimeout, "10 ms PCM preview");
        var shortPlay = Element("PlayPauseButton");
        WaitFor(() => shortPlay.IsEnabled ? window : null, InteractionTimeout, "short preview ready");
        shortPlay.Patterns.Invoke.Pattern.Invoke();
        WaitFor(() => shortPlay.Name == "Play" && Math.Abs(range.Value.Value - range.Maximum.Value) < .0001 ? window : null,
            InteractionTimeout, "short preview reaches its endpoint");
        end.Focus();
        Keyboard.Type(VirtualKeyShort.END);
        Keyboard.Type(VirtualKeyShort.LEFT);
        WaitFor(() => Math.Abs(range.Maximum.Value - 9.9) < .001 ? window : null, InteractionTimeout, "end handle nudge");
        WaitFor(() => Element("AudioEdit_TrimEndTime").Name == "0:09.90" ? window : null, InteractionTimeout, "end time readout");
        Assert.IsTrue(reset.IsEnabled);
        Assert.AreEqual(trimBounds, trim.BoundingRectangle, "Entering trim must keep the toggle under the pointer.");
        Assert.AreEqual(saveBounds, Element("AudioEdit_Save").BoundingRectangle);
        Assert.IsGreaterThanOrEqualTo(Element("AudioEdit_CommandBar").BoundingRectangle.Bottom, reset.BoundingRectangle.Top);
        Assert.IsLessThanOrEqualTo(timeline.BoundingRectangle.Top, reset.BoundingRectangle.Bottom);
        string screenshot = Path.Combine(folder, "trim.png");
        window.CaptureToFile(screenshot);
        TestContext.AddResultFile(screenshot);
        toggle.Toggle();
        WaitForElementRemoved(window, automation, "AudioEdit_TrimStart", InteractionTimeout);
        WaitForElementRemoved(window, automation, "AudioEdit_ResetTrim", InteractionTimeout);
        Assert.AreEqual(trimBounds, trim.BoundingRectangle);
        double from = range.Minimum.Value, to = range.Maximum.Value;
        Assert.AreEqual(2, from, .03);
        Assert.AreEqual(9.9, to, .001);

        var play = Element("PlayPauseButton");
        WaitFor(() => play.IsEnabled && Previews(folder).Length == 1 ? window : null, InteractionTimeout, "replacement preview ready");
        range.SetValue(to - .4);
        WaitFor(() => Math.Abs(range.Value.Value - (to - .4)) < .025 ? window : null, InteractionTimeout, "seek inside selection");
        play.Patterns.Invoke.Pattern.Invoke();
        WaitFor(() => play.Name == "Play" && Math.Abs(range.Value.Value - to) < .001 ? window : null,
            InteractionTimeout, "playback stops at the cut");
        play.Patterns.Invoke.Pattern.Invoke();
        WaitFor(() => play.Name == "Pause" && range.Value.Value > from && range.Value.Value < from + 1 ? window : null,
            InteractionTimeout, "replay from trim start");
        play.Patterns.Invoke.Pattern.Invoke();

        var save = Element("AudioEdit_Save");
        save.Click();
        var factory = automation.ConditionFactory;
        var dialog = factory.ByClassName("#32770").And(factory.ByProcessId(processId)).And(factory.ByControlType(ControlType.Window));
        var picker = WaitFor(() => window.FindFirstDescendant(dialog) ?? automation.GetDesktop().FindFirstChild(dialog),
            InteractionTimeout, "trimmed audio save dialog");
        string output = Path.Combine(folder, "trimmed.wav");
        var name = WaitForElement(picker, automation, "1001", InteractionTimeout).AsTextBox();
        name.Focus();
        string target = Path.ChangeExtension(output, null);
        name.Text = target;
        Assert.AreEqual(target, name.Text);
        var accept = factory.ByAutomationId("1").And(factory.ByControlType(ControlType.Button));
        WaitFor(() => picker.FindFirstDescendant(accept), InteractionTimeout, "save button").Patterns.Invoke.Pattern.Invoke();
        WaitFor(() => File.Exists(output) && save.IsEnabled ? window : null, InteractionTimeout, "saved selection");
        Assert.AreEqual(to - from, (new FileInfo(output).Length - 44) / 96000d, .0001);
        CollectionAssert.AreEqual(File.ReadAllBytes(output), File.ReadAllBytes(Previews(folder).Single()));
        CollectionAssert.AreEqual(original, File.ReadAllBytes(recording));
        toggle.Toggle();
        window.Patterns.Transform.Pattern.Resize(500, 374);
        var compactReset = Element("AudioEdit_ResetTrim");
        WaitFor(() => compactReset.BoundingRectangle.Top >= timeline.BoundingRectangle.Bottom ? window : null,
            InteractionTimeout, "reset beside the times in a short window");
        Thread.Sleep(200); // Let the toolbar finish sliding into its click position before capturing it.
        var endTime = Element("AudioEdit_TrimEndTime");
        Assert.IsLessThanOrEqualTo(compactReset.BoundingRectangle.Left, endTime.BoundingRectangle.Right);
        Assert.IsLessThanOrEqualTo(endTime.BoundingRectangle.Top, Element("AudioEdit_TrimEnd").BoundingRectangle.Bottom);
        string compact = Path.Combine(folder, "trim-compact.png");
        window.CaptureToFile(compact);
        TestContext.AddResultFile(compact);
        compactReset.Click();
        WaitFor(() => range.Minimum.Value == 0 && range.Maximum.Value == 10 ? window : null, InteractionTimeout, "full range restored");
        WaitFor(() => Previews(folder).Length == 0 ? window : null, InteractionTimeout, "reset releases all preview files");

        // Resetting after Save as is a new edit relative to the last saved selection.
        WaitForElementByName(window, automation, "File", InteractionTimeout).Patterns.ExpandCollapse.Pattern.Expand();
        Element("AppMenu_HomeItem").Patterns.Invoke.Pattern.Invoke();
        WaitForElementByName(window, automation, "Discard", InteractionTimeout).AsButton().Invoke();
        Element("Home_RecentCaptures");
    }
}
