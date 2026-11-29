using System.Runtime.InteropServices;

namespace PlainDesk;

internal static class WindowFocus
{
    [DllImport("user32.dll")]
    public static extern nint GetForegroundWindow();

    public static void Restore(nint window)
    {
        if (window != 0 && WindowsDesktop.IsWindow(window))
            SetForegroundWindow(window);
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(nint window);
}
