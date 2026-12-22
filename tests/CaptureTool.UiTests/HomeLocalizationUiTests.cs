using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;
using FlaUI.UIA3;
using System.Globalization;
using System.Text.Json;
using System.Xml.Linq;

namespace CaptureTool.UiTests;

public sealed partial class ImageEditTextExtractionUiTests
{
    [TestMethod]
    [DataRow("en-US")]
    [DataRow("de-DE")]
    [DataRow("es-ES")]
    [DataRow("fr-FR")]
    [DataRow("ru-RU")]
    [DataRow("zh-CN")]
    [TestCategory("UI")]
    public void Home_LocalizesLabelsMenusAndDialogs(string language)
    {
        if (!ShouldRunUiTests()) Assert.Inconclusive("Enable isolated desktop UI tests.");
        using var dpi = new DesktopDpiScope();
        string repo = FindRepositoryRoot();
        string isolated = Path.Combine(repo, "tests", "CaptureTool.UiTests", "TestResults", "artifacts",
            "home-localization", language, Guid.NewGuid().ToString("N"));
        string data = Path.Combine(isolated, "data");
        string fixture = Path.Combine(isolated, "Localization.png");
        CreateHomeRecentImage(data, fixture);
        var resources = XDocument.Load(Path.Combine(repo, "src", "CaptureTool.Presentation.Windows.WinUI",
            "Strings", language, "Resources.resw")).Root!.Elements("data")
            .ToDictionary(item => (string)item.Attribute("name")!, item => item.Element("value")!.Value);
        using var app = LaunchApp(ResolveAppExecutablePath(repo), string.Empty, data,
            Path.Combine(isolated, "temp"), language);
        using var automation = new UIA3Automation();
        var window = WaitForMainWindow(app, automation, AppLaunchTimeout);
        MaximizeWindow(window);
        foreach (string key in new[] { "HomePage_StartCaptureLabel.Text", "HomePage_RecentCapturesHeaderLabel.Text",
            "NewCaptureButton_Image_Label.Text", "NewCaptureButton_Video_Label.Text", "NewCaptureButton_Audio_Label.Text",
            "HomePage_ClearRecentCapturesButton.Text", "AppMenu_FileMenuItem.Title", "AppMenu_HelpMenuItem.Title" })
        {
            Localized(window, key);
        }
        foreach (string media in new[] { "Image", "Video", "Audio" })
        {
            Assert.IsNotNull(window.FindFirstDescendant(automation.ConditionFactory.ByControlType(ControlType.Button)
                .And(automation.ConditionFactory.ByName(resources[$"NewCaptureButton_{media}.AutomationProperties.Name"]))));
        }
        var sort = Element("Home_SortCaptures");
        var filter = Element("Home_FilterCaptures");
        var clear = Element("Home_ClearRecentCaptures");
        Assert.AreEqual(resources["HomePage_ClearHistoryButton.AutomationProperties.Name"], clear.Name);

        VerifyMenu(sort, "Sort", "HomePage_SortCapturesToolTipFormat",
            ["HomePage_SortDateNewest.Text", "HomePage_SortDateOldest.Text", "HomePage_SortNameAscending.Text", "HomePage_SortNameDescending.Text"]);
        VerifyMenu(filter, "Filter", "HomePage_FilterCapturesToolTipFormat",
            ["HomePage_FilterAll.Text", "HomePage_FilterImages.Text", "HomePage_FilterVideo.Text", "HomePage_FilterAudio.Text"]);
        Assert.AreEqual(resources["HomePage_NoMatchingCaptures.Text"], Element("Home_NoMatchingCaptures").Name);
        filter.Patterns.ExpandCollapse.Pattern.Expand();
        Element("Home_FilterOption0").Patterns.Toggle.Pattern.Toggle();
        filter.Patterns.ExpandCollapse.Pattern.Collapse();

        var capture = Element("Home_RecentCaptures").FindFirstDescendant(automation.ConditionFactory.ByControlType(ControlType.ListItem));
        Assert.IsNotNull(capture);
        capture.Focus();
        Keyboard.Type(VirtualKeyShort.APPS);
        Localized(window, "HomePage_RecentCaptureOpenMenuItem.Text");
        Localized(window, "HomePage_RecentCaptureRemoveMenuItem.Text");
        Screenshot("context-menu");
        Keyboard.Type(VirtualKeyShort.ESCAPE);

        window.Patterns.Window.Pattern.SetWindowVisualState(WindowVisualState.Normal);
        window.Patterns.Transform.Pattern.Resize(600, 850);
        WaitFor(() => Element("Home_RecentCapturesHeader").BoundingRectangle.Bottom <= sort.BoundingRectangle.Top
            ? window : null, InteractionTimeout, "translated heading has its own compact row");
        Assert.IsLessThanOrEqualTo(window.BoundingRectangle.Right, clear.BoundingRectangle.Right);
        Screenshot("compact");
        Mouse.MoveTo(clear.GetClickablePoint());
        Thread.Sleep(1200);
        Screenshot("clear-tooltip");

        clear.AsButton().Invoke();
        var dialog = Element("Home_ClearHistoryDialog");
        Localized(dialog, "HomePage_ClearHistoryDialog.Title");
        Localized(dialog, "HomePage_ClearHistoryExplanation.Text");
        Localized(dialog, "HomePage_ClearHistoryDialog.CloseButtonText");
        Screenshot("confirmation");
        Localized(dialog, "HomePage_ClearHistoryDialog.PrimaryButtonText").AsButton().Invoke();
        WaitForElementRemoved(window, automation, "Home_ClearHistoryDialog", InteractionTimeout);
        Localized(window, "HomePage_EmptyRecentCapturesLabel.Text");
        Assert.IsTrue(File.Exists(fixture));

        AutomationElement Element(string id) => WaitForElement(window, automation, id, InteractionTimeout);
        AutomationElement Localized(AutomationElement root, string key) =>
            WaitForElementByName(root, automation, resources[key], InteractionTimeout);
        void VerifyMenu(AutomationElement button, string menu, string formatKey, string[] optionKeys)
        {
            Assert.AreEqual(string.Format(CultureInfo.InvariantCulture, resources[formatKey], resources[optionKeys[0]]), button.Name);
            for (int index = 0; index < optionKeys.Length; index++)
            {
                button.Patterns.ExpandCollapse.Pattern.Expand();
                var option = Element($"Home_{menu}Option{index}");
                Assert.AreEqual(resources[optionKeys[index]], option.Name);
                option.Patterns.Toggle.Pattern.Toggle();
                button.Patterns.ExpandCollapse.Pattern.Collapse();
                // WinUI retires the popup asynchronously. Reopening it during
                // dismissal can lose the next expansion request.
                WaitForElementRemoved(window, automation, $"Home_{menu}Option{index}", InteractionTimeout);
                Assert.AreEqual(string.Format(CultureInfo.InvariantCulture, resources[formatKey], resources[optionKeys[index]]), button.Name);
            }
        }
        void Screenshot(string name)
        {
            Thread.Sleep(500);
            string path = Path.Combine(isolated, name + ".png");
            CaptureWindowScreenshot(app.ProcessId, window, path);
            TestContext.AddResultFile(path);
        }
    }

    private static void CreateHomeRecentImage(string data, string fixture)
    {
        Directory.CreateDirectory(data);
        CreateOcrFixtureImage(fixture);
        using var stream = File.Create(Path.Combine(data, "RecentCaptures.json"));
        using var json = new Utf8JsonWriter(stream);
        json.WriteStartArray();
        json.WriteStartObject();
        json.WriteString("FilePath", fixture);
        json.WriteNumber("CaptureFileType", 0);
        json.WriteNumber("Origin", 0);
        json.WriteString("LastActivityUtc", DateTime.UtcNow);
        json.WriteEndObject();
        json.WriteEndArray();
    }
}
