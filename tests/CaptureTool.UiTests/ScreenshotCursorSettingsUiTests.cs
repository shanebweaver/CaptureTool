using FlaUI.Core.Definitions;
using FlaUI.UIA3;

namespace CaptureTool.UiTests;

public sealed partial class ImageEditTextExtractionUiTests
{
    [TestMethod]
    [TestCategory("UI")]
    public void ScreenshotCursorSetting_DefaultsOffAndPersistsAcrossRestarts()
    {
        if (!ShouldRunUiTests()) { Assert.Inconclusive("Enable isolated desktop UI tests."); }
        using var dpi = new DesktopDpiScope();
        string repo = FindRepositoryRoot();
        string isolated = Path.Combine(repo, "tests", "CaptureTool.UiTests", "TestResults", "artifacts",
            "cursor-settings", Guid.NewGuid().ToString("N"));
        string data = Path.Combine(isolated, "data"), temp = Path.Combine(isolated, "temp");
        Directory.CreateDirectory(data);
        Directory.CreateDirectory(temp);
        string fixture = Path.Combine(isolated, "capture.png");
        CreateOcrFixtureImage(fixture);
        using var automation = new UIA3Automation();
        for (int launch = 0; launch < 3; launch++)
        {
            using var app = LaunchApp(ResolveAppExecutablePath(repo), fixture, data, temp, "en-US");
            var window = WaitForMainWindow(app, automation, AppLaunchTimeout);
            WaitForElement(window, automation, "ImageEdit_CommandBar", InteractionTimeout);
            MaximizeWindow(window);
            WaitForElementByName(window, automation, "File", InteractionTimeout).Click();
            WaitForElement(window, automation, "AppMenu_SettingsItem", InteractionTimeout).Patterns.Invoke.Pattern.Invoke();
            SelectSettingsSection(window, automation, "Screenshots");
            var toggle = WaitForElement(window, automation, "ImageCaptureIncludeCursor", InteractionTimeout);
            ToggleState expected = launch == 1 ? ToggleState.On : ToggleState.Off;
            WaitFor(() => toggle.IsEnabled && toggle.Patterns.Toggle.Pattern.ToggleState.Value == expected
                ? toggle : null, InteractionTimeout, "persisted screenshot cursor preference");
            Assert.AreEqual("Include mouse cursor", toggle.Name);

            if (launch < 2)
            {
                toggle.Patterns.Toggle.Pattern.Toggle();
                ToggleState updated = launch == 0 ? ToggleState.On : ToggleState.Off;
                WaitFor(() => toggle.IsEnabled && toggle.Patterns.Toggle.Pattern.ToggleState.Value == updated
                    ? toggle : null, InteractionTimeout, "saved screenshot cursor preference");
            }

            if (launch == 0)
            {
                // UI Automation observes the state before the navigation and
                // toggle animations have necessarily reached the compositor.
                window.Focus();
                Thread.Sleep(500);
                string screenshot = Path.Combine(isolated, "settings-cursor-enabled.png");
                CaptureWindowScreenshot(app.ProcessId, window, screenshot);
                TestContext.AddResultFile(screenshot);
            }
        }
    }
}
