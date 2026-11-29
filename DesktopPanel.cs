using System.Runtime.InteropServices;

namespace PlainDesk;

internal sealed class DesktopPanel : Form
{
    private enum View { Notes, Editor, Order }

    internal static readonly Color Background = Color.FromArgb(41, 38, 56);
    private static readonly Color Surface = Color.FromArgb(51, 47, 68);
    internal static readonly Color TextColor = Color.FromArgb(250, 247, 255);
    private static readonly Color Muted = Color.FromArgb(209, 202, 223);
    private static readonly Color Accent = Color.FromArgb(223, 210, 255);
    private static readonly Color Divider = Color.FromArgb(84, 77, 106);

    private readonly Font headingFont = new("Segoe UI", 22f, FontStyle.Bold);
    private readonly Font interfaceFont = new("Microsoft YaHei UI", 9f);
    private readonly Font memoFont = new("Segoe UI", 10f);
    private readonly Panel header = new();
    private readonly Panel body = new();
    private readonly Label rule = new();
    private readonly Label status = new();
    private readonly System.Windows.Forms.Timer statusTimer = new() { Interval = 1500 };
    private readonly Action<string[]> save;
    private string[] notes;
    private View view;
    private int? editingIndex;
    private TextBox? editor;
    private Rectangle workArea;
    private int dpi = 96;

    public DesktopPanel(string[] notes, Action<string[]> save)
    {
        this.notes = notes;
        this.save = save;

        Text = "PlainDesk";
        AccessibleName = "PlainDesk 桌面";
        ShowInTaskbar = false;
        TopLevel = false;
        FormBorderStyle = FormBorderStyle.None;
        AutoScaleMode = AutoScaleMode.None;
        BackColor = Background;
        ForeColor = TextColor;
        Font = interfaceFont;

        status.AutoEllipsis = true;
        status.ForeColor = Accent;
        status.TextAlign = ContentAlignment.MiddleLeft;
        status.AccessibleRole = AccessibleRole.StatusBar;
        rule.BackColor = Divider;
        Controls.AddRange([header, rule, body, status]);
        statusTimer.Tick += (_, _) =>
        {
            statusTimer.Stop();
            status.Text = string.Empty;
        };
    }

    protected override bool ShowWithoutActivation => true;

    public void Fit(Size displaySize, Rectangle workspace, int deviceDpi)
    {
        if (ClientSize == displaySize && workArea == workspace && dpi == deviceDpi)
            return;

        ClientSize = displaySize;
        workArea = workspace;
        dpi = deviceDpi;
        Render(preserveScroll: true);
    }

    private void Render(bool preserveScroll = false, int? revealIndex = null)
    {
        string? draft = editor?.Text;
        int scroll = preserveScroll ? -body.AutoScrollPosition.Y : 0;
        editor = null;

        SuspendLayout();
        body.SuspendLayout();
        ClearControls(header);
        ClearControls(body);
        body.AutoScroll = false;
        body.AutoScrollMinSize = Size.Empty;

        int inset = D(44);
        int width = Math.Min(D(740), workArea.Width - 2 * inset);
        int left = workArea.Left + inset;
        int headerTop = workArea.Top + inset;
        int headerHeight = D(48);
        int bodyTop = headerTop + headerHeight + D(14);
        int bodyLimit = Math.Max(D(38), workArea.Bottom - bodyTop - D(73));

        header.SetBounds(left, headerTop, width, headerHeight);
        rule.SetBounds(left, header.Bottom + D(2), width, 1);
        BuildHeader(width);

        int bodyHeight = view == View.Editor
            ? BuildEditor(bodyLimit, draft)
            : BuildNotes(width, bodyLimit);
        body.SetBounds(left, bodyTop, width, bodyHeight);
        status.SetBounds(left, bodyTop + bodyHeight + D(6), width, D(24));

        body.ResumeLayout();
        ResumeLayout();

        if (body.AutoScroll)
        {
            body.AutoScrollPosition = new Point(0, scroll);
            if (revealIndex is int index)
                body.ScrollControlIntoView(body.Controls[index]);
        }
    }

    private void BuildHeader(int width)
    {
        var title = new Label
        {
            Text = view switch
            {
                View.Order => "调整顺序",
                View.Editor => editingIndex.HasValue ? "编辑备忘" : "新增备忘",
                _ => "PlainDesk"
            },
            Font = headingFont,
            ForeColor = TextColor,
            TextAlign = ContentAlignment.MiddleLeft,
            AutoEllipsis = true
        };
        title.SetBounds(D(1), 0, width - D(128), header.Height);
        header.Controls.Add(title);

        switch (view)
        {
            case View.Notes:
                if (notes.Length > 1)
                    AddHeaderButton("排序", width - D(121), D(53), () => ChangeView(View.Order));
                AddHeaderButton("新增", width - D(60), D(60), () => OpenEditor(null), primary: true);
                break;
            case View.Order:
                AddHeaderButton("完成", width - D(60), D(60), () => ChangeView(View.Notes), primary: true);
                break;
            case View.Editor:
                AddHeaderButton("取消", width - D(121), D(53), () => ChangeView(View.Notes));
                AddHeaderButton("保存", width - D(60), D(60), SaveEditor, primary: true);
                break;
        }
    }

    private void AddHeaderButton(string text, int left, int width, Action action, bool primary = false)
    {
        var button = MakeButton(text, action, primary);
        button.SetBounds(left, (header.Height - D(34)) / 2, width, D(34));
        header.Controls.Add(button);
    }

    private int BuildEditor(int limit, string? draft)
    {
        int height = Math.Min(D(250), limit);
        editor = new TextBox
        {
            Multiline = true,
            AcceptsReturn = true,
            AcceptsTab = true,
            ScrollBars = ScrollBars.Vertical,
            WordWrap = true,
            MaxLength = int.MaxValue,
            AccessibleName = "备忘正文",
            Text = draft ?? (editingIndex.HasValue ? notes[editingIndex.Value] : string.Empty),
            BackColor = Surface,
            ForeColor = TextColor,
            BorderStyle = BorderStyle.FixedSingle,
            Font = memoFont,
            Dock = DockStyle.Fill
        };
        body.Controls.Add(editor);
        return height;
    }

    private int BuildNotes(int width, int limit)
    {
        if (notes.Length == 0)
        {
            int height = Math.Min(D(73), limit);
            var empty = new Label
            {
                Text = "点「新增」放入常用命令或文字。",
                BackColor = Background,
                ForeColor = Muted,
                TextAlign = ContentAlignment.MiddleLeft,
                Padding = new Padding(D(12), 0, D(8), 0),
                Dock = DockStyle.Fill
            };
            body.Controls.Add(empty);
            return height;
        }

        int toolsWidth = D(view == View.Order ? 72 : 56);
        using Graphics graphics = CreateGraphics();
        int[] heights = MeasureRows(graphics, width - toolsWidth);
        int total = heights.Sum();
        if (total > limit)
        {
            width -= SystemInformation.VerticalScrollBarWidth;
            heights = MeasureRows(graphics, width - toolsWidth);
            total = heights.Sum();
        }

        int top = 0;
        for (int i = 0; i < notes.Length; i++)
        {
            Control row = BuildRow(i, width, toolsWidth, heights[i]);
            row.Location = new Point(0, top);
            body.Controls.Add(row);
            top += heights[i];
        }

        int visibleHeight = Math.Min(total, limit);
        if (total > visibleHeight)
        {
            body.AutoScroll = true;
            body.AutoScrollMinSize = new Size(0, total);
        }

        return visibleHeight;
    }

    private int[] MeasureRows(Graphics graphics, int memoWidth)
    {
        int padding = D(9);
        int line = MemoPreview.LineHeight(graphics, memoFont);
        return notes.Select(note =>
        {
            int count = MemoPreview.MeasureLines(graphics, memoFont, note, memoWidth - 2 * padding, line);
            return Math.Max(D(42), count * line + 2 * padding);
        }).ToArray();
    }

    private Control BuildRow(int index, int width, int toolsWidth, int height)
    {
        string note = notes[index];
        var row = new Panel { Size = new Size(width, height), BackColor = Background };
        var separator = new Label { BackColor = Divider, TabStop = false };
        separator.SetBounds(0, height - 1, width, 1);
        var preview = new MemoPreview(note, memoFont, D(9));
        preview.SetBounds(0, 0, width - toolsWidth, height - 1);
        preview.Click += (_, _) => Copy(note);
        row.Controls.Add(preview);

        if (view == View.Order)
        {
            AddRowButton("↑", "上移备忘", width - D(68), D(28), index > 0, () => MoveNote(index, -1));
            AddRowButton("↓", "下移备忘", width - D(36), D(28), index + 1 < notes.Length, () => MoveNote(index, 1));
        }
        else
        {
            AddRowButton("编辑", "编辑备忘", width - D(52), D(44), true, () => OpenEditor(index));
        }

        row.Controls.Add(separator);
        return row;

        void AddRowButton(string text, string name, int left, int buttonWidth, bool enabled, Action action)
        {
            var button = MakeButton(text, action);
            button.AccessibleName = name;
            button.Enabled = enabled;
            button.SetBounds(left, (height - D(29)) / 2, buttonWidth, D(29));
            row.Controls.Add(button);
        }
    }

    private Button MakeButton(string text, Action action, bool primary = false)
    {
        var button = new Button
        {
            Text = text,
            FlatStyle = FlatStyle.Flat,
            UseVisualStyleBackColor = false,
            BackColor = primary ? Accent : Background,
            ForeColor = primary ? Background : TextColor,
            Cursor = Cursors.Hand,
            Margin = Padding.Empty
        };
        button.FlatAppearance.BorderColor = primary ? Accent : Divider;
        button.FlatAppearance.MouseOverBackColor = primary ? Color.White : Surface;
        button.Click += (_, _) => action();
        return button;
    }

    private void ChangeView(View next)
    {
        view = next;
        SetStatus(string.Empty);
        Render();
    }

    private void OpenEditor(int? index)
    {
        editingIndex = index;
        ChangeView(View.Editor);
        if (editor is not null)
        {
            editor.SelectionStart = editor.TextLength;
            editor.Focus();
        }
    }

    private void SaveEditor()
    {
        if (editor is null)
            return;

        string text = editor.Text;
        if (string.IsNullOrWhiteSpace(text))
        {
            SetStatus("请输入备忘正文。");
            editor.Focus();
            return;
        }

        int index = editingIndex ?? notes.Length;
        string[] updated = editingIndex.HasValue ? (string[])notes.Clone() : [.. notes, text];
        updated[index] = text;
        if (!TrySave(updated))
            return;

        view = View.Notes;
        Render(revealIndex: index);
        SetStatus("已保存", transient: true);
    }

    private void MoveNote(int from, int offset)
    {
        int to = from + offset;
        var updated = (string[])notes.Clone();
        (updated[from], updated[to]) = (updated[to], updated[from]);
        if (TrySave(updated))
        {
            Render(preserveScroll: true, revealIndex: to);
            SetStatus("顺序已保存", transient: true);
        }
    }

    private bool TrySave(string[] updated)
    {
        try
        {
            save(updated);
            notes = updated;
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            SetStatus("保存失败。请检查备忘文件夹权限后重试。");
            return false;
        }
    }

    private void Copy(string note)
    {
        try
        {
            var data = new DataObject();
            data.SetData(DataFormats.UnicodeText, false, note);
            Clipboard.SetDataObject(data, copy: true, retryTimes: 4, retryDelay: 40);
            SetStatus("已复制", transient: true);
        }
        catch (ExternalException)
        {
            SetStatus("剪贴板暂时不可用，请重试。");
        }
    }

    private void SetStatus(string message, bool transient = false)
    {
        statusTimer.Stop();
        status.Text = message;
        if (transient)
            statusTimer.Start();
    }

    private int D(int value) => (value * dpi + 48) / 96;

    private static void ClearControls(Control parent)
    {
        while (parent.Controls.Count > 0)
            parent.Controls[0].Dispose();
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
        {
            statusTimer.Dispose();
            headingFont.Dispose();
            interfaceFont.Dispose();
            memoFont.Dispose();
        }
    }
}

