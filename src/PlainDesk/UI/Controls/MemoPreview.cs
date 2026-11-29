using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.Text;

namespace PlainDesk;

internal sealed class MemoPreview : Button
{
    private const int MaxLines = 1;
    private readonly int inset;
    private ContentLayout layout;
    private bool emphasized;

    public sealed record ContentLayout(PreviewLine[] Lines, int LineHeight, bool IsTruncated)
    {
        public int Height => Lines.Length * LineHeight;
    }

    public readonly record struct PreviewLine(PreviewRun[] Runs, float Width);
    public readonly record struct PreviewRun(string Text, Font Font, float Left);

    public MemoPreview(string content, ContentLayout layout, int inset, string action)
    {
        Text = content;
        this.layout = layout;
        this.inset = inset;
        string firstLine = content.Split(['\r', '\n'], 2, StringSplitOptions.None)[0].Trim();
        var textElements = new StringInfo(firstLine);
        if (textElements.LengthInTextElements > 48)
            firstLine = textElements.SubstringByTextElements(0, 48) + "…";
        AccessibleName = firstLine.Length > 0 ? $"{action}，{firstLine}" : action;
        UseMnemonic = false;
        FlatStyle = FlatStyle.Flat;
        Cursor = Cursors.Hand;
        SetStyle(ControlStyles.OptimizedDoubleBuffer, true);
    }

    public void ApplyAppearance(Memo entry, ContentLayout updatedLayout)
    {
        layout = updatedLayout;
        ForeColor = DesktopTheme.MemoInk(entry.Color);
        emphasized = entry.Emphasized;
        Invalidate();
    }

    public static ContentLayout Measure(Graphics graphics, string content, int width, int leading, Font mono, Font reading)
    {
        graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        int lineHeight = (int)Math.Ceiling(Math.Max(mono.GetHeight(graphics), reading.GetHeight(graphics))) + leading;
        var lines = new List<PreviewLine>(MaxLines);
        using var reader = new StringReader(content);

        while (reader.ReadLine() is string paragraph)
        {
            if (lines.Count == MaxLines)
                return new ContentLayout(lines.ToArray(), lineHeight, true);

            var runs = new List<PreviewRun>();
            float left = 0;
            foreach ((string segment, Font font) in SplitByFont(paragraph, mono, reading))
            {
                using var format = CreateFormat(graphics, font);
                string remaining = segment;
                while (remaining.Length != 0)
                {
                    if (lines.Count == MaxLines)
                        return new ContentLayout(lines.ToArray(), lineHeight, true);

                    float available = Math.Max(1, width - left);
                    SizeF size = graphics.MeasureString(remaining, font, new SizeF(available, lineHeight),
                        format, out int count, out _);
                    if (count > 0 && count < remaining.Length && char.IsLowSurrogate(remaining[count]))
                        count--;
                    if (count == 0 && runs.Count > 0)
                    {
                        FinishLine();
                        continue;
                    }

                    if (count == 0)
                        count = StringInfo.GetNextTextElementLength(remaining);

                    string text = remaining[..count];
                    runs.Add(new PreviewRun(text, font, left));
                    left += count == remaining.Length
                        ? size.Width
                        : graphics.MeasureString(text, font, PointF.Empty, format).Width;
                    remaining = remaining[count..];
                    if (remaining.Length != 0)
                        FinishLine();
                }
            }
            FinishLine();

            void FinishLine()
            {
                lines.Add(new PreviewLine(runs.ToArray(), left));
                runs.Clear();
                left = 0;
            }
        }

        return new ContentLayout(lines.ToArray(), lineHeight, false);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(DesktopTheme.Background);
        bool focus = Focused;
        bool hover = ClientRectangle.Contains(PointToClient(Cursor.Position));
        if (focus || hover || emphasized)
        {
            var bounds = Rectangle.Inflate(ClientRectangle, -1, -1);
            if (bounds.Width > 0 && bounds.Height > 0)
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                if (focus || hover)
                {
                    using var path = DesktopTheme.RoundedRectangle(bounds, Math.Max(1, inset / 2));
                    using var background = new SolidBrush(DesktopTheme.Hover);
                    e.Graphics.FillPath(background, path);
                }
                if (focus || emphasized)
                {
                    int offset = Math.Max(2, inset / 3);
                    using var indicator = new Pen(focus ? DesktopTheme.Accent : ForeColor, offset / 2f);
                    e.Graphics.DrawLine(indicator, offset, offset + 2, offset, Height - offset - 2);
                }
            }
        }

        int width = Math.Max(1, Width - 2 * inset);
        e.Graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        float top = Math.Max(0, (Height - layout.Height) / 2f);
        using var brush = new SolidBrush(ForeColor);
        for (int i = 0; i < layout.Lines.Length; i++)
        {
            PreviewLine line = layout.Lines[i];
            float y = top + i * layout.LineHeight;
            bool truncated = layout.IsTruncated && i == layout.Lines.Length - 1;
            float textWidth = width;
            if (truncated)
            {
                Font ellipsisFont = line.Runs.LastOrDefault().Font ?? Font;
                using var format = CreatePaintFormat(e.Graphics, ellipsisFont);
                float ellipsis = (float)Math.Ceiling(e.Graphics.MeasureString("…", ellipsisFont, PointF.Empty, format).Width) + 1;
                textWidth = Math.Max(0, width - ellipsis);
                float end = Math.Min(line.Width, textWidth);
                var area = new RectangleF(inset + end, y, width - end, layout.LineHeight);
                e.Graphics.DrawString("…", ellipsisFont, brush, area, format);
            }

            foreach (PreviewRun run in line.Runs)
            {
                if (run.Left >= textWidth)
                    break;
                using var format = CreatePaintFormat(e.Graphics, run.Font);
                var area = new RectangleF(inset + run.Left, y, textWidth - run.Left, layout.LineHeight);
                e.Graphics.DrawString(run.Text, run.Font, brush, area, format);
            }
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
        var format = new StringFormat(StringFormatFlags.FitBlackBox | StringFormatFlags.LineLimit
            | StringFormatFlags.MeasureTrailingSpaces)
        {
            Alignment = StringAlignment.Near,
            Trimming = StringTrimming.None
        };
        using var tabMeasure = new StringFormat(StringFormatFlags.FitBlackBox | StringFormatFlags.MeasureTrailingSpaces);
        float tab = Math.Max(1, graphics.MeasureString("    ", font, PointF.Empty, tabMeasure).Width);
        format.SetTabStops(0, [tab]);
        return format;
    }

    private static StringFormat CreatePaintFormat(Graphics graphics, Font font)
    {
        var format = CreateFormat(graphics, font);
        format.FormatFlags |= StringFormatFlags.NoWrap;
        format.LineAlignment = StringAlignment.Center;
        format.Trimming = StringTrimming.Character;
        return format;
    }

    private static IEnumerable<(string Text, Font Font)> SplitByFont(string text, Font mono, Font reading)
    {
        int start = 0;
        int index = 0;
        Font font = mono;
        foreach (Rune rune in text.EnumerateRunes())
        {
            Font next = DesktopTheme.IsCjk(rune.Value) ? reading : mono;
            if (Rune.GetUnicodeCategory(rune) is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark)
                next = font;
            if (next != font && index > start)
            {
                yield return (text[start..index], font);
                start = index;
            }
            font = next;
            index += rune.Utf16SequenceLength;
        }
        if (index > start)
            yield return (text[start..], font);
    }
}
