namespace PlainDesk;

internal sealed class DesktopSession : ApplicationContext
{
    private readonly NoteStore store;
    private readonly NotifyIcon tray;
    private readonly ContextMenuStrip menu;
    private readonly System.Windows.Forms.Timer reconnect = new() { Interval = 1200 };
    private DesktopPanel? panel;
    private string[] notes;
    private Rectangle lastDisplayArea;
    private Rectangle lastWorkArea;
    private int lastDpi;

    public DesktopSession(NoteStore store)
    {
        this.store = store;
        notes = store.Read();

        menu = new ContextMenuStrip();
        menu.Items.Add("转到桌面", null, (_, _) => ShowDesktop());
        menu.Items.Add("退出 PlainDesk", null, (_, _) => ExitThread());
        tray = new NotifyIcon
        {
            Text = "PlainDesk",
            Icon = SystemIcons.Application,
            ContextMenuStrip = menu,
            Visible = true
        };
        tray.DoubleClick += (_, _) => ShowDesktop();

        UpdateDesktop();
        reconnect.Tick += (_, _) => UpdateDesktop();
        reconnect.Start();
    }

    private void UpdateDesktop()
    {
        nint host = WindowsDesktop.FindHost();
        Screen? primary = Screen.PrimaryScreen;
        if (host == 0 || primary is null)
            return;

        Rectangle displayArea = primary.Bounds;
        Rectangle workArea = primary.WorkingArea;
        if (panel is null || panel.IsDisposed || !panel.IsHandleCreated || !WindowsDesktop.IsWindow(panel.Handle))
        {
            panel?.Dispose();
            panel = new DesktopPanel(notes, Save);
        }

        bool attaching = WindowsDesktop.GetParent(panel.Handle) != host;
        if ((attaching || !panel.Visible) && !WindowsDesktop.Attach(panel.Handle, host))
            return;

        int dpi = (int)WindowsDesktop.GetDpiForWindow(panel.Handle);
        if (dpi == 0)
            dpi = 96;

        if (attaching || !panel.Visible || displayArea != lastDisplayArea || workArea != lastWorkArea || dpi != lastDpi)
        {
            var relativeWorkArea = new Rectangle(workArea.Left - displayArea.Left, workArea.Top - displayArea.Top,
                workArea.Width, workArea.Height);
            panel.Fit(displayArea.Size, relativeWorkArea, dpi);
            if (!WindowsDesktop.Place(panel.Handle, host, displayArea.Location))
                return;

            panel.Show();
            lastDisplayArea = displayArea;
            lastWorkArea = workArea;
            lastDpi = dpi;
        }
    }

    private void Save(string[] updated)
    {
        store.Save(updated);
        notes = updated;
    }

    private void ShowDesktop()
    {
        UpdateDesktop();
        try
        {
            var shell = new Shell32();
            try
            {
                ((dynamic)shell).MinimizeAll();
            }
            finally
            {
                System.Runtime.InteropServices.Marshal.FinalReleaseComObject(shell);
            }
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            tray.ShowBalloonTip(1800, "PlainDesk", "切回桌面即可看到备忘面板。", ToolTipIcon.Info);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            reconnect.Dispose();
            panel?.Dispose();
            tray.Dispose();
            menu.Dispose();
        }

        base.Dispose(disposing);
    }

    [System.Runtime.InteropServices.ComImport]
    [System.Runtime.InteropServices.Guid("13709620-C279-11CE-A49E-444553540000")]
    private class Shell32;
}
