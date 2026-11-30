using System.Windows.Forms.Automation;
using static PlainDesk.DesktopTheme;

namespace PlainDesk;

internal sealed class WorkspaceLayoutDialog : Form
{
    private readonly Font interfaceFont = new("Microsoft YaHei UI", 10f);
    private readonly Font titleFont = SettingsChrome.Heading(23);

    public WorkspaceLayoutDialog(WorkspaceLayoutEditor editor, Screen? display)
    {
        Text = "PlainDesk 分屏布局";
        AccessibleName = "分屏布局";
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        StartPosition = FormStartPosition.Manual;
        FormBorderStyle = FormBorderStyle.Sizable;
        MinimizeBox = false;
        ShowInTaskbar = false;
        ClientSize = new Size(1110, 676);
        Padding = new Padding(24, 14, 24, 8);
        if (display is not null)
            Location = display.Bounds.Location;
        DoubleBuffered = true;
        BackColor = Background;
        ForeColor = DesktopTheme.Text;
        Font = interfaceFont;

        var header = new Panel { Dock = DockStyle.Top, TabIndex = 0 };
        var title = SettingsChrome.Label("分屏布局", DesktopTheme.Text);
        title.Font = titleFont;
        var instructions = SettingsChrome.Label("选择一个分区，即可调整它的名称、位置和占比。", Muted);
        instructions.AutoEllipsis = true;
        WorkspaceToggle modeSwitch = editor.ModeSwitch;
        header.Controls.AddRange([title, instructions, modeSwitch]);

        var apply = new SettingsButton("应用分屏布局", ActionIcon.Check, prominent: true) { TabIndex = 1 };
        var close = new SettingsButton("关闭", ActionIcon.Cancel) { DialogResult = DialogResult.Cancel, TabIndex = 0 };
        var status = SettingsChrome.Label(string.Empty, Warning);
        status.AutoEllipsis = true;
        status.LiveSetting = AutomationLiveSetting.Polite;
        var footer = new Panel { Dock = DockStyle.Bottom, TabIndex = 2, AccessibleName = "分屏设置操作" };
        footer.Paint += (_, e) => SettingsChrome.Rule(e.Graphics, new Point(0, D(7)), new Point(footer.Width - 1, D(7)));
        footer.Controls.AddRange([status, close, apply]);
        editor.TabIndex = 1;
        Controls.AddRange([editor, footer, header]);
        AcceptButton = apply;
        CancelButton = close;

        Load += (_, _) =>
        {
            SettingsChrome.FitWindow(this, (display ?? Screen.FromControl(this)).WorkingArea,
                new Size(1180, 765), new Size(628, 496));
            modeSwitch.FitWidth();
            Arrange();
        };
        ClientSizeChanged += (_, _) => Arrange();
        DpiChanged += (_, _) => Arrange();
        editor.UnappliedChangesChanged += (_, _) => UpdateFooter();
        apply.Click += (_, _) =>
        {
            if (editor.Apply())
                Close();
        };
        Arrange();
        UpdateFooter();

        int D(int value) => SettingsChrome.Scale(this, value);

        void Arrange()
        {
            int width = ClientSize.Width - Padding.Horizontal;
            if (width <= 0)
                return;
            header.Height = D(85);
            int switchWidth = Math.Max(D(145), modeSwitch.Width);
            modeSwitch.SetBounds(Math.Max(0, width - switchWidth), D(17), switchWidth, D(34));
            title.SetBounds(0, 0, Math.Max(1, modeSwitch.Left - D(12)), Math.Max(D(44), titleFont.Height));
            instructions.SetBounds(0, title.Bottom, width, D(24));
            footer.Height = D(64);
            apply.SetBounds(width - D(184), D(16), D(184), D(44));
            close.SetBounds(apply.Left - D(88), D(16), D(82), D(44));
            status.SetBounds(0, D(15), Math.Max(1, close.Left - D(12)), D(44));
        }

        void UpdateFooter()
        {
            bool dirty = editor.HasUnappliedChanges;
            apply.Enabled = dirty;
            status.Text = dirty ? "有未应用的更改" : string.Empty;
            if (dirty && status.IsHandleCreated)
                status.AccessibilityObject.RaiseLiveRegionChanged();
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        SettingsChrome.ApplyWindowFrame(this);
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
        {
            interfaceFont.Dispose();
            titleFont.Dispose();
        }
    }
}
