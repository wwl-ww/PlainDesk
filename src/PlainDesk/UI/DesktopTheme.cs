using System.Drawing.Drawing2D;

namespace PlainDesk;

internal static class DesktopTheme
{
    // Windows Terminal One Half Dark supplies the canvas, foreground and accent.
    public static readonly Color Background = Color.FromArgb(0x28, 0x2c, 0x34);
    public static readonly Color Text = Color.FromArgb(0xdc, 0xdf, 0xe4);
    public static readonly Color Accent = Color.FromArgb(0x61, 0xaf, 0xef);
    public static readonly Color AccentHover = Color.FromArgb(0x91, 0xc7, 0xf3);
    public static readonly Color AccentPressed = Color.FromArgb(0x53, 0xa5, 0xe5);
    public static readonly Color Surface = Color.FromArgb(0x31, 0x36, 0x40);
    public static readonly Color Hover = Color.FromArgb(0x38, 0x40, 0x4e);
    public static readonly Color Muted = Color.FromArgb(0xad, 0xb8, 0xc8);
    public static readonly Color Dimmed = Color.FromArgb(0x75, 0x80, 0x92);
    public static readonly Color Divider = Color.FromArgb(0x4b, 0x55, 0x65);
    public static readonly Color AccentInk = Color.FromArgb(0x20, 0x25, 0x2d);
    public static readonly Color PromptGold = Color.FromArgb(0xf3, 0xae, 0x35);
    public static readonly Color Success = Color.FromArgb(0x59, 0xc9, 0xa5);
    public static readonly Color Warning = Color.FromArgb(0xe5, 0xc0, 0x7b);
    public static readonly Color Lavender = Color.FromArgb(0xbd, 0xa6, 0xe8);
    public static readonly Color Danger = Color.FromArgb(0xe1, 0x83, 0x8b);

    public static Color MemoInk(MemoColor color) => color switch
    {
        MemoColor.Blue => AccentHover,
        MemoColor.Purple => Lavender,
        MemoColor.Green => Success,
        MemoColor.Gold => Warning,
        MemoColor.Red => Color.FromArgb(0xf3, 0x98, 0xa0),
        _ => Text
    };

    public static Font CreateMonoFont(float size, FontStyle style = FontStyle.Regular)
    {
        string[] families =
        [
            "JetBrainsMono NFM", "JetBrainsMono Nerd Font Mono", "JetBrainsMono NF",
            "JetBrainsMono Nerd Font", "JetBrains Mono", "Cascadia Mono", "Consolas"
        ];
        foreach (string family in families)
        {
            var font = new Font(family, size, style);
            if (string.Equals(font.Name, family, StringComparison.OrdinalIgnoreCase))
                return font;

            font.Dispose();
        }

        return new Font(FontFamily.GenericMonospace, size, style);
    }

    public static bool HasCjkText(string text)
    {
        foreach (var rune in text.EnumerateRunes())
        {
            if (IsCjk(rune.Value))
                return true;
        }

        return false;
    }

    public static bool IsCjk(int codePoint) => codePoint is >= 0x2e80 and <= 0xd7af
        or >= 0xf900 and <= 0xfaff
        or >= 0xff00 and <= 0xffef
        or >= 0x20000 and <= 0x323af;

    public static GraphicsPath RoundedRectangle(Rectangle bounds, int radius)
    {
        int arc = Math.Min(radius * 2, Math.Min(bounds.Width, bounds.Height));
        var path = new GraphicsPath();
        path.AddArc(bounds.Left, bounds.Top, arc, arc, 180, 90);
        path.AddArc(bounds.Right - arc, bounds.Top, arc, arc, 270, 90);
        path.AddArc(bounds.Right - arc, bounds.Bottom - arc, arc, arc, 0, 90);
        path.AddArc(bounds.Left, bounds.Bottom - arc, arc, arc, 90, 90);
        path.CloseFigure();
        return path;
    }
}
