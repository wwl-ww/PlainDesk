using static PlainDesk.DesktopTheme;

namespace PlainDesk;

internal sealed class DisplayWorkspace : DesktopSurfaceForm
{
    private readonly string displayId;
    private readonly DesktopSession session;
    private readonly SessionStore store;
    private readonly Dictionary<Guid, WorkspacePane> panes = [];
    private readonly Dictionary<Guid, Panel> dividers = [];
    private readonly ToolTip tips = new() { InitialDelay = 400 };
    private readonly Font interfaceFont = new("Microsoft YaHei UI", 10f);
    private DesktopPartition root;
    private Rectangle workArea;
    private int dpi = 96;
    private DesktopPreferences preferences = new();
    private Memo[] notes = [];

    public DisplayWorkspace(string displayId, DesktopPartition root, DesktopSession session, SessionStore store)
    {
        this.displayId = displayId;
        this.root = root;
        this.session = session;
        this.store = store;
        Text = WindowsDesktop.MainSurfaceTitle;
        AccessibleName = "PlainDesk 分区桌面";
        ShowInTaskbar = false;
        TopLevel = false;
        FormBorderStyle = FormBorderStyle.None;
        AutoScaleMode = AutoScaleMode.None;
        BackColor = Background;
        ForeColor = DesktopTheme.Text;
        Font = interfaceFont;
    }

    public bool UpdateScreen(nint host, Screen screen, DesktopPreferences nextPreferences, Memo[] entries)
    {
        Rectangle screenBounds = screen.Bounds;
        if (!PlaceOnDesktop(host, screenBounds))
            return false;

        preferences = nextPreferences;
        notes = entries;
        Rectangle area = screen.WorkingArea;
        area.Offset(-screenBounds.Left, -screenBounds.Top);
        int nextDpi = Math.Max(96, (int)WindowsDesktop.GetDpiForWindow(Handle));
        bool rearrange = workArea != area || dpi != nextDpi || panes.Count == 0;
        workArea = area;
        dpi = nextDpi;
        if (!Visible)
            Show();
        if (rearrange)
            ArrangePanes();
        else
            foreach (WorkspacePane pane in panes.Values)
                UpdatePane(pane);
        return PresentDesktop();
    }

    public bool FlushDrafts()
    {
        bool saved = true;
        foreach (WorkspacePane pane in panes.Values)
            saved &= pane.Editor?.FlushDraft() != false;
        return saved;
    }

    private int D(int logical) => (logical * dpi + 48) / 96;

    private void ArrangePanes()
    {
        var remainingPanes = panes.Keys.ToHashSet();
        var remainingDividers = dividers.Keys.ToHashSet();
        SuspendLayout();
        try
        {
            var layout = new PartitionLayout(workArea, dpi);
            int screenMargin = WorkspaceLayout.DesktopMargin(workArea.Width, dpi);
            int paneMargin = D(8);
            layout.Arrange(root, (definition, bounds) =>
            {
                remainingPanes.Remove(definition.Id);
                if (!panes.TryGetValue(definition.Id, out WorkspacePane? pane))
                {
                    pane = new WorkspacePane(definition, () => session.OpenWorkspaceLayout(displayId), tips);
                    panes.Add(definition.Id, pane);
                    Controls.Add(pane);
                }

                bool topEdge = bounds.Top == workArea.Top;
                bool bottomEdge = bounds.Bottom == workArea.Bottom;
                bool rightEdge = bounds.Right == workArea.Right;
                int verticalEdges = (topEdge ? 1 : 0) + (bottomEdge ? 1 : 0);
                int extraHeight = Math.Max(0, bounds.Height - layout.MinimumLeaf.Height);
                int verticalMargin = Math.Min(screenMargin, paneMargin + extraHeight / Math.Max(1, verticalEdges));
                pane.Definition = definition;
                pane.ContentPadding = new Padding(bounds.Left == workArea.Left ? screenMargin : paneMargin,
                    topEdge ? verticalMargin : paneMargin, rightEdge ? screenMargin : paneMargin,
                    bottomEdge ? verticalMargin : paneMargin);
                pane.Bounds = bounds;
                pane.PlaceSettings(D(38), paneMargin, verticalMargin + D(5), topEdge && rightEdge);
                UpdatePane(pane);
            }, placement =>
            {
                remainingDividers.Remove(placement.Id);
                if (!dividers.TryGetValue(placement.Id, out Panel? divider))
                {
                    divider = new Panel { BackColor = Divider, TabStop = false, Enabled = false };
                    dividers.Add(placement.Id, divider);
                    Controls.Add(divider);
                }
                Rectangle bounds = placement.Bounds;
                int thickness = Math.Min(D(1), placement.SideBySide ? bounds.Width : bounds.Height);
                divider.Bounds = placement.SideBySide
                    ? new Rectangle(bounds.Left + (bounds.Width - thickness) / 2, bounds.Top, thickness, bounds.Height)
                    : new Rectangle(bounds.Left, bounds.Top + (bounds.Height - thickness) / 2, bounds.Width, thickness);
            });
            foreach (Guid id in remainingPanes)
            {
                panes[id].Dispose();
                panes.Remove(id);
            }
            foreach (Guid id in remainingDividers)
            {
                dividers[id].Dispose();
                dividers.Remove(id);
            }
        }
        finally
        {
            ResumeLayout(performLayout: false);
        }
    }

    private void UpdatePane(WorkspacePane pane)
    {
        if (!pane.Definition.ShowsEntries)
        {
            pane.UpdateSpecialContent();
            return;
        }

        Guid id = pane.Definition.Id;
        if (pane.Editor is not DesktopPanel editor)
        {
            pane.Entries = session.SelectPartitionNotes(notes, pane.Definition);
            editor = new DesktopPanel(pane.Entries, updated =>
            {
                Memo[] saved = session.SavePartitionNotes(pane.Definition, pane.Entries, updated);
                pane.Entries = saved;
                return saved;
            }, store.ReadDraft(id), draft => store.SaveDraft(id, draft), preferences,
                updated => session.SavePartitionPreferences(pane.Editor?.Workspace.Preferences ?? preferences, updated),
                readScript: session.ReadScript);
            pane.AddEditor(editor);
            editor.Show();
        }
        else if (!editor.IsEditing)
        {
            Memo[] updated = session.SelectPartitionNotes(notes, pane.Definition);
            if (!pane.Entries.SequenceEqual(updated))
            {
                pane.Entries = updated;
                editor.RefreshMemos(updated);
            }
        }

        Size size = pane.ClientSize;
        editor.UpdateWorkspace(new DesktopWorkspace(size, new Rectangle(Point.Empty, size), dpi, preferences,
            true, [], pane.Definition.Caption(), pane.ContentPadding, pane.Definition.IsCollection));
    }

    public bool CanApplyLayout(DesktopPartition updated)
    {
        var retained = updated.Leaves().ToDictionary(pane => pane.Id);
        foreach (WorkspacePane pane in panes.Values)
            if ((!retained.TryGetValue(pane.Definition.Id, out DesktopPartition? next) || next.Kind != pane.Definition.Kind
                || next.Content != pane.Definition.Content)
                && pane.Editor is DesktopPanel memo &&
                (memo.HasEditor || !memo.FlushDraft()))
                return false;
        return true;
    }

    public void ApplyLayout(DesktopPartition updated)
    {
        if (root == updated)
            return;
        root = updated;
        ArrangePanes();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            tips.Dispose();
        base.Dispose(disposing);
        if (disposing)
            interfaceFont.Dispose();
    }

    private sealed class WorkspacePane : Panel
    {
        public DesktopPartition Definition;
        public Padding ContentPadding;
        public Memo[] Entries = [];
        public DesktopPanel? Editor;
        private readonly ActionButton settings;
        private PartitionPicture? picture;

        public WorkspacePane(DesktopPartition definition, Action openSettings, ToolTip tips)
        {
            Definition = definition;
            BackColor = Background;
            settings = new ActionButton("桌面设置", ActionIcon.Settings, false, 8, 2, 15, 0, iconOnly: true)
            {
                AccessibleName = "桌面设置"
            };
            settings.Click += (_, _) => openSettings();
            tips.SetToolTip(settings, "桌面设置");
            Controls.Add(settings);
        }

        public void PlaceSettings(int height, int inset, int top, bool show)
        {
            settings.Visible = show;
            settings.SetBounds(Math.Max(0, Width - height - inset), top, height, height);
        }

        public void AddEditor(DesktopPanel editor)
        {
            picture?.Dispose();
            picture = null;
            Editor = editor;
            Controls.Add(editor);
            settings.BringToFront();
        }

        public void UpdateSpecialContent()
        {
            Editor?.Dispose();
            Editor = null;
            Entries = [];
            if (Definition.Kind == PartitionKind.Blank)
            {
                picture?.Dispose();
                picture = null;
                return;
            }

            if (picture is null)
            {
                picture = new PartitionPicture();
                Controls.Add(picture);
                settings.BringToFront();
            }
            Padding padding = ContentPadding;
            picture.SetBounds(padding.Left, padding.Top, Math.Max(0, Width - padding.Horizontal),
                Math.Max(0, Height - padding.Vertical));
            picture.ShowFile(Definition.ImagePath);
        }
    }
}
