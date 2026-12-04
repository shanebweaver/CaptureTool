using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.UIA3;
using System.Text.Json;

namespace CaptureTool.UiTests;

public sealed partial class ImageEditTextExtractionUiTests
{
    [TestMethod]
    [TestCategory("UI")]
    public void Home_SortFilterAndClearHistory_RequireConfirmationAndFitCompactWindow()
    {
        if (!ShouldRunUiTests()) Assert.Inconclusive("Enable isolated desktop UI tests.");
        using var dpi = new DesktopDpiScope();
        string repo = FindRepositoryRoot();
        string isolated = Path.Combine(repo, "tests", "CaptureTool.UiTests", "TestResults", "artifacts",
            "home-sort-filter", Guid.NewGuid().ToString("N"));
        string data = Path.Combine(isolated, "data");
        Directory.CreateDirectory(data);
        string[] names = ["Zebra.png", "Apple.png", "Recording.wav"];
        string[] paths = names.Select(name => Path.Combine(isolated, name)).ToArray();
        CreateOcrFixtureImage(paths[0]);
        File.Copy(paths[0], paths[1]);
        using (var writer = new BinaryWriter(File.Create(paths[2])))
        {
            const int bytes = 48000 * 2;
            writer.Write("RIFF"u8); writer.Write(36 + bytes); writer.Write("WAVEfmt "u8);
            writer.Write(16); writer.Write((short)1); writer.Write((short)1); writer.Write(48000);
            writer.Write(96000); writer.Write((short)2); writer.Write((short)16);
            writer.Write("data"u8); writer.Write(bytes); writer.Write(new byte[bytes]);
        }
        using (var stream = File.Create(Path.Combine(data, "RecentCaptures.json")))
        using (var json = new Utf8JsonWriter(stream))
        {
            json.WriteStartArray();
            for (int index = 0; index < paths.Length; index++)
            {
                json.WriteStartObject(); json.WriteString("FilePath", paths[index]);
                json.WriteNumber("CaptureFileType", index == 2 ? 2 : 0); json.WriteNumber("Origin", 0);
                json.WriteString("LastActivityUtc", DateTime.UtcNow.AddMinutes(-index)); json.WriteEndObject();
            }
            json.WriteEndArray();
        }
        using var app = LaunchApp(ResolveAppExecutablePath(repo), string.Empty, data,
            Path.Combine(isolated, "temp"), "en-US");
        using var automation = new UIA3Automation();
        var window = WaitForMainWindow(app, automation, AppLaunchTimeout);
        MaximizeWindow(window);
        var sort = Element("Home_SortCaptures");
        var filter = Element("Home_FilterCaptures");
        Assert.AreEqual("Sort by: Date captured (newest first)", sort.Name);
        Assert.AreEqual("Media type: All media", filter.Name);
        Gallery(names);
        SelectOption(sort, "Sort", 2);
        Gallery("Apple.png", "Recording.wav", "Zebra.png");
        SelectOption(filter, "Filter", 1);
        Gallery("Apple.png", "Zebra.png");
        SelectOption(sort, "Sort", 3);
        Gallery("Zebra.png", "Apple.png");
        Assert.AreEqual("Sort by: File name (Z–A)", sort.Name);
        Assert.AreEqual("Media type: Images", filter.Name);
        Screenshot("wide");
        var wideCard = Element("Home_RecentCaptures")
            .FindFirstDescendant(automation.ConditionFactory.ByControlType(ControlType.ListItem));
        Assert.IsNotNull(wideCard);
        var wideCardBounds = wideCard.BoundingRectangle;
        Assert.IsLessThanOrEqualTo(window.BoundingRectangle.Right, Element("Home_ClearRecentCaptures").BoundingRectangle.Right,
            "The wide layout must keep the history controls inside the window.");
        Assert.IsLessThanOrEqualTo(window.BoundingRectangle.Right, Element("Home_RecentCaptures").BoundingRectangle.Right,
            "The wide gallery must fit inside the window.");
        sort.Patterns.ExpandCollapse.Pattern.Expand();
        Assert.AreEqual(ToggleState.On, Element("Home_SortOption3").Patterns.Toggle.Pattern.ToggleState.Value);
        Screenshot("sort-menu");
        sort.Patterns.ExpandCollapse.Pattern.Collapse();
        filter.Patterns.ExpandCollapse.Pattern.Expand();
        Assert.AreEqual(ToggleState.On, Element("Home_FilterOption1").Patterns.Toggle.Pattern.ToggleState.Value);
        Screenshot("filter-menu");
        Element("Home_FilterOption3").Patterns.Toggle.Pattern.Toggle();
        filter.Patterns.ExpandCollapse.Pattern.Collapse();
        Gallery("Recording.wav");
        SelectOption(filter, "Filter", 2);
        Gallery();
        Element("Home_NoMatchingCaptures");
        SelectOption(filter, "Filter", 0);
        Gallery("Zebra.png", "Recording.wav", "Apple.png");
        SelectOption(sort, "Sort", 1);
        Gallery(names);

        window.Patterns.Window.Pattern.SetWindowVisualState(WindowVisualState.Normal);
        window.Patterns.Transform.Pattern.Resize(600, 850);
        var clear = Element("Home_ClearRecentCaptures");
        Assert.AreEqual(clear.BoundingRectangle.Top, sort.BoundingRectangle.Top, 2);
        Assert.AreEqual(clear.BoundingRectangle.Top, filter.BoundingRectangle.Top, 2);
        Assert.IsLessThanOrEqualTo(sort.BoundingRectangle.Top, Element("Home_RecentCapturesHeader").BoundingRectangle.Bottom);
        Assert.IsLessThanOrEqualTo(window.BoundingRectangle.Right, sort.BoundingRectangle.Right);
        Assert.IsLessThanOrEqualTo(window.BoundingRectangle.Right, filter.BoundingRectangle.Right);
        Screenshot("compact");
        var compactCard = Element("Home_RecentCaptures")
            .FindFirstDescendant(automation.ConditionFactory.ByControlType(ControlType.ListItem));
        Assert.IsNotNull(compactCard);
        var compactCardBounds = compactCard.BoundingRectangle;
        Assert.IsGreaterThan(compactCardBounds.Width, wideCardBounds.Width,
            "Recent cards should be wider in a maximized window than in the compact view.");
        Assert.IsGreaterThan(compactCardBounds.Height, wideCardBounds.Height,
            "Recent cards should be taller in a maximized window than in the compact view.");
        FlaUI.Core.Input.Mouse.MoveTo(sort.GetClickablePoint());
        Thread.Sleep(1500);
        Screenshot("sort-tooltip");
        Assert.IsTrue(paths.All(File.Exists), "Sorting and filtering must preserve media files.");

        // Clear applies to all history, including the audio file hidden by this filter.
        SelectOption(filter, "Filter", 1);
        Gallery("Zebra.png", "Apple.png");
        clear.AsButton().Invoke();
        var confirmation = Element("Home_ClearHistoryDialog");
        Assert.IsTrue(confirmation.FindAllDescendants().Any(item =>
            item.Properties.Name.ValueOrDefault?.Contains("The files themselves will not be deleted.", StringComparison.Ordinal) == true));
        Screenshot("clear-history-confirmation");
        WaitForElementByName(confirmation, automation, "Cancel", InteractionTimeout).AsButton().Invoke();
        WaitForElementRemoved(window, automation, "Home_ClearHistoryDialog", InteractionTimeout);
        Gallery("Zebra.png", "Apple.png");
        Assert.AreEqual(3, HistoryCount());

        clear.AsButton().Invoke();
        Element("Home_ClearHistoryDialog");
        FlaUI.Core.Input.Keyboard.Type(FlaUI.Core.WindowsAPI.VirtualKeyShort.RETURN);
        WaitForElementRemoved(window, automation, "Home_ClearHistoryDialog", InteractionTimeout);
        Assert.AreEqual(3, HistoryCount(), "Enter must default to Cancel, preserving history.");

        clear.AsButton().Invoke();
        Element("Home_ClearHistoryDialog");
        FlaUI.Core.Input.Keyboard.Type(FlaUI.Core.WindowsAPI.VirtualKeyShort.ESCAPE);
        WaitForElementRemoved(window, automation, "Home_ClearHistoryDialog", InteractionTimeout);
        Assert.AreEqual(3, HistoryCount(), "Escape must preserve history.");

        clear.AsButton().Invoke();
        confirmation = Element("Home_ClearHistoryDialog");
        WaitForElementByName(confirmation, automation, "Clear history", InteractionTimeout).AsButton().Invoke();
        WaitForElementRemoved(window, automation, "Home_ClearHistoryDialog", InteractionTimeout);
        Gallery();
        Assert.AreEqual(0, HistoryCount(), "Confirmation must also clear entries hidden by the media filter.");
        Assert.IsTrue(paths.All(File.Exists), "Clearing history must not delete any media files.");
        SelectOption(filter, "Filter", 0);
        Gallery();

        int HistoryCount()
        {
            using var catalog = JsonDocument.Parse(File.ReadAllText(Path.Combine(data, "RecentCaptures.json")));
            return catalog.RootElement.GetArrayLength();
        }

        AutomationElement Element(string id) => WaitForElement(window, automation, id, InteractionTimeout);
        void SelectOption(AutomationElement button, string menu, int index)
        {
            button.Patterns.ExpandCollapse.Pattern.Expand();
            Element($"Home_{menu}Option{index}").Patterns.Toggle.Pattern.Toggle();
            button.Patterns.ExpandCollapse.Pattern.Collapse();
        }
        void Gallery(params string[] expected)
        {
            try
            {
                WaitFor(() => Element("Home_RecentCaptures").FindAllDescendants()
                    .Select(item => item.Properties.Name.ValueOrDefault).Where(names.Contains).Distinct().SequenceEqual(expected) ? window : null,
                    InteractionTimeout, "expected gallery order: " + string.Join(", ", expected));
            }
            catch
            {
                TestContext.WriteLine($"Sort: {sort.Name}; filter: {filter.Name}");
                Screenshot("failure");
                throw;
            }
        }
        void Screenshot(string name)
        {
            // Let the gallery's item transitions finish before capturing the rendered layout.
            Thread.Sleep(500);
            string path = Path.Combine(isolated, name + ".png");
            CaptureWindowScreenshot(app.ProcessId, window, path);
            TestContext.AddResultFile(path);
        }
    }
}
