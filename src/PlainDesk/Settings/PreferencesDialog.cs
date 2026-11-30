namespace PlainDesk;

internal sealed class PreferencesDialog : Form
{
    private sealed record DisplayChoice(string? Id, string Text)
    {
        public override string ToString() => Text;
    }

    public PreferencesDialog(DesktopPreferences preferences, DisplayTarget[] displays, Action<DesktopPreferences> save,
        Action? openWorkspaceLayout = null)
    {
        Text = "PlainDesk 桌面设置";
        AutoScaleMode = AutoScaleMode.Dpi;
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ClientSize = new Size(460, 393);
        Padding = new Padding(18);
        DoubleBuffered = true;
        BackColor = DesktopTheme.Background;
        ForeColor = DesktopTheme.Text;

        var form = new TableLayoutPanel
        {
            Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2, RowCount = 8
        };
        form.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        form.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        var fields = new Panel { Dock = DockStyle.Fill, AutoScroll = true, TabIndex = 0 };
        fields.Controls.Add(form);

        var monitor = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
        monitor.Items.Add(new DisplayChoice(null, "跟随主屏"));
        monitor.Items.AddRange(displays.Select(display => new DisplayChoice(display.Id, display.Label)).ToArray());
        if (preferences.DisplayId is string disconnected &&
            !displays.Any(display => string.Equals(display.Id, disconnected, StringComparison.OrdinalIgnoreCase)))
            monitor.Items.Add(new DisplayChoice(disconnected, "上次选择的显示器（未连接）"));
        monitor.SelectedItem = monitor.Items.Cast<DisplayChoice>().First(choice =>
            string.Equals(choice.Id, preferences.DisplayId, StringComparison.OrdinalIgnoreCase));
        var size = new NumericUpDown { Minimum = 9, Maximum = 18, DecimalPlaces = 1, Increment = 0.5m,
            Value = preferences.TextSize / 10m, Width = 96 };
        var width = new NumericUpDown { Minimum = 420, Maximum = 1200, Increment = 20,
            Value = preferences.ListWidth, Width = 96 };
        var placement = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
        placement.Items.AddRange(["隐藏", "放在列表左侧", "放在列表右侧"]);
        placement.SelectedIndex = (int)preferences.Reference;
        var referenceWidth = new NumericUpDown { Minimum = 220, Maximum = 520, Increment = 20,
            Value = preferences.ReferenceWidth, Width = 96 };
        var referenceMonitor = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
        referenceMonitor.Items.Add(new DisplayChoice(null, "随当前桌面布局显示"));
        referenceMonitor.Items.AddRange(displays.Select(display => new DisplayChoice(display.Id, display.Label)).ToArray());
        if (preferences.ReferenceDisplayId is string disconnectedReference &&
            !displays.Any(display => string.Equals(display.Id, disconnectedReference, StringComparison.OrdinalIgnoreCase)))
            referenceMonitor.Items.Add(new DisplayChoice(disconnectedReference, "上次选择的资料屏（未连接）"));
        referenceMonitor.SelectedItem = referenceMonitor.Items.Cast<DisplayChoice>().First(choice =>
            string.Equals(choice.Id, preferences.ReferenceDisplayId, StringComparison.OrdinalIgnoreCase));
        var wrap = new CheckBox { Text = "启用", Checked = preferences.Wrap, AutoSize = true, Anchor = AnchorStyles.Left };
        var tabWidth = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat, Anchor = AnchorStyles.Left,
            Width = 110, BackColor = DesktopTheme.Surface, ForeColor = DesktopTheme.Text
        };
        tabWidth.Items.AddRange(Enumerable.Range(2, 7).Select(width => $"{width} 格").ToArray());
        tabWidth.SelectedIndex = Math.Clamp(preferences.TabWidth, 2, 8) - 2;

        AddRow("显示器", monitor, 0);
        AddRow("正文字号", size, 1, "pt");
        AddRow("列表宽度", width, 2, "逻辑像素");
        AddRow("常用条目区域", placement, 3);
        AddRow("常用区域宽度", referenceWidth, 4, "逻辑像素");
        AddRow("资料屏", referenceMonitor, 5);
        AddRow("自动折行", wrap, 6);
        AddRow("Tab 宽度", tabWidth, 7);

        var apply = new Button { Text = "应用", AutoSize = true, ForeColor = DesktopTheme.AccentInk,
            BackColor = DesktopTheme.Accent, FlatStyle = FlatStyle.Flat };
        var close = new Button { Text = "关闭", AutoSize = true, DialogResult = DialogResult.Cancel };
        var actions = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, WrapContents = false,
            AutoSizeMode = AutoSizeMode.GrowAndShrink, FlowDirection = FlowDirection.RightToLeft, TabIndex = 1 };
        actions.Controls.AddRange([apply, close]);
        if (openWorkspaceLayout is not null)
        {
            var layout = new Button { Text = "分屏布局…", AutoSize = true };
            layout.Click += (_, _) => openWorkspaceLayout();
            actions.Controls.Add(layout);
        }
        Controls.AddRange([fields, actions]);
        AcceptButton = apply;
        CancelButton = close;
        apply.Click += (_, _) =>
        {
            try
            {
                var selected = (DisplayChoice)monitor.SelectedItem!;
                save(preferences with
                {
                    DisplayId = selected.Id, TextSize = (int)(size.Value * 10), ListWidth = (int)width.Value,
                    Reference = (ReferencePlacement)placement.SelectedIndex, ReferenceWidth = (int)referenceWidth.Value,
                    ReferenceDisplayId = ((DisplayChoice)referenceMonitor.SelectedItem!).Id,
                    Wrap = wrap.Checked, TabWidth = tabWidth.SelectedIndex + 2
                });
                Close();
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                MessageBox.Show(this, "无法保存桌面设置，请检查数据文件夹后重试。", "PlainDesk",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        };

        void AddRow(string label, Control control, int index, string? unit = null)
        {
            form.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            form.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left,
                Margin = new Padding(3, 4, 12, 4) }, 0, index);
            control.AccessibleName = unit is null ? label : $"{label}（{unit}）";
            control.TabIndex = index;
            if (unit is null)
            {
                control.Margin = new Padding(3, 4, 3, 4);
                form.Controls.Add(control, 1, index);
                return;
            }

            var input = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
                WrapContents = false, Anchor = AnchorStyles.Left, TabIndex = index, Margin = new Padding(3, 4, 3, 4) };
            control.Anchor = AnchorStyles.Left;
            control.Margin = Padding.Empty;
            input.Controls.AddRange([control, new Label { Text = unit, AutoSize = true, Anchor = AnchorStyles.Left,
                Margin = new Padding(8, 0, 0, 0) }]);
            form.Controls.Add(input, 1, index);
        }
    }
}
