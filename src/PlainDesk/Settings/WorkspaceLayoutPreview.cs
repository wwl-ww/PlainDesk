using System.Drawing.Drawing2D;
using static PlainDesk.DesktopTheme;

namespace PlainDesk;

internal sealed class WorkspaceLayoutPreview : Control
{
    private const string PaneDragFormat = "PlainDesk.WorkspacePane";
    private readonly List<(DesktopPartition Pane, Rectangle Bounds)> panes = [];
    private readonly List<PartitionDivider> dividers = [];
    private readonly Action<Guid> selectPane;
    private readonly Action<Guid, double> resizeDivider;
    private readonly Action<Guid, Guid> swapPanes;
    private DesktopPartition? layout;
    private Size surface;
    private int layoutDpi;
    private Guid? selected;
    private Guid? lastSelected;
    private Guid? hoverPane;
    private Guid? dropTarget;
    private Guid? pressedPane;
    private Guid? hoverDivider;
    private PartitionDivider? dragging;
    private Point pressPoint;
    private int dragOffset;

    public WorkspaceLayoutPreview(Action<Guid> selectPane, Action<Guid, double> resizeDivider, Action<Guid, Guid> swapPanes)
    {
        this.selectPane = selectPane;
        this.resizeDivider = resizeDivider;
        this.swapPanes = swapPanes;
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        BackColor = Surface;
        TabStop = true;
        AccessibleRole = AccessibleRole.Pane;
        AllowDrop = true;
    }

    private int D(int value) => (value * DeviceDpi + 48) / 96;

    private float PreviewScale => Math.Min(Math.Max(1, ClientSize.Width - D(24)) / (float)Math.Max(1, surface.Width),
        Math.Max(1, ClientSize.Height - D(22)) / (float)Math.Max(1, surface.Height));

    public void SetLayout(DesktopPartition root, Size displaySize, int dpi, Guid? selection)
    {
        if (ReferenceEquals(layout, root) && surface == displaySize && layoutDpi == dpi && selected == selection)
            return;
        if (!ReferenceEquals(layout, root) || surface != displaySize || layoutDpi != dpi)
        {
            layout = root;
            surface = displaySize;
            layoutDpi = dpi;
            panes.Clear();
            dividers.Clear();
            new PartitionLayout(new Rectangle(Point.Empty, surface), dpi)
                .Arrange(root, (pane, bounds) => panes.Add((pane, bounds)), dividers.Add);
        }
        selected = selection;
        if (selection.HasValue)
            lastSelected = selection;
        string? caption = panes.FirstOrDefault(item => item.Pane.Id == selection).Pane?.Caption();
        AccessibleDescription = caption is null ? "用方向键选择分区" : $"当前分区 {caption}。用方向键切换分区。";
        Invalidate();
    }

    public Rectangle PaneBounds(Guid pane) => panes.FirstOrDefault(item => item.Pane.Id == pane).Bounds;

    public PartitionDivider? FindDivider(Guid id)
    {
        foreach (PartitionDivider divider in dividers)
            if (divider.Id == id)
                return divider;
        return null;
    }

    private PointF Origin => new((Width - surface.Width * PreviewScale) / 2, (Height - surface.Height * PreviewScale) / 2);

    private Rectangle DisplayBounds(Rectangle area)
    {
        float scale = PreviewScale;
        PointF origin = Origin;
        return Rectangle.Round(new RectangleF(origin.X + area.X * scale, origin.Y + area.Y * scale,
            area.Width * scale, area.Height * scale));
    }

    private Point SurfacePoint(Point location)
    {
        PointF origin = Origin;
        return new Point((int)Math.Round((location.X - origin.X) / PreviewScale),
            (int)Math.Round((location.Y - origin.Y) / PreviewScale));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(BackColor);
        DrawGrid(e.Graphics, e.ClipRectangle);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        Rectangle screen = DisplayBounds(new Rectangle(Point.Empty, surface));
        if (screen.Width < D(10) || screen.Height < D(10))
            return;
        Fill(e.Graphics, screen, D(9), Background);
        using (var frame = RoundedRectangle(screen, D(9)))
        using (var outline = new Pen(Divider))
            e.Graphics.DrawPath(outline, frame);
        foreach (var (pane, bounds) in panes)
            DrawPane(e.Graphics, pane, Rectangle.Inflate(DisplayBounds(bounds), -D(3), -D(3)));
        foreach (PartitionDivider divider in dividers)
            DrawDivider(e.Graphics, divider);
    }

    private void DrawGrid(Graphics graphics, Rectangle clip)
    {
        int step = D(18);
        using var dots = new SolidBrush(Color.FromArgb(68, Divider));
        int dot = Math.Max(1, D(1));
        for (int y = (clip.Top / step) * step; y < clip.Bottom; y += step)
            for (int x = (clip.Left / step) * step; x < clip.Right; x += step)
                graphics.FillRectangle(dots, x, y, dot, dot);
    }

    private void DrawPane(Graphics graphics, DesktopPartition pane, Rectangle bounds)
    {
        if (bounds.Width < D(6) || bounds.Height < D(6))
            return;

        bool active = selected == pane.Id || dropTarget == pane.Id;
        bool pointed = hoverPane == pane.Id;
        Color tint = dropTarget == pane.Id ? Success : active ? PromptGold : Accent;
        Color fill = Color.FromArgb(active ? 48 : pointed ? 34 : 20, tint);
        Fill(graphics, bounds, D(6), fill);
        if (active)
        {
            using var border = new Pen(Focused && dropTarget is null ? AccentHover : tint, D(2));
            using var shape = RoundedRectangle(Rectangle.Inflate(bounds, -1, -1), D(6));
            graphics.DrawPath(border, shape);
        }
        if (bounds.Width < D(36) || bounds.Height < Font.Height + D(4))
            return;

        const TextFormatFlags flags = TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter |
            TextFormatFlags.NoPrefix;
        Rectangle text = Rectangle.Inflate(bounds, -D(10), 0);
        if (bounds.Width >= D(90) && pane.Kind != PartitionKind.Blank)
        {
            int iconSize = D(15);
            ActionIcon symbol = pane.Kind switch
            {
                PartitionKind.View => ActionIcon.Search,
                PartitionKind.Image => ActionIcon.Image,
                _ => ActionIcon.Note
            };
            ActionGlyphs.Draw(graphics, symbol, new Point(text.Left, text.Top + (text.Height - iconSize) / 2), iconSize, tint);
            text.X += D(23);
            text.Width -= D(23);
        }
        TextRenderer.DrawText(graphics, pane.Caption(), Font, text, DesktopTheme.Text, flags);
    }

    private void DrawDivider(Graphics graphics, PartitionDivider divider)
    {
        Rectangle area = DisplayBounds(divider.Bounds);
        int extent = divider.SideBySide ? area.Height : area.Width;
        if (extent < D(15) || !CanResize(divider))
            return;

        int centerX = area.Left + area.Width / 2;
        int centerY = area.Top + area.Height / 2;
        bool active = hoverDivider == divider.Id || dragging?.Id == divider.Id;
        Color ink = active ? Accent : Muted;
        using var stroke = new Pen(active ? Accent : Divider, active ? D(2) : 1);
        if (divider.SideBySide)
            graphics.DrawLine(stroke, centerX, area.Top + D(6), centerX, area.Bottom - D(6));
        else
            graphics.DrawLine(stroke, area.Left + D(6), centerY, area.Right - D(6), centerY);
        Rectangle handle = divider.SideBySide
            ? new Rectangle(centerX - D(5), centerY - D(12), D(10), D(24))
            : new Rectangle(centerX - D(12), centerY - D(5), D(24), D(10));
        Fill(graphics, handle, D(4), active ? Hover : Surface);
        using var dot = new SolidBrush(ink);
        int diameter = Math.Max(2, D(2));
        for (int i = -1; i <= 1; i++)
            graphics.FillEllipse(dot, centerX + (divider.SideBySide ? 0 : D(5) * i) - diameter / 2,
                centerY + (divider.SideBySide ? D(5) * i : 0) - diameter / 2, diameter, diameter);
    }

    private static void Fill(Graphics graphics, Rectangle bounds, int radius, Color color)
    {
        using var shape = RoundedRectangle(bounds, radius);
        using var brush = new SolidBrush(color);
        graphics.FillPath(brush, shape);
    }

    private static bool CanResize(PartitionDivider divider) => divider.MinimumFirst + divider.MinimumSecond < divider.Length;

    private PartitionDivider? DividerAt(Point location)
    {
        PartitionDivider? nearest = null;
        int distance = int.MaxValue;
        foreach (PartitionDivider divider in dividers)
        {
            if (!CanResize(divider))
                continue;
            Rectangle target = DisplayBounds(divider.Bounds);
            int center = divider.SideBySide ? target.Left + target.Width / 2 : target.Top + target.Height / 2;
            int gap = Math.Abs((divider.SideBySide ? location.X : location.Y) - center);
            target.Inflate(divider.SideBySide ? D(9) : 0, divider.SideBySide ? 0 : D(9));
            if (gap >= distance || !target.Contains(location))
                continue;
            distance = gap;
            nearest = divider;
        }
        return nearest;
    }

    private Guid? PaneAt(Point location)
    {
        foreach (var (pane, bounds) in panes)
            if (DisplayBounds(bounds).Contains(location))
                return pane.Id;
        return null;
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left)
            return;
        dragging = DividerAt(e.Location);
        if (dragging is PartitionDivider divider)
        {
            Point point = SurfacePoint(e.Location);
            dragOffset = divider.SideBySide ? point.X - divider.Bounds.Left : point.Y - divider.Bounds.Top;
            Capture = true;
            Invalidate();
            return;
        }
        if (PaneAt(e.Location) is Guid pane)
        {
            pressedPane = pane;
            pressPoint = e.Location;
            selectPane(pane);
            Focus();
            Capture = true;
        }
    }

    protected override void OnGotFocus(EventArgs e)
    {
        base.OnGotFocus(e);
        if (selected is null && panes.Count != 0)
        {
            DesktopPartition? previous = panes.FirstOrDefault(item => item.Pane.Id == lastSelected).Pane;
            selectPane((previous ?? panes[0].Pane).Id);
        }
        Invalidate();
    }

    protected override void OnLostFocus(EventArgs e)
    {
        base.OnLostFocus(e);
        Invalidate();
    }

    private static bool IsNavigationKey(Keys key) =>
        key is Keys.Left or Keys.Right or Keys.Up or Keys.Down or Keys.Home or Keys.End;

    protected override bool IsInputKey(Keys keyData) =>
        IsNavigationKey(keyData & Keys.KeyCode) || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!IsNavigationKey(e.KeyCode) || panes.Count == 0)
            return;

        var current = panes.FirstOrDefault(item => item.Pane.Id == selected);
        DesktopPartition? target = e.KeyCode switch
        {
            Keys.Home => panes[0].Pane,
            Keys.End => panes[^1].Pane,
            _ => current.Pane is null ? panes[0].Pane : AdjacentPane(current.Bounds, e.KeyCode)
        };
        if (target is not null)
            selectPane(target.Id);
        e.SuppressKeyPress = true;
    }

    private DesktopPartition? AdjacentPane(Rectangle current, Keys key)
    {
        bool horizontal = key is Keys.Left or Keys.Right;
        int direction = key is Keys.Left or Keys.Up ? -1 : 1;
        int x = current.Left + current.Width / 2;
        int y = current.Top + current.Height / 2;
        DesktopPartition? nearest = null;
        int best = int.MaxValue;
        foreach (var (pane, bounds) in panes)
        {
            int dx = bounds.Left + bounds.Width / 2 - x;
            int dy = bounds.Top + bounds.Height / 2 - y;
            int forward = direction * (horizontal ? dx : dy);
            if (forward <= 0)
                continue;
            int score = forward + 2 * Math.Abs(horizontal ? dy : dx);
            if (score >= best)
                continue;
            nearest = pane;
            best = score;
        }
        return nearest;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (dragging is PartitionDivider divider && Capture)
        {
            Point location = SurfacePoint(e.Location);
            location.Offset(divider.SideBySide ? -dragOffset : 0, divider.SideBySide ? 0 : -dragOffset);
            resizeDivider(divider.Id, divider.RatioAt(location));
            return;
        }

        if (pressedPane is Guid pane && Capture &&
            (Math.Abs(e.X - pressPoint.X) >= SystemInformation.DragSize.Width ||
             Math.Abs(e.Y - pressPoint.Y) >= SystemInformation.DragSize.Height))
        {
            pressedPane = null;
            Capture = false;
            DoDragDrop(new DataObject(PaneDragFormat, pane.ToString("N")), DragDropEffects.Move);
            return;
        }

        PartitionDivider? hovered = DividerAt(e.Location);
        Guid? pointed = hovered is null ? PaneAt(e.Location) : null;
        if (hoverDivider != hovered?.Id || hoverPane != pointed)
        {
            hoverDivider = hovered?.Id;
            hoverPane = pointed;
            Invalidate();
        }
        Cursor = hovered is PartitionDivider current ? current.SideBySide ? Cursors.VSplit : Cursors.HSplit
            : pointed.HasValue ? Cursors.Hand : Cursors.Default;
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button == MouseButtons.Left)
            Capture = false;
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if (!Capture)
        {
            dragging = null;
            pressedPane = null;
            Invalidate();
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        hoverDivider = null;
        hoverPane = null;
        Invalidate();
    }

    protected override void OnDragEnter(DragEventArgs e) => UpdateDropTarget(e);

    protected override void OnDragOver(DragEventArgs e) => UpdateDropTarget(e);

    protected override void OnDragLeave(EventArgs e)
    {
        dropTarget = null;
        Invalidate();
    }

    protected override void OnDragDrop(DragEventArgs e)
    {
        Guid? destination = UpdateDropTarget(e);
        if (destination is Guid target && ReadDraggedPane(e) is Guid source)
            swapPanes(source, target);
        dropTarget = null;
        Invalidate();
    }

    private Guid? UpdateDropTarget(DragEventArgs e)
    {
        Guid? destination = PaneAt(PointToClient(new Point(e.X, e.Y)));
        Guid? source = ReadDraggedPane(e);
        Guid? target = source is Guid id && destination != id ? destination : null;
        e.Effect = target.HasValue ? DragDropEffects.Move : DragDropEffects.None;
        if (dropTarget != target)
        {
            dropTarget = target;
            Invalidate();
        }
        return target;
    }

    private static Guid? ReadDraggedPane(DragEventArgs e) =>
        Guid.TryParseExact(e.Data?.GetData(PaneDragFormat, autoConvert: false) as string, "N", out Guid id) ? id : null;
}
