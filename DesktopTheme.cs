namespace PlainDesk;

internal static class DesktopTheme
{
    // Windows Terminal One Half Dark supplies the canvas, foreground and accent.
    public static readonly Color Background = Color.FromArgb(0x28, 0x2c, 0x34);
    public static readonly Color Text = Color.FromArgb(0xdc, 0xdf, 0xe4);
    public static readonly Color Accent = Color.FromArgb(0x61, 0xaf, 0xef);
    public static readonly Color Surface = Color.FromArgb(0x31, 0x36, 0x40);
    public static readonly Color Hover = Color.FromArgb(0x38, 0x40, 0x4e);
    public static readonly Color Muted = Color.FromArgb(0xad, 0xb8, 0xc8);
    public static readonly Color Divider = Color.FromArgb(0x4b, 0x55, 0x65);
    public static readonly Color AccentInk = Color.FromArgb(0x20, 0x25, 0x2d);
    public static readonly Color PromptGold = Color.FromArgb(0xf3, 0xae, 0x35);

    public static Font CreateMonoFont(float size, FontStyle style = FontStyle.Regular)
    {
        foreach (string family in new[] { "JetBrainsMono Nerd Font", "Cascadia Mono", "Consolas" })
        {
            var font = new Font(family, size, style);
            if (string.Equals(font.Name, family, StringComparison.OrdinalIgnoreCase))
                return font;

            font.Dispose();
        }

        return new Font(FontFamily.GenericMonospace, size, style);
    }
}

