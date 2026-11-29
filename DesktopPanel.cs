using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms.Automation;
using static PlainDesk.DesktopTheme;

namespace PlainDesk;

internal sealed class DesktopPanel : Form
{
    private enum View { Notes, Editor, Order }

    private const int PrimaryActionWidth = 88;
    private const int SecondaryActionWidth = 76;
    private const int HeaderActionGap = 8;
    private const int HeaderActionsWidth = PrimaryActionWidth + SecondaryActionWidth + HeaderActionGap;
    private const int HeaderStatusWidth = 135;

    private readonly Font headingFont = CreateMonoFont(14f, FontStyle.Bold);
    private readonly Font interfaceFont = new("Microsoft YaHei UI", 10f);
    private readonly Font memoFont = CreateMonoFont(11.5f);
    private readonly Font readingFont = new("Microsoft YaHei UI", 11.5f);
    private readonly Panel header = new();
    private readonly Panel body = new();
    private readonly Label rule = new();
    private readonly Label status = new();
    private readonly System.Windows.Forms.Timer statusTimer = new() { Interval = 1500 };
    private readonly Action<string[]> save;
    private string[] notes;
    private View view;
    private int? editingIndex;
    private MemoEditor? editor;
    private ActionButton? primaryAction;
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
        ForeColor = DesktopTheme.Text;
        Font = interfaceFont;

        status.AutoEllipsis = true;
        status.ForeColor = Accent;
        status.TextAlign = ContentAlignment.MiddleLeft;
        status.AccessibleRole = AccessibleRole.StatusBar;
        status.LiveSetting = AutomationLiveSetting.Polite;
        rule.BackColor = Divider;
        Controls.AddRange([header, rule, body, status]);
        body.Paint += PaintEditorSurface;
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
        primaryAction = null;

        SuspendLayout();
        body.SuspendLayout();
        ClearControls(header);
        ClearControls(body);
        body.AutoScroll = false;
        body.AutoScrollMinSize = Size.Empty;
        body.Padding = Padding.Empty;

        int inset = Math.Clamp(workArea.Width / 24, D(20), D(44));
        int width = Math.Min(D(740), workArea.Width - 2 * inset);
        int left = workArea.Left + inset;
        int headerTop = workArea.Top + inset;
        int headerHeight = D(48);
        int bodyTop = headerTop + headerHeight + D(14);
        int bodyLimit = Math.Max(D(38), workArea.Bottom - bodyTop - D(73));
        bool statusInHeader = view != View.Editor && width >= D(650);
        int statusLeft = width - D(HeaderActionsWidth + HeaderStatusWidth + 12);

        header.SetBounds(left, headerTop, width, headerHeight);
        rule.SetBounds(left, header.Bottom + D(2), width, 1);
        BuildHeader(statusInHeader ? statusLeft - D(8) : width - D(HeaderActionsWidth + 12));

        int bodyHeight = view == View.Editor
            ? BuildEditor(bodyLimit, draft)
            : BuildNotes(width, bodyLimit);
        body.SetBounds(left, bodyTop, width, bodyHeight);
        status.TextAlign = statusInHeader ? ContentAlignment.MiddleRight : ContentAlignment.MiddleLeft;
        if (statusInHeader)
        {
            status.SetBounds(left + statusLeft, headerTop + D(12), D(HeaderStatusWidth), D(24));
            status.BringToFront();
        }
        else
        {
            status.SetBounds(left, bodyTop + bodyHeight + D(6), width, D(24));
        }

        body.ResumeLayout();
        ResumeLayout();

        if (body.AutoScroll)
        {
            body.AutoScrollPosition = new Point(0, scroll);
            if (revealIndex is int index)
                body.ScrollControlIntoView(body.Controls[index]);
        }
    }

    private void BuildHeader(int captionWidth)
    {
        string mode = view switch
        {
            View.Order => "调整顺序",
            View.Editor => editingIndex.HasValue ? "编辑备忘" : "新增备忘",
            _ => string.Empty
        };
        var title = new PromptCaption(mode, headingFont, interfaceFont, D(12));
        title.SetBounds(0, 0, captionWidth, header.Height);
        header.Controls.Add(title);

        switch (view)
        {
            case View.Notes:
                if (notes.Length > 1)
                    AddHeaderButton("排序", ActionIcon.Sort, () => ChangeView(View.Order));
                AddHeaderButton("新增", ActionIcon.Add, () => OpenEditor(null), primary: true);
                break;
            case View.Order:
                AddHeaderButton("完成", ActionIcon.Check, () => ChangeView(View.Notes), primary: true);
                break;
            case View.Editor:
                AddHeaderButton("取消", ActionIcon.Cancel, () => ChangeView(View.Notes));
                AddHeaderButton("保存", ActionIcon.Check, SaveEditor, primary: true);
                break;
        }
    }

    private void AddHeaderButton(string text, ActionIcon icon, Action action, bool primary = false)
    {
        var button = MakeButton(text, icon, action, primary);
        int width = D(primary ? PrimaryActionWidth : SecondaryActionWidth);
        int right = primary ? header.Width : header.Width - D(PrimaryActionWidth + HeaderActionGap);
        button.SetBounds(right - width, (header.Height - D(38)) / 2, width, D(38));
        header.Controls.Add(button);
        if (primary)
            primaryAction = button;
    }

    private int BuildEditor(int limit, string? draft)
    {
        int height = Math.Min(D(250), limit);
        body.Padding = new Padding(D(18), D(15), D(15), D(15));
        string text = draft ?? (editingIndex.HasValue ? notes[editingIndex.Value] : string.Empty);
        editor = new MemoEditor { Font = text.Length == 0 ? readingFont : NoteFont(text) };
        editor.GotFocus += (_, _) => body.Invalidate();
        editor.LostFocus += (_, _) => body.Invalidate();
        body.Controls.Add(editor);
        editor.Text = text;
        return height;
    }

    private void PaintEditorSurface(object? sender, PaintEventArgs e)
    {
        if (view != View.Editor)
            return;

        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var outline = RoundedRectangle(body.ClientRectangle, D(14));
        using var fill = new SolidBrush(Surface);
        e.Graphics.FillPath(fill, outline);
        if (editor?.Focused == true)
        {
            using var indicator = new SolidBrush(Accent);
            e.Graphics.FillRectangle(indicator, D(8), D(16), D(2), D(23));
        }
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

        int toolsWidth = D(view == View.Order ? 86 : 76);
        using Graphics graphics = CreateGraphics();
        MemoPreview.ContentLayout[] layouts = MeasureRows(graphics, width - toolsWidth);
        int total = layouts.Sum(RowHeight);
        if (total > limit)
        {
            width -= SystemInformation.VerticalScrollBarWidth;
            layouts = MeasureRows(graphics, width - toolsWidth);
            total = layouts.Sum(RowHeight);
        }

        int top = 0;
        for (int i = 0; i < notes.Length; i++)
        {
            int height = RowHeight(layouts[i]);
            Control row = BuildRow(i, width, toolsWidth, height, layouts[i]);
            row.Location = new Point(0, top);
            body.Controls.Add(row);
            top += height;
        }

        int visibleHeight = Math.Min(total, limit);
        if (total > visibleHeight)
        {
            body.AutoScroll = true;
            body.AutoScrollMinSize = new Size(0, total);
        }

        return visibleHeight;
    }

    private MemoPreview.ContentLayout[] MeasureRows(Graphics graphics, int memoWidth)
    {
        int textWidth = Math.Max(1, memoWidth - 2 * D(12));
        return notes.Select(note => MemoPreview.Measure(graphics, note, textWidth, D(3), memoFont, readingFont)).ToArray();
    }

    private int RowHeight(MemoPreview.ContentLayout layout) => Math.Max(D(46), layout.Height + D(20));

    private Font NoteFont(string text) => HasCjkText(text) ? readingFont : memoFont;

    private Control BuildRow(int index, int width, int toolsWidth, int height, MemoPreview.ContentLayout layout)
    {
        string note = notes[index];
        var row = new Panel { Size = new Size(width, height), BackColor = Background };
        var separator = new Label { BackColor = Divider, TabStop = false };
        separator.SetBounds(0, height - 1, width, 1);
        var preview = new MemoPreview(note, layout, D(12));
        preview.SetBounds(0, 0, width - toolsWidth, height - 1);
        preview.Click += (_, _) => Copy(note);
        row.Controls.Add(preview);

        if (view == View.Order)
        {
            AddRowButton("↑", "上移备忘", ActionIcon.Up, width - D(80), D(34), index > 0, () => MoveNote(index, -1));
            AddRowButton("↓", "下移备忘", ActionIcon.Down, width - D(42), D(34), index + 1 < notes.Length, () => MoveNote(index, 1));
        }
        else
        {
            AddRowButton("编辑", "编辑备忘", ActionIcon.Edit, width - D(72), D(68), true, () => OpenEditor(index));
        }

        row.Controls.Add(separator);
        return row;

        void AddRowButton(string text, string name, ActionIcon icon, int left, int buttonWidth, bool enabled, Action action)
        {
            var button = MakeButton(text, icon, action);
            button.AccessibleName = name;
            button.Enabled = enabled;
            button.SetBounds(left, (height - D(36)) / 2, buttonWidth, D(36));
            row.Controls.Add(button);
        }
    }

    private ActionButton MakeButton(string text, ActionIcon icon, Action action, bool primary = false)
    {
        var button = new ActionButton(text, icon, primary, D(12), D(2), D(16), D(7));
        button.Click += (_, _) => action();
        return button;
    }

    private void ChangeView(View next)
    {
        bool preserveScroll = view != View.Editor && next != View.Editor;
        int? editedNote = view == View.Editor && next == View.Notes ? editingIndex : null;
        view = next;
        SetStatus(string.Empty);
        Render(preserveScroll, editedNote);
        if (editedNote is int index)
            FocusMemo(index);
        else if (next != View.Editor)
            primaryAction?.Focus();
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
        // Rich Edit returns LF. Keep the original string when saving an unchanged note.
        text = text.Replace("\r\n", "\n");
        text = editingIndex.HasValue && text == notes[index].Replace("\r\n", "\n")
            ? notes[index]
            : text.Replace("\n", "\r\n");
        string[] updated = editingIndex.HasValue ? (string[])notes.Clone() : [.. notes, text];
        updated[index] = text;
        if (!TrySave(updated))
            return;

        view = View.Notes;
        Render(revealIndex: index);
        FocusMemo(index);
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
            var row = body.Controls[to];
            ActionIcon direction = offset < 0 ? ActionIcon.Up : ActionIcon.Down;
            var mover = row.Controls.OfType<ActionButton>().First(button => button.Icon == direction);
            if (!mover.Focus())
                FocusMemo(to);
            SetStatus("顺序已保存", transient: true);
        }
    }

    private void FocusMemo(int index) => body.Controls[index].Controls.OfType<MemoPreview>().First().Focus();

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
        status.ForeColor = transient ? Success : Warning;
        if (message.Length > 0 && status.Text == message)
            status.AccessibilityObject.RaiseLiveRegionChanged();
        else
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
            readingFont.Dispose();
        }
    }
}

