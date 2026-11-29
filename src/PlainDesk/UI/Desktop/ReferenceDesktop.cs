namespace PlainDesk;

internal sealed class ReferenceDesktop : Form
{
    private readonly ReferenceRegion region;
    private readonly Font font = new("Microsoft YaHei UI", 11.5f);
    private Rectangle placement;

    public ReferenceDesktop(Action<Guid> toggleTodo)
    {
        region = new ReferenceRegion(DesktopPanel.WriteClipboard, toggleTodo);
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

    protected override bool ShowWithoutActivation => true;

    public bool UpdateScreen(nint host, Screen screen, DesktopPreferences preferences, Memo[] notes, ExtensionManifest[] extensions)
    {
        bool attaching = WindowsDesktop.GetParent(Handle) != host;
        if ((attaching || !Visible) && !WindowsDesktop.Attach(Handle, host))
            return false;

        Rectangle bounds = screen.Bounds;
        if (attaching || !Visible || placement != bounds)
        {
            ClientSize = bounds.Size;
            if (!WindowsDesktop.Place(Handle, host, bounds.Location))
                return false;
            Show();
            placement = bounds;
        }

        Rectangle work = screen.WorkingArea;
        int dpi = Math.Max(96, (int)WindowsDesktop.GetDpiForWindow(Handle));
        int inset = 44 * dpi / 96;
        var area = new Rectangle(work.Left - bounds.Left + inset, work.Top - bounds.Top + inset,
            Math.Min(preferences.ReferenceWidth * dpi / 96, Math.Max(1, work.Width - 2 * inset)),
            Math.Max(1, work.Height - 2 * inset));
        if (region.Bounds != area)
            region.Bounds = area;
        region.ShowMemos(notes, preferences.Favorites);
        region.ShowExtensions(extensions);
        return true;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            font.Dispose();
        base.Dispose(disposing);
    }
}
