using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;

namespace PlainDesk;

internal sealed class MemoPreview : Button
{
    private readonly int inset;
    private MemoPreviewLayout layout;
    private bool emphasized;

    public MemoPreview(string content, MemoPreviewLayout layout, int inset, string action)
    {
        this.inset = inset;
        this.layout = layout;
        UpdateContent(content, layout, action);
        UseMnemonic = false;
        FlatStyle = FlatStyle.Flat;
        Cursor = Cursors.Hand;
        SetStyle(ControlStyles.OptimizedDoubleBuffer, true);
    }

    public void UpdateContent(string content, MemoPreviewLayout updatedLayout, string action)
    {
        if (Text == content && ReferenceEquals(layout, updatedLayout) && AccessibleName is not null)
            return;
        Text = content;
        layout = updatedLayout;
        string firstLine = content.Split(['\r', '\n'], 2, StringSplitOptions.None)[0].Trim();
        var textElements = new StringInfo(firstLine);
        if (textElements.LengthInTextElements > 48)
            firstLine = textElements.SubstringByTextElements(0, 48) + "…";
        AccessibleName = firstLine.Length > 0 ? $"{action}，{firstLine}" : action;
        Invalidate();
    }

    public void ApplyAppearance(Memo entry, MemoPreviewLayout updatedLayout)
    {
        layout = updatedLayout;
        ForeColor = DesktopTheme.MemoInk(entry.Color);
        emphasized = entry.Emphasized;
        Invalidate();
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

        if (layout.Line is not MemoPreviewLayout.PreviewLine line)
            return;

        int width = Math.Max(1, Width - 2 * inset);
        e.Graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        float top = Math.Max(0, (Height - layout.Height) / 2f);
        using var brush = new SolidBrush(ForeColor);
        float textWidth = width;
        if (layout.IsTruncated)
        {
            Font ellipsisFont = line.Runs.LastOrDefault().Font ?? Font;
            using var format = MemoPreviewLayout.CreatePaintFormat(e.Graphics, ellipsisFont);
            float ellipsis = (float)Math.Ceiling(e.Graphics.MeasureString("…", ellipsisFont, PointF.Empty, format).Width) + 1;
            textWidth = Math.Max(0, width - ellipsis);
            float end = Math.Min(line.Width, textWidth);
            var area = new RectangleF(inset + end, top, width - end, layout.LineHeight);
            e.Graphics.DrawString("…", ellipsisFont, brush, area, format);
        }

        foreach (MemoPreviewLayout.PreviewRun run in line.Runs)
        {
            if (run.Left >= textWidth)
                break;
            using var format = MemoPreviewLayout.CreatePaintFormat(e.Graphics, run.Font);
            var area = new RectangleF(inset + run.Left, top, textWidth - run.Left, layout.LineHeight);
            e.Graphics.DrawString(run.Text, run.Font, brush, area, format);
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
}
