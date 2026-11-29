namespace PlainDesk;

internal abstract class DesktopSurfaceForm : Form
{
    private const int UpdateUiStateMessage = 0x0128;
    private nint placedHandle;
    private nint presentedHandle;
    private nint placedHost;
    private Rectangle placement;

    protected DesktopSurfaceForm() => DoubleBuffered = true;

    protected override bool ShowWithoutActivation => true;

    public bool PlaceOnDesktop(nint host, Rectangle bounds)
    {
        nint window = Handle;
        bool attaching = window != placedHandle || host != placedHost || WindowsDesktop.GetParent(window) != host;
        if (!attaching && placement == bounds)
            return true;
        if (attaching && !WindowsDesktop.Attach(window, host, presentedHandle == window ? null : (byte)0))
            return false;
        if (!WindowsDesktop.Place(window, host, bounds, attaching))
            return false;
        placedHandle = window;
        placedHost = host;
        placement = bounds;
        return true;
    }

    public bool PresentDesktop()
    {
        nint window = Handle;
        if (presentedHandle == window)
            return true;
        if (!WindowsDesktop.PaintAndReveal(window))
            return false;
        presentedHandle = window;
        return true;
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        placedHandle = 0;
        presentedHandle = 0;
        base.OnHandleDestroyed(e);
    }

    protected override void WndProc(ref Message message)
    {
        if (message.Msg == UpdateUiStateMessage)
        {
            // The desktop frame has no focus or mnemonic cues. Let Windows propagate the
            // state to native children without WinForms invalidating the entire desktop.
            DefWndProc(ref message);
            return;
        }
        base.WndProc(ref message);
    }
}
