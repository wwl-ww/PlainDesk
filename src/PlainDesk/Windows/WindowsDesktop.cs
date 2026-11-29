using System.Runtime.InteropServices;

namespace PlainDesk;

internal static class WindowsDesktop
{
    public const string MainSurfaceTitle = "PlainDesk";
    public const string SessionMutexName = @"Local\PlainDesk.DesktopSurface";
    public const int CompositedStyle = 0x02000000;
    private const uint NoZOrder = 0x0004;
    private const uint NoActivate = 0x0010;
    private const uint LayeredAlpha = 0x0002;
    private const uint InvalidatePaint = 0x0001;
    private const uint PaintChildren = 0x0080;
    private const uint PaintNow = 0x0100;
    private const int LayeredStyle = 0x00080000;
    private const int ExtendedStyle = -20;

    public static nint FindHost()
    {
        nint shell = GetShellWindow();
        return ShellDesktopWindows(shell).FirstOrDefault(host =>
            (host == shell || IsWindowVisible(host)) && FindWindowEx(host, 0, "SHELLDLL_DefView", null) != 0);
    }

    public static bool HasRunningSurface() => ShellDesktopWindows(GetShellWindow()).Any(HasDesktopPanel);

    public static bool HasDesktopPanel(nint host) => host != 0 && FindWindowEx(host, 0, null, MainSurfaceTitle) != 0;

    public static bool IsDesktopForeground(nint host)
    {
        nint foreground = GetForegroundWindow();
        return foreground != 0 && (foreground == GetShellWindow() || IsDesktopWindow(foreground, host));
    }

    public static bool IsDesktopWindow(nint window, nint host) => host != 0 && (window == host || IsChild(host, window));

    private static IEnumerable<nint> ShellDesktopWindows(nint shell)
    {
        if (shell == 0)
            yield break;
        yield return shell;

        GetWindowThreadProcessId(shell, out uint shellProcess);
        nint worker = 0;
        while ((worker = FindWindowEx(0, worker, "WorkerW", null)) != 0)
        {
            GetWindowThreadProcessId(worker, out uint process);
            if (process == shellProcess)
                yield return worker;
        }
    }

    public static bool Attach(nint panel, nint host, byte? opacity = null)
    {
        if (GetParent(panel) != host)
            SetParent(panel, host);
        if (GetParent(panel) != host)
            return false;

        // Enable redirection after attaching to the desktop. A layered child needs a real parent.
        int style = GetWindowLong(panel, ExtendedStyle);
        if ((style & LayeredStyle) == 0)
        {
            SetWindowLong(panel, ExtendedStyle, style | LayeredStyle);
            opacity ??= byte.MaxValue;
        }
        return opacity is not byte alpha || SetLayeredWindowAttributes(panel, 0, alpha, LayeredAlpha);
    }

    public static bool Place(nint panel, nint host, Rectangle bounds, bool attaching)
    {
        var point = new NativePoint { X = bounds.X, Y = bounds.Y };
        uint flags = attaching ? NoActivate : NoActivate | NoZOrder;
        return ScreenToClient(host, ref point) && SetWindowPos(panel, 0, point.X, point.Y, bounds.Width, bounds.Height, flags);
    }

    public static bool PaintAndReveal(nint panel) =>
        RedrawWindow(panel, 0, 0, InvalidatePaint | PaintChildren | PaintNow) &&
        SetLayeredWindowAttributes(panel, 0, byte.MaxValue, LayeredAlpha);

    [DllImport("user32.dll")]
    public static extern nint GetParent(nint window);

    [DllImport("user32.dll")]
    public static extern uint GetDpiForWindow(nint window);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool IsWindow(nint window);

    [DllImport("user32.dll")]
    private static extern nint GetShellWindow();

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsChild(nint parent, nint window);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint FindWindowEx(nint parent, nint after, string? className, string? windowName);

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
    private static extern bool RedrawWindow(nint window, nint rect, nint region, uint flags);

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

