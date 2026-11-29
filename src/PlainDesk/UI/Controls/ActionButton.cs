using System.Drawing.Drawing2D;
using static PlainDesk.DesktopTheme;

namespace PlainDesk;

internal sealed class ActionButton : Button
{
    private const TextFormatFlags LabelFlags = TextFormatFlags.SingleLine | TextFormatFlags.NoPadding
        | TextFormatFlags.NoPrefix | TextFormatFlags.VerticalCenter;
    private bool primary;
    private readonly int radius;
    private readonly int focusStroke;
    private readonly int iconSize;
    private readonly int iconGap;
    private readonly bool iconOnly;
    private readonly Color? tint;
    private bool emphasized;

    public ActionButton(string label, ActionIcon icon, bool primary, int radius, int focusStroke, int iconSize, int iconGap,
        bool iconOnly = false, Color? tint = null)
    {
        Text = label;
        Icon = icon;
        this.primary = primary;
        this.radius = radius;
        this.focusStroke = focusStroke;
        this.iconSize = iconSize;
        this.iconGap = iconGap;
        this.iconOnly = iconOnly;
        this.tint = tint;
        FlatStyle = FlatStyle.Flat;
        UseMnemonic = false;
        Cursor = Cursors.Hand;
        Margin = Padding.Empty;
        SetStyle(ControlStyles.OptimizedDoubleBuffer, true);
    }

    public ActionIcon Icon { get; }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool Primary
    {
        get => primary;
        set
        {
            if (primary == value)
                return;
            primary = value;
            Invalidate();
        }
    }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool Emphasized
    {
        get => emphasized;
        set
        {
            if (emphasized == value)
                return;
            emphasized = value;
            Invalidate();
        }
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
        bool tinted = Enabled && tint.HasValue;
        bool highlighted = hover || focus || emphasized;
        graphics.SmoothingMode = SmoothingMode.AntiAlias;

        if (primary || highlighted)
        {
            Color fill = primary
                ? pressed ? AccentPressed : hover ? AccentHover : Accent
                : tint is Color actionColor && tinted
                    ? Blend(Background, actionColor, pressed ? 26 : hover ? 19 : 13)
                : pressed ? Surface : Hover;
            using var brush = new SolidBrush(fill);
            using var path = RoundedRectangle(face, radius);
            graphics.FillPath(brush, path);
            if (focus || emphasized && tinted)
            {
                Color outline = primary ? DesktopTheme.Text : tint ?? Accent;
                if (!focus)
                    outline = Blend(Background, outline, 60);
                using var pen = new Pen(outline, focusStroke);
                graphics.DrawPath(pen, path);
            }
        }

        Color ink = primary ? AccentInk : !Enabled ? Dimmed
            : tint is Color glyphColor ? (highlighted ? glyphColor : Blend(Muted, glyphColor, 72))
            : highlighted ? DesktopTheme.Text : Muted;
        int labelWidth = iconOnly ? 0 : TextRenderer.MeasureText(Text, Font, Size.Empty, LabelFlags).Width;
        int gap = iconOnly ? 0 : iconGap;
        int glyphSize = iconOnly ? Math.Min(iconSize, Math.Min(face.Width, face.Height)) : iconSize;
        int left = face.Left + (face.Width - glyphSize - gap - labelWidth) / 2;
        int top = face.Top + (face.Height - glyphSize) / 2;
        ActionGlyphs.Draw(graphics, Icon, new Point(left, top), glyphSize, ink);
        if (!iconOnly)
        {
            var label = new Rectangle(left + iconSize + gap, face.Top, labelWidth, face.Height);
            TextRenderer.DrawText(graphics, Text, Font, label, ink, LabelFlags);
        }
    }

    private static Color Blend(Color background, Color foreground, int amount) => Color.FromArgb(
        (background.R * (100 - amount) + foreground.R * amount) / 100,
        (background.G * (100 - amount) + foreground.G * amount) / 100,
        (background.B * (100 - amount) + foreground.B * amount) / 100);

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
