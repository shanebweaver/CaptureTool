using CaptureTool.Tests.Fixtures;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.UIA3;

namespace CaptureTool.UiTests;

public sealed partial class ImageEditTextExtractionUiTests
{
    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    [TestCategory("UI")]
    public void VideoAudioExport_PickerAndMissingTrack(bool withAudio)
    {
        if (!ShouldRunUiTests()) Assert.Inconclusive("Enable isolated desktop UI tests to run this check.");
        using var dpi = new DesktopDpiScope();
        string repo = FindRepositoryRoot();
        string folder = Path.Combine(repo, "tests", "CaptureTool.UiTests", "TestResults", "artifacts",
            "video-audio-export", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        string video = Path.Combine(folder, "Demo.v2.mp4");
        VideoAudioFixture.CreateAsync(video, TestContext.CancellationToken, withAudio).GetAwaiter().GetResult();
        var original = File.ReadAllBytes(video);
        string image = Path.Combine(folder, "startup.png");
        CreateOcrFixtureImage(image);
        using var app = LaunchApp(ResolveAppExecutablePath(repo), image, Path.Combine(folder, "data"),
            Path.Combine(folder, "temp"), "en-US");
        using var automation = new UIA3Automation();
        var window = WaitForMainWindow(app, automation, AppLaunchTimeout);
        WaitForElement(window, automation, "ImageEdit_CommandBar", InteractionTimeout);
        OpenVideoFromFileMenu(app, window, automation, video);
        var factory = automation.ConditionFactory;
        var dialog = factory.ByClassName("#32770").And(factory.ByProcessId(app.ProcessId))
            .And(factory.ByControlType(ControlType.Window));
        var export = factory.ByAutomationId("VideoEdit_ExportAudioButton");
        var toolbar = WaitForElement(window, automation, "VideoEdit_CommandBar", InteractionTimeout);
        if (!withAudio)
        {
            WaitForElement(toolbar, automation, "VideoEdit_ExportAudioButton", InteractionTimeout).Click();
            WaitForElementByName(window, automation, "This video has no audio track.", InteractionTimeout);
            Assert.IsNull(window.FindFirstDescendant(dialog));
            Assert.IsNull(automation.GetDesktop().FindFirstChild(dialog));
            return;
        }

        string screenshot = Path.Combine(folder, "export-audio.png");
        window.CaptureToFile(screenshot);
        TestContext.AddResultFile(screenshot);

        foreach (string extension in new[] { "", ".wav", ".mp3" })
        {
            if (extension == ".mp3")
            {
                window.Patterns.Transform.Pattern.Resize(520, 540);
                WaitFor(() => toolbar.FindFirstDescendant(export) is not { IsOffscreen: false } ? toolbar : null,
                    InteractionTimeout, "audio export to move to overflow");
                WaitForElement(toolbar, automation, "MoreButton", InteractionTimeout).Click();
            }
            var button = WaitForElement(window, automation, "VideoEdit_ExportAudioButton", InteractionTimeout);
            Assert.AreEqual("Export audio", button.Name);
            button.Click();
            var picker = WaitFor(() => window.FindFirstDescendant(dialog) ?? automation.GetDesktop().FindFirstChild(dialog),
                InteractionTimeout, "video audio save dialog");
            var types = WaitForElement(picker, automation, "FileTypeControlHost", InteractionTimeout).AsComboBox();
            var name = WaitForElement(picker, automation, "1001", InteractionTimeout).AsTextBox();
            Assert.AreEqual("WAV (*.wav)", SelectedFormat(types));
            Assert.AreEqual("Demo.v2.wav", name.Text);
            SelectAudioFormat(picker, automation, app.ProcessId, "MP3 (*.mp3)");
            Assert.AreEqual("Demo.v2.mp3", name.Text);
            string edited = Path.Combine(folder, "Edited.name");
            name.Focus();
            name.Text = edited + ".mp3";
            SelectAudioFormat(picker, automation, app.ProcessId, "WAV (*.wav)");
            Assert.AreEqual(edited + ".wav", name.Text);

            string path = edited + (extension == "" ? ".wav" : extension);
            if (extension == ".mp3") SelectAudioFormat(picker, automation, app.ProcessId, "MP3 (*.mp3)");
            name.Focus();
            Assert.AreEqual(path, name.Text);
            var action = factory.ByAutomationId(extension == "" ? "2" : "1").And(factory.ByControlType(ControlType.Button));
            WaitFor(() => picker.FindFirstDescendant(action), InteractionTimeout, "save dialog action")
                .Patterns.Invoke.Pattern.Invoke();
            WaitFor(() => window.FindFirstDescendant(dialog) == null && automation.GetDesktop().FindFirstChild(dialog) == null &&
                (extension == "" || File.Exists(path)) ? toolbar : null,
                InteractionTimeout, extension == "" ? "dialog cancellation" : "export to " + path);
            WaitForElementRemoved(window, automation, "AudioExport_Progress", InteractionTimeout);
            if (extension == "") Assert.IsFalse(File.Exists(path));
            else if (extension == ".wav") Assert.IsTrue(File.ReadAllBytes(path).AsSpan().StartsWith("RIFF"u8));
            else Assert.AreEqual(0xff, (int)File.ReadAllBytes(path)[0]);
        }
        CollectionAssert.AreEqual(original, File.ReadAllBytes(video));
        Assert.IsEmpty(Directory.GetFiles(folder, ".CaptureTool-*"));
    }
}
