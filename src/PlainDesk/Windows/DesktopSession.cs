using Microsoft.Win32;

namespace PlainDesk;

internal sealed class DesktopSession : ApplicationContext
{
    private readonly SessionStore store;
    private readonly TextMemoStore library;
    private readonly ExtensionCatalog extensionCatalog;
    private readonly NotifyIcon tray;
    private readonly ContextMenuStrip menu;
    private readonly System.Windows.Forms.Timer reconnect = new() { Interval = 1200 };
    private DesktopPanel? panel;
    private ReferenceDesktop? referenceDesktop;
    private Memo[] notes;
    private ExtensionManifest[] extensions;
    private DesktopPreferences preferences;

    public DesktopSession(SessionStore store, TextMemoStore library, Memo[] notes)
    {
        this.store = store;
        this.library = library;
        this.notes = notes;
        extensionCatalog = new ExtensionCatalog(store.DataDirectory);
        extensions = extensionCatalog.Read().Active;
        preferences = store.ReadPreferences();

        menu = new ContextMenuStrip();
        menu.Items.Add("转到桌面", null, (_, _) => ShowDesktop());
        menu.Items.Add("桌面设置", null, (_, _) => OpenPreferences());
        menu.Items.Add("扩展管理", null, (_, _) => OpenExtensions());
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
        reconnect.Tick += (_, _) =>
        {
            RefreshMemos();
            UpdateDesktop();
        };
        reconnect.Start();
    }

    private void OpenExtensions()
    {
        using var manager = new ExtensionManager(extensionCatalog, active =>
        {
            extensions = active;
            UpdateDesktop();
        });
        manager.ShowDialog();
    }

    private void UpdateDesktop()
    {
        nint host = WindowsDesktop.FindHost();
        var assignment = DisplayTarget.Assign(DisplayTarget.List(), preferences);
        Screen? target = assignment.Main?.Screen;
        if (host == 0 || target is null)
            return;

        nint currentWindow = panel is { IsDisposed: false, IsHandleCreated: true } ? panel.Handle : 0;
        if ((currentWindow == 0 || WindowsDesktop.GetParent(currentWindow) != host) && WindowsDesktop.HasDesktopPanel(host))
            return;

        Rectangle displayArea = target.Bounds;
        Rectangle workArea = target.WorkingArea;
        if (panel is null || panel.IsDisposed || !panel.IsHandleCreated || !WindowsDesktop.IsWindow(panel.Handle))
        {
            panel?.Dispose();
            panel = new DesktopPanel(notes, Save, store.ReadDraft(), store.SaveDraft, preferences, SavePreferences,
                readScript: ReadScript);
        }

        if (!panel.PlaceOnDesktop(host, displayArea))
            return;

        int dpi = Math.Max(96, (int)WindowsDesktop.GetDpiForWindow(panel.Handle));
        var relativeWorkArea = new Rectangle(workArea.Left - displayArea.Left, workArea.Top - displayArea.Top,
            workArea.Width, workArea.Height);
        bool referenceAttached = UpdateReference(host, assignment.Reference?.Screen);
        // Draft controls require a shown parent. A new layered surface is transparent until it has painted.
        if (!panel.Visible)
            panel.Show();
        panel.UpdateWorkspace(new DesktopWorkspace(displayArea.Size, relativeWorkArea, dpi, preferences, referenceAttached, extensions));
        panel.PresentDesktop();
    }

    private bool UpdateReference(nint host, Screen? screen)
    {
        if (screen is null)
        {
            referenceDesktop?.Dispose();
            referenceDesktop = null;
            return false;
        }
        if (referenceDesktop is null || referenceDesktop.IsDisposed || !referenceDesktop.IsHandleCreated
            || !WindowsDesktop.IsWindow(referenceDesktop.Handle))
        {
            referenceDesktop?.Dispose();
            referenceDesktop = new ReferenceDesktop(ToggleTodo, ReadScript, current => panel?.ReviewScript(current), SaveReferenceFolders);
        }
        return referenceDesktop.UpdateScreen(host, screen, preferences, notes, extensions);
    }

    private Memo? ReadScript(Guid id) => library.Refresh().FirstOrDefault(memo => memo.Id == id);

    private Memo[] Save(Memo[] updated)
    {
        var saved = library.Save(notes, updated);
        notes = saved.Notes;
        if (saved.Conflict)
            tray.ShowBalloonTip(3000, "PlainDesk", "检测到同时修改。两个版本都已保存在备忘库中。", ToolTipIcon.Warning);
        return notes;
    }

    private void ToggleTodo(Guid id)
    {
        Memo[] updated = Save(Memo.ToggleTodo(notes, id));
        panel?.RefreshMemos(updated);
        UpdateDesktop();
    }

    private void RefreshMemos()
    {
        if (panel?.IsEditing == true)
            return;
        try
        {
            Memo[] updated = library.Refresh();
            if (notes.SequenceEqual(updated))
                return;
            notes = updated;
            panel?.RefreshMemos(updated);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Text.DecoderFallbackException)
        {
            // A text editor may still be saving. The next tick re-reads the library.
        }
    }

    private void SavePreferences(DesktopPreferences updated)
    {
        store.SavePreferences(updated);
        preferences = updated;
    }

    private void SaveReferenceFolders(Guid[] opened)
    {
        SavePreferences(preferences with { OpenReferenceFolders = opened });
        if (panel is not null)
            panel.UpdateWorkspace(panel.Workspace with { Preferences = preferences });
    }

    private void OpenPreferences()
    {
        using var dialog = new PreferencesDialog(preferences, DisplayTarget.List(), updated =>
        {
            SavePreferences(updated);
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
        nint host = panel is { IsHandleCreated: true } ? WindowsDesktop.GetParent(panel.Handle) : 0;
        if (WindowsDesktop.IsDesktopForeground(host))
            return;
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
            referenceDesktop?.Dispose();
            tray.Dispose();
            menu.Dispose();
        }

        base.Dispose(disposing);
    }

    [System.Runtime.InteropServices.ComImport]
    [System.Runtime.InteropServices.Guid("13709620-C279-11CE-A49E-444553540000")]
    private class Shell32;
}
