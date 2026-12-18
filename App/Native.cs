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

    internal static bool OwnWindowInFront
    {
        get
        {
            _ = GetWindowThreadProcessId(GetForegroundWindow(), out uint process);
            return process == Environment.ProcessId;
        }
    }
}
