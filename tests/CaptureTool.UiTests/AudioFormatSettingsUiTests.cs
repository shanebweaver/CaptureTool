using FlaUI.Core.AutomationElements;
using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;
using FlaUI.UIA3;

namespace CaptureTool.UiTests;

public sealed partial class ImageEditTextExtractionUiTests
{
    [TestMethod]
    [TestCategory("UI")]
    public void AudioFormatSetting_KeyboardSelectionPersistsBetweenLaunches()
    {
        if (!ShouldRunUiTests()) { Assert.Inconclusive("Enable isolated desktop UI tests."); }
        using var dpi = new DesktopDpiScope();
        string repo = FindRepositoryRoot();
        string isolated = Path.Combine(repo, "artifacts", "audio-format-settings", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(isolated);
        string fixture = Path.Combine(isolated, "capture.png");
        CreateOcrFixtureImage(fixture);
        using var automation = new UIA3Automation();
        string[] choices = ["WAV (.wav)", "MP3 (.mp3)"];

        for (int launch = 0; launch < 3; launch++)
        {
            using var app = LaunchApp(ResolveAppExecutablePath(repo), fixture,
                Path.Combine(isolated, "data"), Path.Combine(isolated, "temp"), "en-US");
            var window = WaitForMainWindow(app, automation, AppLaunchTimeout);
            WaitForElement(window, automation, "ImageEdit_CommandBar", InteractionTimeout);
            MaximizeWindow(window);
            WaitForElementByName(window, automation, "File", InteractionTimeout).Click();
            WaitForElement(window, automation, "AppMenu_SettingsItem", InteractionTimeout).Patterns.Invoke.Pattern.Invoke();
            WaitForElement(window, automation, "CaptureTypePreference", InteractionTimeout);
            SelectSettingsSection(window, automation, "Audio");

            var format = WaitForElement(window, automation, "AudioCaptureDefaultFormat", InteractionTimeout).AsComboBox();
            Assert.AreEqual("Default audio save format", format.Name);
            WaitFor(() => format.IsEnabled && format.SelectedItem?.Text == choices[launch % 2] ? format : null,
                InteractionTimeout, "restored audio format");
            if (launch == 2) break;

            window.Focus();
            format.Focus();
            Keyboard.Type(VirtualKeyShort.SPACE);
            WaitFor(() => format.Items.Length == 2 ? format : null, InteractionTimeout, "audio format options");
            CollectionAssert.AreEqual(choices, format.Items.Select(item => item.Text).ToArray());
            Keyboard.Type(launch == 0 ? VirtualKeyShort.DOWN : VirtualKeyShort.UP);
            Keyboard.Type(VirtualKeyShort.RETURN);
            WaitFor(() => format.IsEnabled && format.SelectedItem?.Text == choices[1 - launch] ? format : null,
                InteractionTimeout, "committed audio format");
        }
    }
}
