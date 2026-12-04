using CaptureTool.Domain.Capture;
using System.Drawing;
using System.Runtime.InteropServices;

namespace CaptureTool.Infrastructure.Capture.Windows.Tests;

[TestClass]
public sealed class WindowsScreenshotCursorTests
{
    [TestMethod]
    [DataRow(96u)]
    [DataRow(192u)]
    public void Draw_UsesPhysicalCoordinatesAndHotspotOnNegativeMonitor(uint dpi)
    {
        using WindowsScreenshotCursor cursor = CreateCursorSnapshot(new Point(-50, -45));
        MonitorCaptureResult monitor = CreateMonitor(new Rectangle(-64, -64, 64, 64), dpi);

        cursor.Draw(monitor);

        AssertPixels(monitor, new Rectangle(-53, -49, 16, 16));
    }

    [TestMethod]
    public void Draw_ClipsAcrossAdjacentMonitorsWithDifferentDpi()
    {
        using WindowsScreenshotCursor cursor = CreateCursorSnapshot(new Point(2, -18));
        MonitorCaptureResult left = CreateMonitor(new Rectangle(-32, -32, 32, 32), 96);
        MonitorCaptureResult right = CreateMonitor(new Rectangle(0, -32, 32, 32), 192);

        cursor.Draw(left);
        cursor.Draw(right);

        var cursorBounds = new Rectangle(-1, -22, 16, 16);
        AssertPixels(left, cursorBounds);
        AssertPixels(right, cursorBounds);
    }

    [TestMethod]
    public void Draw_WhenOutsideMonitor_DoesNotChangePixels()
    {
        using WindowsScreenshotCursor cursor = CreateCursorSnapshot(new Point(100, 100));
        MonitorCaptureResult monitor = CreateMonitor(new Rectangle(0, 0, 32, 32), 96);
        byte[] original = [.. monitor.PixelBuffer];

        cursor.Draw(monitor);

        CollectionAssert.AreEqual(original, monitor.PixelBuffer);
    }

    [TestMethod]
    public void Draw_MonochromeXorCursor_InvertsBackgroundAndKeepsOpaqueAlpha()
    {
        using WindowsScreenshotCursor cursor = CreateCursorSnapshot(new Point(8, 8), invert: true);
        MonitorCaptureResult monitor = CreateMonitor(new Rectangle(0, 0, 32, 32), 96);

        cursor.Draw(monitor);

        int offset = (8 * 32 + 8) * 4;
        CollectionAssert.AreEqual(new byte[] { 0xef, 0xdf, 0xcf, 255 }, monitor.PixelBuffer[offset..(offset + 4)]);
        Assert.AreEqual((byte)0x10, monitor.PixelBuffer[0]);
    }

    [TestMethod]
    public void Draw_AlphaBlendedCursor_CompositesOverCapturedBackground()
    {
        // Create a half-transparent red cursor through the Windows icon API.
        var pixels = new byte[16 * 16 * 4];
        for (int offset = 0; offset < pixels.Length; offset += 4)
        {
            pixels[offset + 2] = 255;
            pixels[offset + 3] = 128;
        }
        nint color = CreateBitmap(16, 16, 1, 32, pixels);
        nint mask = CreateBitmap(16, 16, 1, 1, new byte[32]);
        nint icon = 0;
        try
        {
            var info = new NativeIconInfo { HotspotX = 3, HotspotY = 4, Mask = mask, Color = color };
            icon = CreateIconIndirect(ref info);
            Assert.AreNotEqual((nint)0, icon);
            using WindowsScreenshotCursor? cursor = WindowsScreenshotCursor.Copy(icon, new Point(16, 16));
            Assert.IsNotNull(cursor);
            MonitorCaptureResult monitor = CreateMonitor(new Rectangle(0, 0, 32, 32), 96);
            cursor.Draw(monitor);

            int offset = (16 * 32 + 16) * 4;
            Assert.IsLessThanOrEqualTo(1, Math.Abs(monitor.PixelBuffer[offset] - 8));
            Assert.IsLessThanOrEqualTo(1, Math.Abs(monitor.PixelBuffer[offset + 1] - 16));
            Assert.IsLessThanOrEqualTo(1, Math.Abs(monitor.PixelBuffer[offset + 2] - 152),
                $"Actual BGRA: {string.Join(',', monitor.PixelBuffer[offset..(offset + 4)])}");
            Assert.AreEqual((byte)255, monitor.PixelBuffer[offset + 3]);
        }
        finally
        {
            if (icon != 0) { _ = DestroyIcon(icon); }
            if (color != 0) { _ = DeleteObject(color); }
            if (mask != 0) { _ = DeleteObject(mask); }
        }
    }

    [TestMethod]
    public void Copy_WhenCursorIsUnavailable_ReturnsNull()
        => Assert.IsNull(WindowsScreenshotCursor.Copy(0, Point.Empty));

    [TestMethod]
    public void Draw_AfterDisposal_RejectsUseOfReleasedCursor()
    {
        WindowsScreenshotCursor cursor = CreateCursorSnapshot(new Point(8, 8));
        cursor.Dispose();
        cursor.Dispose();

        Assert.ThrowsExactly<ObjectDisposedException>(() =>
            cursor.Draw(CreateMonitor(new Rectangle(0, 0, 32, 32), 96)));
    }

    private static WindowsScreenshotCursor CreateCursorSnapshot(Point position, bool invert = false)
    {
        var andMask = new byte[32];
        var xorMask = new byte[32];
        Array.Fill(xorMask, (byte)255);
        if (invert) { Array.Fill(andMask, (byte)255); }
        nint handle = CreateCursor(0, 3, 4, 16, 16, andMask, xorMask);
        Assert.AreNotEqual((nint)0, handle);
        try
        {
            WindowsScreenshotCursor? snapshot = WindowsScreenshotCursor.Copy(handle, position);
            Assert.IsNotNull(snapshot);
            return snapshot;
        }
        finally { _ = DestroyCursor(handle); }
    }

    private static MonitorCaptureResult CreateMonitor(Rectangle bounds, uint dpi)
    {
        var pixels = new byte[bounds.Width * bounds.Height * 4];
        for (int offset = 0; offset < pixels.Length; offset += 4)
        {
            pixels[offset] = 0x10;
            pixels[offset + 1] = 0x20;
            pixels[offset + 2] = 0x30;
            pixels[offset + 3] = 255;
        }

        return new(1, pixels, dpi, bounds, bounds, true);
    }

    private static void AssertPixels(MonitorCaptureResult monitor, Rectangle cursorBounds)
    {
        for (int y = 0; y < monitor.MonitorBounds.Height; y++)
        {
            for (int x = 0; x < monitor.MonitorBounds.Width; x++)
            {
                bool isCursor = cursorBounds.Contains(x + monitor.MonitorBounds.X, y + monitor.MonitorBounds.Y);
                int offset = (y * monitor.MonitorBounds.Width + x) * 4;
                Assert.AreEqual(isCursor ? (byte)255 : (byte)0x10, monitor.PixelBuffer[offset], $"Blue at ({x},{y})");
                Assert.AreEqual(isCursor ? (byte)255 : (byte)0x20, monitor.PixelBuffer[offset + 1], $"Green at ({x},{y})");
                Assert.AreEqual(isCursor ? (byte)255 : (byte)0x30, monitor.PixelBuffer[offset + 2], $"Red at ({x},{y})");
                Assert.AreEqual((byte)255, monitor.PixelBuffer[offset + 3], $"Alpha at ({x},{y})");
            }
        }
    }

    [DllImport("user32.dll")]
    private static extern nint CreateCursor(nint instance, int hotspotX, int hotspotY, int width, int height, byte[] andMask, byte[] xorMask);
    [DllImport("user32.dll")]
    private static extern int DestroyCursor(nint cursor);
    [DllImport("user32.dll")]
    private static extern int DestroyIcon(nint icon);
    [DllImport("user32.dll")]
    private static extern nint CreateIconIndirect(ref NativeIconInfo info);
    [DllImport("gdi32.dll")]
    private static extern nint CreateBitmap(int width, int height, uint planes, uint bitsPerPixel, byte[] pixels);
    [DllImport("gdi32.dll")]
    private static extern int DeleteObject(nint value);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeIconInfo
    {
        public int IsIcon;
        public uint HotspotX;
        public uint HotspotY;
        public nint Mask;
        public nint Color;
    }
}
