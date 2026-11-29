using Microsoft.Win32;

namespace PlainDesk;

internal sealed class DesktopSession : ApplicationContext
{
    private readonly NoteStore store;
    private readonly NotifyIcon tray;
    private readonly ContextMenuStrip menu;
    private readonly System.Windows.Forms.Timer reconnect = new() { Interval = 1200 };
    private DesktopPanel? panel;
    private Memo[] notes;
    private DesktopPreferences preferences;
    private Rectangle lastDisplayArea;
    private Rectangle lastWorkArea;
    private int lastDpi;

    public DesktopSession(NoteStore store, Memo[] notes)
    {
        this.store = store;
        this.notes = notes;
        preferences = store.ReadPreferences();

        menu = new ContextMenuStrip();
        menu.Items.Add("转到桌面", null, (_, _) => ShowDesktop());
        menu.Items.Add("桌面设置", null, (_, _) => OpenPreferences());
        var startup = new ToolStripMenuItem("登录 Windows 时启动");
        menu.Opening += (_, _) => ReadStartup(startup);
        startup.Click += (_, _) => SetStartup(startup);
        menu.Items.Add(startup);
        menu.Items.Add("退出 PlainDesk", null, (_, _) =>
        {
            if (panel?.FlushDraft() != false)
                ExitThread();
            else
                ShowDesktop();
        });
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
        Screen? target = preferences.DisplayId is null ? Screen.PrimaryScreen : DisplayTarget.Select(preferences.DisplayId);
        if (host == 0 || target is null)
            return;

        Rectangle displayArea = target.Bounds;
        Rectangle workArea = target.WorkingArea;
        if (panel is null || panel.IsDisposed || !panel.IsHandleCreated || !WindowsDesktop.IsWindow(panel.Handle))
        {
            panel?.Dispose();
            panel = new DesktopPanel(notes, Save, store.ReadDraft(), store.SaveDraft, preferences, SavePreferences);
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

    private void Save(Memo[] updated)
    {
        store.Save(updated);
        notes = updated;
    }

    private void SavePreferences(DesktopPreferences updated)
    {
        store.SavePreferences(updated);
        preferences = updated;
    }

    private void OpenPreferences()
    {
        using var dialog = new PreferencesDialog(preferences, DisplayTarget.List(), updated =>
        {
            SavePreferences(updated);
            panel?.ApplyPreferences(updated);
            UpdateDesktop();
        });
        dialog.ShowDialog();
    }

    private void ReadStartup(ToolStripMenuItem item)
    {
        try
        {
            item.Checked = LoginStartup.IsRegistered(Registry.CurrentUser);
            item.Enabled = true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            item.Enabled = false;
        }
    }

    private void SetStartup(ToolStripMenuItem item)
    {
        try
        {
            LoginStartup.Set(Registry.CurrentUser, Application.ExecutablePath, !item.Checked);
            ReadStartup(item);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            MessageBox.Show(error.Message, "PlainDesk", MessageBoxButtons.OK, MessageBoxIcon.Error);
            ReadStartup(item);
        }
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
