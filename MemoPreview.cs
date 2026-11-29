namespace PlainDesk;

internal sealed class MemoPreview : Button
{
    private static readonly Color Hover = Color.FromArgb(67, 60, 88);
    private const int MaxLines = 3;
    private readonly int inset;

    public MemoPreview(string content, Font font, int inset)
    {
        Text = content;
        Font = font;
        this.inset = inset;
        AccessibleName = "复制备忘";
        AccessibleDescription = content;
        UseMnemonic = false;
        FlatStyle = FlatStyle.Flat;
        Cursor = Cursors.Hand;
        SetStyle(ControlStyles.OptimizedDoubleBuffer, true);
    }

    public static int LineHeight(Graphics graphics, Font font) => (int)Math.Ceiling(font.GetHeight(graphics));

    public static int MeasureLines(Graphics graphics, Font font, string content, int width, int lineHeight)
    {
        using var format = CreateFormat();
        graphics.MeasureString(content, font, new SizeF(width, MaxLines * lineHeight), format, out _, out int lines);
        return Math.Clamp(lines, 1, MaxLines);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Color background = ClientRectangle.Contains(PointToClient(Cursor.Position)) ? Hover : Parent!.BackColor;
        e.Graphics.Clear(background);

        int lineHeight = LineHeight(e.Graphics, Font);
        int width = Math.Max(1, Width - 2 * inset);
        int lines = MeasureLines(e.Graphics, Font, Text, width, lineHeight);
        int height = lines * lineHeight;
        var textArea = new RectangleF(inset, Math.Max(0, (Height - height) / 2), width, height);
        using var format = CreateFormat();
        using var brush = new SolidBrush(DesktopPanel.TextColor);
        e.Graphics.DrawString(Text, Font, brush, textArea, format);

        if (Focused && ShowFocusCues)
        {
            var focus = Rectangle.Inflate(ClientRectangle, -2, -2);
            ControlPaint.DrawFocusRectangle(e.Graphics, focus, DesktopPanel.TextColor, background);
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

    private static StringFormat CreateFormat() => new()
    {
        FormatFlags = StringFormatFlags.LineLimit | StringFormatFlags.MeasureTrailingSpaces,
        Trimming = StringTrimming.EllipsisCharacter
    };
}
