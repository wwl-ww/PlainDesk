using System.Drawing.Drawing2D;
using static PlainDesk.DesktopTheme;

namespace PlainDesk;

internal sealed class ActionButton : Button
{
    private readonly bool primary;
    private readonly int radius;
    private readonly int focusStroke;

    public ActionButton(string label, bool primary, int radius, int focusStroke)
    {
        Text = label;
        this.primary = primary;
        this.radius = radius;
        this.focusStroke = focusStroke;
        FlatStyle = FlatStyle.Flat;
        UseMnemonic = false;
        Cursor = Cursors.Hand;
        Margin = Padding.Empty;
        SetStyle(ControlStyles.OptimizedDoubleBuffer, true);
    }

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

        Color ink = primary ? AccentInk : Enabled ? DesktopTheme.Text : Dimmed;
        TextRenderer.DrawText(graphics, Text, Font, face, ink, TextFormatFlags.HorizontalCenter
            | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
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
