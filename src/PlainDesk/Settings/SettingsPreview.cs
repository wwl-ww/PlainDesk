using System.Drawing.Drawing2D;
using static PlainDesk.DesktopTheme;

namespace PlainDesk;

internal sealed class SettingsPreview : Control
{
    private static readonly TextFormatFlags Line = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine |
        TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding;
    private readonly DisplayTarget[] displays;
    private readonly bool reading;
    private readonly Font heading = SettingsChrome.Heading(11);
    private readonly Font metric = CreateMonoFont(9);
    private Font? sampleFont;
    private DesktopPreferences settings = new();

    public SettingsPreview(DisplayTarget[] displays, bool reading = false)
    {
        this.displays = displays;
        this.reading = reading;
        BackColor = AccentInk;
        AccessibleName = reading ? "阅读预览" : "桌面布局预览";
        AccessibleRole = AccessibleRole.Graphic;
        TabStop = false;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
    }

    public void UpdatePreferences(DesktopPreferences updated)
    {
        if (reading && (sampleFont is null || updated.TextSize != settings.TextSize))
        {
            sampleFont?.Dispose();
            sampleFont = new Font("Microsoft YaHei UI", updated.TextSize / 10f);
        }
        settings = updated;
        AccessibleDescription = reading
            ? $"字号 {updated.TextSize / 10f:0.#} pt，Tab {updated.TabWidth} 格，{(updated.Wrap ? "自动折行" : "单行预览")}"
            : PlacementSummary();
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics graphics = e.Graphics;
        graphics.Clear(BackColor);
        if (Width < D(110) || Height < D(100))
            return;
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var edge = new Pen(Divider);
        graphics.DrawRectangle(edge, 0, 0, Width - 1, Height - 1);
        var caption = new Rectangle(D(19), D(14), Width - D(38), D(24));
        TextRenderer.DrawText(graphics, AccessibleName, heading, caption, DesktopTheme.Text, Line);
        SettingsChrome.Rule(graphics, new Point(D(18), D(50)), new Point(Width - D(19), D(50)));
        var sample = new Rectangle(D(19), D(62), Width - D(38), Height - D(103));
        if (reading)
            DrawReading(graphics, sample);
        else
            DrawDisplays(graphics, sample);
        var footer = new Rectangle(D(19), Height - D(32), Width - D(38), D(22));
        TextRenderer.DrawText(graphics, AccessibleDescription ?? string.Empty, Font, footer, Muted, Line);
    }

    private void DrawDisplays(Graphics graphics, Rectangle area)
    {
        var (main, reference) = DisplayTarget.Assign(displays, settings);
        Size mainSize = main?.Screen.Bounds.Size ?? new Size(1920, 1080);
        Size otherSize = reference?.Screen.Bounds.Size ?? Size.Empty;
        int gap = otherSize.IsEmpty ? 0 : D(10);
        int maxHeight = Math.Max(mainSize.Height, otherSize.Height);
        float scale = Math.Min((area.Width - gap) / (float)(mainSize.Width + otherSize.Width),
            Math.Max(1, area.Height - D(25)) / (float)maxHeight);
        int firstWidth = (int)Math.Round(mainSize.Width * scale);
        int secondWidth = (int)Math.Round(otherSize.Width * scale);
        int left = area.Left + (area.Width - firstWidth - secondWidth - gap) / 2;
        int bottom = area.Top + (area.Height + (int)Math.Round(maxHeight * scale) - D(20)) / 2;
        var mainScreen = MonitorBounds(mainSize, left, bottom, scale);
        var local = settings with { Reference = LocalPlacement(reference) };
        WorkspaceLayout arranged = WorkspaceLayout.Arrange(new Rectangle(Point.Empty, mainSize), Math.Max(96, DeviceDpi), local, D(48));
        DrawMonitor(graphics, mainScreen, mainSize, arranged.Notes, arranged.Reference, "桌面");
        if (!otherSize.IsEmpty)
        {
            var otherScreen = MonitorBounds(otherSize, mainScreen.Right + gap, bottom, scale);
            int padding = D(44);
            var lane = new Rectangle(padding, padding, Math.Min(D(settings.ReferenceWidth), Math.Max(1, otherSize.Width - padding * 2)),
                Math.Max(1, otherSize.Height - padding * 2));
            DrawMonitor(graphics, otherScreen, otherSize, Rectangle.Empty, lane, "资料屏");
        }
    }

    private static Rectangle MonitorBounds(Size size, int left, int bottom, float scale)
    {
        int height = (int)Math.Round(size.Height * scale);
        return new Rectangle(left, bottom - height, (int)Math.Round(size.Width * scale), height);
    }

    private void DrawMonitor(Graphics graphics, Rectangle monitor, Size source, Rectangle notes, Rectangle reference, string name)
    {
        if (monitor.Width <= 1 || monitor.Height <= 1)
            return;
        SettingsChrome.Fill(graphics, monitor, D(5), Background);
        using var rim = new Pen(Divider);
        using var screenPath = RoundedRectangle(monitor, D(5));
        graphics.DrawPath(rim, screenPath);
        DrawRegion(notes, Accent, "备忘");
        DrawRegion(reference, PromptGold, "常用");
        var caption = new Rectangle(monitor.Left, monitor.Bottom + D(4), monitor.Width, D(20));
        TextRenderer.DrawText(graphics, name, Font, caption, Muted, Line | TextFormatFlags.HorizontalCenter);

        void DrawRegion(Rectangle region, Color color, string label)
        {
            if (region.IsEmpty)
                return;
            float sx = monitor.Width / (float)source.Width;
            float sy = monitor.Height / (float)source.Height;
            var rect = new Rectangle(monitor.Left + (int)Math.Round(region.Left * sx),
                monitor.Top + (int)Math.Round(region.Top * sy), (int)Math.Round(region.Width * sx),
                (int)Math.Round(region.Height * sy));
            SettingsChrome.Fill(graphics, rect, D(4), Color.FromArgb(43, color));
            if (rect.Width >= D(36) && rect.Height >= D(24))
                TextRenderer.DrawText(graphics, label, Font, Rectangle.Inflate(rect, -D(4), 0), color,
                    Line | TextFormatFlags.HorizontalCenter);
        }
    }

    private string PlacementSummary()
    {
        var (main, reference) = DisplayTarget.Assign(displays, settings);
        string dimensions = main is null ? string.Empty : $"{main.Screen.Bounds.Width} × {main.Screen.Bounds.Height}   ·   ";
        string placement = reference is not null ? "独立资料屏" : LocalPlacement(reference) switch
        {
            ReferencePlacement.Left => "常用区在左侧",
            ReferencePlacement.Right => "常用区在右侧",
            _ => "常用区隐藏"
        };
        return dimensions + placement;
    }

    private ReferencePlacement LocalPlacement(DisplayTarget? reference)
    {
        if (reference is not null)
            return ReferencePlacement.Hidden;
        return settings.Reference == ReferencePlacement.Hidden && settings.ReferenceDisplayId is not null
            ? ReferencePlacement.Right : settings.Reference;
    }

    private void DrawReading(Graphics graphics, Rectangle area)
    {
        if (sampleFont is null)
            return;
        SettingsChrome.Fill(graphics, area, D(6), Background);
        var marker = new Rectangle(area.Left + D(14), area.Top + D(10), area.Width - D(28), D(20));
        TextRenderer.DrawText(graphics, "PlainDesk", metric, marker, PromptGold, Line);
        var text = new Rectangle(marker.Left, marker.Bottom + D(8), marker.Width, Math.Max(1, area.Bottom - marker.Bottom - D(18)));
        const TextFormatFlags plain = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.TextBoxControl;
        string sample = "把项目入口放在手边，随时找到常用的命令和文件。";
        TextFormatFlags flags = settings.Wrap ? plain | TextFormatFlags.WordBreak : plain | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis;
        TextRenderer.DrawText(graphics, sample, sampleFont, text, DesktopTheme.Text, flags);
        int lines = settings.Wrap ? TextRenderer.MeasureText(graphics, sample, sampleFont, text.Size, flags).Height : sampleFont.Height;
        int lower = text.Top + lines + D(8);
        if (lower + sampleFont.Height < area.Bottom - D(6))
        {
            var indented = new Rectangle(text.Left, lower, text.Width, sampleFont.Height);
            TextRenderer.DrawText(graphics, new string(' ', settings.TabWidth) + "git status", metric, indented, AccentHover, Line);
        }
    }

    private int D(int value) => SettingsChrome.Scale(this, value);

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            heading.Dispose();
            metric.Dispose();
            sampleFont?.Dispose();
        }
        base.Dispose(disposing);
    }
}
