using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace PlainDesk;

internal sealed class PromptCaption : Label
{
    private const string Brand = "PlainDesk";
    private readonly string mode;
    private readonly Font modeFont;
    private readonly int padding;

    public PromptCaption(string mode, Font brandFont, Font modeFont, int padding)
    {
        this.mode = mode;
        this.modeFont = modeFont;
        this.padding = padding;
        Text = mode.Length == 0 ? Brand : $"{Brand} {mode}";
        Font = brandFont;
        SetStyle(ControlStyles.OptimizedDoubleBuffer, true);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics graphics = e.Graphics;
        graphics.Clear(DesktopTheme.Background);

        using var format = StringFormat.GenericTypographic;
        format.Alignment = StringAlignment.Center;
        format.LineAlignment = StringAlignment.Center;
        format.FormatFlags |= StringFormatFlags.NoWrap;
        format.Trimming = StringTrimming.EllipsisCharacter;
        int height = Math.Min(Height, Font.Height + padding);
        int top = (Height - height) / 2;
        int point = Math.Max(1, height / 4);
        int brandWidth = Math.Min(Width - point, (int)Math.Ceiling(graphics.MeasureString(Brand, Font, PointF.Empty, format).Width) + 2 * padding);
        if (brandWidth <= 0)
            return;

        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        if (mode.Length > 0)
        {
            int modeLeft = brandWidth + point;
            int modeWidth = Math.Min(Width - modeLeft - point,
                (int)Math.Ceiling(graphics.MeasureString(mode, modeFont, PointF.Empty, format).Width) + 2 * padding);
            if (modeWidth > padding)
            {
                FillSegment(graphics, brandWidth, top, modeWidth + point, height, point, DesktopTheme.Surface);
                using var modeInk = new SolidBrush(DesktopTheme.Text);
                graphics.DrawString(mode, modeFont, modeInk, new RectangleF(modeLeft, top, modeWidth, height), format);
            }
        }

        FillSegment(graphics, 0, top, brandWidth, height, point, DesktopTheme.PromptGold);
        using var brandInk = new SolidBrush(DesktopTheme.AccentInk);
        graphics.DrawString(Brand, Font, brandInk, new RectangleF(0, top, brandWidth, height), format);
    }

    private static void FillSegment(Graphics graphics, int left, int top, int width, int height, int point, Color color)
    {
        using var brush = new SolidBrush(color);
        Point[] outline =
        [
            new Point(left, top),
            new Point(left + width, top),
            new Point(left + width + point, top + height / 2),
            new Point(left + width, top + height),
            new Point(left, top + height)
        ];
        graphics.FillPolygon(brush, outline);
    }
}
