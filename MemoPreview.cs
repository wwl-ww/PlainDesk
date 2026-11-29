using System.Drawing.Drawing2D;
using System.Globalization;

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
        string firstLine = content.Split(['\r', '\n'], 2, StringSplitOptions.None)[0].Trim();
        var textElements = new StringInfo(firstLine);
        if (textElements.LengthInTextElements > 48)
            firstLine = textElements.SubstringByTextElements(0, 48) + "…";
        AccessibleName = firstLine.Length > 0 ? $"复制备忘，{firstLine}" : "复制备忘";
        UseMnemonic = false;
        FlatStyle = FlatStyle.Flat;
        Cursor = Cursors.Hand;
        SetStyle(ControlStyles.OptimizedDoubleBuffer, true);
    }

    public static int LineHeight(Graphics graphics, Font font) => (int)Math.Ceiling(font.GetHeight(graphics));

    public static int MeasureLines(Graphics graphics, Font font, string content, int width, int lineHeight)
    {
        using var format = CreateFormat(graphics, font);
        return MeasureLines(graphics, font, content, width, lineHeight, format);
    }

    private static int MeasureLines(Graphics graphics, Font font, string content, int width, int lineHeight, StringFormat format)
    {
        graphics.MeasureString(content, font, new SizeF(width, MaxLines * lineHeight), format, out _, out int lines);
        return Math.Clamp(lines, 1, MaxLines);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(DesktopTheme.Background);
        bool focus = Focused;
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
                    int offset = Math.Max(2, inset / 3);
                    using var indicator = new Pen(DesktopTheme.Accent, offset / 2f);
                    e.Graphics.DrawLine(indicator, offset, offset + 2, offset, Height - offset - 2);
                }
            }
        }

        int lineHeight = LineHeight(e.Graphics, Font);
        int width = Math.Max(1, Width - 2 * inset);
        using var format = CreateFormat(e.Graphics, Font);
        int lines = MeasureLines(e.Graphics, Font, Text, width, lineHeight, format);
        int height = lines * lineHeight;
        var textArea = new RectangleF(inset, Math.Max(0, (Height - height) / 2), width, height);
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

    private static StringFormat CreateFormat(Graphics graphics, Font font)
    {
        var format = new StringFormat
        {
            FormatFlags = StringFormatFlags.LineLimit | StringFormatFlags.MeasureTrailingSpaces,
            Trimming = StringTrimming.EllipsisCharacter
        };
        using var tabMeasure = StringFormat.GenericTypographic;
        float tab = Math.Max(1, graphics.MeasureString("0000", font, PointF.Empty, tabMeasure).Width);
        format.SetTabStops(0, [tab]);
        return format;
    }
}
