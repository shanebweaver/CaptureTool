using CaptureKit.Abstractions;
using CaptureKit.Windows.DependencyInjection;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.UIA3;
using Microsoft.Extensions.DependencyInjection;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;

namespace CaptureTool.MarketingScreenshots;

internal static class Program
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(45);
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length != 4 || args[2] is not ("both" or "light" or "dark"))
        {
            Console.Error.WriteLine("Usage: CaptureTool.MarketingScreenshots <app.exe> <empty-output-directory> <both|light|dark> <repo>");
            return 2;
        }
        string output = Path.GetFullPath(args[1]);
        try
        {
            if (!Environment.UserInteractive) throw new InvalidOperationException("An interactive, unlocked Windows desktop is required.");
            if (!File.Exists(args[0])) throw new FileNotFoundException("Capture Tool executable not found.", args[0]);
            if (Directory.Exists(output) && Directory.EnumerateFileSystemEntries(output).Any())
                throw new IOException("Use an empty output directory to avoid mixing old and new screenshots.");
            Directory.CreateDirectory(output);
            Native.SetThreadDpiAwarenessContext(new nint(-4));
            using var cursor = new Native.CursorRestorer();
            using var services = new ServiceCollection().AddCaptureKitWindows().BuildServiceProvider();
            var capture = services.GetRequiredService<IImageCaptureService>();
            using var automation = new UIA3Automation();
            string[] themes = args[2] == "both" ? ["light", "dark"] : [args[2]];
            var fixturePaths = DemoArtwork.Create(Path.Combine(output, "fixtures"));
            var images = new List<Screenshot>();
            foreach (string theme in themes)
                foreach (string scene in new[] { "home", "crop", "edit" })
                    images.Add(CaptureScene(args[0], output, theme, scene, fixturePaths, automation, capture));

            DemoArtwork.CreateContactSheet(output, images);
            File.WriteAllText(Path.Combine(output, "manifest.json"), JsonSerializer.Serialize(new
            {
                schemaVersion = 1,
                generatedAtUtc = DateTimeOffset.UtcNow,
                sourceCommit = Git(args[3], "rev-parse", "HEAD"),
                sourceDirty = !string.IsNullOrEmpty(Git(args[3], "status", "--porcelain")),
                appVersion = FileVersionInfo.GetVersionInfo(args[0]).ProductVersion,
                appSha256 = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(args[0]))),
                appAssemblySha256 = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.ChangeExtension(args[0], ".dll")))),
                language = "en-US",
                windowSizeDip = new { width = 1120, height = 800 },
                captureBackend = "CaptureKit Windows window capture (external process)",
                crop = new { x = 240, y = 160, width = 720, height = 480 },
                images,
            }, JsonOptions));
            Console.WriteLine($"Saved {images.Count} screenshots and contact-sheet.png to {output}");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception);
            return 1;
        }
    }

    private static Screenshot CaptureScene(string executable, string output, string theme, string scene,
        string[] fixtures, UIA3Automation automation, IImageCaptureService capture)
    {
        Console.WriteLine($"Preparing {scene} ({theme})...");
        string session = Path.Combine(output, "sessions", $"{scene}-{theme}");
        string data = Path.Combine(session, "data");
        Directory.CreateDirectory(data);
        File.WriteAllText(Path.Combine(data, "RecentCaptures.json"), JsonSerializer.Serialize(
            fixtures.Select((path, index) => new
            {
                FilePath = path, CaptureFileType = 0, Origin = 0,
                LastActivityUtc = new DateTimeOffset(2026, 1, 15, 12, 0, 0, TimeSpan.Zero).AddMinutes(-index),
            }), JsonOptions));
        var start = new ProcessStartInfo(executable)
        {
            UseShellExecute = false,
            WorkingDirectory = Path.GetDirectoryName(executable),
        };
        string[] arguments = ["--capturetool-screenshots", "--screenshot-scene", scene,
            "--screenshot-theme", theme, "--ui-test-data-dir", data,
            "--ui-test-temp-dir", Path.Combine(session, "temp"), "--ui-test-language", "en-US"];
        foreach (string argument in arguments) start.ArgumentList.Add(argument);
        if (scene != "home")
        {
            start.ArgumentList.Add("--ui-test-image");
            start.ArgumentList.Add(fixtures[0]);
        }
        using var app = Process.Start(start) ?? throw new InvalidOperationException("Could not launch Capture Tool.");
        Window? window = null;
        try
        {
            window = WaitFor(() => automation.GetDesktop()
                .FindAllChildren(automation.ConditionFactory.ByProcessId(app.Id))
                .Where(element => element.ControlType == ControlType.Window)
                .Select(element => element.AsWindow())
                .FirstOrDefault(element => element.BoundingRectangle.Width > 0), app, "app window");
            nint handle = window.Properties.NativeWindowHandle.Value;
            uint dpi = Native.GetDpiForWindow(handle);
            if (dpi == 0) throw new InvalidOperationException("Could not determine window DPI.");
            int width = (int)Math.Round(1120 * dpi / 96d);
            int height = (int)Math.Round(800 * dpi / 96d);
            Native.PlaceWindow(handle, width, height);

            WaitFor(() =>
            {
                if (scene == "home")
                {
                    var gallery = Find("Home_RecentCaptures");
                    var items = gallery?.FindAllChildren(automation.ConditionFactory.ByControlType(ControlType.ListItem));
                    return items?.Length == 3 && items.All(item => item.Properties.HelpText.ValueOrDefault == "screenshot:thumbnail-ready")
                        ? gallery : null;
                }
                // UserControl does not necessarily expose an automation peer.
                // Read the canvas-ready marker from the existing toolbar button.
                var readyMarker = Find("Editor_DetailsToggle");
                var crop = Find("ImageEdit_CropButton");
                bool expectedMode = crop?.Patterns.Toggle.Pattern.ToggleState.Value ==
                    (scene == "crop" ? ToggleState.On : ToggleState.Off);
                return readyMarker?.Properties.HelpText.ValueOrDefault == $"screenshot:{scene}:{theme}" && expectedMode
                    ? readyMarker : null;
            }, app, $"{scene} readiness");

            string filename = $"capture-{scene}-{theme}.png";
            string destination = Path.Combine(output, filename);
            CaptureStable(capture, handle, destination, session, app);
            using var bitmap = new Bitmap(destination);
            if (bitmap.Width < width - 32 || bitmap.Width > width + 2 ||
                bitmap.Height < height - 32 || bitmap.Height > height + 2)
                throw new InvalidOperationException($"Unexpected capture dimensions {bitmap.Width}x{bitmap.Height}; requested window {width}x{height}.");
            Console.WriteLine($"Saved {filename} ({bitmap.Width} x {bitmap.Height}, {dpi} DPI)");
            return new(scene, theme, filename, bitmap.Width, bitmap.Height, dpi);

            AutomationElement? Find(string id) => window.FindFirstDescendant(automation.ConditionFactory.ByAutomationId(id));
        }
        catch (Exception exception)
        {
            File.WriteAllText(Path.Combine(session, "failure.txt"), exception.ToString());
            if (window != null)
            {
                try
                {
                    File.WriteAllLines(Path.Combine(session, "automation.txt"), window.FindAllDescendants().Select(element =>
                        $"{element.ControlType} | {element.AutomationId} | {element.Name} | {element.Properties.HelpText.ValueOrDefault}"));
                }
                catch (Exception diagnosticError) { Console.Error.WriteLine($"Automation diagnostics: {diagnosticError.Message}"); }
                try { capture.Capture(new ImageCaptureRequest(CaptureTarget.Window(window.Properties.NativeWindowHandle.Value), Path.Combine(session, "failure.png"))); }
                catch (Exception diagnosticError) { Console.Error.WriteLine($"Failure capture: {diagnosticError.Message}"); }
            }
            throw;
        }
        finally
        {
            // Only close the process this scene launched; never attach to the user's app.
            if (!app.HasExited)
            {
                app.CloseMainWindow();
                if (!app.WaitForExit(3000))
                {
                    app.Kill(entireProcessTree: true);
                    app.WaitForExit(5000);
                }
            }
        }
    }

    private static T WaitFor<T>(Func<T?> probe, Process app, string description) where T : class
    {
        var watch = Stopwatch.StartNew();
        Exception? last = null;
        while (watch.Elapsed < Timeout)
        {
            if (app.HasExited) throw new InvalidOperationException($"App exited ({app.ExitCode}) while waiting for {description}.");
            try { if (probe() is { } result) return result; }
            catch (Exception exception) { last = exception; }
            Thread.Sleep(150);
        }
        throw new TimeoutException($"Timed out waiting for {description}. Keep the desktop unlocked. See session logs.", last);
    }

    private static void CaptureStable(IImageCaptureService capture, nint handle, string destination, string session, Process app)
    {
        string sample = Path.Combine(session, "latest-frame.png");
        string? previous = null;
        int matches = 0;
        var watch = Stopwatch.StartNew();
        // Allow thumbnails, initial layout, and window activation transitions to start.
        Thread.Sleep(1000);
        while (watch.Elapsed < Timeout)
        {
            if (app.HasExited) throw new InvalidOperationException("App exited before capture.");
            capture.Capture(new ImageCaptureRequest(CaptureTarget.Window(handle), sample));
            using var bitmap = new Bitmap(sample);
            // Compare decoded pixels, not PNG metadata. Sampling tolerates decoder
            // metadata differences while still detecting animation and layout changes.
            byte[] pixels = PixelSample(bitmap);
            string hash = Convert.ToHexString(SHA256.HashData(pixels));
            matches = hash == previous ? matches + 1 : 0;
            previous = hash;
            if (matches >= 3 && pixels.Distinct().Count() > 24)
            {
                File.Copy(sample, destination, overwrite: false);
                return;
            }
            Thread.Sleep(250);
        }
        throw new TimeoutException("Window did not produce a stable, nonblank capture. See latest-frame.png.");
    }

    private static byte[] PixelSample(Bitmap bitmap)
    {
        var values = new List<byte>();
        for (int y = 8; y < bitmap.Height - 8; y += 8)
            for (int x = 8; x < bitmap.Width - 8; x += 8)
            {
                Color pixel = bitmap.GetPixel(x, y);
                values.Add(pixel.R); values.Add(pixel.G); values.Add(pixel.B);
            }
        return [.. values];
    }

    private static string Git(string repo, params string[] arguments)
    {
        var start = new ProcessStartInfo("git") { WorkingDirectory = repo, UseShellExecute = false, RedirectStandardOutput = true };
        foreach (string argument in arguments) start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Could not start git.");
        string result = process.StandardOutput.ReadToEnd().Trim();
        process.WaitForExit();
        if (process.ExitCode != 0) throw new InvalidOperationException("Could not read repository provenance.");
        return result;
    }
}

internal sealed record Screenshot(string Scene, string Theme, string File, int Width, int Height, uint Dpi);

internal static class Native
{
    [DllImport("user32.dll")] internal static extern nint SetThreadDpiAwarenessContext(nint context);
    [DllImport("user32.dll")] internal static extern uint GetDpiForWindow(nint handle);
    [DllImport("user32.dll")] private static extern nint MonitorFromWindow(nint handle, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Auto)] private static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo info);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint handle, nint after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint handle);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out Point point);
    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct MonitorInfo { public int Size; public Rect Monitor, Work; public uint Flags; }

    internal sealed class CursorRestorer : IDisposable
    {
        private readonly Point _position;
        private readonly bool _restore;
        internal CursorRestorer() => _restore = GetCursorPos(out _position);
        public void Dispose()
        {
            if (_restore) SetCursorPos(_position.X, _position.Y);
        }
    }

    internal static void PlaceWindow(nint handle, int width, int height)
    {
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfo(MonitorFromWindow(handle, 2), ref info)) throw new InvalidOperationException("Could not read monitor work area.");
        int availableWidth = info.Work.Right - info.Work.Left;
        int availableHeight = info.Work.Bottom - info.Work.Top;
        if (availableWidth < width || availableHeight < height)
            throw new InvalidOperationException("Screenshot scenes need a monitor work area of at least 1120 x 800 logical pixels. Reduce display scaling or use a larger display.");
        if (!SetWindowPos(handle, 0, info.Work.Left + (availableWidth - width) / 2,
            info.Work.Top + (availableHeight - height) / 2, width, height, 0x0040))
            throw new InvalidOperationException("Could not size the screenshot window.");
        SetForegroundWindow(handle);
        // Avoid hover highlights, tooltips, and transient scrollbars in the shot.
        SetCursorPos(info.Work.Right - 1, info.Work.Bottom - 1);
    }
}
