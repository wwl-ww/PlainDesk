using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;

namespace PlainDesk;

internal sealed class MemoPreview : Button
{
    private const int MaxLines = 3;
    private readonly int inset;
    private readonly ContentLayout layout;

    public sealed record ContentLayout(PreviewLine[] Lines, int LineHeight, bool IsTruncated)
    {
        public int Height => Lines.Length * LineHeight;
    }

    public readonly record struct PreviewLine(string Text, Font Font);

    public MemoPreview(string content, ContentLayout layout, int inset)
    {
        Text = content;
        this.layout = layout;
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

    public static ContentLayout Measure(Graphics graphics, string content, int width, int leading, Font mono, Font reading)
    {
        graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        int lineHeight = (int)Math.Ceiling(Math.Max(mono.GetHeight(graphics), reading.GetHeight(graphics))) + leading;
        var lines = new List<PreviewLine>(MaxLines);
        using var reader = new StringReader(content);

        while (reader.ReadLine() is string remaining)
        {
            Font font = DesktopTheme.HasCjkText(remaining) ? reading : mono;
            using var format = CreateFormat(graphics, font);
            do
            {
                if (lines.Count == MaxLines)
                    return new ContentLayout(lines.ToArray(), lineHeight, true);

                graphics.MeasureString(remaining, font, new SizeF(width, lineHeight), format, out int count, out _);
                if (count > 0 && count < remaining.Length && char.IsLowSurrogate(remaining[count]))
                    count--;
                if (count == 0 && remaining.Length > 0)
                    count = StringInfo.GetNextTextElementLength(remaining);

                lines.Add(new PreviewLine(remaining[..count], font));
                remaining = remaining[count..];
            }
            while (remaining.Length != 0);
        }

        return new ContentLayout(lines.ToArray(), lineHeight, false);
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

        int width = Math.Max(1, Width - 2 * inset);
        e.Graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        float top = Math.Max(0, (Height - layout.Height) / 2f);
        using var brush = new SolidBrush(DesktopTheme.Text);
        for (int i = 0; i < layout.Lines.Length; i++)
        {
            PreviewLine line = layout.Lines[i];
            string text = layout.IsTruncated && i == layout.Lines.Length - 1
                ? line.Text.TrimEnd() + "…"
                : line.Text;
            using var format = CreateFormat(e.Graphics, line.Font);
            format.FormatFlags |= StringFormatFlags.NoWrap;
            format.LineAlignment = StringAlignment.Center;
            format.Trimming = StringTrimming.EllipsisCharacter;
            var area = new RectangleF(inset, top + i * layout.LineHeight, width, layout.LineHeight);
            e.Graphics.DrawString(text, line.Font, brush, area, format);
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

    private static StringFormat CreateFormat(Graphics graphics, Font font)
    {
        var format = new StringFormat
        {
            FormatFlags = StringFormatFlags.LineLimit | StringFormatFlags.MeasureTrailingSpaces,
            Trimming = StringTrimming.None
        };
        using var tabMeasure = StringFormat.GenericTypographic;
        tabMeasure.FormatFlags |= StringFormatFlags.MeasureTrailingSpaces;
        float tab = Math.Max(1, graphics.MeasureString("    ", font, PointF.Empty, tabMeasure).Width);
        format.SetTabStops(0, [tab]);
        return format;
    }
}
