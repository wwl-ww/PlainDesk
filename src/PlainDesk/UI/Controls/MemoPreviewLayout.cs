using System.Drawing.Text;
using System.Globalization;
using System.Text;

namespace PlainDesk;

internal sealed record MemoPreviewLayout(MemoPreviewLayout.PreviewLine? Line, int LineHeight, bool IsTruncated)
{
    public readonly record struct PreviewLine(PreviewRun[] Runs, float Width);
    public readonly record struct PreviewRun(string Text, Font Font, float Left);

    public int Height => Line.HasValue ? LineHeight : 0;

    public static MemoPreviewLayout Measure(Graphics graphics, string content, int width, int leading, Font mono, Font reading)
    {
        graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        int lineHeight = (int)Math.Ceiling(Math.Max(mono.GetHeight(graphics), reading.GetHeight(graphics))) + leading;
        using var reader = new StringReader(content);
        if (reader.ReadLine() is not string paragraph)
            return new MemoPreviewLayout(null, lineHeight, false);

        var runs = new List<PreviewRun>();
        float left = 0;
        foreach ((string segment, Font font) in SplitByFont(paragraph, mono, reading))
        {
            using var format = CreateFormat(graphics, font);
            SizeF size = graphics.MeasureString(segment, font, new SizeF(Math.Max(1, width - left), lineHeight),
                format, out int count, out _);
            if (count > 0 && count < segment.Length && char.IsLowSurrogate(segment[count]))
                count--;
            if (count == 0 && runs.Count > 0)
                return Finish(truncated: true);

            if (count == 0)
                count = StringInfo.GetNextTextElementLength(segment);
            string text = segment[..count];
            runs.Add(new PreviewRun(text, font, left));
            left += count == segment.Length
                ? size.Width
                : graphics.MeasureString(text, font, PointF.Empty, format).Width;
            if (count < segment.Length)
                return Finish(truncated: true);
        }

        return Finish(reader.ReadLine() is not null);

        MemoPreviewLayout Finish(bool truncated) => new(new PreviewLine(runs.ToArray(), left), lineHeight, truncated);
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

    public static StringFormat CreatePaintFormat(Graphics graphics, Font font)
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
