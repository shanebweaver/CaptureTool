using System.ComponentModel;
using System.Drawing;
using System.Runtime.InteropServices;

namespace CaptureTool.UiTests;

/// <summary>Real Windows touch frames, including stationary contacts and OS cancellation.</summary>
internal sealed class TouchInput : IDisposable
{
    private const uint DownFlag = 0x10000, UpdateFlag = 0x20000, UpFlag = 0x40000, CanceledFlag = 0x8000;
    private readonly object _gate = new();
    private readonly Dictionary<uint, Point> _contacts = [];
    private readonly Timer _heartbeat;
    private Exception? _failure;

    public TouchInput()
    {
        if (!InitializeTouchInjection(3, 3)) throw new Win32Exception(Marshal.GetLastWin32Error()); // contact IDs 1 and 2; feedback off
        _heartbeat = new Timer(_ => KeepContactsAlive(), null, 50, 50);
    }

    public void Down(uint id, Point point)
    {
        lock (_gate)
        {
            CheckFailure();
            _contacts.Add(id, point);
            Send(id, DownFlag);
        }
    }

    public void Move(uint id, Point point)
    {
        lock (_gate)
        {
            CheckFailure();
            if (!_contacts.ContainsKey(id)) throw new InvalidOperationException("No active touch contact.");
            _contacts[id] = point;
            Send(id, UpdateFlag);
        }
    }

    public void Up(uint id) => End(id, false);
    public void Cancel(uint id) => End(id, true);
    private void End(uint id, bool cancel)
    {
        lock (_gate)
        {
            CheckFailure();
            Send(id, UpFlag | (cancel ? CanceledFlag : 0));
            _contacts.Remove(id);
        }
    }

    private void KeepContactsAlive()
    {
        lock (_gate)
        {
            if (_contacts.Count == 0 || _failure is not null) return;
            try { Send(0, UpdateFlag); }
            catch (Exception error) { _failure = error; }
        }
    }

    private void CheckFailure()
    {
        if (_failure is not null) throw new InvalidOperationException("Touch injection failed.", _failure);
    }

    private void Send(uint changed, uint flags)
    {
        if (_contacts.Count == 0) return;
        var frame = _contacts.Select(contact => new PointerTouchInfo
        {
            Pointer = new PointerInfo
            {
                Type = 2, Id = contact.Key, PixelLocation = new(contact.Value.X, contact.Value.Y),
                Flags = contact.Key == changed && (flags & UpFlag) != 0 ? flags
                    : 2 | 4 | (contact.Key == changed ? flags : UpdateFlag)
            }
        }).ToArray();
        // The heartbeat runs on a pool thread. It must use the same physical-pixel
        // coordinates as UIA and the test thread, including at 125% display scaling.
        nint previousDpi = SetThreadDpiAwarenessContext(new nint(-4));
        try
        {
            // Windows assigns timestamps; retry an input frame that shares the last tick.
            for (int attempt = 0; ; attempt++)
            {
                if (InjectTouchInput((uint)frame.Length, frame)) return;
                int error = Marshal.GetLastWin32Error();
                if (error != 21 || attempt == 4) throw new Win32Exception(error);
                Thread.Sleep(2);
            }
        }
        finally
        {
            if (previousDpi != 0) SetThreadDpiAwarenessContext(previousDpi);
        }
    }

    public void Dispose()
    {
        _heartbeat.Dispose();
        lock (_gate)
        {
            foreach (uint id in _contacts.Keys.ToArray())
            {
                try { Send(id, UpFlag | CanceledFlag); }
                catch (Win32Exception) { /* Windows may already have canceled the contacts. */ }
                finally { _contacts.Remove(id); }
            }
        }
    }

    [StructLayout(LayoutKind.Sequential)] private readonly record struct NativePoint(int X, int Y);
    [StructLayout(LayoutKind.Sequential)] private struct NativeRect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct PointerInfo
    {
        public uint Type, Id, Frame, Flags;
        public nint Device, Window;
        public NativePoint PixelLocation, HimetricLocation, PixelLocationRaw, HimetricLocationRaw;
        public uint Time, HistoryCount;
        public int InputData;
        public uint KeyStates;
        public ulong PerformanceCount;
        public uint ButtonChange;
    }
    [StructLayout(LayoutKind.Sequential)] private struct PointerTouchInfo
    {
        public PointerInfo Pointer;
        public uint Flags, Mask;
        public NativeRect Contact, ContactRaw;
        public uint Orientation, Pressure;
    }
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool InitializeTouchInjection(uint maxCount, uint feedback);
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool InjectTouchInput(uint count, [In] PointerTouchInfo[] contacts);
    [DllImport("user32.dll")]
    private static extern nint SetThreadDpiAwarenessContext(nint context);
}
