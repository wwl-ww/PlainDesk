using static PlainDesk.DesktopTheme;

namespace PlainDesk;

internal sealed class DesktopMenu : ContextMenuStrip
{
    private readonly Control owner;
    private Action? chosen;
    private bool closeQueued;

    public DesktopMenu(Control owner, string label, bool themed = true)
    {
        this.owner = owner;
        AccessibleName = label;
        if (!themed)
            return;
        Font = owner.Font;
        BackColor = Surface;
        ForeColor = DesktopTheme.Text;
        ShowImageMargin = false;
        ShowCheckMargin = false;
        Padding = new Padding(4);
        Renderer = new MenuRenderer();
    }

    public void BindChoice(ToolStripMenuItem item, Action select) => item.Click += (_, _) => chosen = select;

    protected override void OnClosed(ToolStripDropDownClosedEventArgs e)
    {
        base.OnClosed(e);
        // WinForms still accesses the menu handle after raising Closed. Wait until
        // the message loop is idle before disposing or opening another dialog.
        if (!closeQueued)
        {
            closeQueued = true;
            Application.Idle += FinishClose;
        }
    }

    private void FinishClose(object? sender, EventArgs e)
    {
        Action? select = chosen;
        chosen = null;
        Dispose();
        if (!owner.IsDisposed && !owner.Disposing)
            select?.Invoke();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            Application.Idle -= FinishClose;
        base.Dispose(disposing);
    }

    private sealed class MenuRenderer() : ToolStripProfessionalRenderer(new MenuColors())
    {
        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            var item = e.Item;
            Rectangle bounds = Rectangle.Inflate(new Rectangle(Point.Empty, item.Size), -2, -2);
            if (bounds.Width < 2 || bounds.Height < 2)
                return;

            bool current = item is ToolStripMenuItem { Checked: true };
            if (item.Selected || current)
            {
                using var fill = new SolidBrush(item.Selected ? Hover : AccentInk);
                using var path = RoundedRectangle(bounds, 5);
                e.Graphics.FillPath(fill, path);
            }
            if (current)
            {
                using var marker = new SolidBrush(Accent);
                e.Graphics.FillRectangle(marker, bounds.Left + 3, bounds.Top + 7, 2, Math.Max(0, bounds.Height - 14));
            }
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = e.Item.Enabled ? DesktopTheme.Text : Muted;
            base.OnRenderItemText(e);
        }

        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            e.ArrowColor = Muted;
            base.OnRenderArrow(e);
        }
    }

    private sealed class MenuColors : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground => Surface;
        public override Color MenuBorder => Divider;
        public override Color ImageMarginGradientBegin => Surface;
        public override Color ImageMarginGradientMiddle => Surface;
        public override Color ImageMarginGradientEnd => Surface;
    }
}
