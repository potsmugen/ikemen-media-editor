using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Avalonia.Controls;

namespace Editor;

/// <summary>
/// Hides a window from the screen on Windows without hiding it (DWM cloaking): it keeps its size,
/// position, focus and taskbar state, and nothing is drawn for it until uncloaked.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class WinCloak
{
    private const int DwmwaCloak = 13;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint hwnd, int attribute, ref int value, int size);

    /// <summary>Cloaks or uncloaks the window; false if it has no handle yet or DWM refused.</summary>
    public static bool Set(Window window, bool cloaked)
    {
        if (window.TryGetPlatformHandle()?.Handle is not { } hwnd || hwnd == 0) return false;
        int value = cloaked ? 1 : 0;
        int hr = DwmSetWindowAttribute(hwnd, DwmwaCloak, ref value, sizeof(int));
        if (hr != 0) CrashLog.Error("WinCloak", $"DwmSetWindowAttribute(cloak={value}) failed, hr=0x{hr:X8}");
        return hr == 0;
    }
}
