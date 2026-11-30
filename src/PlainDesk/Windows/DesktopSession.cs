using Microsoft.Win32;

namespace PlainDesk;

internal sealed class DesktopSession : ApplicationContext
{
    private readonly SessionStore store;
    private readonly TextMemoStore library;
    private readonly Func<nint> findDesktopHost;
    private readonly ExtensionCatalog extensionCatalog;
    private readonly NotifyIcon tray;
    private readonly ContextMenuStrip menu;
    private readonly System.Windows.Forms.Timer reconnect = new() { Interval = 1200 };
    private readonly Dictionary<string, DisplayWorkspace> workspaces = new(StringComparer.OrdinalIgnoreCase);
    private DesktopPanel? panel;
    private ReferenceDesktop? referenceDesktop;
    private Memo[] notes;
    private ExtensionManifest[] extensions;
    private DesktopPreferences preferences;
    private DisplayPartitions partitions;
    private PartitionMemos partitionMemos;
    private bool workspaceLayoutOpen;

    public DesktopSession(SessionStore store, TextMemoStore library, Memo[] notes, Func<nint>? findDesktopHost = null)
    {
        this.store = store;
        this.library = library;
        this.findDesktopHost = findDesktopHost ?? WindowsDesktop.FindHost;
        this.notes = notes;
        extensionCatalog = new ExtensionCatalog(store.DataDirectory);
        extensions = extensionCatalog.Read().Active;
        preferences = store.ReadPreferences();
        partitions = store.ReadPartitions();
        partitionMemos = new PartitionMemos(partitions);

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
            if (FlushAllDrafts())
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
        nint host = findDesktopHost();
        if (host == 0)
            return;

        DisplayTarget[] displays = DisplayTarget.List();
        if (partitions.Enabled)
        {
            UpdateWorkspaces(host, displays);
            return;
        }

        var assignment = DisplayTarget.Assign(displays, preferences);
        Screen? target = assignment.Main?.Screen;
        if (target is null)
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

    private bool FlushAllDrafts()
    {
        bool saved = panel?.FlushDraft() != false;
        foreach (DisplayWorkspace workspace in workspaces.Values)
            saved &= workspace.FlushDrafts();
        return saved;
    }

    private void RefreshWorkspaceMode()
    {
        if (!partitions.Enabled)
        {
            foreach (DisplayWorkspace workspace in workspaces.Values)
                workspace.Dispose();
            workspaces.Clear();
        }
        UpdateDesktop();
    }

    internal bool ApplyWorkspaceSettings(DisplayPartitions original, DisplayPartitions edited, out string? warning)
    {
        warning = null;
        bool enabled = edited.Enabled == original.Enabled ? partitions.Enabled : edited.Enabled;
        var layouts = new Dictionary<string, DesktopPartition>(partitions.Layouts ?? [], StringComparer.OrdinalIgnoreCase);
        var changes = edited.Layouts ?? [];
        foreach (var (display, layout) in changes)
        {
            DesktopPartition? previous = original.Layouts?.GetValueOrDefault(display);
            DesktopPartition? current = layouts.GetValueOrDefault(display);
            if (current != previous && layout != current)
            {
                warning = "显示器布局在打开设置后发生了变化。请重新打开设置后再编辑。";
                return false;
            }
            if (workspaces.TryGetValue(display, out DisplayWorkspace? workspace) && !workspace.CanApplyLayout(layout))
            {
                warning = "要移动、删除或更改内容来源的分区正在编辑条目。请先保存或取消编辑。";
                return false;
            }
            layouts[display] = layout;
        }
        if (enabled != partitions.Enabled && !FlushAllDrafts())
            return false;
        DisplayTarget[] displays = DisplayTarget.List();
        if (enabled)
            AddMissingLayouts(layouts, displays);
        Guid? mainPane = ChooseMainPane(layouts, displays);
        if (!TrySavePartitions(partitions with { Enabled = enabled, Layouts = layouts, MainPane = mainPane }))
            return false;
        if (enabled)
        {
            foreach (var (display, layout) in changes)
                if (workspaces.TryGetValue(display, out DisplayWorkspace? workspace))
                    workspace.ApplyLayout(layout, notes);
        }
        RefreshWorkspaceMode();
        return true;
    }

    private void UpdateWorkspaces(nint host, DisplayTarget[] displays)
    {
        if (panel is not null)
        {
            panel.Dispose();
            panel = null;
        }
        if (referenceDesktop is not null)
        {
            referenceDesktop.Dispose();
            referenceDesktop = null;
        }

        var connected = displays.Select(display => display.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (string id in workspaces.Keys.Where(id => !connected.Contains(id)).ToArray())
        {
            DisplayWorkspace workspace = workspaces[id];
            if (!workspace.FlushDrafts())
            {
                workspace.Hide();
                continue;
            }
            workspace.Dispose();
            workspaces.Remove(id);
        }
        if (WindowsDesktop.HasDesktopPanel(host) && !workspaces.Values.Any(workspace =>
                workspace.IsHandleCreated && WindowsDesktop.GetParent(workspace.Handle) == host))
            return;

        var layouts = new Dictionary<string, DesktopPartition>(partitions.Layouts ?? [], StringComparer.OrdinalIgnoreCase);
        bool added = AddMissingLayouts(layouts, displays);
        Guid? mainPane = ChooseMainPane(layouts, displays);
        if ((added || partitions.MainPane != mainPane) && !TrySavePartitions(partitions with { Layouts = layouts, MainPane = mainPane }))
            return;

        foreach (DisplayTarget display in displays)
        {
            if (!workspaces.TryGetValue(display.Id, out DisplayWorkspace? workspace) || workspace.IsDisposed ||
                (workspace.IsHandleCreated && !WindowsDesktop.IsWindow(workspace.Handle)))
            {
                if (workspace is { IsDisposed: false } && !workspace.FlushDrafts())
                    continue;
                workspace?.Dispose();
                workspace = new DisplayWorkspace(display.Id, layouts[display.Id], this, store);
                workspaces[display.Id] = workspace;
            }
            workspace.UpdateScreen(host, display.Screen, preferences, notes);
        }
    }

    private bool AddMissingLayouts(Dictionary<string, DesktopPartition> layouts, DisplayTarget[] displays)
    {
        DisplayTarget? main = DisplayTarget.Select(displays, preferences.DisplayId);
        bool added = false;
        foreach (DisplayTarget display in displays)
        {
            if (layouts.ContainsKey(display.Id))
                continue;
            layouts.Add(display.Id, DesktopPartition.Create(display == main ? "备忘" : null));
            added = true;
        }
        return added;
    }

    private Guid? ChooseMainPane(Dictionary<string, DesktopPartition> layouts, DisplayTarget[] displays)
    {
        if (partitions.MainPane is Guid current &&
            layouts.Values.Any(root => root.Leaves().Any(pane => pane.Id == current && pane.Kind == PartitionKind.Notes)))
            return current;

        DisplayTarget? preferred = DisplayTarget.Select(displays, preferences.DisplayId);
        if (preferred is not null && layouts.TryGetValue(preferred.Id, out DesktopPartition? selected) &&
            selected.Leaves().FirstOrDefault(pane => pane.Kind == PartitionKind.Notes) is DesktopPartition onPreferred)
            return onPreferred.Id;
        return layouts.Values.SelectMany(root => root.Leaves()).FirstOrDefault(pane => pane.Kind == PartitionKind.Notes)?.Id;
    }

    private bool TrySavePartitions(DisplayPartitions updated)
    {
        try
        {
            store.SavePartitions(updated);
            partitions = updated;
            partitionMemos = new PartitionMemos(partitions);
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            tray.ShowBalloonTip(2500, "PlainDesk", "无法保存分区布局。", ToolTipIcon.Error);
            return false;
        }
    }

    public bool UpdatePartitionBranch(string displayId, Guid paneId, Func<DesktopPartition, DesktopPartition> update)
    {
        if (partitions.Layouts?.GetValueOrDefault(displayId) is not DesktopPartition root ||
            !root.Leaves().Any(pane => pane.Id == paneId && pane.Kind == PartitionKind.Notes))
            return false;

        DesktopPartition next = root.Replace(paneId, update);
        if (root == next)
            return true;
        var layouts = new Dictionary<string, DesktopPartition>(partitions.Layouts, StringComparer.OrdinalIgnoreCase)
        {
            [displayId] = next
        };
        if (!TrySavePartitions(partitions with { Layouts = layouts }))
            return false;
        if (workspaces.TryGetValue(displayId, out DisplayWorkspace? workspace))
            workspace.ApplyLayout(next, notes);
        return true;
    }

    public Memo[] SelectPartitionNotes(Memo[] entries, Guid pane) => partitionMemos.Select(entries, pane);

    public Memo[] SelectPartitionNotes(Memo[] entries, DesktopPartition pane) =>
        partitionMemos.Select(entries, pane, preferences.Favorites);

    public Memo[] SavePartitionNotes(DesktopPartition pane, Memo[] baseline, Memo[] desired)
    {
        var updated = pane.IsCollection ? PartitionMemos.ApplyView(notes, baseline, desired)
            : partitionMemos.Apply(notes, pane.Id, baseline, desired, pane.CurrentBranch()?.Id);
        Memo[] saved = Save(updated.Entries);
        if (updated.Conflict)
            tray.ShowBalloonTip(3000, "PlainDesk", "条目已在另一分区发生变化，原有内容已保留。", ToolTipIcon.Warning);
        return SelectPartitionNotes(saved, pane);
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

    public Memo? ReadScript(Guid id) => library.Refresh().FirstOrDefault(memo => memo.Id == id);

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

    public void SavePreferences(DesktopPreferences updated)
    {
        store.SavePreferences(updated);
        preferences = updated;
    }

    public void SavePartitionPreferences(DesktopPreferences previous, DesktopPreferences updated) =>
        SavePreferences(preferences.ApplyEntryChanges(previous, updated));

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
        }, () => OpenWorkspaceLayout());
        dialog.ShowDialog();
    }

    public void OpenWorkspaceLayout(string? layoutDisplay = null)
    {
        if (workspaceLayoutOpen)
            return;
        workspaceLayoutOpen = true;
        try
        {
            DisplayTarget[] displays = DisplayTarget.List();
            DisplayPartitions original = partitions;
            var editor = new WorkspaceLayoutEditor(original, displays, preferences.DisplayId, ApplyLayout, layoutDisplay);
            DisplayTarget? target = DisplayTarget.Select(displays, layoutDisplay);
            using var dialog = new WorkspaceLayoutDialog(editor, target?.Screen);
            using var owner = new DesktopDialogOwner();
            dialog.ShowDialog(owner);

            bool ApplyLayout(DisplayPartitions updated)
            {
                if (ApplyWorkspaceSettings(original, updated, out string? warning))
                    return true;
                if (warning is not null)
                    MessageBox.Show(warning, "分屏布局", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return false;
            }
        }
        finally
        {
            workspaceLayoutOpen = false;
        }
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
        DesktopSurfaceForm? surface = panel ?? (DesktopSurfaceForm?)workspaces.Values.FirstOrDefault(workspace => workspace.Visible);
        nint host = surface is { IsHandleCreated: true } ? WindowsDesktop.GetParent(surface.Handle) : 0;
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
            foreach (DisplayWorkspace workspace in workspaces.Values)
                workspace.Dispose();
            tray.Dispose();
            menu.Dispose();
        }

        base.Dispose(disposing);
    }

    [System.Runtime.InteropServices.ComImport]
    [System.Runtime.InteropServices.Guid("13709620-C279-11CE-A49E-444553540000")]
    private class Shell32;
}
