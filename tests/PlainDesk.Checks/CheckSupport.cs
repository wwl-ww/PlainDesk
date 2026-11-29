using System.Runtime.InteropServices;
using PlainDesk;

internal static partial class Program
{
    private static void Click(Control root, string name, int occurrence = 0) =>
        Descendants(root).OfType<Button>().Where(button => button.Text == name).ElementAt(occurrence).PerformClick();

    private static IEnumerable<Control> Descendants(Control root)
    {
        foreach (Control child in root.Controls)
        {
            yield return child;
            foreach (Control descendant in Descendants(child))
                yield return descendant;
        }
    }

    private static string Normalize(string value) => value.Replace("\r\n", "\n");

    private static bool PressKey(Control control, Keys key)
    {
        var message = Message.Create(control.Handle, 0x0100, (nint)key, 0); // WM_KEYDOWN
        return control.PreProcessMessage(ref message);
    }

    private static void Require(bool condition, string label)
    {
        if (!condition)
            throw new InvalidOperationException(label);
    }

    private static void Expect<T>(Action action, Func<T, bool>? filter = null) where T : Exception
    {
        try
        {
            action();
        }
        catch (T error) when (filter is null || filter(error))
        {
            return;
        }
        throw new InvalidOperationException($"Expected {typeof(T).Name}.");
    }

    private sealed class OffscreenHost : Form
    {
        protected override bool ShowWithoutActivation => true;

        protected override void WndProc(ref Message message)
        {
            // Match the native desktop host, which lets Windows propagate keyboard cues.
            if (message.Msg == 0x0128) // WM_UPDATEUISTATE
                DefWndProc(ref message);
            else
                base.WndProc(ref message);
        }
    }

    private sealed class FullPaintObserver : NativeWindow, IDisposable
    {
        private readonly Control surface;
        public int Count { get; private set; }
        public int PositionChanges { get; private set; }

        public FullPaintObserver(Control surface)
        {
            this.surface = surface;
            AssignHandle(surface.Handle);
        }

        protected override void WndProc(ref Message message)
        {
            if (message.Msg == 0x0047) // WM_WINDOWPOSCHANGED
                PositionChanges++;
            if (message.Msg == 0x000F && GetUpdateRect(Handle, out var dirty, false) &&
                dirty.Left == 0 && dirty.Top == 0 && dirty.Right == surface.ClientSize.Width && dirty.Bottom == surface.ClientSize.Height)
                Count++;
            base.WndProc(ref message);
        }

        public void Dispose() => ReleaseHandle();

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetUpdateRect(nint window, out PaintRectangle bounds, [MarshalAs(UnmanagedType.Bool)] bool erase);

        [StructLayout(LayoutKind.Sequential)]
        private struct PaintRectangle
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }
    }

    private sealed record TemporaryDirectory(string Path) : IDisposable
    {
        public void Dispose()
        {
            string full = System.IO.Path.GetFullPath(Path);
            if (System.IO.Path.GetDirectoryName(full) == System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetTempPath())
                && System.IO.Path.GetFileName(full).StartsWith("PlainDesk-check-", StringComparison.Ordinal))
                Directory.Delete(full, recursive: true);
        }
    }
}
