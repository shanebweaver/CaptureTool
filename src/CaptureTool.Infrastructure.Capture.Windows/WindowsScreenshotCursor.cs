using CaptureTool.Domain.Capture;
using Microsoft.Win32.SafeHandles;
using System.ComponentModel;
using System.Drawing;
using System.Runtime.InteropServices;

namespace CaptureTool.Infrastructure.Capture.Windows;

internal interface IScreenshotCursor : IDisposable
{
    void Draw(MonitorCaptureResult monitor);
}

internal sealed partial class WindowsScreenshotCursor : IScreenshotCursor
{
    private readonly CursorHandle _cursor;
    private readonly Rectangle _bounds;

    private WindowsScreenshotCursor(CursorHandle cursor, Rectangle bounds)
    {
        _cursor = cursor;
        _bounds = bounds;
    }

    public static IScreenshotCursor? Capture()
    {
        var info = new CursorInfo { Size = (uint)Marshal.SizeOf<CursorInfo>() };
        const uint CursorShowing = 1;
        if (GetCursorInfo(ref info) == 0 || info.Flags != CursorShowing
            || GetPhysicalCursorPos(out NativePoint position) == 0)
        {
            return null;
        }

        return Copy(info.Cursor, new Point(position.X, position.Y));
    }

    internal static WindowsScreenshotCursor? Copy(nint cursor, Point position)
    {
        CursorHandle? ownedCursor = new(CopyIcon(cursor));
        IconInfo info = default;
        try
        {
            if (ownedCursor.IsInvalid || GetIconInfo(ownedCursor, out info) == 0)
            {
                return null;
            }

            nint bitmapHandle = info.Color != 0 ? info.Color : info.Mask;
            if (GetObject(bitmapHandle, Marshal.SizeOf<NativeBitmap>(), out NativeBitmap bitmap) == 0)
            {
                return null;
            }

            // A monochrome cursor's mask contains both the AND and XOR images.
            int height = info.Color != 0 ? bitmap.Height : bitmap.Height / 2;
            if (bitmap.Width <= 0 || height <= 0)
            {
                return null;
            }

            var bounds = new Rectangle(
                position.X - (int)info.HotspotX,
                position.Y - (int)info.HotspotY,
                bitmap.Width,
                height);
            var snapshot = new WindowsScreenshotCursor(ownedCursor, bounds);
            ownedCursor = null;
            return snapshot;
        }
        finally
        {
            if (info.Color != 0) { _ = DeleteObject(info.Color); }
            if (info.Mask != 0) { _ = DeleteObject(info.Mask); }
            ownedCursor?.Dispose();
        }
    }

    public void Draw(MonitorCaptureResult monitor)
    {
        ObjectDisposedException.ThrowIf(_cursor.IsClosed, this);
        Rectangle intersection = Rectangle.Intersect(_bounds, monitor.MonitorBounds);
        if (intersection.Width <= 0 || intersection.Height <= 0)
        {
            return;
        }

        int monitorStride = checked(monitor.MonitorBounds.Width * 4);
        if (monitor.PixelBuffer.LongLength != (long)monitorStride * monitor.MonitorBounds.Height)
        {
            throw new ArgumentException("Pixel buffer must match the BGRA monitor dimensions.", nameof(monitor));
        }

        // Draw onto the captured background so monochrome/XOR and alpha cursors
        // retain their Windows appearance. Only allocate the intersecting region.
        var bitmapInfo = new BitmapInfo
        {
            Header = new BitmapInfoHeader
            {
                Size = (uint)Marshal.SizeOf<BitmapInfoHeader>(),
                Width = intersection.Width,
                Height = -intersection.Height,
                Planes = 1,
                BitCount = 32,
            },
        };
        nint dc = CreateCompatibleDC(0);
        if (dc == 0) { throw new Win32Exception(Marshal.GetLastPInvokeError()); }
        nint bitmap = 0;
        nint previousBitmap = 0;
        try
        {
            bitmap = CreateDIBSection(dc, ref bitmapInfo, 0, out nint pixels, 0, 0);
            if (bitmap == 0) { throw new Win32Exception(Marshal.GetLastPInvokeError()); }
            previousBitmap = SelectObject(dc, bitmap);
            if (previousBitmap == 0 || previousBitmap == -1)
            {
                throw new Win32Exception(Marshal.GetLastPInvokeError());
            }

            int rowBytes = intersection.Width * 4;
            int offset = checked((intersection.Y - monitor.MonitorBounds.Y) * monitorStride
                + (intersection.X - monitor.MonitorBounds.X) * 4);
            for (int row = 0; row < intersection.Height; row++)
            {
                Marshal.Copy(monitor.PixelBuffer, offset + row * monitorStride, pixels + row * rowBytes, rowBytes);
            }

            const uint DrawNormal = 3;
            if (DrawIconEx(dc, _bounds.X - intersection.X, _bounds.Y - intersection.Y,
                _cursor, _bounds.Width, _bounds.Height, 0, 0, DrawNormal) == 0)
            {
                throw new Win32Exception(Marshal.GetLastPInvokeError());
            }

            // Synchronize GDI before reading the DIB's memory directly.
            _ = GdiFlush();
            for (int row = 0; row < intersection.Height; row++)
            {
                int destination = offset + row * monitorStride;
                Marshal.Copy(pixels + row * rowBytes, monitor.PixelBuffer, destination, rowBytes);
                // GDI raster operations do not preserve the alpha byte. The
                // screenshot background remains opaque beneath the cursor.
                for (int alpha = destination + 3; alpha < destination + rowBytes; alpha += 4)
                {
                    monitor.PixelBuffer[alpha] = byte.MaxValue;
                }
            }
        }
        finally
        {
            if (previousBitmap != 0 && previousBitmap != -1) { _ = SelectObject(dc, previousBitmap); }
            if (bitmap != 0) { _ = DeleteObject(bitmap); }
            _ = DeleteDC(dc);
        }
    }

    public void Dispose() => _cursor.Dispose();

    private sealed class CursorHandle : SafeHandleZeroOrMinusOneIsInvalid
    {
        public CursorHandle(nint value) : base(true)
        {
            SetHandle(value);
        }

        protected override bool ReleaseHandle() => DestroyIcon(handle) != 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CursorInfo
    {
        public uint Size;
        public uint Flags;
        public nint Cursor;
        public NativePoint Position;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IconInfo
    {
        public int IsIcon;
        public uint HotspotX;
        public uint HotspotY;
        public nint Mask;
        public nint Color;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeBitmap
    {
        public int Type;
        public int Width;
        public int Height;
        public int WidthBytes;
        public ushort Planes;
        public ushort BitsPixel;
        public nint Bits;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfoHeader
    {
        public uint Size;
        public int Width;
        public int Height;
        public ushort Planes;
        public ushort BitCount;
        public uint Compression;
        public uint SizeImage;
        public int XPelsPerMeter;
        public int YPelsPerMeter;
        public uint ColorsUsed;
        public uint ColorsImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfo
    {
        public BitmapInfoHeader Header;
        public uint Color;
    }

    [LibraryImport("user32.dll")]
    private static partial int GetCursorInfo(ref CursorInfo info);
    [LibraryImport("user32.dll")]
    private static partial int GetPhysicalCursorPos(out NativePoint point);
    [LibraryImport("user32.dll")]
    private static partial nint CopyIcon(nint icon);
    [LibraryImport("user32.dll")]
    private static partial int GetIconInfo(CursorHandle icon, out IconInfo info);
    [LibraryImport("user32.dll")]
    private static partial int DestroyIcon(nint icon);
    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial int DrawIconEx(nint dc, int x, int y, CursorHandle icon, int width, int height, uint step, nint brush, uint flags);
    [LibraryImport("gdi32.dll", EntryPoint = "GetObjectW")]
    private static partial int GetObject(nint handle, int size, out NativeBitmap bitmap);
    [LibraryImport("gdi32.dll", SetLastError = true)]
    private static partial nint CreateCompatibleDC(nint dc);
    [LibraryImport("gdi32.dll", SetLastError = true)]
    private static partial nint CreateDIBSection(nint dc, ref BitmapInfo info, uint usage, out nint pixels, nint section, uint offset);
    [LibraryImport("gdi32.dll", SetLastError = true)]
    private static partial nint SelectObject(nint dc, nint value);
    [LibraryImport("gdi32.dll")]
    private static partial int DeleteObject(nint value);
    [LibraryImport("gdi32.dll")]
    private static partial int DeleteDC(nint dc);
    [LibraryImport("gdi32.dll")]
    private static partial int GdiFlush();
}
