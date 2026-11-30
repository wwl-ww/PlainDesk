using System.Drawing.Drawing2D;
using static PlainDesk.DesktopTheme;

namespace PlainDesk;

internal sealed class WorkspaceToggle : CheckBox
{
    private const TextFormatFlags LabelFlags = TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix |
        TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter;

    public WorkspaceToggle()
    {
        AutoSize = false;
        UseMnemonic = false;
        Cursor = Cursors.Hand;
        SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
    }

    private int D(int value) => (value * DeviceDpi + 48) / 96;

    internal void FitWidth()
    {
        if (!IsHandleCreated)
            return;
        using Graphics graphics = CreateGraphics();
        Width = D(57) + TextRenderer.MeasureText(graphics, Text, Font, Size.Empty, LabelFlags).Width;
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        FitWidth();
    }

    protected override void OnFontChanged(EventArgs e)
    {
        base.OnFontChanged(e);
        FitWidth();
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        FitWidth();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(BackColor);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        var track = new Rectangle(D(4), (Height - D(18)) / 2, D(33), D(18));
        using var shape = RoundedRectangle(track, D(9));
        using var fill = new SolidBrush(Checked ? Accent : Divider);
        e.Graphics.FillPath(fill, shape);
        if (Focused)
        {
            using var outline = new Pen(DesktopTheme.Text, D(1));
            e.Graphics.DrawPath(outline, shape);
        }
        int knob = D(12);
        using var knobInk = new SolidBrush(Checked ? AccentInk : DesktopTheme.Text);
        e.Graphics.FillEllipse(knobInk, Checked ? track.Right - knob - D(3) : track.Left + D(3),
            track.Top + (track.Height - knob) / 2, knob, knob);
        TextRenderer.DrawText(e.Graphics, Text, Font, new Rectangle(D(46), 0, Math.Max(0, Width - D(46)), Height),
            DesktopTheme.Text, LabelFlags);
    }

    protected override void OnCheckedChanged(EventArgs e)
    {
        base.OnCheckedChanged(e);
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

internal sealed class WorkspacePartitionButton : Button
{
    private const TextFormatFlags LabelFlags = TextFormatFlags.SingleLine | TextFormatFlags.NoPadding |
        TextFormatFlags.NoPrefix | TextFormatFlags.VerticalCenter;
    private readonly ActionIcon icon;
    private readonly bool iconOnly;
    private readonly Color? tint;

    public WorkspacePartitionButton(string label, ActionIcon icon, bool iconOnly, Color? tint)
    {
        this.icon = icon;
        this.iconOnly = iconOnly;
        this.tint = tint;
        Text = label;
        AccessibleName = label;
        FlatStyle = FlatStyle.Flat;
        UseMnemonic = false;
        Dock = DockStyle.Fill;
        Cursor = Cursors.Hand;
        SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
    }

    private int D(int value) => (value * DeviceDpi + 48) / 96;

    protected override void OnPaint(PaintEventArgs e)
    {
        Color canvas = Parent?.BackColor ?? Background;
        e.Graphics.Clear(canvas);
        Rectangle face = Rectangle.Inflate(ClientRectangle, -1, -1);
        if (face.Width <= 0 || face.Height <= 0)
            return;

        bool hover = Enabled && ClientRectangle.Contains(PointToClient(Cursor.Position));
        bool pressed = hover && Capture && (Control.MouseButtons & MouseButtons.Left) != 0;
        Color fill = !Enabled ? canvas : pressed ? Divider : hover ? Hover : canvas == Surface ? Background : Surface;
        Color ink = Enabled ? tint ?? DesktopTheme.Text : Dimmed;
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var shape = RoundedRectangle(face, D(6));
        using var brush = new SolidBrush(fill);
        e.Graphics.FillPath(brush, shape);
        if (Focused)
        {
            using var outline = new Pen(AccentHover, D(1));
            e.Graphics.DrawPath(outline, shape);
        }

        int glyphSize = Math.Min(D(18), Math.Min(face.Width, face.Height));
        int labelWidth = iconOnly ? 0 : TextRenderer.MeasureText(e.Graphics, Text, Font, Size.Empty, LabelFlags).Width;
        int gap = iconOnly ? 0 : D(7);
        if (labelWidth + glyphSize + gap + D(10) > face.Width)
            glyphSize = gap = 0;
        int left = face.Left + Math.Max(D(2), (face.Width - glyphSize - gap - labelWidth) / 2);
        if (glyphSize > 0)
            ActionGlyphs.Draw(e.Graphics, icon, new Point(left, face.Top + (face.Height - glyphSize) / 2), glyphSize, ink);
        if (!iconOnly)
        {
            int labelLeft = left + glyphSize + gap;
            var labelBounds = new Rectangle(labelLeft, face.Top, Math.Max(0, face.Right - labelLeft), face.Height);
            TextRenderer.DrawText(e.Graphics, Text, Font, labelBounds, ink, LabelFlags | TextFormatFlags.EndEllipsis);
        }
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

internal sealed class WorkspaceRatioSlider : Control
{
    private int value = 100;

    public WorkspaceRatioSlider()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
            ControlStyles.Selectable, true);
        TabStop = true;
        Cursor = Cursors.Hand;
        AccessibleRole = AccessibleRole.Slider;
        AccessibleDescription = "当前占比 100%";
    }

    public int Value => value;
    public event EventHandler? ValueChanged;

    public void SetValue(int selection)
    {
        selection = Math.Clamp(selection, 0, 100);
        if (value == selection)
            return;
        value = selection;
        AccessibleDescription = $"当前占比 {value}%";
        Invalidate();
    }

    private int D(int unit) => (unit * DeviceDpi + 48) / 96;

    private int Travel => Math.Max(1, Width - D(16));

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(BackColor);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        int start = D(8);
        int end = start + Travel;
        int position = start + (int)Math.Round(Travel * value / 100.0);
        int y = Height / 2;
        using var empty = new Pen(Divider, D(4)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        using var filled = new Pen(Enabled ? Accent : Divider, D(4)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        e.Graphics.DrawLine(empty, start, y, end, y);
        if (position > start)
            e.Graphics.DrawLine(filled, start, y, position, y);
        if (!Enabled)
            return;

        int radius = D(6);
        using var thumb = new SolidBrush(DesktopTheme.Text);
        e.Graphics.FillEllipse(thumb, position - radius, y - radius, radius * 2, radius * 2);
        if (Focused)
        {
            using var outline = new Pen(Accent, D(2));
            int focusRadius = radius + D(2);
            e.Graphics.DrawEllipse(outline, position - focusRadius, y - focusRadius, 2 * focusRadius, 2 * focusRadius);
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Left)
        {
            Focus();
            Capture = true;
            MoveTo(e.X);
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (Capture)
            MoveTo(e.X);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button == MouseButtons.Left)
            Capture = false;
    }

    private void MoveTo(int x) => ChangeValue((int)Math.Round((x - D(8)) * 100.0 / Travel));

    private void ChangeValue(int next)
    {
        int previous = value;
        SetValue(next);
        if (value != previous)
            ValueChanged?.Invoke(this, EventArgs.Empty);
    }

    private static bool IsAdjustmentKey(Keys key) => key is Keys.Left or Keys.Right or Keys.Up or Keys.Down or Keys.Home or Keys.End;

    protected override bool IsInputKey(Keys keyData) => IsAdjustmentKey(keyData & Keys.KeyCode) || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!IsAdjustmentKey(e.KeyCode))
            return;
        int step = e.Shift ? 5 : 1;
        int next = e.KeyCode switch
        {
            Keys.Home => 0,
            Keys.End => 100,
            Keys.Left or Keys.Down => value - step,
            _ => value + step
        };
        ChangeValue(next);
        e.Handled = true;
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
