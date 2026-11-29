using System.Runtime.InteropServices;

namespace PlainDesk;

internal static class WindowsDesktop
{
    public const int CompositedStyle = 0x02000000;
    private const uint NoSize = 0x0001;
    private const uint NoActivate = 0x0010;
    private const uint LayeredAlpha = 0x0002;
    private const int LayeredStyle = 0x00080000;
    private const int ExtendedStyle = -20;

    public static nint FindHost()
    {
        nint shell = GetShellWindow();
        if (shell == 0)
            return 0;

        nint view = FindWindowEx(shell, 0, "SHELLDLL_DefView", null);
        if (view != 0)
            return shell;

        GetWindowThreadProcessId(shell, out uint shellProcess);
        nint worker = 0;
        while ((worker = FindWindowEx(0, worker, "WorkerW", null)) != 0)
        {
            GetWindowThreadProcessId(worker, out uint process);
            if (process != shellProcess || !IsWindowVisible(worker))
                continue;

            view = FindWindowEx(worker, 0, "SHELLDLL_DefView", null);
            if (view != 0)
                return worker;
        }

        return 0;
    }

    public static bool Attach(nint panel, nint host)
    {
        if (GetParent(panel) != host)
            SetParent(panel, host);
        if (GetParent(panel) != host)
            return false;

        // Enable redirection after attaching to the desktop. A layered child needs a real parent.
        SetWindowLong(panel, ExtendedStyle, GetWindowLong(panel, ExtendedStyle) | LayeredStyle);
        return SetLayeredWindowAttributes(panel, 0, 255, LayeredAlpha);
    }

    public static bool Place(nint panel, nint host, Point screenPosition)
    {
        var point = new NativePoint { X = screenPosition.X, Y = screenPosition.Y };
        return ScreenToClient(host, ref point) && SetWindowPos(panel, 0, point.X, point.Y, 0, 0, NoSize | NoActivate);
    }

    [DllImport("user32.dll")]
    public static extern nint GetParent(nint window);

    [DllImport("user32.dll")]
    public static extern uint GetDpiForWindow(nint window);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool IsWindow(nint window);

    [DllImport("user32.dll")]
    private static extern nint GetShellWindow();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint FindWindowEx(nint parent, nint after, string className, string? windowName);

    [DllImport("user32.dll")]
    private static extern nint SetParent(nint window, nint parent);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowLong(nint window, int index);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int SetWindowLong(nint window, int index, int value);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetLayeredWindowAttributes(nint window, uint key, byte opacity, uint flags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(nint window);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint window, out uint processId);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ScreenToClient(nint window, ref NativePoint point);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(nint window, nint insertAfter, int x, int y, int width, int height, uint flags);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }
}

