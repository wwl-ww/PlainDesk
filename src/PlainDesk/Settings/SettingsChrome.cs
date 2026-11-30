using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using static PlainDesk.DesktopTheme;

namespace PlainDesk;

internal static class SettingsChrome
{
    private const int CaptionColor = 35;
    private const int CaptionTextColor = 36;

    public static int Scale(Control control, int value) => (value * control.DeviceDpi + 48) / 96;

    public static Label Label(string text, Color ink) => new()
    {
        Text = text, ForeColor = ink, UseMnemonic = false, TextAlign = ContentAlignment.MiddleLeft
    };

    public static Font Heading(float size) => new("Microsoft YaHei UI", size, FontStyle.Bold);

    public static void ApplyWindowFrame(Form window)
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000) || SystemInformation.HighContrast)
            return;
        int caption = ColorTranslator.ToWin32(AccentInk);
        int ink = ColorTranslator.ToWin32(DesktopTheme.Text);
        _ = DwmSetWindowAttribute(window.Handle, CaptionColor, ref caption, sizeof(int));
        _ = DwmSetWindowAttribute(window.Handle, CaptionTextColor, ref ink, sizeof(int));
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);

    public static void FitWindow(Form window, Rectangle area, Size preferred, Size minimum)
    {
        int gap = Scale(window, 20);
        int width = Math.Max(1, Math.Min(Scale(window, preferred.Width), area.Width - gap * 2));
        int height = Math.Max(1, Math.Min(Scale(window, preferred.Height), area.Height - gap * 2));
        window.MinimumSize = new Size(Math.Min(width, Scale(window, minimum.Width)), Math.Min(height, Scale(window, minimum.Height)));
        window.Bounds = new Rectangle(area.Left + (area.Width - width) / 2, area.Top + (area.Height - height) / 2, width, height);
    }

    public static void Fill(Graphics graphics, Rectangle bounds, int radius, Color color)
    {
        if (bounds.Width <= 1 || bounds.Height <= 1)
            return;
        using var path = RoundedRectangle(bounds, radius);
        using var brush = new SolidBrush(color);
        graphics.FillPath(brush, path);
    }

    public static void Rule(Graphics graphics, Point from, Point to)
    {
        using var pen = new Pen(Divider);
        graphics.DrawLine(pen, from, to);
    }

    public static void DrawChevron(Graphics graphics, Point center, int size, Color ink, bool up = false)
    {
        int direction = up ? -1 : 1;
        using var pen = new Pen(ink, Math.Max(1, size / 4f)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        graphics.DrawLines(pen, new Point[] { new(center.X - size, center.Y - direction * size / 2),
            new(center.X, center.Y + direction * size / 2), new(center.X + size, center.Y - direction * size / 2) });
    }
}

internal sealed class SettingsComboBox : ComboBox
{
    private const TextFormatFlags ItemFlags = TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix |
        TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis;

    public SettingsComboBox()
    {
        DropDownStyle = ComboBoxStyle.DropDownList;
        DrawMode = DrawMode.OwnerDrawFixed;
        FlatStyle = FlatStyle.Flat;
        BackColor = AccentInk;
        ForeColor = DesktopTheme.Text;
        IntegralHeight = false;
        MaxDropDownItems = 9;
        Cursor = Cursors.Hand;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.ResizeRedraw, true);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics graphics = e.Graphics;
        graphics.Clear(Parent?.BackColor ?? Surface);
        if (Width <= 2 || Height <= 2)
            return;
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        var bounds = Rectangle.Inflate(ClientRectangle, -1, -1);
        bool pointed = ClientRectangle.Contains(PointToClient(Cursor.Position));
        using var shape = RoundedRectangle(bounds, D(6));
        using var fill = new SolidBrush(pointed || DroppedDown ? Background : BackColor);
        graphics.FillPath(fill, shape);
        using var outline = new Pen(Focused || DroppedDown ? AccentHover : Divider);
        graphics.DrawPath(outline, shape);
        int center = bounds.Right - D(15);
        SettingsChrome.DrawChevron(graphics, new Point(center, bounds.Height / 2), D(4), Muted, up: DroppedDown);
        var label = new Rectangle(D(9), 0, Math.Max(1, center - D(20)), Height);
        TextRenderer.DrawText(graphics, GetItemText(SelectedItem), Font, label, Enabled ? ForeColor : Dimmed, ItemFlags);
    }

    protected override void OnDrawItem(DrawItemEventArgs e)
    {
        if (e.Bounds.IsEmpty)
            return;
        bool field = (e.State & DrawItemState.ComboBoxEdit) != 0;
        bool selected = (e.State & DrawItemState.Selected) != 0;
        using var fill = new SolidBrush(!field && selected ? Hover : BackColor);
        e.Graphics.FillRectangle(fill, e.Bounds);
        if (e.Index >= 0 && e.Index < Items.Count)
        {
            int inset = D(7);
            var bounds = new Rectangle(e.Bounds.Left + inset, e.Bounds.Top, Math.Max(1, e.Bounds.Width - inset * 2), e.Bounds.Height);
            TextRenderer.DrawText(e.Graphics, GetItemText(Items[e.Index]), Font, bounds, Enabled ? ForeColor : Dimmed, ItemFlags);
        }
        if (Focused && field)
            ControlPaint.DrawBorder(e.Graphics, e.Bounds, AccentHover, ButtonBorderStyle.Solid);
    }

    protected override void OnFontChanged(EventArgs e)
    {
        base.OnFontChanged(e);
        ItemHeight = Font.Height + D(9);
    }

    private int D(int value) => SettingsChrome.Scale(this, value);

    protected override void OnSelectedIndexChanged(EventArgs e) { base.OnSelectedIndexChanged(e); Invalidate(); }
    protected override void OnDropDown(EventArgs e) { base.OnDropDown(e); Invalidate(); }
    protected override void OnDropDownClosed(EventArgs e) { base.OnDropDownClosed(e); Invalidate(); }
    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); Invalidate(); }
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
}

internal sealed class SettingsNumberInput : NumericUpDown
{
    public SettingsNumberInput()
    {
        BorderStyle = BorderStyle.None;
        BackColor = AccentInk;
        ForeColor = DesktopTheme.Text;
        TextAlign = HorizontalAlignment.Center;
        Width = 92;
        Control buttons = Controls.Cast<Control>().Single(control => control is not TextBox);
        buttons.Paint += DrawButtons;
        buttons.MouseEnter += (_, _) => buttons.Invalidate();
        buttons.MouseLeave += (_, _) => buttons.Invalidate();
    }

    private static void DrawButtons(object? sender, PaintEventArgs e)
    {
        var buttons = (Control)sender!;
        Graphics graphics = e.Graphics;
        graphics.Clear(Background);
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        int middle = buttons.Height / 2;
        int x = buttons.Width / 2;
        bool pointed = buttons.ClientRectangle.Contains(buttons.PointToClient(Cursor.Position));
        Color ink = !buttons.Enabled ? Dimmed : pointed ? AccentHover : Muted;
        int size = Math.Max(2, SettingsChrome.Scale(buttons, 3));
        SettingsChrome.Rule(graphics, new Point(0, middle), new Point(buttons.Width, middle));
        SettingsChrome.DrawChevron(graphics, new Point(x, middle / 2), size, ink, up: true);
        SettingsChrome.DrawChevron(graphics, new Point(x, (middle + buttons.Height) / 2), size, ink);
    }
}

internal sealed class SettingsButton : Button
{
    private const TextFormatFlags LabelFlags = TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix |
        TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis;
    private readonly ActionIcon icon;
    private readonly bool prominent;
    private readonly bool navigation;
    private bool selected;

    public SettingsButton(string label, ActionIcon icon, bool prominent = false, bool navigation = false)
    {
        this.icon = icon;
        this.prominent = prominent;
        this.navigation = navigation;
        Text = AccessibleName = label;
        Cursor = Cursors.Hand;
        UseMnemonic = false;
        FlatStyle = FlatStyle.Flat;
        TabStop = true;
        SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
    }

    public void SetSelected(bool value)
    {
        selected = value;
        AccessibleDescription = value ? "当前设置页面" : null;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics graphics = e.Graphics;
        Color baseColor = Parent?.BackColor ?? Background;
        graphics.Clear(baseColor);
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        var face = Rectangle.Inflate(ClientRectangle, -D(1), -D(1));
        if (face.Width < D(8) || face.Height < D(8))
            return;
        bool hovered = Enabled && ClientRectangle.Contains(PointToClient(Cursor.Position));
        bool pressed = hovered && Capture && (Control.MouseButtons & MouseButtons.Left) != 0;
        Color fill = Enabled
            ? prominent ? (pressed ? Warning : PromptGold)
                : selected || pressed ? Surface : hovered ? Hover : baseColor
            : Surface;
        Color ink = !Enabled ? Dimmed : prominent ? AccentInk : selected ? PromptGold : DesktopTheme.Text;
        SettingsChrome.Fill(graphics, face, D(7), fill);
        if (Focused || navigation && selected)
        {
            using var pen = new Pen(Focused ? AccentHover : Divider, D(1));
            using var shape = RoundedRectangle(face, D(7));
            graphics.DrawPath(pen, shape);
        }
        int glyphSize = D(16);
        int gap = D(8);
        int width = TextRenderer.MeasureText(graphics, Text, Font, Size.Empty, LabelFlags & ~TextFormatFlags.EndEllipsis).Width;
        int left = navigation ? face.Left + D(12) : face.Left + Math.Max(D(8), (face.Width - width - gap - glyphSize) / 2);
        ActionGlyphs.Draw(graphics, icon, new Point(left, face.Top + (face.Height - glyphSize) / 2), glyphSize, ink);
        int textLeft = left + glyphSize + gap;
        var bounds = new Rectangle(textLeft, face.Top, Math.Max(1, face.Right - textLeft - D(5)), face.Height);
        TextRenderer.DrawText(graphics, Text, Font, bounds, ink, LabelFlags);
    }

    private int D(int value) => SettingsChrome.Scale(this, value);

    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); Invalidate(); }
    protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); Invalidate(); }
    protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); Invalidate(); }
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
}
