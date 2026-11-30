using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace PlainDesk;

internal sealed class PromptCaption : Label
{
    private const string Brand = "PlainDesk";
    private readonly string mode;
    private readonly string? branch;
    private readonly Font modeFont;
    private readonly int padding;
    private readonly Action<Control, Point>? openBranches;
    private Rectangle branchBounds;
    private bool branchHovered;
    private bool branchPressed;

    public PromptCaption(string mode, Font brandFont, Font modeFont, int padding, string? branch = null,
        Action<Control, Point>? openBranches = null)
    {
        this.mode = mode;
        this.modeFont = modeFont;
        this.padding = padding;
        this.branch = branch;
        this.openBranches = branch is not null ? openBranches : null;
        Text = mode.Length == 0 ? Brand : $"{Brand} {mode}";
        if (branch is not null)
            Text = $"{Text} {branch}";
        Font = brandFont;
        SetStyle(ControlStyles.OptimizedDoubleBuffer, true);
        if (this.openBranches is not null)
        {
            SetStyle(ControlStyles.Selectable, true);
            TabStop = true;
            AccessibleName = $"切换分支，当前是 {branch}";
            AccessibleRole = AccessibleRole.PushButton;
        }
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
        if (branch is not null)
        {
            PaintBranches(graphics, format, top, height, point, branch);
            return;
        }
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

    private void PaintBranches(Graphics graphics, StringFormat format, int top, int height, int point, string branchName)
    {
        branchBounds = Rectangle.Empty;
        int available = Width - point;
        if (available <= 0 || height <= 0)
            return;

        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        int brandDesired = Measure(Brand, Font) + 2 * padding;
        int modeDesired = Measure(mode, modeFont) + 2 * padding;
        int branchDesired = Measure(branchName, modeFont) + 3 * padding;
        int modeMinimum = Math.Min(modeDesired, 2 * padding);
        int branchMinimum = Math.Min(branchDesired, 3 * padding);
        int brandWidth = Math.Min(brandDesired, Math.Clamp(available - modeMinimum - branchMinimum, 0, available));
        int remaining = available - brandWidth;
        int branchWidth = Math.Min(branchDesired, Math.Max(0, remaining - modeMinimum));
        int modeWidth = Math.Min(modeDesired, remaining - branchWidth);
        int branchLeft = brandWidth + modeWidth;

        if (branchWidth > 0)
        {
            bool pointed = branchHovered || Focused;
            FillSegment(graphics, branchLeft, top, branchWidth, height, point,
                pointed ? DesktopTheme.Divider : DesktopTheme.Hover);
            branchBounds = new Rectangle(branchLeft + point, top, branchWidth, height);
            int caretSpace = Math.Min(padding + 4, branchWidth / 2);
            DrawText(branchName, modeFont, branchBounds.Left, branchWidth - caretSpace, DesktopTheme.Text);
            int caret = Math.Max(2, padding / 3);
            if (caretSpace >= caret * 2)
                SettingsChrome.DrawChevron(graphics, new Point(branchBounds.Right - caretSpace / 2, top + height / 2),
                    caret, DesktopTheme.Text);
            if (Focused && branchWidth > 4 && height > 4)
                ControlPaint.DrawFocusRectangle(graphics, Rectangle.Inflate(branchBounds, -2, -2), DesktopTheme.Text, DesktopTheme.Divider);
        }
        if (modeWidth > 0)
        {
            FillSegment(graphics, brandWidth, top, modeWidth, height, point, DesktopTheme.Surface);
            DrawText(mode, modeFont, brandWidth + point, modeWidth - point, DesktopTheme.Text);
        }
        if (brandWidth > 0)
        {
            FillSegment(graphics, 0, top, brandWidth, height, point, DesktopTheme.PromptGold);
            DrawText(Brand, Font, 0, brandWidth, DesktopTheme.AccentInk);
        }

        int Measure(string text, Font font) => (int)Math.Ceiling(graphics.MeasureString(text, font, PointF.Empty, format).Width);

        void DrawText(string text, Font font, int x, int width, Color color)
        {
            if (width <= 0)
                return;
            using var ink = new SolidBrush(color);
            graphics.DrawString(text, font, ink, new RectangleF(x, top, width, height), format);
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        SetBranchHover(openBranches is not null && branchBounds.Contains(e.Location));
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        SetBranchHover(false);
    }

    private void SetBranchHover(bool value)
    {
        if (branchHovered == value)
            return;
        branchHovered = value;
        Cursor = value ? Cursors.Hand : Cursors.Default;
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (openBranches is not null && e.Button == MouseButtons.Left && branchBounds.Contains(e.Location))
        {
            branchPressed = true;
            Focus();
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button != MouseButtons.Left)
            return;
        bool open = branchPressed && branchBounds.Contains(e.Location);
        branchPressed = false;
        if (open)
            OpenBranchMenu();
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

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (openBranches is not null && keyData is Keys.Enter or Keys.Space or (Keys.Alt | Keys.Down))
        {
            OpenBranchMenu();
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override AccessibleObject CreateAccessibilityInstance() =>
        openBranches is null ? base.CreateAccessibilityInstance() : new BranchAccessibleObject(this);

    private void OpenBranchMenu() =>
        openBranches?.Invoke(this, new Point(branchBounds.Left, branchBounds.IsEmpty ? Height : branchBounds.Bottom));

    private sealed class BranchAccessibleObject(PromptCaption owner) : ControlAccessibleObject(owner)
    {
        public override string DefaultAction => "切换分支";
        public override void DoDefaultAction() => owner.OpenBranchMenu();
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
