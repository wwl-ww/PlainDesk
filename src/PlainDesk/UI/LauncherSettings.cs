namespace PlainDesk;

internal sealed class LauncherSettings : Form
{
    public LauncherSettings(LauncherTarget[] original, Action<LauncherTarget[]> save)
    {
        Text = "管理文字启动器";
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MinimizeBox = false;
        MaximizeBox = false;
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(610, 308);
        Padding = new Padding(14);
        BackColor = DesktopTheme.Background;
        ForeColor = DesktopTheme.Text;

        LauncherTarget[] targets = original;
        var entries = new ListBox { Dock = DockStyle.Left, Width = 172, BackColor = DesktopTheme.Surface,
            ForeColor = DesktopTheme.Text, AccessibleName = "启动项" };
        var form = new TableLayoutPanel
        {
            ColumnCount = 2, RowCount = 5, Dock = DockStyle.Fill, Padding = new Padding(10, 0, 0, 0)
        };
        form.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 66));
        form.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (int i = 0; i < 3; i++)
            form.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
        form.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
        var title = new TextBox { Dock = DockStyle.Fill };
        var address = new TextBox { Dock = DockStyle.Fill };
        var kind = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList };
        kind.Items.AddRange(["应用（EXE 或快捷方式）", "文件夹", "网址"]);
        kind.SelectedIndex = 0;
        AddRow("名称", title, 0);
        AddRow("类型", kind, 1);
        AddRow("位置", address, 2);

        var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill };
        var fresh = new Button { Text = "新增条目", AutoSize = true };
        var apply = new Button { Text = "保存条目", AutoSize = true };
        var remove = new Button { Text = "删除条目", AutoSize = true };
        buttons.Controls.AddRange([fresh, apply, remove]);
        form.Controls.Add(buttons, 0, 3);
        form.SetColumnSpan(buttons, 2);
        var feedback = new Label { Dock = DockStyle.Fill, ForeColor = DesktopTheme.Warning };
        form.Controls.Add(feedback, 0, 4);
        form.SetColumnSpan(feedback, 2);
        Controls.AddRange([form, entries]);

        entries.Items.AddRange(targets);
        entries.SelectedIndexChanged += (_, _) =>
        {
            feedback.Text = string.Empty;
            if (entries.SelectedItem is not LauncherTarget item)
                return;
            title.Text = item.Title;
            address.Text = item.Address;
            kind.SelectedIndex = (int)item.Kind;
        };
        fresh.Click += (_, _) =>
        {
            entries.SelectedIndex = -1;
            title.Clear();
            address.Clear();
            title.Focus();
        };
        apply.Click += (_, _) =>
        {
            try
            {
                var item = new LauncherTarget(title.Text.Trim(), (LauncherKind)kind.SelectedIndex, address.Text.Trim());
                item.Resolve();
                int index = entries.SelectedIndex;
                LauncherTarget[] updated = index < 0 ? [.. targets, item] : (LauncherTarget[])targets.Clone();
                if (index >= 0)
                    updated[index] = item;
                Commit(updated, index < 0 ? updated.Length - 1 : index);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or FormatException or ArgumentException)
            {
                feedback.Text = error.Message;
            }
        };
        remove.Click += (_, _) =>
        {
            int index = entries.SelectedIndex;
            if (index < 0)
                return;
            try
            {
                Commit(targets.Where((_, position) => position != index).ToArray(), -1);
                title.Clear();
                address.Clear();
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                feedback.Text = error.Message;
            }
        };

        void Commit(LauncherTarget[] updated, int selection)
        {
            save(updated);
            targets = updated;
            entries.Items.Clear();
            entries.Items.AddRange(targets);
            entries.SelectedIndex = selection;
            feedback.Text = string.Empty;
        }

        void AddRow(string label, Control control, int row)
        {
            form.Controls.Add(new Label { Text = label, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft }, 0, row);
            control.AccessibleName = label;
            form.Controls.Add(control, 1, row);
        }
    }
}
