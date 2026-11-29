using System.Drawing.Drawing2D;
using static PlainDesk.DesktopTheme;

namespace PlainDesk;

internal enum ActionIcon { Add, Sort, Check, Cancel, Edit, Up, Down, Top, Read, Undo, Copy }

internal sealed class ActionButton : Button
{
    private const TextFormatFlags LabelFlags = TextFormatFlags.SingleLine | TextFormatFlags.NoPadding
        | TextFormatFlags.NoPrefix | TextFormatFlags.VerticalCenter;
    private readonly bool primary;
    private readonly int radius;
    private readonly int focusStroke;
    private readonly int iconSize;
    private readonly int iconGap;

    public ActionButton(string label, ActionIcon icon, bool primary, int radius, int focusStroke, int iconSize, int iconGap)
    {
        Text = label;
        Icon = icon;
        this.primary = primary;
        this.radius = radius;
        this.focusStroke = focusStroke;
        this.iconSize = iconSize;
        this.iconGap = iconGap;
        FlatStyle = FlatStyle.Flat;
        UseMnemonic = false;
        Cursor = Cursors.Hand;
        Margin = Padding.Empty;
        SetStyle(ControlStyles.OptimizedDoubleBuffer, true);
    }

    public ActionIcon Icon { get; }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics graphics = e.Graphics;
        graphics.Clear(Background);
        Rectangle face = Rectangle.Inflate(ClientRectangle, -focusStroke, -focusStroke);
        if (face.Width <= 0 || face.Height <= 0)
            return;

        bool hover = Enabled && ClientRectangle.Contains(PointToClient(Cursor.Position));
        bool focus = Focused;
        bool pressed = hover && Capture && (Control.MouseButtons & MouseButtons.Left) != 0;
        graphics.SmoothingMode = SmoothingMode.AntiAlias;

        if (primary || hover || focus)
        {
            Color fill = primary
                ? pressed ? AccentPressed : hover ? AccentHover : Accent
                : pressed ? Surface : Hover;
            using var brush = new SolidBrush(fill);
            using var path = RoundedRectangle(face, radius);
            graphics.FillPath(brush, path);
        }

        if (focus)
        {
            using var pen = new Pen(primary ? DesktopTheme.Text : Accent, focusStroke);
            using var path = RoundedRectangle(face, radius);
            graphics.DrawPath(pen, path);
        }

        Color ink = primary ? AccentInk : !Enabled ? Dimmed : hover || focus ? DesktopTheme.Text : Muted;
        bool iconOnly = Icon is ActionIcon.Up or ActionIcon.Down;
        int labelWidth = iconOnly ? 0 : TextRenderer.MeasureText(Text, Font, Size.Empty, LabelFlags).Width;
        int gap = iconOnly ? 0 : iconGap;
        int left = face.Left + (face.Width - iconSize - gap - labelWidth) / 2;
        int top = face.Top + (face.Height - iconSize) / 2;
        DrawIcon(graphics, left, top, ink);
        if (!iconOnly)
        {
            var label = new Rectangle(left + iconSize + gap, face.Top, labelWidth, face.Height);
            TextRenderer.DrawText(graphics, Text, Font, label, ink, LabelFlags);
        }
    }

    private void DrawIcon(Graphics graphics, int left, int top, Color color)
    {
        GraphicsState state = graphics.Save();
        graphics.TranslateTransform(left, top);
        graphics.ScaleTransform(iconSize / 16f, iconSize / 16f);
        using var pen = new Pen(color, 1.65f)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round,
            LineJoin = LineJoin.Round
        };

        switch (Icon)
        {
            case ActionIcon.Add:
                graphics.DrawLine(pen, 3, 8, 13, 8);
                graphics.DrawLine(pen, 8, 3, 8, 13);
                break;
            case ActionIcon.Sort:
                graphics.DrawLine(pen, 2, 4, 9, 4);
                graphics.DrawLine(pen, 2, 8, 7, 8);
                graphics.DrawLine(pen, 2, 12, 5, 12);
                graphics.DrawLine(pen, 12, 5, 12, 13);
                graphics.DrawLines(pen, new Point[] { new(10, 11), new(12, 13), new(14, 11) });
                break;
            case ActionIcon.Check:
                graphics.DrawLines(pen, new Point[] { new(3, 8), new(6, 11), new(13, 4) });
                break;
            case ActionIcon.Cancel:
                graphics.DrawLine(pen, 4, 4, 12, 12);
                graphics.DrawLine(pen, 4, 12, 12, 4);
                break;
            case ActionIcon.Edit:
                graphics.DrawPolygon(pen, new Point[] { new(3, 13), new(4, 9), new(11, 2), new(14, 5), new(7, 12) });
                graphics.DrawLine(pen, 9, 4, 12, 7);
                break;
            case ActionIcon.Up:
                graphics.DrawLine(pen, 8, 3, 8, 13);
                graphics.DrawLines(pen, new Point[] { new(4, 7), new(8, 3), new(12, 7) });
                break;
            case ActionIcon.Down:
                graphics.DrawLine(pen, 8, 3, 8, 13);
                graphics.DrawLines(pen, new Point[] { new(4, 9), new(8, 13), new(12, 9) });
                break;
            case ActionIcon.Top:
                graphics.DrawLine(pen, 4, 2, 12, 2);
                graphics.DrawLine(pen, 8, 6, 8, 14);
                graphics.DrawLines(pen, new Point[] { new(4, 10), new(8, 6), new(12, 10) });
                break;
            case ActionIcon.Read:
                graphics.DrawRectangle(pen, 3, 2, 10, 12);
                graphics.DrawLine(pen, 6, 6, 10, 6);
                graphics.DrawLine(pen, 6, 10, 10, 10);
                break;
            case ActionIcon.Undo:
                graphics.DrawLines(pen, new Point[] { new(6, 3), new(2, 7), new(6, 11) });
                graphics.DrawLines(pen, new Point[] { new(2, 7), new(11, 7), new(14, 10), new(14, 13) });
                break;
            case ActionIcon.Copy:
                graphics.DrawRectangle(pen, 6, 6, 8, 8);
                graphics.DrawLines(pen, new Point[] { new(3, 10), new(3, 3), new(10, 3) });
                break;
        }

        graphics.Restore(state);
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        base.OnMouseEnter(e);
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        Invalidate();
    }

    protected override void OnGotFocus(EventArgs e)
    {
        base.OnGotFocus(e);
        Invalidate();
    }

    protected override void OnLostFocus(EventArgs e)
    {
        base.OnLostFocus(e);
        Invalidate();
    }
}
