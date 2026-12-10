using FlaUI.Core.AutomationElements;
using FlaUI.UIA3;

namespace CaptureTool.UiTests;

public sealed partial class ImageEditTextExtractionUiTests
{
    [TestMethod]
    [TestCategory("UI")]
    public void CaptureTypeSetting_DefaultsToRememberAndPersistsAcrossRestarts()
    {
        if (!ShouldRunUiTests()) { Assert.Inconclusive("Enable isolated desktop UI tests."); }
        using var dpi = new DesktopDpiScope();
        string repo = FindRepositoryRoot();
        string isolated = Path.Combine(repo, "artifacts", "capture-type-settings", Guid.NewGuid().ToString("N"));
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
            var preference = WaitForElement(window, automation, "CaptureTypePreference", InteractionTimeout).AsComboBox();
            preference.Patterns.ScrollItem.Pattern.ScrollIntoView();
            string expected = launch == 1 ? "Monitor" : "Remember";
            WaitFor(() => preference.IsEnabled && preference.SelectedItem?.Text == expected ? preference : null,
                InteractionTimeout, "persisted capture mode preference");
            Assert.AreEqual("Default capture mode", preference.Name);

            if (launch < 2)
            {
                preference.Expand();
                CollectionAssert.AreEqual(new[] { "Remember", "Rectangle", "Window", "Monitor" },
                    preference.Items.Select(item => item.Text).ToArray());
                // Select with the pointer: saving temporarily disables the ComboBox,
                // which interrupts UI Automation's synchronous Select call.
                preference.Items[launch == 0 ? 3 : 0].Click();
                WaitFor(() => preference.IsEnabled && preference.SelectedItem?.Text == (launch == 0 ? "Monitor" : "Remember") ? preference : null,
                    InteractionTimeout, "saved capture mode preference");
            }

            if (launch == 0)
            {
                window.Focus();
                var bounds = preference.BoundingRectangle;
                FlaUI.Core.Input.Mouse.MoveTo(new System.Drawing.Point(bounds.Left - 100, bounds.Top));
                FlaUI.Core.Input.Mouse.Scroll(-4);
                Thread.Sleep(500);
                string screenshot = Path.Combine(isolated, "settings-capture-mode.png");
                CaptureWindowScreenshot(app.ProcessId, window, screenshot);
                TestContext.AddResultFile(screenshot);
            }
        }
    }
}
