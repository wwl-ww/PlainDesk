using System.Text.Json;

namespace PlainDesk;

internal sealed class ExtensionManager : Form
{
    private sealed record Item(InstalledExtension Extension)
    {
        public override string ToString() => Extension.Manifest.Title + (Extension.Enabled ? " · 已启用" : " · 已停用");
    }

    public ExtensionManager(ExtensionCatalog catalog, Action<ExtensionManifest[]> sync,
        Func<IWin32Window, string?>? choosePackage = null)
    {
        Text = "管理本地扩展";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(552, 340);
        MinimizeBox = false;
        MaximizeBox = false;
        BackColor = DesktopTheme.Background;
        ForeColor = DesktopTheme.Text;
        DoubleBuffered = true;
        Padding = new Padding(14);
        AutoScaleMode = AutoScaleMode.Dpi;

        var list = new ListBox { Dock = DockStyle.Fill, BackColor = DesktopTheme.Surface,
            ForeColor = DesktopTheme.Text, AccessibleName = "已安装扩展" };
        var notice = new TextBox { Dock = DockStyle.Bottom, Height = 76, Multiline = true,
            ReadOnly = true, ScrollBars = ScrollBars.Vertical, BackColor = DesktopTheme.Surface, ForeColor = DesktopTheme.Muted,
            AccessibleName = "扩展加载状态" };
        var actions = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 38 };
        var install = new Button { Text = "安装 JSON 扩展", AutoSize = true };
        var toggle = new Button { Text = "启用或停用", AutoSize = true };
        var remove = new Button { Text = "卸载", AutoSize = true };
        bool refreshing = false;
        actions.Controls.AddRange([install, toggle, remove]);
        Controls.AddRange([list, notice, actions]);

        install.Click += (_, _) =>
        {
            string? path = (choosePackage ?? PickPackage)(this);
            if (path is not null)
                Apply(() => catalog.Install(path));
        };
        toggle.Click += (_, _) =>
        {
            if (list.SelectedItem is Item item)
                Apply(() => catalog.SetEnabled(item.Extension, !item.Extension.Enabled), item.Extension.Manifest.Id);
        };
        remove.Click += (_, _) =>
        {
            if (list.SelectedItem is Item item)
                Apply(() => catalog.Uninstall(item.Extension));
        };
        list.SelectedIndexChanged += (_, _) =>
        {
            if (!refreshing)
                UpdateButtons();
        };
        RefreshList();

        void UpdateButtons()
        {
            var item = list.SelectedItem as Item;
            toggle.Text = item?.Extension.Enabled == true ? "停用" : "启用";
            toggle.Enabled = remove.Enabled = item is not null;
        }

        void Apply(Action operation, string? selection = null)
        {
            try
            {
                operation();
                RefreshList(selection);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
            {
                notice.Text = error.Message;
            }
        }

        void RefreshList(string? selection = null)
        {
            ExtensionInventory inventory = catalog.Read();
            int top = list.TopIndex;
            list.BeginUpdate();
            refreshing = true;
            try
            {
                list.Items.Clear();
                list.Items.AddRange(inventory.Installed.Select(extension => new Item(extension)).ToArray());
                if (list.Items.Count > 0)
                    list.TopIndex = Math.Clamp(top, 0, list.Items.Count - 1);
                list.SelectedIndex = Array.FindIndex(inventory.Installed, extension => extension.Manifest.Id == selection);
            }
            finally
            {
                list.EndUpdate();
                refreshing = false;
            }
            notice.Text = inventory.Errors.Length > 0 ? string.Join(Environment.NewLine, inventory.Errors)
                : inventory.Installed.Length == 0 ? "请选择一个本地 JSON 扩展。" : string.Empty;
            UpdateButtons();
            sync(inventory.Active);
        }
    }

    private static string? PickPackage(IWin32Window owner)
    {
        using var picker = new OpenFileDialog { Filter = "PlainDesk 扩展 (*.json)|*.json", CheckFileExists = true };
        return picker.ShowDialog(owner) == DialogResult.OK ? picker.FileName : null;
    }
}
