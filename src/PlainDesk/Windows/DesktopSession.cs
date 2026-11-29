using Microsoft.Win32;

namespace PlainDesk;

internal sealed class DesktopSession : ApplicationContext
{
    private readonly NoteStore store;
    private readonly TextMemoStore library;
    private readonly ExtensionCatalog extensionCatalog;
    private readonly NotifyIcon tray;
    private readonly ContextMenuStrip menu;
    private readonly System.Windows.Forms.Timer reconnect = new() { Interval = 1200 };
    private DesktopPanel? panel;
    private ReferenceDesktop? referenceDesktop;
    private QuickMemoPanel? quickPanel;
    private readonly MemoHotKey memoHotKey;
    private Memo[] notes;
    private ExtensionManifest[] extensions;
    private DesktopPreferences preferences;
    private Rectangle lastDisplayArea;
    private Rectangle lastWorkArea;
    private int lastDpi;

    public DesktopSession(NoteStore store, TextMemoStore library, Memo[] notes)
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
        memoHotKey = new MemoHotKey(ToggleQuickPanel);
        menu.Items.Insert(1, new ToolStripMenuItem(memoHotKey.Registered ? "浮动条目（Ctrl+Alt+K）" : "浮动条目",
            null, (_, _) => ToggleQuickPanel()));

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
            panel?.SyncExtensions(active);
            UpdateDesktop();
        });
        manager.ShowDialog();
    }

    private void ToggleQuickPanel()
    {
        if (quickPanel?.Visible == true)
        {
            quickPanel.Dismiss();
            return;
        }
        nint previous = WindowFocus.GetForegroundWindow();
        RefreshMemos();
        quickPanel ??= new QuickMemoPanel(DesktopPanel.WriteClipboard, configure: OpenLauncherSettings, toggleTodo: ToggleTodo);
        quickPanel.SyncLauncherTargets(store.ReadLauncherTargets());
        quickPanel.Present(notes, previous);
    }

    private void OpenLauncherSettings(QuickMemoPanel owner)
    {
        using var settings = new LauncherSettings(store.ReadLauncherTargets(), updated =>
        {
            store.SaveLauncherTargets(updated);
            owner.SyncLauncherTargets(updated);
        });
        settings.ShowDialog(owner);
    }

    private void UpdateDesktop()
    {
        nint host = WindowsDesktop.FindHost();
        var assignment = DisplayTarget.Assign(DisplayTarget.List(), preferences);
        Screen? target = assignment.Main?.Screen;
        if (host == 0 || target is null)
            return;

        Rectangle displayArea = target.Bounds;
        Rectangle workArea = target.WorkingArea;
        if (panel is null || panel.IsDisposed || !panel.IsHandleCreated || !WindowsDesktop.IsWindow(panel.Handle))
        {
            panel?.Dispose();
            panel = new DesktopPanel(notes, Save, store.ReadDraft(), store.SaveDraft, preferences, SavePreferences);
            panel.SyncExtensions(extensions);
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
            if (!WindowsDesktop.Place(panel.Handle, host, displayArea.Location))
                return;

            if (!panel.Visible)
            {
                // Initialize the attached window before adding the native controls of a recovered draft.
                panel.ClientSize = displayArea.Size;
                panel.Show();
            }
            panel.Fit(displayArea.Size, relativeWorkArea, dpi);
            lastDisplayArea = displayArea;
            lastWorkArea = workArea;
            lastDpi = dpi;
        }
        panel.SetReferenceOnOtherDisplay(UpdateReference(host, assignment.Reference?.Screen));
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
            referenceDesktop = new ReferenceDesktop(ToggleTodo);
        }
        return referenceDesktop.UpdateScreen(host, screen, preferences, notes, extensions);
    }

    private Memo[] Save(Memo[] updated)
    {
        var saved = library.Save(notes, updated);
        notes = saved.Notes;
        if (quickPanel?.Visible == true)
            quickPanel.SyncNotes(notes);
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
            if (quickPanel?.Visible == true)
                quickPanel.SyncNotes(updated);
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
            referenceDesktop?.Dispose();
            memoHotKey.Dispose();
            quickPanel?.Dispose();
            tray.Dispose();
            menu.Dispose();
        }

        base.Dispose(disposing);
    }

    [System.Runtime.InteropServices.ComImport]
    [System.Runtime.InteropServices.Guid("13709620-C279-11CE-A49E-444553540000")]
    private class Shell32;
}
