using System.Windows.Forms.Automation;
using static PlainDesk.DesktopTheme;

namespace PlainDesk;

internal sealed class PreferencesDialog : Form
{
    private sealed record DisplayChoice(string? Id, string Text)
    {
        public override string ToString() => Text;
    }

    private sealed record Page(Panel Body, Label Title, Label Description, TableLayoutPanel Fields,
        SettingsPreview Preview, int Rows);

    private readonly Font uiFont = new("Microsoft YaHei UI", 10f);
    private readonly Font titleFont = SettingsChrome.Heading(23);
    private readonly Font brandFont = CreateMonoFont(14, FontStyle.Bold);

    public PreferencesDialog(DesktopPreferences preferences, DisplayTarget[] displays, Action<DesktopPreferences> save,
        Action? openWorkspaceLayout = null)
    {
        Text = "PlainDesk 桌面设置";
        AccessibleName = "桌面设置";
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.Sizable;
        MinimizeBox = false;
        ShowInTaskbar = false;
        ClientSize = new Size(1000, 586);
        DoubleBuffered = true;
        BackColor = Background;
        ForeColor = DesktopTheme.Text;
        Font = uiFont;

        ComboBox monitor = DisplayInput(displays, preferences.DisplayId, "跟随主屏", "上次选择的显示器（未连接）");
        ComboBox referenceMonitor = DisplayInput(displays, preferences.ReferenceDisplayId,
            "随当前桌面布局显示", "上次选择的资料屏（未连接）");
        var placement = ListInput("隐藏", "放在列表左侧", "放在列表右侧");
        placement.SelectedIndex = Math.Clamp((int)preferences.Reference, 0, placement.Items.Count - 1);
        var width = NumberInput(420, 1200, 20, preferences.ListWidth);
        var referenceWidth = NumberInput(220, 520, 20, preferences.ReferenceWidth);
        var size = NumberInput(9, 18, 0.5m, preferences.TextSize / 10m, decimals: 1);
        var wrap = new WorkspaceToggle { Text = "启用", Checked = preferences.Wrap, BackColor = Surface, Height = 34 };
        var tabWidth = ListInput(Enumerable.Range(2, 7).Select(count => (object)$"{count} 格").ToArray());
        tabWidth.SelectedIndex = Math.Clamp(preferences.TabWidth, 2, 8) - 2;

        Page[] pages =
        [
            CreatePage("显示与区域", "选择桌面所在的显示器，以及常用条目的位置和宽度。", new SettingsPreview(displays),
                ("显示器", monitor, null), ("列表宽度", width, "逻辑像素"), ("常用条目区域", placement, null),
                ("常用区域宽度", referenceWidth, "逻辑像素"), ("资料屏", referenceMonitor, null)),
            CreatePage("阅读与排版", "调整字号、自动折行和缩进，在预览中查看阅读效果。", new SettingsPreview(displays, reading: true),
                ("正文字号", size, "pt"), ("自动折行", wrap, null), ("Tab 宽度", tabWidth, null))
        ];
        var rail = new Panel { BackColor = AccentInk, TabIndex = 0, AccessibleName = "设置导航" };
        var brand = SettingsChrome.Label("PlainDesk", PromptGold);
        brand.Font = brandFont;
        rail.Controls.Add(brand);
        SettingsButton[] navigation =
        [
            new("显示与区域", ActionIcon.Window, navigation: true) { TabIndex = 0 },
            new("阅读与排版", ActionIcon.Read, navigation: true) { TabIndex = 1 }
        ];
        rail.Controls.AddRange(navigation);
        var layout = new SettingsButton("分屏布局", ActionIcon.Sort, navigation: true) { TabIndex = 2, Visible = openWorkspaceLayout is not null };
        if (openWorkspaceLayout is not null)
        {
            layout.AccessibleDescription = "打开独立的分屏布局编辑窗口";
            layout.Click += (_, _) => openWorkspaceLayout();
            rail.Controls.Add(layout);
        }
        rail.Paint += (_, e) =>
        {
            bool horizontal = rail.Width > rail.Height;
            Point end = horizontal ? new Point(0, rail.Height - 1) : new Point(rail.Width - 1, 0);
            Point opposite = new(rail.Width - 1, rail.Height - 1);
            SettingsChrome.Rule(e.Graphics, end, opposite);
        };

        var viewport = new Panel { AutoScroll = true, AccessibleName = "设置内容", TabIndex = 1 };
        viewport.Controls.AddRange(pages.Select(page => (Control)page.Body).ToArray());

        var footer = new Panel { AccessibleName = "设置操作", TabIndex = 2 };
        var status = SettingsChrome.Label(string.Empty, Warning);
        status.LiveSetting = AutomationLiveSetting.Polite;
        status.AutoEllipsis = true;
        var cancel = new SettingsButton("关闭", ActionIcon.Cancel) { DialogResult = DialogResult.Cancel, TabIndex = 0 };
        var apply = new SettingsButton("应用", ActionIcon.Check, prominent: true) { TabIndex = 1 };
        footer.Controls.AddRange([status, cancel, apply]);
        footer.Paint += (_, e) => SettingsChrome.Rule(e.Graphics, new Point(D(24), 0), new Point(footer.Width - D(24), 0));
        Controls.AddRange([rail, viewport, footer]);
        AcceptButton = apply;
        CancelButton = cancel;

        int currentPage = 0;
        for (int i = 0; i < navigation.Length; i++)
        {
            int page = i;
            navigation[i].Click += (_, _) => ShowPage(page);
        }

        monitor.SelectedIndexChanged += (_, _) => UpdateDraft();
        referenceMonitor.SelectedIndexChanged += (_, _) => UpdateDraft();
        placement.SelectedIndexChanged += (_, _) => UpdateDraft();
        tabWidth.SelectedIndexChanged += (_, _) => UpdateDraft();
        size.ValueChanged += (_, _) => UpdateDraft();
        width.ValueChanged += (_, _) => UpdateDraft();
        referenceWidth.ValueChanged += (_, _) => UpdateDraft();
        wrap.CheckedChanged += (_, _) => UpdateDraft();
        apply.Click += (_, _) =>
        {
            try
            {
                save(Draft());
                Close();
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                status.ForeColor = Danger;
                status.Text = "无法保存设置。请检查数据文件夹后重试。";
                status.AccessibilityObject.RaiseLiveRegionChanged();
            }
        };
        Load += (_, _) =>
        {
            if (StartPosition != FormStartPosition.Manual)
                SettingsChrome.FitWindow(this, Screen.FromControl(this).WorkingArea, new Size(1030, 635), new Size(560, 440));
            Arrange();
        };
        ClientSizeChanged += (_, _) => Arrange();
        FontChanged += (_, _) => Arrange();
        DpiChanged += (_, _) => Arrange();
        ShowPage(0);
        UpdateDraft();

        int D(int value) => SettingsChrome.Scale(this, value);

        DesktopPreferences Draft() => preferences with
        {
            DisplayId = (monitor.SelectedItem as DisplayChoice)?.Id,
            TextSize = (int)(size.Value * 10),
            ListWidth = (int)width.Value,
            Reference = (ReferencePlacement)placement.SelectedIndex,
            ReferenceWidth = (int)referenceWidth.Value,
            ReferenceDisplayId = (referenceMonitor.SelectedItem as DisplayChoice)?.Id,
            Wrap = wrap.Checked,
            TabWidth = tabWidth.SelectedIndex + 2
        };

        void UpdateDraft()
        {
            DesktopPreferences draft = Draft();
            foreach (Page page in pages)
                page.Preview.UpdatePreferences(draft);
            bool dirty = draft != preferences;
            apply.Enabled = dirty;
            status.ForeColor = Warning;
            status.Text = dirty ? "有未应用的更改" : string.Empty;
        }

        void ShowPage(int selected)
        {
            currentPage = selected;
            for (int i = 0; i < pages.Length; i++)
            {
                pages[i].Body.Visible = i == selected;
                navigation[i].SetSelected(i == selected);
            }
            viewport.AutoScrollPosition = Point.Empty;
            Arrange();
        }

        void Arrange()
        {
            int clientWidth = ClientSize.Width;
            int clientHeight = ClientSize.Height;
            if (clientWidth < D(260) || clientHeight < D(160))
                return;
            bool vertical = clientWidth >= D(825);
            int navigationWidth = vertical ? D(194) : clientWidth;
            int navigationHeight = vertical ? clientHeight : D(60);
            rail.SetBounds(0, 0, navigationWidth, navigationHeight);
            brand.Visible = vertical;
            brand.SetBounds(D(20), D(22), D(150), D(34));
            Control[] routes = openWorkspaceLayout is null ? navigation : [.. navigation, layout];
            for (int i = 0; i < routes.Length; i++)
            {
                if (vertical)
                    routes[i].SetBounds(D(13), D(77) + i * D(50), navigationWidth - D(26), D(44));
                else
                {
                    int slot = (navigationWidth - D(20)) / routes.Length;
                    routes[i].SetBounds(D(10) + i * slot, D(8), Math.Max(1, slot - D(3)), D(44));
                }
            }

            int left = vertical ? navigationWidth : 0;
            int top = vertical ? 0 : navigationHeight;
            int footerHeight = D(66);
            int mainWidth = clientWidth - left;
            viewport.SetBounds(left, top, mainWidth, Math.Max(0, clientHeight - top - footerHeight));
            footer.SetBounds(left, clientHeight - footerHeight, mainWidth, footerHeight);
            apply.SetBounds(mainWidth - D(126), D(11), D(102), D(44));
            cancel.SetBounds(apply.Left - D(86), D(11), D(80), D(44));
            status.SetBounds(D(24), D(11), Math.Max(1, cancel.Left - D(34)), D(44));

            Page page = pages[currentPage];
            int inset = D(24);
            int innerWidth = Math.Max(1, viewport.ClientSize.Width - inset * 2 - SystemInformation.VerticalScrollBarWidth);
            bool columns = innerWidth >= D(672);
            int gap = D(16);
            int formWidth = columns ? (innerWidth - gap) * 55 / 100 : innerWidth;
            int headerHeight = Math.Max(D(40), titleFont.Height + D(6));
            var wrapFlags = TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix;
            int descriptionHeight = Math.Max(D(27), TextRenderer.MeasureText(page.Description.Text, Font,
                new Size(innerWidth, 0), wrapFlags).Height + D(5));
            int contentTop = headerHeight + descriptionHeight + D(15);
            int rowHeight = Math.Max(D(52), Font.Height + D(28));
            int fieldsHeight = D(16) + rowHeight * page.Rows;
            int previewHeight = columns ? Math.Max(fieldsHeight, D(276)) : D(230);
            int previewTop = columns ? contentTop : contentTop + fieldsHeight + gap;
            int pageHeight = Math.Max(contentTop + fieldsHeight, previewTop + previewHeight);
            Point scroll = viewport.AutoScrollPosition;
            page.Body.SetBounds(inset, inset + scroll.Y, innerWidth, pageHeight);
            page.Title.SetBounds(0, 0, innerWidth, headerHeight);
            page.Description.SetBounds(0, headerHeight, innerWidth, descriptionHeight);
            page.Fields.Padding = new Padding(D(13), D(8), D(13), D(8));
            for (int i = 0; i < page.Rows; i++)
                page.Fields.RowStyles[i].Height = rowHeight;
            page.Fields.SetBounds(0, contentTop, formWidth, fieldsHeight);
            page.Preview.SetBounds(columns ? formWidth + gap : 0, previewTop,
                columns ? innerWidth - formWidth - gap : innerWidth, previewHeight);
            viewport.AutoScrollMinSize = new Size(0, pageHeight + inset * 2);
        }

        Page CreatePage(string title, string description, SettingsPreview preview,
            params (string Label, Control Input, string? Unit)[] rows)
        {
            var body = new Panel { BackColor = Background };
            var heading = SettingsChrome.Label(title, DesktopTheme.Text);
            heading.Font = titleFont;
            var detail = SettingsChrome.Label(description, Muted);
            detail.TextAlign = ContentAlignment.TopLeft;
            var fields = new TableLayoutPanel
            {
                ColumnCount = 2, RowCount = rows.Length, BackColor = Surface, Margin = Padding.Empty, TabIndex = 0,
                AccessibleName = title + "设置项"
            };
            fields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 42));
            fields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 58));
            fields.Paint += (_, e) =>
            {
                int line = fields.Padding.Top;
                for (int i = 0; i < rows.Length - 1; i++)
                {
                    line += (int)fields.RowStyles[i].Height;
                    SettingsChrome.Rule(e.Graphics, new Point(fields.Padding.Left, line), new Point(fields.Width - fields.Padding.Right, line));
                }
            };
            for (int index = 0; index < rows.Length; index++)
            {
                var (label, input, unit) = rows[index];
                fields.RowStyles.Add(new RowStyle(SizeType.Absolute, D(52)));
                var caption = SettingsChrome.Label(label, DesktopTheme.Text);
                caption.Dock = DockStyle.Fill;
                caption.Margin = new Padding(0, 0, D(8), 0);
                input.AccessibleName = unit is null ? label : $"{label}（{unit}）";
                input.TabIndex = index;
                input.Margin = Padding.Empty;
                input.Anchor = input is ComboBox ? AnchorStyles.Left | AnchorStyles.Right : AnchorStyles.Left;
                if (unit is null)
                    fields.Controls.Add(input, 1, index);
                else
                {
                    var pair = new FlowLayoutPanel
                    {
                        Anchor = AnchorStyles.Left, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
                        WrapContents = false, TabIndex = index, Margin = Padding.Empty
                    };
                    var suffix = SettingsChrome.Label(unit, Muted);
                    suffix.AutoSize = true;
                    suffix.Anchor = AnchorStyles.Left;
                    suffix.Margin = new Padding(D(8), 0, 0, 0);
                    pair.Controls.AddRange([input, suffix]);
                    fields.Controls.Add(pair, 1, index);
                }
                fields.Controls.Add(caption, 0, index);
            }
            body.Controls.AddRange([heading, detail, fields, preview]);
            return new Page(body, heading, detail, fields, preview, rows.Length);
        }
    }

    private static ComboBox ListInput(params object[] choices)
    {
        var input = new SettingsComboBox();
        input.Items.AddRange(choices);
        return input;
    }

    private static ComboBox DisplayInput(DisplayTarget[] displays, string? selected, string automatic, string disconnected)
    {
        var input = ListInput(new DisplayChoice(null, automatic));
        input.Items.AddRange(displays.Select(display => new DisplayChoice(display.Id, display.Label)).ToArray());
        if (selected is not null && !displays.Any(display => string.Equals(display.Id, selected, StringComparison.OrdinalIgnoreCase)))
            input.Items.Add(new DisplayChoice(selected, disconnected));
        input.SelectedItem = input.Items.Cast<DisplayChoice>().First(choice =>
            string.Equals(choice.Id, selected, StringComparison.OrdinalIgnoreCase));
        return input;
    }

    private static NumericUpDown NumberInput(decimal minimum, decimal maximum, decimal step, decimal value, int decimals = 0) => new SettingsNumberInput
    {
        Minimum = minimum, Maximum = maximum, Increment = step, DecimalPlaces = decimals,
        Value = Math.Clamp(value, minimum, maximum)
    };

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
            uiFont.Dispose();
            titleFont.Dispose();
            brandFont.Dispose();
        }
    }
}
