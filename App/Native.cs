using System.Runtime.InteropServices;

namespace VoiceChat;

/// The parts of Windows that .NET has no own way to reach.
internal static partial class Native
{
    [StructLayout(LayoutKind.Sequential)]
    internal struct KeyInput { public ushort Key, Scan; public uint Flags, Time; public nint Extra; }
    [StructLayout(LayoutKind.Sequential)]
    internal struct MouseInput { public int X, Y; public uint Data, Flags, Time; public nint Extra; }       // not used, but it sets the size
    [StructLayout(LayoutKind.Explicit)]
    internal struct Either { [FieldOffset(0)] public KeyInput Key; [FieldOffset(0)] public MouseInput Mouse; }
    [StructLayout(LayoutKind.Sequential)]
    internal struct Input { public uint Type; public Either Data; }

    internal const uint Keyboard = 1, Extended = 1, KeyUp = 2, Unicode = 4, ScanCode = 8;
    internal const uint Mouse = 0, Move = 1, LeftDown = 2, LeftUp = 4, Wheel = 0x800, WholeDesk = 0x4000, Absolute = 0x8000;

    [LibraryImport("user32.dll", SetLastError = true)]
    internal static partial uint SendInput(uint count, [In] Input[] inputs, int size);
    [LibraryImport("user32.dll")]
    internal static partial nint GetForegroundWindow();
    [LibraryImport("user32.dll")]
    internal static partial uint GetWindowThreadProcessId(nint window, out uint process);
    [LibraryImport("user32.dll")]
    internal static partial nint GetKeyboardLayout(uint thread);
    [LibraryImport("user32.dll", EntryPoint = "VkKeyScanExW", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial short VkKeyScanEx(char c, nint layout);
    [LibraryImport("user32.dll", EntryPoint = "MapVirtualKeyExW")]
    internal static partial uint MapVirtualKeyEx(uint code, uint kind, nint layout);
    [LibraryImport("user32.dll")]
    internal static partial short GetKeyState(int key);
    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    internal static partial nint GetWindowLongPtr(nint window, int index);
    [LibraryImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    internal static partial nint SetWindowLongPtr(nint window, int index, nint value);

    [StructLayout(LayoutKind.Sequential)]
    internal struct Point { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)]
    internal struct Rect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    internal struct BitmapInfo
    {
        public int Size, Width, Height;
        public short Planes, Bits;
        public int Compression, ImageSize, XPerMeter, YPerMeter, Used, Important, Color;
    }

    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetClientRect(nint window, out Rect rect);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool ClientToScreen(nint window, ref Point point);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetCursorPos(out Point point);
    [LibraryImport("user32.dll")]
    internal static partial int GetSystemMetrics(int index);
    [LibraryImport("user32.dll")]
    internal static partial uint GetDpiForWindow(nint window);
    [LibraryImport("user32.dll")]
    internal static partial short GetAsyncKeyState(int key);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool SetWindowDisplayAffinity(nint window, uint affinity);
    [LibraryImport("user32.dll")]
    internal static partial nint GetDC(nint window);
    [LibraryImport("user32.dll")]
    internal static partial int ReleaseDC(nint window, nint dc);
    [LibraryImport("gdi32.dll")]
    internal static partial nint CreateCompatibleDC(nint dc);
    [LibraryImport("gdi32.dll")]
    internal static partial nint CreateDIBSection(nint dc, in BitmapInfo info, uint usage, out nint bits, nint section, uint offset);
    [LibraryImport("gdi32.dll")]
    internal static partial nint SelectObject(nint dc, nint thing);
    [LibraryImport("gdi32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool BitBlt(nint to, int x, int y, int w, int h, nint from, int fromX, int fromY, uint how);
    [LibraryImport("gdi32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool DeleteObject(nint thing);
    [LibraryImport("gdi32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool DeleteDC(nint dc);
    [LibraryImport("winmm.dll")]
    internal static partial uint timeBeginPeriod(uint milliseconds);

    internal static bool OwnWindowInFront
    {
        get
        {
            _ = GetWindowThreadProcessId(GetForegroundWindow(), out uint process);
            return process == Environment.ProcessId;
        }
    }
}
