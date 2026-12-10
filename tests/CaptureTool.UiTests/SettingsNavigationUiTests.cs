using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;
using FlaUI.UIA3;
using System.Xml.Linq;

namespace CaptureTool.UiTests;

public sealed partial class ImageEditTextExtractionUiTests
{
    private static void SelectSettingsSection(Window window, UIA3Automation automation, string section)
    {
        WaitForElement(window, automation, "SettingsNavigation", InteractionTimeout);
        var item = window.FindFirstDescendant(automation.ConditionFactory.ByAutomationId("SettingsNavigation" + section));
        if (item is null || item.IsOffscreen)
        {
            WaitForElement(window, automation, "TogglePaneButton", InteractionTimeout).Patterns.Invoke.Pattern.Invoke();
            item = WaitForElement(window, automation, "SettingsNavigation" + section, InteractionTimeout);
            WaitFor(() => !item.IsOffscreen ? item : null, InteractionTimeout, "open settings navigation pane");
        }

        item.Patterns.SelectionItem.Pattern.Select();
        WaitForElement(window, automation, SettingsSectionAnchor(section), InteractionTimeout);
    }

    private static string SettingsSectionAnchor(string section) => section switch
    {
        "General" => "CaptureTypePreference",
        "Screenshots" => "ImageCaptureIncludeCursor",
        "Video" => "VideoCaptureDefaultLocalAudio",
        "Audio" => "AudioCaptureDefaultLocalAudio",
        "Appearance" => "SettingsThemeHeading",
        "Privacy" => "OptionalUsageDataToggleSwitch",
        "Advanced" => "SettingsRestoreDefaults",
        _ => throw new ArgumentOutOfRangeException(nameof(section)),
    };

    [TestMethod]
    [DataRow("en-US")]
    [DataRow("de-DE")]
    [TestCategory("UI")]
    public void SettingsNavigation_SectionsResetKeyboardResizeAndBack(string language)
    {
        RequireUiTestLanguage(language);
        if (!ShouldRunUiTests()) Assert.Inconclusive("Enable isolated desktop UI tests.");
        using var dpi = new DesktopDpiScope();
        string repo = FindRepositoryRoot();
        string isolated = Path.Combine(repo, "artifacts", "settings-navigation", language, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(isolated);
        string fixture = Path.Combine(isolated, "capture.png");
        CreateOcrFixtureImage(fixture);
        var strings = XDocument.Load(Path.Combine(repo, "src", "CaptureTool.Presentation.Windows.WinUI", "Strings", language, "Resources.resw"))
            .Root!.Elements("data").ToDictionary(item => (string)item.Attribute("name")!, item => item.Element("value")!.Value);
        using var app = LaunchApp(ResolveAppExecutablePath(repo), fixture, Path.Combine(isolated, "data"),
            Path.Combine(isolated, "temp"), language);
        using var automation = new UIA3Automation();
        var window = WaitForMainWindow(app, automation, AppLaunchTimeout);
        Element("ImageEdit_CommandBar");
        MaximizeWindow(window);
        string settingsPath = Path.Combine(isolated, "data", "Settings.json");
        string? settingsBeforeNavigation = File.Exists(settingsPath) ? File.ReadAllText(settingsPath) : null;
        OpenSettings();
        Element("CaptureTypePreference");
        Assert.IsTrue(Element("SettingsNavigationGeneral").Patterns.SelectionItem.Pattern.IsSelected.Value);

        // Exercise native keyboard navigation before using UI Automation's
        // SelectionItem pattern, which does not update NavigationView's focus tracker.
        window.Focus();
        Element("SettingsNavigationGeneral").Focus();
        Keyboard.Type(VirtualKeyShort.DOWN);
        WaitFor(() => Element("SettingsNavigationScreenshots").Properties.HasKeyboardFocus.Value ? window : null,
            InteractionTimeout, "arrow key moves focus to Screenshots");
        Keyboard.Type(VirtualKeyShort.RETURN);
        Element("ImageCaptureIncludeCursor");

        string[] sections = ["General", "Screenshots", "Video", "Audio", "Appearance", "Privacy", "Advanced"];
        foreach (string section in sections)
        {
            var item = Element("SettingsNavigation" + section);
            Assert.AreEqual(strings["Settings_Navigation_" + section + ".Content"], item.Name);
            SelectSettingsSection(window, automation, section);
            Assert.IsTrue(item.Patterns.SelectionItem.Pattern.IsSelected.Value);
            if (section == "Appearance")
            {
                bool release = string.Equals(Environment.GetEnvironmentVariable("CONFIGURATION"), "Release", StringComparison.OrdinalIgnoreCase);
                var languageHeader = window.FindFirstDescendant(automation.ConditionFactory.ByName(strings["Settings_AppLanguageHeaderLabel.Text"]));
                Assert.AreEqual(!release, languageHeader is not null, "Language controls remain Debug-only.");
            }
            foreach (string other in sections.Where(value => value != section))
            {
                Assert.IsNull(window.FindFirstDescendant(automation.ConditionFactory.ByAutomationId(SettingsSectionAnchor(other))),
                    "Only the selected section belongs in the visual tree.");
            }
            Screenshot(section.ToLowerInvariant());
        }
        Assert.AreEqual(settingsBeforeNavigation, File.Exists(settingsPath) ? File.ReadAllText(settingsPath) : null,
            "Opening and switching settings areas must not persist control initialization values.");

        SelectSettingsSection(window, automation, "Screenshots");
        var cursor = Element("ImageCaptureIncludeCursor");
        cursor.Patterns.Toggle.Pattern.Toggle();
        WaitFor(() => cursor.IsEnabled && cursor.Patterns.Toggle.Pattern.ToggleState.Value == ToggleState.On ? cursor : null,
            InteractionTimeout, "saved screenshot cursor setting");

        SelectSettingsSection(window, automation, "Video");
        var videoCopy = Element("VideoCaptureAutoCopy");
        ToggleState initialVideoCopy = videoCopy.Patterns.Toggle.Pattern.ToggleState.Value;
        videoCopy.Patterns.Toggle.Pattern.Toggle();
        WaitFor(() => videoCopy.IsEnabled && videoCopy.Patterns.Toggle.Pattern.ToggleState.Value != initialVideoCopy ? videoCopy : null,
            InteractionTimeout, "saved video setting");
        SelectSettingsSection(window, automation, "Screenshots");
        Assert.AreEqual(ToggleState.On, Element("ImageCaptureIncludeCursor").Patterns.Toggle.Pattern.ToggleState.Value);

        SelectSettingsSection(window, automation, "Appearance");
        WaitForElementByName(window, automation, strings["AppTheme_Dark"], InteractionTimeout).Patterns.SelectionItem.Pattern.Select();
        Screenshot("appearance-dark");
        window.Patterns.Window.Pattern.SetWindowVisualState(WindowVisualState.Normal);
        window.Patterns.Transform.Pattern.Resize(900, 500);
        var sectionScroll = WaitFor(() => window.FindAllDescendants().FirstOrDefault(element =>
            element.Patterns.Scroll.IsSupported && element.Patterns.Scroll.Pattern.VerticallyScrollable.Value &&
            element.FindFirstDescendant(automation.ConditionFactory.ByAutomationId("SettingsThemeHeading")) is not null),
            InteractionTimeout, "scrollable appearance section").Patterns.Scroll.Pattern;
        sectionScroll.SetScrollPercent(-1, 100);
        WaitFor(() => sectionScroll.VerticalScrollPercent.Value >= 99 ? window : null,
            InteractionTimeout, "appearance scroll reaches the bottom");
        double offset = sectionScroll.VerticalScrollPercent.Value;
        Assert.IsGreaterThan(0, offset);
        SelectSettingsSection(window, automation, "Privacy");
        SelectSettingsSection(window, automation, "Appearance");
        Assert.AreEqual(offset, sectionScroll.VerticalScrollPercent.Value, 1, "Switching areas preserves the section's scroll position.");
        window.Patterns.Transform.Pattern.Resize(900, 850);
        SelectSettingsSection(window, automation, "Privacy");
        Assert.IsFalse(Element("OptionalUsageDataToggleSwitch").IsOffscreen);
        Screenshot("privacy-compact-dark");
        window.Patterns.Transform.Pattern.Resize(600, 850);
        SelectSettingsSection(window, automation, "Screenshots");
        Assert.IsFalse(Element("ImageCaptureIncludeCursor").IsOffscreen);
        Assert.IsGreaterThanOrEqualTo(Element("TogglePaneButton").BoundingRectangle.Bottom, Element("SettingsScreenshotHeading").BoundingRectangle.Top,
            "The minimal pane's menu button must not overlap the section heading.");
        Element("TogglePaneButton").Patterns.Invoke.Pattern.Invoke();
        WaitFor(() => !Element("SettingsNavigationScreenshots").IsOffscreen ? window : null,
            InteractionTimeout, "minimal navigation opens");
        Element("SettingsNavigationScreenshots").Click();
        WaitFor(() => window.FindFirstDescendant(automation.ConditionFactory.ByAutomationId("SettingsNavigationScreenshots")) is not { IsOffscreen: false } ? window : null,
            InteractionTimeout, "invoking the current area dismisses the minimal pane");
        Screenshot("screenshots-minimal-dark");

        MaximizeWindow(window);
        SelectSettingsSection(window, automation, "Advanced");
        Element("SettingsRestoreDefaults").Patterns.Invoke.Pattern.Invoke();
        SelectSettingsSection(window, automation, "Screenshots");
        WaitFor(() => Element("ImageCaptureIncludeCursor").Patterns.Toggle.Pattern.ToggleState.Value == ToggleState.Off ? window : null,
            InteractionTimeout, "reset reflected in a cached section");
        SelectSettingsSection(window, automation, "Video");
        Assert.AreEqual(initialVideoCopy, Element("VideoCaptureAutoCopy").Patterns.Toggle.Pattern.ToggleState.Value);
        Element("SettingsBackButton").Patterns.Invoke.Pattern.Invoke();
        Element("ImageEdit_CommandBar");
        OpenSettings();
        Element("CaptureTypePreference");
        Assert.IsTrue(Element("SettingsNavigationGeneral").Patterns.SelectionItem.Pattern.IsSelected.Value);

        void OpenSettings()
        {
            WaitForElementByName(window, automation, strings["AppMenu_FileMenuItem.Title"], InteractionTimeout).Click();
            Element("AppMenu_SettingsItem").Patterns.Invoke.Pattern.Invoke();
        }
        AutomationElement Element(string id) => WaitForElement(window, automation, id, InteractionTimeout);
        void Screenshot(string name)
        {
            Thread.Sleep(250);
            string path = Path.Combine(isolated, name + ".png");
            CaptureWindowScreenshot(app.ProcessId, window, path);
            TestContext.AddResultFile(path);
        }
    }
}
