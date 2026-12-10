using FlaUI.Core.AutomationElements;
using FlaUI.UIA3;
using System.Diagnostics;

namespace CaptureTool.UiTests;

public sealed partial class ImageEditTextExtractionUiTests
{
    [TestMethod]
    [DataRow("ms-screenclip://?source=HotKey")]
    [DataRow("ms-screenclip://?source=ScreenRecorderHotKey&type=recording")]
    [TestCategory("UI")]
    public void Shutdown_FromProtocolSelection_ExitsPromptlyWithoutMainWindow(string protocolUri)
    {
        if (!ShouldRunUiTests()) Assert.Inconclusive("Enable isolated desktop UI tests.");
        using var dpi = new DesktopDpiScope();
        string repo = FindRepositoryRoot();
        string directory = Path.Combine(repo, "tests", "CaptureTool.UiTests", "TestResults", "artifacts",
            "selection-shutdown", Guid.NewGuid().ToString("N"));
        string temp = Path.Combine(directory, "temp");
        Directory.CreateDirectory(temp);
        using var app = LaunchApp(ResolveAppExecutablePath(repo), string.Empty,
            Path.Combine(directory, "data"), temp, "en-US", protocolUri: protocolUri);
        using var process = Process.GetProcessById(app.ProcessId);
        _ = process.Handle;
        using var automation = new UIA3Automation();
        try
        {
            var close = WaitFor(() => automation.GetDesktop()
                .FindAllChildren(automation.ConditionFactory.ByProcessId(app.ProcessId))
                .Select(window => window.FindFirstDescendant(
                    automation.ConditionFactory.ByAutomationId("SelectionOverlay_CloseButton")))
                .FirstOrDefault(button => button != null), AppLaunchTimeout, "selection close button");

            var elapsed = Stopwatch.StartNew();
            close.AsButton().Invoke();
            bool exited = process.WaitForExit(2000);
            TestContext.WriteLine($"Selection close to process exit: {elapsed.Elapsed.TotalMilliseconds:F0} ms ({protocolUri}).");
            Assert.IsTrue(exited && elapsed.Elapsed < TimeSpan.FromSeconds(2),
                "Closing a protocol-only selection must exit within two seconds.");
            Assert.AreEqual(0, process.ExitCode);
            string log = File.ReadAllText(Path.Combine(temp, "capturetool.log"));
            StringAssert.Contains(log, "WinUI application loop exited normally.");
            Assert.IsFalse(log.Contains("ERROR:", StringComparison.Ordinal), log);
        }
        finally
        {
            string logPath = Path.Combine(temp, "capturetool.log");
            if (File.Exists(logPath)) TestContext.AddResultFile(logPath);
        }
    }
}
