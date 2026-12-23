using CaptureTool.Tests.Fixtures;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;
using FlaUI.UIA3;
using System.Drawing;
using System.Drawing.Imaging;

namespace CaptureTool.UiTests;

public sealed partial class ImageEditTextExtractionUiTests
{
    [TestMethod]
    [TestCategory("UI")]
    public void VideoFrame_CancelThenSaveFromOverflowAtSelectedPlayhead()
    {
        if (!ShouldRunUiTests()) Assert.Inconclusive("Enable isolated desktop UI tests to run this check.");
        using var dpi = new DesktopDpiScope();
        string repo = FindRepositoryRoot();
        string folder = Path.Combine(repo, "tests", "CaptureTool.UiTests", "TestResults", "artifacts",
            "video-frame", Guid.NewGuid().ToString("N"));
        string marker = "frame-test-" + Path.GetFileName(folder);
        Directory.CreateDirectory(Path.Combine(folder, marker));
        string video = Path.Combine(folder, "Demo.v2.mp4");
        VideoAudioFixture.CreateAsync(video, TestContext.CancellationToken, withAudio: false).GetAwaiter().GetResult();
        byte[] original = File.ReadAllBytes(video);
        string image = Path.Combine(folder, "startup.png");
        CreateOcrFixtureImage(image);
        using var app = LaunchApp(ResolveAppExecutablePath(repo), image, Path.Combine(folder, "data"),
            Path.Combine(folder, "temp"), "en-US");
        using var automation = new UIA3Automation();
        var window = WaitForMainWindow(app, automation, AppLaunchTimeout);
        WaitForElement(window, automation, "ImageEdit_CommandBar", InteractionTimeout);
        OpenVideoFromFileMenu(app, window, automation, video);
        var toolbar = WaitForElement(window, automation, "VideoEdit_CommandBar", InteractionTimeout);
        var factory = automation.ConditionFactory;
        var button = factory.ByAutomationId("VideoEdit_SaveFrameButton");
        var dialog = factory.ByControlType(ControlType.Window).And(factory.ByName("Save As").Or(factory.ByName("Save")));
        string png = Path.Combine(folder, "Chosen.png");
        string jpg = Path.Combine(folder, "First.jpg");

        void PickImage(string path, bool cancel = false, int expectedSecond = 0)
        {
            var existing = automation.GetDesktop().FindAllDescendants(dialog)
                .Select(element => element.Properties.NativeWindowHandle.Value).ToHashSet();
            var save = WaitForElement(window, automation, "VideoEdit_SaveFrameButton", InteractionTimeout);
            Assert.AreEqual("Save frame", save.Name);
            save.Click();
            var picker = WaitFor(() => automation.GetDesktop().FindAllDescendants(dialog)
                .FirstOrDefault(element => !existing.Contains(element.Properties.NativeWindowHandle.Value)),
                InteractionTimeout, "image save dialog");
            var name = WaitForElement(picker, automation, "1001", InteractionTimeout).AsTextBox();
            StringAssert.StartsWith(name.Text, $"Demo.v2 - 00-00-{expectedSecond:00}-");
            // Navigate first so even a delayed file-type change stays in the isolated directory.
            name.Focus();
            name.Text = folder + Path.DirectorySeparatorChar;
            Keyboard.Type(VirtualKeyShort.RETURN);
            WaitForElementByName(picker, automation, marker, InteractionTimeout);
            SelectSaveFormat(picker, automation, picker.Properties.ProcessId.Value,
                path == jpg ? "JPG (*.jpg)" : "PNG (*.png)");
            name = WaitForElement(picker, automation, "1001", InteractionTimeout).AsTextBox();
            name.Click();
            Keyboard.TypeSimultaneously(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_A);
            Keyboard.Type(Path.GetFileName(path));
            WaitFor(() => name.Text == Path.GetFileName(path) ? name : null, InteractionTimeout, "edited image name");
            var action = factory.ByAutomationId(cancel ? "2" : "1").And(factory.ByControlType(ControlType.Button));
            WaitFor(() => picker.FindFirstDescendant(action), InteractionTimeout, "save dialog action")
                .Patterns.Invoke.Pattern.Invoke();
            WaitFor(() => automation.GetDesktop().FindAllDescendants(dialog)
                .All(element => existing.Contains(element.Properties.NativeWindowHandle.Value)) ? toolbar : null,
                InteractionTimeout, "image dialog dismissal");
        }

        PickImage(png, cancel: true);
        WaitFor(() => toolbar.FindFirstDescendant(button) is { IsEnabled: true } ? toolbar : null,
            InteractionTimeout, "save frame to be available again");
        Assert.IsFalse(File.Exists(png));
        PickImage(jpg);
        WaitFor(() => new FileInfo(jpg).Length > 0 ? toolbar : null, InteractionTimeout, "saved JPEG");
        using (var first = new Bitmap(jpg))
        {
            Assert.AreEqual(ImageFormat.Jpeg.Guid, first.RawFormat.Guid);
            Assert.AreEqual(120, first.GetPixel(320, 240).B, 10, "The video starts with a blue frame.");
        }

        WaitForElement(toolbar, automation, "VideoEdit_TrimButton", InteractionTimeout).Patterns.Toggle.Pattern.Toggle();
        var playhead = WaitForElement(window, automation, "Playhead", InteractionTimeout);
        playhead.Focus();
        for (int i = 0; i < 5; i++) Keyboard.Type(VirtualKeyShort.RIGHT);

        // Confirm the playhead reached the middle of the ten-second clip before resizing.
        var start = WaitForElement(window, automation, "StartThumb", InteractionTimeout).BoundingRectangle;
        var end = WaitForElement(window, automation, "EndThumb", InteractionTimeout).BoundingRectangle;
        int midpoint = (start.Left + end.Right) / 2;
        WaitFor(() => playhead.BoundingRectangle.Contains(midpoint, start.Top + start.Height / 2) ? playhead : null,
            InteractionTimeout, "playhead at five seconds");
        window.Patterns.Transform.Pattern.Resize(520, 540);
        WaitFor(() => toolbar.FindFirstDescendant(button) is not { IsOffscreen: false } ? toolbar : null,
            InteractionTimeout, "save frame to move to overflow");
        WaitForElement(toolbar, automation, "MoreButton", InteractionTimeout).Click();
        PickImage(png, expectedSecond: 5);
        WaitFor(() => new FileInfo(png).Length > 0 ? toolbar : null, InteractionTimeout, "saved PNG");
        using var frame = new Bitmap(png);
        Assert.AreEqual(ImageFormat.Png.Guid, frame.RawFormat.Guid);
        Assert.AreEqual(new Size(640, 480), frame.Size);
        Assert.AreEqual(180, frame.GetPixel(320, 240).R, 10, "The middle section of the video is red.");
        CollectionAssert.AreEqual(original, File.ReadAllBytes(video));
    }
}
