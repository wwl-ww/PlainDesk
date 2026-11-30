using static PlainDesk.DesktopTheme;

namespace PlainDesk;

internal sealed class BranchNameDialog : Form
{
    private readonly TextBox name = new()
    {
        Dock = DockStyle.Top, AccessibleName = "分支名称", Margin = Padding.Empty, MaxLength = 40,
        BackColor = Surface, ForeColor = DesktopTheme.Text, BorderStyle = BorderStyle.FixedSingle
    };

    public BranchNameDialog(PartitionBranch[] branches)
    {
        Text = "新建分支";
        StartPosition = FormStartPosition.Manual;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(360, 126);
        Padding = new Padding(16, 10, 16, 10);
        MaximizeBox = MinimizeBox = ShowInTaskbar = false;
        BackColor = Background;
        Font = new Font("Microsoft YaHei UI", 10f);
        Font interfaceFont = Font;
        Disposed += (_, _) => interfaceFont.Dispose();
        HandleCreated += (_, _) => SettingsChrome.ApplyWindowFrame(this);

        var reserved = branches.Where(branch => branch is not null).Select(branch => branch.Name)
            .Append(DesktopPartition.DefaultBranchName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var label = SettingsChrome.Label("分支名称", DesktopTheme.Text);
        label.Dock = DockStyle.Top;
        label.Height = 25;
        var status = SettingsChrome.Label(string.Empty, Danger);
        status.Dock = DockStyle.Top;
        status.Height = 26;
        var create = new SettingsButton("创建", ActionIcon.Add, prominent: true)
        {
            Size = new Size(84, 35), DialogResult = DialogResult.OK, Enabled = false
        };
        var cancel = new SettingsButton("取消", ActionIcon.Cancel)
        {
            Size = new Size(76, 35), DialogResult = DialogResult.Cancel
        };
        var footer = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom, Height = 40, FlowDirection = FlowDirection.RightToLeft, WrapContents = false
        };
        footer.Controls.AddRange([create, cancel]);
        Controls.AddRange([status, name, label, footer]);
        AcceptButton = create;
        CancelButton = cancel;
        ActiveControl = name;
        name.TextChanged += (_, _) =>
        {
            bool exists = reserved.Contains(BranchName);
            status.Text = exists ? "此分支名称已存在。" : string.Empty;
            create.Enabled = BranchName.Length != 0 && !exists;
        };
    }

    public string BranchName => name.Text.Trim();
}
