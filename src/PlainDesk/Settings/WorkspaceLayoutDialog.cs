using System.Windows.Forms.Automation;
using static PlainDesk.DesktopTheme;

namespace PlainDesk;

internal sealed class WorkspaceLayoutDialog : Form
{
    public WorkspaceLayoutDialog(WorkspaceLayoutEditor editor, Screen? display)
    {
        Text = "PlainDesk 分屏布局";
        AutoScaleMode = AutoScaleMode.Dpi;
        StartPosition = FormStartPosition.Manual;
        FormBorderStyle = FormBorderStyle.None;
        if (display is not null)
            Location = display.Bounds.Location;
        Load += (_, _) =>
        {
            Rectangle area = (display ?? Screen.FromControl(this)).WorkingArea;
            int width = (int)Math.Round(area.Width * 2.0 / 3);
            int height = (int)Math.Round(area.Height * 2.0 / 3);
            Bounds = new Rectangle(area.Left + (area.Width - width) / 2,
                area.Top + (area.Height - height) / 2, width, height);
        };
        Padding = new Padding(18, 12, 18, 12);
        DoubleBuffered = true;
        BackColor = Background;
        ForeColor = DesktopTheme.Text;

        var interfaceFont = new Font("Microsoft YaHei UI", 10f);
        Font = interfaceFont;
        Disposed += (_, _) => interfaceFont.Dispose();
        Font brandFont = CreateMonoFont(14f, FontStyle.Bold);
        var heading = new PromptCaption("分屏布局", brandFont, Font, 12)
        {
            Dock = DockStyle.Fill
        };
        heading.Disposed += (_, _) => brandFont.Dispose();
        var dismiss = new ActionButton("关闭分屏布局", ActionIcon.Cancel, false, 9, 2, 16, 0, iconOnly: true)
        {
            Dock = DockStyle.Right, Width = 42, DialogResult = DialogResult.Cancel, AccessibleName = "关闭分屏布局"
        };
        var header = new Panel { Dock = DockStyle.Top, Height = 54, Padding = new Padding(0, 0, 0, 8) };
        WorkspaceToggle modeSwitch = editor.ModeSwitch;
        modeSwitch.Dock = DockStyle.Right;
        header.Controls.AddRange([heading, modeSwitch, dismiss]);
        Load += (_, _) => modeSwitch.FitWidth();

        var apply = new ActionButton("应用分屏布局", ActionIcon.Check, false, 9, 2, 16, 7)
        {
            Size = new Size(139, 40), Margin = Padding.Empty, AccessibleName = "应用分屏布局"
        };
        var close = new ActionButton("关闭", ActionIcon.Cancel, false, 9, 2, 15, 6)
        {
            Size = new Size(82, 40), Margin = new Padding(0, 0, 8, 0),
            DialogResult = DialogResult.Cancel, AccessibleName = "关闭"
        };
        var actions = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink, FlowDirection = FlowDirection.RightToLeft, WrapContents = false };
        actions.Controls.AddRange([apply, close]);
        var status = new Label { Dock = DockStyle.Fill, ForeColor = PromptGold, TextAlign = ContentAlignment.MiddleLeft,
            LiveSetting = AutomationLiveSetting.Polite };
        var footer = new Panel { Dock = DockStyle.Bottom, Height = 50, Padding = new Padding(0, 10, 0, 0), TabIndex = 2 };
        footer.Controls.AddRange([status, actions]);
        header.TabIndex = 0;
        editor.TabIndex = 1;
        Controls.AddRange([editor, footer, header]);
        AcceptButton = apply;
        CancelButton = close;
        editor.UnappliedChangesChanged += (_, _) => UpdateFooter();
        UpdateFooter();
        apply.Click += (_, _) =>
        {
            if (editor.Apply())
                Close();
        };

        void UpdateFooter()
        {
            bool dirty = editor.HasUnappliedChanges;
            apply.Enabled = dirty;
            apply.Primary = dirty;
            status.Text = dirty ? "有未应用的更改" : string.Empty;
            if (dirty && status.IsHandleCreated)
                status.AccessibilityObject.RaiseLiveRegionChanged();
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        ControlPaint.DrawBorder(e.Graphics, ClientRectangle, Divider, ButtonBorderStyle.Solid);
    }
}
