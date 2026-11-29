namespace PlainDesk;

internal sealed class ReferenceDesktop : DesktopSurfaceForm
{
    private readonly ReferenceRegion region;
    private readonly Font font = new("Microsoft YaHei UI", 11.5f);

    public ReferenceDesktop(Action<Guid> toggleTodo, Func<Guid, Memo?>? readScript = null, Action<Memo>? reviewScript = null,
        Action<Guid[]>? saveOpenFolders = null)
    {
        region = new ReferenceRegion(DesktopPanel.WriteClipboard, toggleTodo, readScript: readScript, reviewScript: reviewScript,
            saveOpenFolders: saveOpenFolders);
        Text = "PlainDesk 资料屏";
        AccessibleName = Text;
        ShowInTaskbar = false;
        TopLevel = false;
        FormBorderStyle = FormBorderStyle.None;
        AutoScaleMode = AutoScaleMode.None;
        BackColor = DesktopTheme.Background;
        region.Font = font;
        Controls.Add(region);
    }

    public bool UpdateScreen(nint host, Screen screen, DesktopPreferences preferences, Memo[] notes, ExtensionManifest[] extensions)
    {
        Rectangle bounds = screen.Bounds;
        if (!PlaceOnDesktop(host, bounds))
            return false;

        Rectangle work = screen.WorkingArea;
        int dpi = Math.Max(96, (int)WindowsDesktop.GetDpiForWindow(Handle));
        int inset = 44 * dpi / 96;
        var area = new Rectangle(work.Left - bounds.Left + inset, work.Top - bounds.Top + inset,
            Math.Min(preferences.ReferenceWidth * dpi / 96, Math.Max(1, work.Width - 2 * inset)),
            Math.Max(1, work.Height - 2 * inset));
        if (region.Bounds != area)
            region.Bounds = area;
        region.ShowMemos(notes, preferences.Favorites, preferences.OpenReferenceFolders);
        region.ShowExtensions(extensions);
        if (!Visible)
            Show();
        return PresentDesktop();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            font.Dispose();
        base.Dispose(disposing);
    }
}
