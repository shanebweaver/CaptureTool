using CaptureTool.Tests.Fixtures;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;
using FlaUI.UIA3;

namespace CaptureTool.UiTests;

public sealed partial class ImageEditTextExtractionUiTests
{
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    [TestCategory("UI")]
    public void VideoResume_ClosingSelectionRestoresPausedPlayback(bool trimmed)
    {
        if (!ShouldRunUiTests()) Assert.Inconclusive("Enable isolated desktop UI tests.");
        using var dpi = new DesktopDpiScope();
        string repo = FindRepositoryRoot();
        string folder = Path.Combine(repo, "tests", "CaptureTool.UiTests", "TestResults", "artifacts",
            "video-resume", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        string video = Path.Combine(folder, "Video.mp4");
        VideoAudioFixture.CreateAsync(video, TestContext.CancellationToken, withAudio: false).GetAwaiter().GetResult();
        string image = Path.Combine(folder, "startup.png");
        CreateOcrFixtureImage(image);
        using var app = LaunchApp(ResolveAppExecutablePath(repo), image, Path.Combine(folder, "data"),
            Path.Combine(folder, "temp"), "en-US");
        using var automation = new UIA3Automation();
        var window = WaitForMainWindow(app, automation, AppLaunchTimeout);
        AutomationElement Element(string id) => WaitForElement(window, automation, id, InteractionTimeout);
        Element("ImageEdit_CommandBar");
        OpenVideoFromFileMenu(app, window, automation, video);
        string? previewPath = null;
        string PreviewFile() => Directory.EnumerateDirectories(Path.Combine(folder, "temp", "Scratch"), "video-trim-preview-*")
            .SelectMany(directory => Directory.EnumerateFiles(directory, "*.mp4")).Single();
        if (trimmed)
        {
            var toggle = Element("VideoEdit_TrimButton").Patterns.Toggle.Pattern;
            toggle.Toggle();
            Element("StartThumb").Focus();
            Keyboard.Type(VirtualKeyShort.RIGHT);
            Keyboard.Type(VirtualKeyShort.RIGHT);
            toggle.Toggle();
            WaitFor(() => Element("TimeElapsedElement").Name.EndsWith("0:00:00", StringComparison.Ordinal)
                && Element("TimeRemainingElement").Name.EndsWith("0:00:08", StringComparison.Ordinal)
                ? window : null, InteractionTimeout, "eight-second rendered preview");
            previewPath = PreviewFile();

            // A dirty editor is retired when starting a new capture. Keep the saved edit open.
            var save = WaitForElementByName(window, automation, "Save as", InteractionTimeout);
            var factory = automation.ConditionFactory;
            var dialog = factory.ByControlType(ControlType.Window).And(factory.ByName("Save As").Or(factory.ByName("Save")));
            var existing = automation.GetDesktop().FindAllDescendants(dialog)
                .Select(element => element.Properties.NativeWindowHandle.Value).ToHashSet();
            save.Click();
            var picker = WaitFor(() => automation.GetDesktop().FindAllDescendants(dialog)
                .FirstOrDefault(element => !existing.Contains(element.Properties.NativeWindowHandle.Value)),
                InteractionTimeout, "trimmed video save dialog");
            string output = Path.Combine(folder, "trimmed.mp4");
            var name = WaitForElement(picker, automation, "1001", InteractionTimeout).AsTextBox();
            name.Focus();
            name.Text = Path.ChangeExtension(output, null);
            var accept = factory.ByAutomationId("1").And(factory.ByControlType(ControlType.Button));
            WaitFor(() => picker.FindFirstDescendant(accept), InteractionTimeout, "save button").Patterns.Invoke.Pattern.Invoke();
            WaitFor(() => File.Exists(output) && save.IsEnabled ? window : null, InteractionTimeout, "saved selection");
        }

        var progress = Element("ProgressSlider").Patterns.RangeValue.Pattern;
        double maximum = progress.Maximum.Value;
        progress.SetValue(maximum * .4);
        WaitFor(() => Math.Abs(progress.Value.Value / maximum - .4) < .03 ? window : null,
            InteractionTimeout, "initial video seek");
        window.Focus();
        Keyboard.TypeSimultaneously(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_N);
        var close = WaitFor(() => automation.GetDesktop()
            .FindAllChildren(automation.ConditionFactory.ByProcessId(app.ProcessId))
            .Select(host => host.FindFirstDescendant(automation.ConditionFactory.ByAutomationId("SelectionOverlay_CloseButton")))
            .FirstOrDefault(button => button != null), InteractionTimeout, "selection close button");
        close.AsButton().Invoke();
        WaitFor(() => !window.IsOffscreen && Element("VideoEdit_TrimButton").IsEnabled ? window : null,
            InteractionTimeout, "video editor visible after selection");
        WaitFor(() =>
        {
            var current = Element("ProgressSlider").Patterns.RangeValue.Pattern;
            return Math.Abs(current.Value.Value / maximum - .4) < .03 ? window : null;
        }, InteractionTimeout, "restored video position");
        if (trimmed) Assert.AreEqual(previewPath, PreviewFile(), "Resume must reuse the completed preview.");
        Assert.AreEqual("Play", Element("PlayPauseButton").Name);
        Element("PlayPauseButton").Patterns.Invoke.Pattern.Invoke();
        WaitFor(() => Element("ProgressSlider").Patterns.RangeValue.Pattern.Value.Value > maximum * .5 ? window : null,
            InteractionTimeout, "media clock advancing after returning from selection");
    }
}
