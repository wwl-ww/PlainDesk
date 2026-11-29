using System.Drawing.Drawing2D;

namespace PlainDesk;

internal sealed class MemoPreview : Button
{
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
        e.Graphics.Clear(DesktopTheme.Background);
        bool focus = Focused && ShowFocusCues;
        bool hover = ClientRectangle.Contains(PointToClient(Cursor.Position));
        if (focus || hover)
        {
            var bounds = Rectangle.Inflate(ClientRectangle, -1, -1);
            if (bounds.Width > 0 && bounds.Height > 0)
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using var path = DesktopTheme.RoundedRectangle(bounds, Math.Max(1, inset / 2));
                using var background = new SolidBrush(DesktopTheme.Hover);
                e.Graphics.FillPath(background, path);
                if (focus)
                {
                    using var outline = new Pen(DesktopTheme.Accent, 2);
                    e.Graphics.DrawPath(outline, path);
                }
            }
        }

        int lineHeight = LineHeight(e.Graphics, Font);
        int width = Math.Max(1, Width - 2 * inset);
        int lines = MeasureLines(e.Graphics, Font, Text, width, lineHeight);
        int height = lines * lineHeight;
        var textArea = new RectangleF(inset, Math.Max(0, (Height - height) / 2), width, height);
        using var format = CreateFormat();
        using var brush = new SolidBrush(DesktopTheme.Text);
        e.Graphics.DrawString(Text, Font, brush, textArea, format);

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
