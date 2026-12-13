using System.Runtime.InteropServices;

namespace BillReminder.App.Services;

/// <summary>What a quiet moment for an update needs to know from Windows.</summary>
internal static class Idle
{
    /// <summary>How long since anyone used the keyboard or mouse (any app).</summary>
    public static TimeSpan Time()
    {
        var info = new LastInputInfo { Size = (uint)Marshal.SizeOf<LastInputInfo>() };
        if (!GetLastInputInfo(ref info)) return TimeSpan.Zero;
        return TimeSpan.FromMilliseconds(unchecked((uint)Environment.TickCount - info.Time));
    }

    /// <summary>True while a message box of this app is on screen (they aren't WPF windows, so they're looked for here).</summary>
    public static bool MessageBoxOpen()
    {
        bool found = false;
        EnumThreadWindows(GetCurrentThreadId(), (hwnd, _) =>
        {
            if (!IsWindowVisible(hwnd)) return true;
            var name = new char[16];
            int n = GetClassName(hwnd, name, name.Length);
            found = n > 0 && new string(name, 0, n) == "#32770";
            return !found;
        }, IntPtr.Zero);
        return found;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LastInputInfo
    {
        public uint Size;
        public uint Time;
    }

    private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool GetLastInputInfo(ref LastInputInfo info);

    [DllImport("user32.dll")]
    private static extern bool EnumThreadWindows(uint threadId, EnumWindowsProc callback, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hwnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hwnd, char[] className, int maxCount);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();
}
