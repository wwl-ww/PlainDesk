using static PlainDesk.DesktopTheme;

namespace PlainDesk;

internal sealed class WorkspaceLayoutEditor : UserControl
{
    private sealed record MonitorPreview(DisplayTarget Display, string Role, WorkspaceLayoutPreview Canvas, Label Caption, Panel Frame);
    private sealed record ContentChoice(PartitionContent Value)
    {
        public override string ToString() => Value.Label();
    }
    private sealed record KindChoice(PartitionKind Value)
    {
        public override string ToString() => Value.Label();
    }

    internal static readonly Color CanvasColor = AccentInk;
    private readonly TextBox name = new() { MaxLength = 40 };
    private readonly SettingsComboBox content = new() { AccessibleName = "内容来源", Dock = DockStyle.Top, TabIndex = 1 };
    private readonly SettingsComboBox newKind = new() { AccessibleName = "新建分区类型", Dock = DockStyle.Top, TabIndex = 0 };
    private readonly Panel viewOptions = new() { Dock = DockStyle.Top, TabIndex = 1, Visible = false };
    private readonly Panel imageOptions = new() { Dock = DockStyle.Top, TabIndex = 1, Visible = false };
    private readonly SettingsButton image = new("选择图片", ActionIcon.Image) { Dock = DockStyle.Top, TabIndex = 0 };
    private readonly WorkspaceToggle enabled = new() { Text = "分屏桌面", AccessibleName = "在所有显示器启用分区桌面" };
    private readonly WorkspaceRatioSlider size = new();
    private readonly Label percentage = new() { Dock = DockStyle.Right, ForeColor = AccentHover,
        TextAlign = ContentAlignment.MiddleRight };
    private readonly Label displayContext = new() { Dock = DockStyle.Top, ForeColor = PromptGold,
        TextAlign = ContentAlignment.MiddleLeft, AccessibleName = "分区检查器" };
    private readonly Dictionary<string, MonitorPreview> previews = new(StringComparer.OrdinalIgnoreCase);
    private readonly WorkspacePartitionButton remove;
    private readonly WorkspacePartitionButton swap;
    private readonly (PartitionDirection Direction, WorkspacePartitionButton Button)[] split;
    private readonly ToolTip tips = new() { InitialDelay = 380 };
    private readonly Font metricFont = CreateMonoFont(9f);
    private readonly Dictionary<string, DesktopPartition> layouts;
    private readonly Dictionary<string, DesktopPartition> initialDraft;
    private readonly bool originallyEnabled;
    private readonly Func<DisplayPartitions, bool> apply;
    private bool refreshing;
    private bool hasUnappliedChanges;
    private Guid? selected;
    private DisplayTarget? activeDisplay;

    public WorkspaceToggle ModeSwitch => enabled;
    public bool HasUnappliedChanges => hasUnappliedChanges;
    public event EventHandler? UnappliedChangesChanged;

    public WorkspaceLayoutEditor(DisplayPartitions initial, DisplayTarget[] displays, string? mainDisplay,
        Func<DisplayPartitions, bool> apply, string? selectedDisplay)
    {
        this.apply = apply;
        layouts = new Dictionary<string, DesktopPartition>(initial.Layouts ?? [], StringComparer.OrdinalIgnoreCase);
        DisplayTarget? main = DisplayTarget.Select(displays, mainDisplay);
        foreach (DisplayTarget display in displays)
            if (!layouts.ContainsKey(display.Id))
                layouts.Add(display.Id, DesktopPartition.Create());
        initialDraft = new Dictionary<string, DesktopPartition>(layouts, StringComparer.OrdinalIgnoreCase);
        originallyEnabled = initial.Enabled;

        Dock = DockStyle.Fill;
        BackColor = Background;
        ForeColor = DesktopTheme.Text;
        enabled.Checked = initial.Enabled;
        enabled.BackColor = Background;
        activeDisplay = displays.FirstOrDefault(display =>
            string.Equals(display.Id, selectedDisplay, StringComparison.OrdinalIgnoreCase)) ?? main;

        DisplayTarget[] ordered = displays.OrderBy(display => display.Screen.Bounds.Left)
            .ThenBy(display => display.Screen.Bounds.Top).ToArray();
        var monitorGrid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = Math.Max(1, ordered.Length),
            RowCount = 1, Margin = Padding.Empty, BackColor = CanvasColor };
        long totalWidth = ordered.Sum(display => (long)display.Screen.Bounds.Width);
        for (int i = 0; i < ordered.Length; i++)
        {
            DisplayTarget display = ordered[i];
            string role = display.Screen.Primary ? "主屏" : ordered.Length <= 2 ? "副屏" : $"显示器 {i + 1}";
            MonitorPreview monitor = CreatePreview(display, role, i == ordered.Length - 1);
            previews.Add(display.Id, monitor);
            monitorGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,
                100f * display.Screen.Bounds.Width / Math.Max(1, totalWidth)));
            monitorGrid.Controls.Add(monitor.Frame, i, 0);
        }

        var workspace = new Panel { Dock = DockStyle.Fill, BackColor = Background };
        var canvas = new Panel { BackColor = CanvasColor, Padding = new Padding(16, 12, 16, 10), TabIndex = 0 };
        var canvasHeading = new Label { Text = "布局画布", Dock = DockStyle.Top, Height = 34,
            ForeColor = DesktopTheme.Text, TextAlign = ContentAlignment.MiddleLeft };
        var canvasFont = SettingsChrome.Heading(12);
        canvasHeading.Font = canvasFont;
        canvasHeading.Disposed += (_, _) => canvasFont.Dispose();
        var guide = new Label { Text = "拖动分隔线调整占比，拖动分区交换位置。", Dock = DockStyle.Bottom, Height = 28,
            ForeColor = Muted, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
        canvas.Paint += (_, e) => ControlPaint.DrawBorder(e.Graphics, canvas.ClientRectangle, Divider, ButtonBorderStyle.Solid);
        canvas.Controls.AddRange([monitorGrid, guide, canvasHeading]);

        var inspector = new Panel { BackColor = Surface, AutoScroll = true, Padding = new Padding(16), TabIndex = 1 };
        var inspectorContent = new Panel { Dock = DockStyle.Top };
        var details = new Panel { TabIndex = 0 };
        var operations = new Panel { TabIndex = 1 };
        var contextFont = SettingsChrome.Heading(12);
        displayContext.Font = contextFont;
        displayContext.Disposed += (_, _) => contextFont.Dispose();
        percentage.Font = metricFont;
        var nameLabel = InspectorLabel("分区名称");
        var contentLabel = InspectorLabel("内容来源");
        content.Items.AddRange(Enum.GetValues<PartitionContent>().Where(value => value != PartitionContent.Own)
            .Select(value => new ContentChoice(value)).ToArray());
        var imageLabel = InspectorLabel("图片");
        viewOptions.Controls.AddRange([content, contentLabel]);
        imageOptions.Controls.AddRange([image, imageLabel]);
        var ratioLabel = InspectorLabel("分区占比");
        var ratioHeading = new Panel { Dock = DockStyle.Top };
        ratioHeading.Controls.AddRange([ratioLabel, percentage]);

        name.AccessibleName = "分区名称";
        name.BackColor = AccentInk;
        name.ForeColor = DesktopTheme.Text;
        name.BorderStyle = BorderStyle.None;
        var nameField = new Panel { Dock = DockStyle.Top, TabIndex = 0 };
        nameField.Controls.Add(name);
        nameField.Paint += (_, e) =>
        {
            Rectangle face = Rectangle.Inflate(nameField.ClientRectangle, -1, -1);
            if (face.Width <= 0 || face.Height <= 0)
                return;
            e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using var shape = RoundedRectangle(face, D(7));
            using var fill = new SolidBrush(AccentInk);
            e.Graphics.FillPath(fill, shape);
            using var outline = new Pen(name.Focused ? Accent : Divider);
            e.Graphics.DrawPath(outline, shape);
        };
        nameField.Resize += (_, _) => PositionName();
        name.GotFocus += (_, _) => nameField.Invalidate();
        name.LostFocus += (_, _) => nameField.Invalidate();
        name.FontChanged += (_, _) => PositionName();
        PositionName();
        size.BackColor = Surface;
        size.AccessibleName = "分区占比";
        size.Dock = DockStyle.Top;
        size.TabIndex = 2;
        var fieldSpacing = new Panel { Dock = DockStyle.Top, TabStop = false };
        details.Controls.AddRange([size, ratioHeading, fieldSpacing, imageOptions, viewOptions, nameField, nameLabel]);

        split =
        [
            (PartitionDirection.Left, MakeAction("向左拆分", ActionIcon.Left, () => SplitPane(PartitionDirection.Left), iconOnly: true)),
            (PartitionDirection.Right, MakeAction("向右拆分", ActionIcon.Right, () => SplitPane(PartitionDirection.Right), iconOnly: true)),
            (PartitionDirection.Above, MakeAction("向上拆分", ActionIcon.Up, () => SplitPane(PartitionDirection.Above), iconOnly: true)),
            (PartitionDirection.Below, MakeAction("向下拆分", ActionIcon.Down, () => SplitPane(PartitionDirection.Below), iconOnly: true))
        ];
        swap = MakeAction("交换位置", ActionIcon.Sort, SwapPanes, AccentHover);
        remove = MakeAction("删除分区", ActionIcon.Trash, RemovePane, MemoInk(MemoColor.Red));
        var kindLabel = InspectorLabel("新建分区类型");
        newKind.Items.AddRange(Enum.GetValues<PartitionKind>().Select(value => new KindChoice(value)).ToArray());
        newKind.SelectedIndex = 0;
        var splitLabel = InspectorLabel("添加方向");
        var splitButtons = CommandRow(split.Select(item => item.Button).ToArray());
        var paneButtons = CommandRow(swap, remove);
        splitButtons.TabIndex = 1;
        paneButtons.TabIndex = 2;
        var rule = new Panel { Dock = DockStyle.Top, BackColor = Divider, TabStop = false };
        var actionSpacing = new Panel { Dock = DockStyle.Top, TabStop = false };
        operations.Controls.AddRange([paneButtons, actionSpacing, splitButtons, splitLabel, newKind, kindLabel]);
        inspectorContent.Controls.AddRange([details, operations, rule, displayContext]);
        inspector.Controls.Add(inspectorContent);
        workspace.Controls.AddRange([canvas, inspector]);
        Controls.Add(workspace);
        workspace.Layout += (_, _) => ArrangeWorkspace();
        inspectorContent.Resize += (_, _) => ArrangeInspector();
        size.VisibleChanged += (_, _) => ArrangeInspector();
        viewOptions.VisibleChanged += (_, _) => ArrangeInspector();
        imageOptions.VisibleChanged += (_, _) => ArrangeInspector();
        ArrangeWorkspace();

        enabled.CheckedChanged += (_, _) => UpdateUnappliedChanges();
        name.TextChanged += (_, _) =>
        {
            if (!refreshing)
                EditSelection(pane => pane with { Name = name.Text });
        };
        content.SelectedIndexChanged += (_, _) =>
        {
            if (!refreshing && content.SelectedItem is ContentChoice choice)
                EditSelection(pane => pane.IsCollection ? pane with { Content = choice.Value } : pane);
        };
        image.Click += (_, _) => ChooseImage();
        size.ValueChanged += (_, _) => ChangeSize();
        RefreshControls();

        void PositionName()
        {
            int inset = D(11);
            name.SetBounds(inset, Math.Max(0, (nameField.ClientSize.Height - name.PreferredHeight) / 2),
                Math.Max(1, nameField.ClientSize.Width - 2 * inset), name.PreferredHeight);
        }

        void ArrangeWorkspace()
        {
            int width = workspace.ClientSize.Width;
            int height = workspace.ClientSize.Height;
            int gap = D(16);
            if (width >= D(790) && height >= D(330))
            {
                int inspectorWidth = Math.Clamp(width * 29 / 100, D(260), D(310));
                canvas.SetBounds(0, 0, width - inspectorWidth - gap, height);
                inspector.SetBounds(width - inspectorWidth, 0, inspectorWidth, height);
            }
            else
            {
                int preferredHeight = D(width >= D(540) ? 285 : 438);
                int inspectorHeight = Math.Min(preferredHeight, Math.Max(0, height - Math.Min(height / 2, D(120)) - gap));
                canvas.SetBounds(0, 0, width, Math.Max(0, height - inspectorHeight - gap));
                inspector.SetBounds(0, height - inspectorHeight, width, inspectorHeight);
            }
            ArrangeInspector();
        }

        void ArrangeInspector()
        {
            int width = inspectorContent.ClientSize.Width;
            int labelHeight = D(23);
            int toolbarHeight = D(42);
            displayContext.Height = D(38);
            rule.Height = D(1);
            nameLabel.Height = contentLabel.Height = imageLabel.Height = ratioHeading.Height = splitLabel.Height =
                kindLabel.Height = labelHeight;
            percentage.Width = D(54);
            nameField.Height = D(36);
            fieldSpacing.Height = D(10);
            viewOptions.Padding = imageOptions.Padding = new Padding(0, D(8), 0, 0);
            image.Height = D(34);
            viewOptions.Height = labelHeight + content.Height + viewOptions.Padding.Vertical;
            imageOptions.Height = labelHeight + image.Height + imageOptions.Padding.Vertical;
            size.Height = D(27);
            splitButtons.Height = paneButtons.Height = toolbarHeight;
            actionSpacing.Height = D(8);
            var buttonGap = new Padding(0, 0, D(6), 0);
            for (int i = 0; i < split.Length - 1; i++)
                split[i].Button.Margin = buttonGap;
            split[^1].Button.Margin = remove.Margin = Padding.Empty;
            swap.Margin = buttonGap;

            int top = displayContext.Height + rule.Height + D(10);
            int optionHeight = viewOptions.Visible ? viewOptions.Height : imageOptions.Visible ? imageOptions.Height : 0;
            int detailsHeight = 2 * labelHeight + nameField.Height + fieldSpacing.Height + optionHeight + (size.Visible ? size.Height : 0);
            int commandsHeight = 2 * labelHeight + newKind.Height + 2 * toolbarHeight + actionSpacing.Height;
            bool sideBySide = width >= D(500);
            int gap = D(20);
            int detailsWidth = sideBySide ? Math.Max(0, (width - gap) / 2) : width;
            details.SetBounds(0, top, detailsWidth, detailsHeight);
            if (sideBySide)
                operations.SetBounds(detailsWidth + gap, top, Math.Max(0, width - detailsWidth - gap), commandsHeight);
            else
                operations.SetBounds(0, top + detailsHeight + D(12), width, commandsHeight);

            inspectorContent.Height = Math.Max(details.Bottom, operations.Bottom) + D(4);
        }
    }

    private static Label InspectorLabel(string text) => new()
    {
        Text = text, Dock = DockStyle.Top, ForeColor = Muted, TextAlign = ContentAlignment.MiddleLeft
    };

    private static TableLayoutPanel CommandRow(params WorkspacePartitionButton[] buttons)
    {
        var row = new TableLayoutPanel { Dock = DockStyle.Top, ColumnCount = buttons.Length, RowCount = 1 };
        row.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        for (int i = 0; i < buttons.Length; i++)
        {
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / buttons.Length));
            row.Controls.Add(buttons[i], i, 0);
        }
        return row;
    }

    private int D(int value) => (value * DeviceDpi + 48) / 96;

    private MonitorPreview CreatePreview(DisplayTarget display, string role, bool last)
    {
        Rectangle bounds = display.Screen.Bounds;
        var frame = new Panel { Dock = DockStyle.Fill, BackColor = CanvasColor,
            Margin = new Padding(0, 0, last ? 0 : 14, 0) };
        var title = new Label { Text = role, Dock = DockStyle.Left, Width = 76, Padding = new Padding(8, 0, 0, 0),
            ForeColor = DesktopTheme.Text, TextAlign = ContentAlignment.MiddleLeft };
        var detail = new Label { Text = $"{bounds.Width} × {bounds.Height}", Dock = DockStyle.Fill,
            ForeColor = Muted, Font = metricFont, TextAlign = ContentAlignment.MiddleRight, Padding = new Padding(0, 0, 8, 0) };
        var header = new Panel { Dock = DockStyle.Top, Height = 32, BackColor = Background };
        header.Controls.AddRange([detail, title]);
        var canvas = new WorkspaceLayoutPreview(id => SelectPane(display, id),
            (divider, ratio) => ResizeDivider(display, divider, ratio),
            (from, to) => SwapDisplayedPanes(display, from, to))
        {
            Dock = DockStyle.Fill, BackColor = CanvasColor, AccessibleName = $"{role}布局预览"
        };
        frame.Controls.AddRange([canvas, header]);
        return new MonitorPreview(display, role, canvas, title, frame);
    }

    public bool Apply()
    {
        var changes = layouts.Where(item => initialDraft[item.Key] != item.Value)
            .ToDictionary(item => item.Key, item => item.Value, StringComparer.OrdinalIgnoreCase);
        return apply(new DisplayPartitions(enabled.Checked, changes));
    }

    private void UpdateUnappliedChanges()
    {
        bool dirty = enabled.Checked != originallyEnabled ||
            layouts.Any(pair => !initialDraft.TryGetValue(pair.Key, out DesktopPartition? original) || original != pair.Value);
        if (dirty == hasUnappliedChanges)
            return;
        hasUnappliedChanges = dirty;
        UnappliedChangesChanged?.Invoke(this, EventArgs.Empty);
    }

    private DisplayTarget? Display => activeDisplay;
    private DesktopPartition? Root => Display is DisplayTarget display ? layouts[display.Id] : null;
    private WorkspaceLayoutPreview? Preview => Display is DisplayTarget display ? previews[display.Id].Canvas : null;
    private int LayoutDpi => Math.Max(96, DeviceDpi);

    private WorkspacePartitionButton MakeAction(string label, ActionIcon icon, Action run, Color? tint = null,
        bool iconOnly = false)
    {
        var button = new WorkspacePartitionButton(label, icon, iconOnly, tint);
        tips.SetToolTip(button, label);
        button.Click += (_, _) => run();
        return button;
    }

    private void SelectPane(DisplayTarget display, Guid id)
    {
        activeDisplay = display;
        selected = id;
        RefreshControls();
    }

    private void SetLayout(DesktopPartition updated)
    {
        if (Display is not DisplayTarget display)
            return;
        layouts[display.Id] = updated;
        RefreshControls();
    }

    private void EditSelection(Func<DesktopPartition, DesktopPartition> edit)
    {
        if (Root is DesktopPartition root && selected is Guid id)
            SetLayout(root.Replace(id, edit));
    }

    private void RefreshControls()
    {
        refreshing = true;
        try
        {
            DesktopPartition? root = Root;
            DesktopPartition[] panes = root?.Leaves().ToArray() ?? [];
            DesktopPartition? pane = panes.FirstOrDefault(item => item.Id == selected) ?? panes.FirstOrDefault();
            selected = pane?.Id;
            Size workArea = Display?.Screen.WorkingArea.Size ?? Size.Empty;
            RefreshPreviews();

            displayContext.Text = Display is DisplayTarget active && pane is not null
                ? $"{previews[active.Id].Role} · {pane.Kind.Label()}" : "无可用显示器";
            string currentName = pane?.Name ?? string.Empty;
            if (name.Text != currentName)
                name.Text = currentName;
            name.PlaceholderText = pane?.DefaultCaption() ?? string.Empty;
            name.Enabled = pane is not null;
            viewOptions.Visible = pane?.IsCollection == true;
            content.SelectedIndex = (int)(pane?.ViewSource() ?? PartitionContent.Memo) - 1;
            imageOptions.Visible = pane?.Kind == PartitionKind.Image;
            string? imagePath = pane?.ImagePath;
            image.Text = string.IsNullOrEmpty(imagePath) ? "选择图片" : Path.GetFileName(imagePath);
            tips.SetToolTip(image, imagePath ?? "选择一张图片");
            newKind.Enabled = pane is not null;

            Rectangle bounds = selected is Guid id ? Preview?.PaneBounds(id) ?? Rectangle.Empty : Rectangle.Empty;
            var layout = new PartitionLayout(new Rectangle(Point.Empty, workArea), LayoutDpi);
            foreach (var (direction, button) in split)
                button.Enabled = pane is not null && layout.CanSplit(bounds, direction);

            bool hasNeighbor = pane is not null && root?.ParentOf(pane.Id) is not null;
            remove.Enabled = hasNeighbor;
            string removal = pane?.Kind == PartitionKind.Notes ? "删除分区，保留里面的条目" : "删除分区";
            tips.SetToolTip(remove, removal);
            remove.AccessibleDescription = removal;
            swap.Enabled = selected.HasValue && previews.Values.SelectMany(view => layouts[view.Display.Id].Leaves()).Skip(1).Any();
            RefreshProportion();
        }
        finally
        {
            refreshing = false;
        }
        UpdateUnappliedChanges();
    }

    private void RefreshPreviews()
    {
        string? active = Display?.Id;
        foreach (MonitorPreview monitor in previews.Values)
        {
            bool selectedScreen = string.Equals(active, monitor.Display.Id, StringComparison.OrdinalIgnoreCase);
            monitor.Caption.ForeColor = selectedScreen ? PromptGold : DesktopTheme.Text;
            monitor.Canvas.SetLayout(layouts[monitor.Display.Id], monitor.Display.Screen.WorkingArea.Size,
                LayoutDpi, selectedScreen ? selected : null);
        }
    }

    private void RefreshProportion()
    {
        if (selected is not Guid id || Root?.ParentOf(id) is not DesktopPartition parent ||
            Preview?.FindDivider(parent.Id) is not PartitionDivider divider || divider.Length <= 0)
        {
            size.Enabled = false;
            size.Visible = false;
            size.SetValue(100);
            percentage.Text = "整屏";
            return;
        }

        int firstLength = divider.SideBySide ? divider.Bounds.Left - divider.Container.Left
            : divider.Bounds.Top - divider.Container.Top;
        double fraction = (double)firstLength / divider.Length;
        if (parent.Split!.First.Id != id)
            fraction = 1 - fraction;
        size.SetValue((int)Math.Round(fraction * 100));
        percentage.Text = $"{size.Value}%";
        size.Enabled = divider.MinimumFirst + divider.MinimumSecond < divider.Length;
        size.Visible = size.Enabled;
    }

    private void SplitPane(PartitionDirection direction)
    {
        if (Root is not DesktopPartition root || selected is not Guid id)
            return;
        DesktopPartition pane = root.Leaves().First(item => item.Id == id);
        PartitionKind kind = newKind.SelectedItem is KindChoice choice ? choice.Value : PartitionKind.Notes;
        DesktopPartition divided = pane.Divide(direction, kind);
        selected = divided.Leaves().First(item => item.Id != id).Id;
        SetLayout(root.Replace(id, _ => divided));
        name.Focus();
        name.SelectAll();
    }

    private void ChooseImage()
    {
        using var dialog = new OpenFileDialog
        {
            Title = "选择分区图片",
            Filter = "图片 (*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff)|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff",
            CheckFileExists = true
        };
        if (dialog.ShowDialog(FindForm()) == DialogResult.OK)
            EditSelection(pane => pane.Kind == PartitionKind.Image ? pane with { ImagePath = dialog.FileName } : pane);
    }

    private void RemovePane()
    {
        if (Root is DesktopPartition root && selected is Guid id && root.Remove(id) is DesktopPartition remainder)
            SetLayout(remainder);
    }

    private void SwapPanes()
    {
        if (selected is not Guid id)
            return;
        var menu = new DesktopMenu(swap, "交换分区位置");
        foreach (MonitorPreview monitor in previews.Values)
        {
            var screen = new ToolStripMenuItem(monitor.Role) { BackColor = Surface, ForeColor = DesktopTheme.Text };
            foreach (DesktopPartition pane in layouts[monitor.Display.Id].Leaves().Where(pane => pane.Id != id))
            {
                var option = new ToolStripMenuItem(pane.Caption()) { BackColor = Surface, ForeColor = DesktopTheme.Text };
                menu.BindChoice(option, () => SwapDisplayedPanes(monitor.Display, id, pane.Id));
                screen.DropDownItems.Add(option);
            }
            if (screen.DropDownItems.Count > 0)
                menu.Items.Add(screen);
        }
        menu.Show(swap, new Point(0, swap.Height));
    }

    private void ChangeSize()
    {
        if (refreshing || Display is not DisplayTarget display || selected is not Guid id ||
            Root?.ParentOf(id) is not DesktopPartition parent || Preview?.FindDivider(parent.Id) is not PartitionDivider divider)
            return;
        double share = size.Value / 100.0;
        if (parent.Split!.First.Id != id)
            share = 1 - share;
        int offset = (int)Math.Round(divider.Length * share);
        Point cursor = divider.Container.Location;
        cursor.Offset(divider.SideBySide ? offset : 0, divider.SideBySide ? 0 : offset);
        ResizeDivider(display, parent.Id, divider.RatioAt(cursor));
    }

    private void ResizeDivider(DisplayTarget display, Guid id, double ratio)
    {
        DesktopPartition root = layouts[display.Id];
        layouts[display.Id] = root.Replace(id, divider => divider.WithRatio(ratio));
        if (!string.Equals(Display?.Id, display.Id, StringComparison.OrdinalIgnoreCase))
        {
            SelectPane(display, root.Leaves().First().Id);
            return;
        }

        refreshing = true;
        try
        {
            RefreshPreviews();
            RefreshProportion();
            if (selected is Guid pane && Preview is WorkspaceLayoutPreview canvas)
            {
                Rectangle bounds = canvas.PaneBounds(pane);
                var layout = new PartitionLayout(new Rectangle(Point.Empty, display.Screen.WorkingArea.Size), LayoutDpi);
                foreach (var (direction, button) in split)
                    button.Enabled = layout.CanSplit(bounds, direction);
            }
        }
        finally
        {
            refreshing = false;
        }
        UpdateUnappliedChanges();
    }

    private void SwapDisplayedPanes(DisplayTarget display, Guid source, Guid destination)
    {
        MonitorPreview? origin = previews.Values.FirstOrDefault(item =>
            layouts[item.Display.Id].Leaves().Any(pane => pane.Id == source));
        if (origin is null)
            return;
        string originalDisplay = origin.Display.Id;
        DesktopPartition originalRoot = layouts[originalDisplay];
        DesktopPartition destinationRoot = layouts[display.Id];
        DesktopPartition from = originalRoot.Leaves().First(pane => pane.Id == source);
        DesktopPartition? to = destinationRoot.Leaves().FirstOrDefault(pane => pane.Id == destination);
        if (to is null || from.Id == to.Id)
            return;

        if (string.Equals(originalDisplay, display.Id, StringComparison.OrdinalIgnoreCase))
            layouts[display.Id] = originalRoot.MapPanes(pane => pane.Id == from.Id ? to : pane.Id == to.Id ? from : pane);
        else
        {
            layouts[originalDisplay] = originalRoot.Replace(from.Id, _ => to);
            layouts[display.Id] = destinationRoot.Replace(to.Id, _ => from);
        }
        SelectPane(display, from.Id);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            tips.Dispose();
            metricFont.Dispose();
        }
        base.Dispose(disposing);
    }
}
