using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms.Automation;
using static PlainDesk.DesktopTheme;

namespace PlainDesk;

internal sealed class DesktopPanel : Form
{
    private enum View { Notes, Editor, Reader, Order }

    private const int PrimaryActionWidth = 88;
    private const int SecondaryActionWidth = 76;
    private const int HeaderActionGap = 8;
    private const int HeaderActionsWidth = PrimaryActionWidth + SecondaryActionWidth + HeaderActionGap;
    private const int HeaderStatusWidth = 135;

    private readonly Font headingFont = CreateMonoFont(14f, FontStyle.Bold);
    private readonly Font interfaceFont = new("Microsoft YaHei UI", 10f);
    private Font memoFont;
    private Font readingFont;
    private readonly Panel header = new();
    private readonly Panel body = new();
    private readonly Label rule = new();
    private readonly Label status = new();
    private readonly System.Windows.Forms.Timer statusTimer = new() { Interval = 1500 };
    private readonly System.Windows.Forms.Timer draftTimer = new() { Interval = 300 };
    private readonly System.Windows.Forms.Timer copyTimer = new() { Interval = 1600 };
    private readonly Panel toolbar = new();
    private readonly Label searchLabel = new();
    private readonly TextBox search = new();
    private readonly Dictionary<Guid, Control> rows = new();
    private readonly Dictionary<Guid, Label> copyLabels = new();
    private readonly Action<Memo[]> save;
    private readonly Action<MemoDraft?> saveDraft;
    private readonly Action<DesktopPreferences> savePreferences;
    private readonly Action<string> writeClipboard;
    private Memo[] notes;
    private DesktopPreferences preferences;
    private MemoDraft? draft;
    private bool draftDirty;
    private (Memo Note, int Index)? deleted;
    private Guid? copiedId;
    private bool copySucceeded;
    private View view;
    private Guid? openId;
    private MemoEditor? editor;
    private ActionButton? primaryAction;
    private Rectangle workArea;
    private int dpi = 96;

    public DesktopPanel(Memo[] notes, Action<Memo[]> save, MemoDraft? recoveredDraft, Action<MemoDraft?> saveDraft,
        DesktopPreferences preferences, Action<DesktopPreferences> savePreferences, Action<string>? writeClipboard = null)
    {
        this.notes = notes;
        this.save = save;
        this.saveDraft = saveDraft;
        this.savePreferences = savePreferences;
        this.writeClipboard = writeClipboard ?? WriteClipboard;
        this.preferences = preferences;
        memoFont = CreateMonoFont(preferences.TextSize / 10f);
        readingFont = new Font("Microsoft YaHei UI", preferences.TextSize / 10f);

        if (recoveredDraft is { Text: not null })
        {
            Memo? saved = notes.FirstOrDefault(note => note.Id == (recoveredDraft.MemoId ?? recoveredDraft.NewMemoId));
            if (saved is not null && Normalize(saved.Text) == Normalize(recoveredDraft.Text))
            {
                draftDirty = true;
            }
            else
            {
                openId = notes.Any(note => note.Id == recoveredDraft.MemoId) ? recoveredDraft.MemoId : null;
                draft = recoveredDraft with { MemoId = openId, NewMemoId = saved is null ? recoveredDraft.NewMemoId : null };
                view = View.Editor;
            }
        }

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
        search.PlaceholderText = "搜索完整备忘";
        search.AccessibleName = "全文搜索";
        search.BackColor = Surface;
        search.ForeColor = DesktopTheme.Text;
        search.BorderStyle = BorderStyle.FixedSingle;
        search.TextChanged += (_, _) => Render();
        searchLabel.Text = "搜索";
        searchLabel.ForeColor = Muted;
        searchLabel.TextAlign = ContentAlignment.MiddleLeft;
        Controls.AddRange([header, rule, searchLabel, search, toolbar, body, status]);
        body.Paint += PaintEditorSurface;
        statusTimer.Tick += (_, _) =>
        {
            statusTimer.Stop();
            status.Text = string.Empty;
        };
        draftTimer.Tick += (_, _) =>
        {
            draftTimer.Stop();
            FlushDraft();
        };
        copyTimer.Tick += (_, _) =>
        {
            copyTimer.Stop();
            if (copiedId is Guid id && copyLabels.TryGetValue(id, out Label? label))
                label.Text = string.Empty;
            copiedId = null;
        };
        if (draftDirty)
            draftTimer.Start();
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

    public void ApplyPreferences(DesktopPreferences updated)
    {
        preferences = updated;
        if (Math.Abs(memoFont.Size - updated.TextSize / 10f) < 0.001f)
        {
            Render(preserveScroll: true);
            return;
        }
        using var previousMemoFont = memoFont;
        using var previousReadingFont = readingFont;
        memoFont = CreateMonoFont(updated.TextSize / 10f);
        readingFont = new Font("Microsoft YaHei UI", updated.TextSize / 10f);
        Render(preserveScroll: true);
    }

    private void Render(bool preserveScroll = false, Guid? revealId = null)
    {
        bool editorFocused = editor?.Focused == true;
        int caret = editor?.SelectionStart ?? 0;
        int selectionLength = editor?.SelectionLength ?? 0;
        int scroll = preserveScroll ? -body.AutoScrollPosition.Y : 0;
        editor = null;
        primaryAction = null;

        SuspendLayout();
        body.SuspendLayout();
        ClearControls(header);
        ClearControls(toolbar);
        ClearControls(body);
        rows.Clear();
        copyLabels.Clear();
        body.AutoScroll = false;
        body.AutoScrollMinSize = Size.Empty;
        body.Padding = Padding.Empty;

        int inset = Math.Clamp(workArea.Width / 24, D(20), D(44));
        int width = Math.Max(1, Math.Min(D(preferences.ListWidth), workArea.Width - 2 * inset));
        int left = workArea.Left + inset;
        int headerTop = workArea.Top + inset;
        int headerHeight = D(48);
        int bodyTop = headerTop + headerHeight + D(14);
        search.Visible = view == View.Notes;
        searchLabel.Visible = view == View.Notes;
        toolbar.Visible = view is View.Editor or View.Notes;
        if (view == View.Notes)
        {
            searchLabel.SetBounds(left + D(3), bodyTop + D(4), D(47), search.PreferredHeight);
            search.SetBounds(left + D(50), bodyTop + D(4), width - D(deleted.HasValue ? 148 : 50), search.PreferredHeight);
            if (deleted.HasValue)
            {
                toolbar.SetBounds(left + width - D(90), bodyTop, D(90), D(34));
                AddToolbarButton("撤销删除", ActionIcon.Undo, 0, 90, UndoDelete);
            }
            bodyTop += D(43);
        }
        else if (view == View.Editor)
        {
            toolbar.SetBounds(left, bodyTop - D(2), width, D(68));
            BuildEditorToolbar(width);
            bodyTop += D(69);
        }
        int bodyLimit = Math.Max(D(38), workArea.Bottom - bodyTop - D(73));
        bool statusInHeader = view != View.Editor && width >= D(650);
        int statusLeft = width - D(HeaderActionsWidth + HeaderStatusWidth + 12);

        header.SetBounds(left, headerTop, width, headerHeight);
        rule.SetBounds(left, header.Bottom + D(2), width, 1);
        BuildHeader(statusInHeader ? statusLeft - D(8) : width - D(HeaderActionsWidth + 12));

        int bodyHeight = view == View.Editor
            ? BuildEditor(bodyLimit)
            : view == View.Reader ? BuildReader(bodyLimit) : BuildNotes(width, bodyLimit);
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
            if (revealId is Guid id && rows.TryGetValue(id, out Control? row))
                body.ScrollControlIntoView(row);
        }
        if (editorFocused && editor is not null)
        {
            editor.Select(caret, selectionLength);
            editor.Focus();
        }
    }

    private void BuildHeader(int captionWidth)
    {
        string mode = view switch
        {
            View.Order => "调整顺序",
            View.Editor => openId.HasValue ? "编辑备忘" : "新增备忘",
            View.Reader => "查看全文",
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
                AddHeaderButton("取消", ActionIcon.Cancel, CancelEditor);
                AddHeaderButton("保存", ActionIcon.Check, SaveEditor, primary: true);
                break;
            case View.Reader:
                AddHeaderButton("复制", ActionIcon.Copy, CopySelection);
                AddHeaderButton("返回", ActionIcon.Cancel, ReturnToNotes, primary: true);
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

    private void BuildEditorToolbar(int width)
    {
        var wrap = new CheckBox { Text = "自动折行", Checked = preferences.Wrap, AutoSize = true };
        wrap.Location = new Point(D(3), D(11));
        var label = new Label { Text = "Tab 宽度", AutoSize = true, Location = new Point(D(109), D(12)) };
        var tabs = new NumericUpDown
        {
            Minimum = 2, Maximum = 8, Value = preferences.TabWidth, AccessibleName = "Tab 显示宽度",
            BackColor = Surface, ForeColor = DesktopTheme.Text
        };
        tabs.SetBounds(D(171), D(7), D(50), D(29));
        toolbar.Controls.AddRange([wrap, label, tabs]);
        wrap.CheckedChanged += (_, _) => UpdateEditorPreferences(preferences with { Wrap = wrap.Checked });
        tabs.ValueChanged += (_, _) => UpdateEditorPreferences(preferences with { TabWidth = (int)tabs.Value });

        if (openId.HasValue)
        {
            AddToolbarButton("复制为新备忘", ActionIcon.Add, Math.Max(0, (width - D(216)) * 96 / dpi), 126, DuplicateMemo, 32);
            AddToolbarButton("删除", ActionIcon.Cancel, Math.Max(128, (width - D(82)) * 96 / dpi), 82, DeleteMemo, 32);
        }
    }

    private void AddToolbarButton(string text, ActionIcon icon, int left, int width, Action action, int top = 0)
    {
        var button = MakeButton(text, icon, action);
        button.SetBounds(D(left), D(top), D(width), D(32));
        toolbar.Controls.Add(button);
    }

    private void UpdateEditorPreferences(DesktopPreferences updated)
    {
        try
        {
            savePreferences(updated);
            preferences = updated;
            editor?.ApplyDisplayOptions(updated.Wrap, updated.TabWidth);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Render();
            SetStatus("无法保存编辑器设置。");
        }
    }

    private int BuildEditor(int limit)
    {
        int height = Math.Min(D(250), limit);
        body.Padding = new Padding(D(18), D(15), D(15), D(15));
        string text = draft?.Text ?? CurrentMemo()?.Text ?? string.Empty;
        editor = new MemoEditor { Font = text.Length == 0 ? readingFont : NoteFont(text) };
        editor.GotFocus += (_, _) => body.Invalidate();
        editor.LostFocus += (_, _) => body.Invalidate();
        body.Controls.Add(editor);
        editor.Text = text;
        editor.ApplyDisplayOptions(preferences.Wrap, preferences.TabWidth);
        editor.TextChanged += (_, _) =>
        {
            if (editor is not null)
                UpdateDraft(new MemoDraft(openId, editor.Text, openId.HasValue ? null : draft?.NewMemoId ?? Guid.NewGuid()));
        };
        return height;
    }

    private int BuildReader(int limit)
    {
        string text = CurrentMemo()?.Text ?? string.Empty;
        body.Padding = new Padding(D(18), D(15), D(15), D(15));
        var reader = new MemoEditor { Font = NoteFont(text), ReadOnly = true, AccessibleName = "备忘全文" };
        body.Controls.Add(reader);
        reader.Text = text;
        reader.ApplyDisplayOptions(preferences.Wrap, preferences.TabWidth);
        return Math.Min(D(490), limit);
    }

    private void PaintEditorSurface(object? sender, PaintEventArgs e)
    {
        if (view is not (View.Editor or View.Reader) || body.Width == 0 || body.Height == 0)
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
        string query = search.Text.Trim();
        Memo[] visible = view == View.Order || query.Length == 0
            ? notes
            : notes.Where(note => note.Text.Contains(query, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (visible.Length == 0)
        {
            int height = Math.Min(D(73), limit);
            var empty = new Label
            {
                Text = notes.Length == 0 ? "点「新增」放入常用命令或文字。" : "没有匹配的备忘。",
                BackColor = Background,
                ForeColor = Muted,
                TextAlign = ContentAlignment.MiddleLeft,
                Padding = new Padding(D(12), 0, D(8), 0),
                Dock = DockStyle.Fill
            };
            body.Controls.Add(empty);
            return height;
        }

        int toolsWidth = D(view == View.Order ? 135 : 203);
        using Graphics graphics = CreateGraphics();
        MemoPreview.ContentLayout[] layouts = MeasureRows(graphics, visible, width - toolsWidth);
        int total = layouts.Sum(RowHeight);
        if (total > limit)
        {
            width -= SystemInformation.VerticalScrollBarWidth;
            layouts = MeasureRows(graphics, visible, width - toolsWidth);
            total = layouts.Sum(RowHeight);
        }

        int top = 0;
        for (int i = 0; i < visible.Length; i++)
        {
            int height = RowHeight(layouts[i]);
            Control row = BuildRow(visible[i], i, width, toolsWidth, height, layouts[i]);
            row.Location = new Point(0, top);
            body.Controls.Add(row);
            rows.Add(visible[i].Id, row);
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

    private MemoPreview.ContentLayout[] MeasureRows(Graphics graphics, Memo[] visible, int memoWidth)
    {
        int textWidth = Math.Max(1, memoWidth - 2 * D(12));
        return visible.Select(note => MemoPreview.Measure(graphics, note.Text, textWidth, D(3), memoFont, readingFont)).ToArray();
    }

    private int RowHeight(MemoPreview.ContentLayout layout) => Math.Max(D(46), layout.Height + D(20));

    private Font NoteFont(string text) => HasCjkText(text) ? readingFont : memoFont;

    private Control BuildRow(Memo note, int index, int width, int toolsWidth, int height, MemoPreview.ContentLayout layout)
    {
        var row = new Panel { Size = new Size(width, height), BackColor = Background };
        var separator = new Label { BackColor = Divider, TabStop = false };
        separator.SetBounds(0, height - 1, width, 1);
        var preview = new MemoPreview(note.Text, layout, D(12));
        preview.SetBounds(0, 0, Math.Max(1, width - toolsWidth), height - 1);
        preview.Click += (_, _) => Copy(note);
        row.Controls.Add(preview);

        if (view == View.Order)
        {
            AddRowButton("置顶", "移到最前", ActionIcon.Top, width - D(133), D(55), index > 0, () => MoveNote(index, 0, ActionIcon.Top));
            AddRowButton("↑", "上移备忘", ActionIcon.Up, width - D(77), D(34), index > 0, () => MoveNote(index, index - 1, ActionIcon.Up));
            AddRowButton("↓", "下移备忘", ActionIcon.Down, width - D(42), D(34), index + 1 < notes.Length, () => MoveNote(index, index + 1, ActionIcon.Down));
        }
        else
        {
            var feedback = new Label
            {
                AutoEllipsis = true, LiveSetting = AutomationLiveSetting.Polite, TextAlign = ContentAlignment.MiddleCenter
            };
            feedback.SetBounds(width - D(201), (height - D(29)) / 2, D(65), D(29));
            row.Controls.Add(feedback);
            copyLabels.Add(note.Id, feedback);
            if (copiedId == note.Id)
                SetCopyLabel(feedback);
            AddRowButton("全文", "只读查看全文", ActionIcon.Read, width - D(136), D(62), true, () => OpenReader(note.Id));
            AddRowButton("编辑", "编辑备忘", ActionIcon.Edit, width - D(71), D(68), true, () => OpenEditor(note.Id));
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
        bool preserveScroll = view is View.Notes or View.Order && next is View.Notes or View.Order;
        Guid? editedNote = next == View.Notes ? openId : null;
        view = next;
        SetStatus(string.Empty);
        Render(preserveScroll, editedNote);
        if (editedNote is Guid id)
            FocusMemo(id);
        else if (next != View.Editor)
            primaryAction?.Focus();
    }

    private Memo? CurrentMemo() => notes.FirstOrDefault(note => note.Id == openId);

    private void OpenEditor(Guid? id)
    {
        openId = id;
        draft = null;
        ChangeView(View.Editor);
        if (editor is not null)
        {
            editor.SelectionStart = editor.TextLength;
            editor.Focus();
        }
    }

    private void OpenReader(Guid id)
    {
        openId = id;
        ChangeView(View.Reader);
        body.Controls[0].Focus();
    }

    private void ReturnToNotes() => ChangeView(View.Notes);

    private void CancelEditor()
    {
        if (ClearDraft())
            ReturnToNotes();
    }

    private void UpdateDraft(MemoDraft? updated)
    {
        draft = updated;
        draftDirty = true;
        draftTimer.Stop();
        draftTimer.Start();
    }

    public bool FlushDraft()
    {
        if (!draftDirty)
            return true;

        try
        {
            saveDraft(draft);
            draftDirty = false;
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            SetStatus("无法保存草稿，请检查数据文件夹后重试。");
            return false;
        }
    }

    private bool ClearDraft()
    {
        MemoDraft? original = draft;
        bool wasDirty = draftDirty;
        draftTimer.Stop();
        draft = null;
        draftDirty = true;
        if (FlushDraft())
            return true;
        draft = original;
        draftDirty = wasDirty;
        return false;
    }

    private void DuplicateMemo()
    {
        Memo? original = CurrentMemo();
        if (original is null)
            return;

        MemoDraft? previous = draft;
        bool wasDirty = draftDirty;
        draft = new MemoDraft(null, editor?.Text ?? original.Text, Guid.NewGuid());
        draftDirty = true;
        if (!FlushDraft())
        {
            draft = previous;
            draftDirty = wasDirty;
            return;
        }
        openId = null;
        Render();
        editor?.Focus();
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

        int index = Array.FindIndex(notes, note => note.Id == openId);
        // Rich Edit returns LF. Keep the original string when saving an unchanged note.
        text = Normalize(text);
        text = index >= 0 && text == Normalize(notes[index].Text)
            ? notes[index].Text
            : text.Replace("\n", "\r\n");
        if (!FlushDraft())
            return;
        Guid newId = draft?.NewMemoId is Guid id && id != Guid.Empty ? id : Guid.NewGuid();
        Memo memo = index >= 0 ? notes[index] with { Text = text } : new Memo(newId, text);
        Memo[] updated = index >= 0 ? (Memo[])notes.Clone() : [.. notes, memo];
        if (index >= 0)
            updated[index] = memo;
        if (!TrySave(updated))
            return;

        bool draftCleared = ClearDraft();
        if (!draftCleared)
            UpdateDraft(null);
        openId = memo.Id;
        view = View.Notes;
        Render(revealId: memo.Id);
        FocusMemo(memo.Id);
        SetStatus(draftCleared ? "已保存" : "已保存备忘，正在重试清理草稿。", transient: draftCleared);
    }

    private void DeleteMemo()
    {
        int index = Array.FindIndex(notes, note => note.Id == openId);
        if (index < 0)
            return;
        Memo memo = notes[index];
        if (!TrySave(notes.Where(note => note.Id != memo.Id).ToArray()))
            return;
        deleted = (memo, index);
        if (!ClearDraft())
            UpdateDraft(null);
        openId = null;
        view = View.Notes;
        Render();
        SetStatus("已删除，可撤销。", transient: true);
    }

    private void UndoDelete()
    {
        if (deleted is not { } undo)
            return;
        var updated = notes.ToList();
        updated.Insert(Math.Min(undo.Index, updated.Count), undo.Note);
        if (!TrySave(updated.ToArray()))
            return;
        deleted = null;
        Render(revealId: undo.Note.Id);
        FocusMemo(undo.Note.Id);
        SetStatus("已撤销删除", transient: true);
    }

    private void MoveNote(int from, int to, ActionIcon direction)
    {
        var updated = notes.ToList();
        Memo moved = updated[from];
        updated.RemoveAt(from);
        updated.Insert(to, moved);
        if (TrySave(updated.ToArray()))
        {
            Render(preserveScroll: true, revealId: moved.Id);
            var row = rows[moved.Id];
            var mover = row.Controls.OfType<ActionButton>().First(button => button.Icon == direction);
            if (!mover.Focus())
                FocusMemo(moved.Id);
            SetStatus("顺序已保存", transient: true);
        }
    }

    private void FocusMemo(Guid id)
    {
        if (rows.TryGetValue(id, out Control? row))
            row.Controls.OfType<MemoPreview>().First().Focus();
    }

    private static string Normalize(string text) => text.Replace("\r\n", "\n");

    private bool TrySave(Memo[] updated)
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

    private void Copy(Memo note)
    {
        try
        {
            writeClipboard(note.Text);
            ShowCopyResult(note.Id, true);
        }
        catch (ExternalException)
        {
            ShowCopyResult(note.Id, false);
        }
    }

    private void CopySelection()
    {
        string? selection = body.Controls.OfType<MemoEditor>().FirstOrDefault()?.SelectedText;
        if (string.IsNullOrEmpty(selection))
        {
            SetStatus("请先选中要复制的文字。");
            return;
        }
        try
        {
            writeClipboard(selection);
            SetStatus("已复制选中文字", transient: true);
        }
        catch (ExternalException)
        {
            SetStatus("剪贴板暂时不可用，请重试。");
        }
    }

    private static void WriteClipboard(string text)
    {
        var data = new DataObject();
        data.SetData(DataFormats.UnicodeText, false, text);
        Clipboard.SetDataObject(data, copy: true, retryTimes: 4, retryDelay: 40);
    }

    private void ShowCopyResult(Guid id, bool success)
    {
        if (copiedId is Guid previous && copyLabels.TryGetValue(previous, out Label? priorLabel))
            priorLabel.Text = string.Empty;
        copiedId = id;
        copySucceeded = success;
        if (copyLabels.TryGetValue(id, out Label? label))
            SetCopyLabel(label);
        else
            SetStatus(success ? "已复制" : "剪贴板暂时不可用。", transient: success);
        copyTimer.Stop();
        copyTimer.Start();
    }

    private void SetCopyLabel(Label label)
    {
        label.ForeColor = copySucceeded ? Success : Warning;
        label.Text = copySucceeded ? "已复制" : "复制失败";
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
        if (disposing && !IsDisposed)
            FlushDraft();
        base.Dispose(disposing);
        if (disposing)
        {
            statusTimer.Dispose();
            draftTimer.Dispose();
            copyTimer.Dispose();
            headingFont.Dispose();
            interfaceFont.Dispose();
            memoFont.Dispose();
            readingFont.Dispose();
        }
    }
}

