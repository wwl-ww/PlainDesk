using System.Drawing.Drawing2D;
using static PlainDesk.DesktopTheme;

namespace PlainDesk;

internal sealed partial class DesktopPanel
{
    private CheckedListBox? folderPicker;
    private List<Guid>? folderMembers;

    private sealed record FolderCandidate(Memo Entry)
    {
        public override string ToString() => Entry.ListLabel();
    }

    private int BuildEditorToolbar(int width)
    {
        MemoKind[] kinds = [MemoKind.Script, MemoKind.Link, MemoKind.Software, MemoKind.File,
            MemoKind.Memo, MemoKind.Todo, MemoKind.Tip, MemoKind.Folder];
        if (isCollection)
            kinds = kinds[..^1];
        MemoKind current = EditorKind();
        int left = D(44);
        int buttonWidth = D(72);
        int stepX = buttonWidth + D(4);
        int stepY = D(38);
        int columns = Math.Clamp((width - left + D(4)) / stepX, 1, kinds.Length);
        if (toolbar.Controls.Count == 0 || toolbar.Width != width || editorToolbarDpi != dpi)
        {
            ClearControls(toolbar);
            toolbar.Controls.Add(new Label { Text = "类型", ForeColor = Muted, AutoSize = true, Location = new Point(D(2), D(8)) });
            for (int i = 0; i < kinds.Length; i++)
            {
                MemoKind kind = kinds[i];
                var button = MakeButton(kind.Label(), EntryTypeLabel.IconFor(kind), () => SelectEditorKind(kind));
                button.AccessibleName = kind == MemoKind.Software ? "软件（快捷方式）" : kind.Label();
                button.Tag = kind;
                button.SetBounds(left + i % columns * stepX, i / columns * stepY, buttonWidth, D(34));
                toolbar.Controls.Add(button);
            }
            editorToolbarDpi = dpi;
        }
        foreach (ActionButton button in toolbar.Controls.OfType<ActionButton>())
        {
            button.Primary = Equals(button.Tag, current);
            button.AccessibleDescription = button.Primary ? "当前类型" : null;
        }
        return (kinds.Length + columns - 1) / columns * stepY + D(8);
    }

    private void SelectEditorKind(MemoKind kind)
    {
        if (kind == EditorKind())
            return;
        UpdateEditorDraft(kind);
        SetStatus(string.Empty);
        Render();
        toolbar.Controls.OfType<ActionButton>().First(button => Equals(button.Tag, kind)).Focus();
    }

    private MemoKind EditorKind() => draft?.Kind is MemoKind kind && Enum.IsDefined(kind)
        ? kind : CurrentMemo()?.Kind ?? MemoKind.Memo;

    private ScriptShell EditorShell() => draft?.Shell is ScriptShell shell && Enum.IsDefined(shell)
        ? shell : CurrentMemo()?.Shell ?? ScriptShell.PowerShell;

    private void SelectScriptShell(ScriptShell shell)
    {
        if (shell == EditorShell())
            return;
        UpdateEditorDraft(shell: shell);
        SetStatus(string.Empty);
        string fieldName = EditorFieldName();
        contentCaption!.Text = fieldName;
        editor!.AccessibleName = fieldName;
        foreach (ActionButton button in body.Controls.OfType<ActionButton>().Where(button => button.Tag is ScriptShell))
        {
            button.Primary = Equals(button.Tag, shell);
            button.AccessibleDescription = button.Primary ? "当前命令解释器" : null;
            if (button.Primary)
                button.Focus();
        }
    }

    private string EditorFieldName() => EditorKind() switch
    {
        MemoKind.Link => "链接网址",
        MemoKind.Software => "软件或快捷方式路径",
        MemoKind.File => "文件夹路径",
        MemoKind.Script => $"{EditorShell().Label()} 命令",
        MemoKind.Todo => "待办事项",
        MemoKind.Tip => "生活贴士",
        MemoKind.Folder => "选入已有条目",
        _ => "备忘正文"
    };

    private void ChooseEntryFile()
    {
        using var dialog = new OpenFileDialog
        {
            Title = "选择软件或 Windows 快捷方式",
            Filter = "应用和快捷方式 (*.exe;*.lnk)|*.exe;*.lnk",
            DereferenceLinks = false
        };
        using var owner = partitionTitle is null ? null : new DesktopDialogOwner();
        if (dialog.ShowDialog((IWin32Window?)owner ?? this) == DialogResult.OK)
            SetPickedPath(dialog.FileName);
    }

    private void ChooseEntryFolder()
    {
        using var dialog = new FolderBrowserDialog { Description = "选择文件夹", UseDescriptionForTitle = true };
        using var owner = partitionTitle is null ? null : new DesktopDialogOwner();
        if (dialog.ShowDialog((IWin32Window?)owner ?? this) == DialogResult.OK)
            SetPickedPath(dialog.SelectedPath);
    }

    private void SetPickedPath(string path)
    {
        if (editor is null)
            return;
        editor.Text = path;
        if (editor is MemoEditor)
            Render();
        editor?.Focus();
    }

    private int BuildEditor(int width, int limit)
    {
        MemoKind kind = EditorKind();
        Memo? saved = CurrentMemo();
        string text = draft?.Text ?? (saved?.Kind != MemoKind.Folder ? saved?.Text : null) ?? string.Empty;
        bool collection = kind == MemoKind.Folder;
        bool address = kind is MemoKind.Link or MemoKind.Software or MemoKind.File;
        bool folder = kind == MemoKind.File;
        bool hasPicker = folder || kind == MemoKind.Software;
        string fieldName = EditorFieldName();
        bool singleLine = address && !text.Contains('\n') && !text.Contains('\r');
        int labelHeight = D(32);
        int titleHeight = D(38);
        int shellTop = labelHeight + titleHeight + D(12);
        int shellLabelWidth = TextRenderer.MeasureText("命令解释器", Font).Width + D(8);
        int shellGap = D(4);
        int cmdWidth = D(68);
        int powershellWidth = D(122);
        int pickerWidth = D(folder ? 126 : 104);
        int fieldCaptionWidth = hasPicker ? TextRenderer.MeasureText(fieldName, Font).Width : 0;
        int shellStep = labelHeight + shellGap;
        int contentLabelTop = shellTop + ShellRows(width) * shellStep;
        int contentTop = contentLabelTop + labelHeight + PickerOffset(width);
        int preferredContentHeight = singleLine ? 40 : kind switch
        {
            MemoKind.Script or MemoKind.Memo or MemoKind.Folder => 232,
            MemoKind.Todo or MemoKind.Tip => 104,
            _ => 92
        };
        int contentHeight = Math.Min(D(preferredContentHeight), Math.Max(D(singleLine ? 40 : 74), limit - contentTop));
        int totalHeight = contentTop + contentHeight;
        if (totalHeight > limit)
        {
            width = Math.Max(1, width - SystemInformation.VerticalScrollBarWidth);
            contentLabelTop = shellTop + ShellRows(width) * shellStep;
            contentTop = contentLabelTop + labelHeight + PickerOffset(width);
            contentHeight = Math.Min(D(preferredContentHeight), Math.Max(D(singleLine ? 40 : 74), limit - contentTop));
            totalHeight = contentTop + contentHeight;
            body.AutoScroll = true;
            body.AutoScrollMinSize = new Size(0, totalHeight);
        }

        AddFieldLabel("标题（可选）", 0);
        if (openId.HasValue && !collection && !isCollection)
            AddFieldAction("复制为新条目", ActionIcon.Add, DuplicateMemo, 0, D(126));
        titleInput = CreateLineInput("标题", collection ? "留空时显示第一条的标题" : "留空时在桌面显示内容");
        titleInput.Text = draft?.Title ?? saved?.Title ?? string.Empty;
        AddEditorInput(titleInput, new Rectangle(0, labelHeight, width, titleHeight));
        titleInput.TextChanged += (_, _) => UpdateEditorDraft();

        if (kind == MemoKind.Script)
        {
            AddFieldLabel("命令解释器", shellTop);
            int shellRows = ShellRows(width);
            int cmdLeft = shellRows == 1 ? shellLabelWidth : 0;
            int cmdTop = shellRows == 1 ? shellTop : shellTop + shellStep;
            AddShellButton(ScriptShell.Cmd, cmdLeft, cmdTop, cmdWidth);
            AddShellButton(ScriptShell.PowerShell, shellRows == 3 ? 0 : cmdLeft + cmdWidth + shellGap,
                shellRows == 3 ? cmdTop + shellStep : cmdTop, powershellWidth);
        }

        contentCaption = AddFieldLabel(fieldName, contentLabelTop);
        if (collection)
        {
            var bounds = new Rectangle(0, contentTop, width, contentHeight);
            string? members = draft?.FolderContent ?? (saved?.Kind == MemoKind.Folder ? saved.Text : null);
            BuildFolderPicker(bounds, members);
            return Math.Min(totalHeight, limit);
        }
        if (folder)
            AddFieldAction("选择文件夹", ActionIcon.Folder, ChooseEntryFolder, contentLabelTop + PickerOffset(width), pickerWidth);
        else if (hasPicker)
            AddFieldAction("选择文件", ActionIcon.Paperclip, ChooseEntryFile, contentLabelTop + PickerOffset(width), pickerWidth);
        string placeholder = kind == MemoKind.Link ? "https://" : folder ? "输入或选择文件夹路径" : "输入完整路径或选择文件";
        editor = singleLine ? CreateLineInput(fieldName, placeholder)
            : new MemoEditor { Font = kind == MemoKind.Script ? memoFont : NoteFont(text), AccessibleName = fieldName };
        AddEditorInput(editor, new Rectangle(0, contentTop, width, contentHeight));
        editor.Text = text;
        if (editor is MemoEditor multiline)
            multiline.ApplyDisplayOptions(preferences.Wrap, preferences.TabWidth);
        editor.TextChanged += (_, _) => UpdateEditorDraft();
        return Math.Min(totalHeight, limit);

        Label AddFieldLabel(string label, int top)
        {
            var caption = new Label { Text = label, ForeColor = Muted, TextAlign = ContentAlignment.MiddleLeft, AutoSize = true };
            caption.Location = new Point(D(2), top + D(6));
            body.Controls.Add(caption);
            return caption;
        }

        void AddFieldAction(string label, ActionIcon icon, Action action, int top, int size)
        {
            var button = MakeButton(label, icon, action);
            button.SetBounds(Math.Max(0, width - size), top, size, labelHeight);
            body.Controls.Add(button);
        }

        int PickerOffset(int availableWidth) => hasPicker && availableWidth < fieldCaptionWidth + pickerWidth + D(10)
            ? labelHeight : 0;

        int ShellRows(int availableWidth)
        {
            if (kind != MemoKind.Script)
                return 0;
            int buttonsWidth = cmdWidth + shellGap + powershellWidth;
            return availableWidth >= shellLabelWidth + buttonsWidth ? 1 : availableWidth >= buttonsWidth ? 2 : 3;
        }

        void AddShellButton(ScriptShell shell, int left, int top, int size)
        {
            bool selected = shell == EditorShell();
            var button = MakeButton(shell.Label(), EntryTypeLabel.IconFor(MemoKind.Script, shell: shell),
                () => SelectScriptShell(shell), primary: selected);
            button.AccessibleDescription = selected ? "当前命令解释器" : null;
            button.Tag = shell;
            button.SetBounds(left, top, Math.Min(size, width - left), labelHeight);
            body.Controls.Add(button);
        }
    }

    private void BuildFolderPicker(Rectangle bounds, string? contents)
    {
        Memo[] candidates = notes.Where(note => note.Kind != MemoKind.Folder && note.Id != openId).ToArray();
        var byId = candidates.ToDictionary(note => note.Id);
        // A folder created on the full desktop may reference entries outside this partition.
        var selectedOrder = EntryFolders.ReadMembers(contents)
            .Where(id => partitionTitle is not null || byId.ContainsKey(id)).ToList();
        folderMembers = selectedOrder;
        if (candidates.Length == 0)
        {
            body.Controls.Add(new Label
            {
                Bounds = bounds, ForeColor = Muted, Text = "创建其他条目后，可以把它们选入文件夹。",
                Padding = new Padding(D(12), D(8), D(8), 0)
            });
            return;
        }

        var selected = selectedOrder.ToHashSet();
        var picker = new CheckedListBox
        {
            Bounds = bounds, BackColor = Surface, ForeColor = DesktopTheme.Text, BorderStyle = BorderStyle.None,
            IntegralHeight = false, CheckOnClick = true, AccessibleName = "选入已有条目",
            AccessibleDescription = "如果条目已经在另一个文件夹里，保存后会移到这里。"
        };
        foreach (Guid id in selectedOrder)
            if (byId.TryGetValue(id, out Memo? member))
                picker.Items.Add(new FolderCandidate(member), true);
        foreach (Memo note in candidates)
            if (!selected.Contains(note.Id))
                picker.Items.Add(new FolderCandidate(note), false);
        picker.ItemCheck += (_, e) =>
        {
            Guid id = ((FolderCandidate)picker.Items[e.Index]).Entry.Id;
            if (e.NewValue == CheckState.Checked)
                selectedOrder.Add(id);
            else
                selectedOrder.Remove(id);
            UpdateEditorDraft();
        };
        folderPicker = picker;
        body.Controls.Add(picker);
    }

    private static TextBox CreateLineInput(string label, string placeholder) => new()
    {
        AccessibleName = label, PlaceholderText = placeholder, BorderStyle = BorderStyle.None,
        BackColor = Surface, ForeColor = DesktopTheme.Text
    };

    private void AddEditorInput(TextBoxBase input, Rectangle bounds)
    {
        var field = new Panel { Bounds = bounds };
        field.Paint += (_, e) =>
        {
            if (field.ClientSize.Width <= 2 || field.ClientSize.Height <= 2)
                return;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using var outline = RoundedRectangle(Rectangle.Inflate(field.ClientRectangle, -1, -1), D(10));
            using var fill = new SolidBrush(Surface);
            e.Graphics.FillPath(fill, outline);
            using var border = new Pen(input.Focused ? Accent : Divider, D(1));
            e.Graphics.DrawPath(border, outline);
        };
        field.Controls.Add(input);
        body.Controls.Add(field);
        if (input is TextBox line)
        {
            line.SetBounds(D(12), Math.Max(0, (bounds.Height - line.PreferredHeight) / 2),
                Math.Max(1, bounds.Width - D(24)), line.PreferredHeight);
        }
        else
        {
            field.Padding = new Padding(D(14), D(10), D(14), D(10));
        }
        input.GotFocus += (_, _) => field.Invalidate();
        input.LostFocus += (_, _) => field.Invalidate();
    }

    private int BuildReader(int limit)
    {
        Memo? entry = CurrentMemo();
        bool tip = entry?.Kind == MemoKind.Tip;
        string text = entry?.Text ?? string.Empty;
        body.Padding = new Padding(D(18), D(15), D(15), D(15));
        var reader = new MemoEditor
        {
            Font = NoteFont(text), ReadOnly = true, AcceptsTab = !tip,
            AccessibleName = tip ? "贴士正文" : "条目全文"
        };
        body.Controls.Add(reader);
        if (tip && !string.IsNullOrWhiteSpace(entry?.Title))
            body.Controls.Add(new Label
            {
                Text = entry.Title, AutoEllipsis = true, Dock = DockStyle.Top, Height = D(36),
                ForeColor = Accent, UseMnemonic = false
            });
        reader.Text = text;
        reader.ApplyDisplayOptions(tip || preferences.Wrap, preferences.TabWidth);
        return Math.Min(D(490), limit);
    }

    private void PaintEditorSurface(object? sender, PaintEventArgs e)
    {
        if (view != View.Reader || body.Width == 0 || body.Height == 0)
            return;

        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var outline = RoundedRectangle(body.ClientRectangle, D(14));
        using var fill = new SolidBrush(Surface);
        e.Graphics.FillPath(fill, outline);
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
        else if (folderPicker?.Focus() != true)
            titleInput?.Focus();
    }

    private void OpenReader(Guid id)
    {
        readerReturnView = view == View.Order ? View.Order : View.Notes;
        openId = id;
        ChangeView(View.Reader);
        body.Controls[0].Focus();
    }

    private void CloseReader() => ChangeView(readerReturnView);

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

    private void UpdateEditorDraft(MemoKind? kind = null, ScriptShell? shell = null)
    {
        if (editor is not null || folderMembers is not null)
        {
            MemoKind currentKind = kind ?? EditorKind();
            string text = editor?.Text ?? draft?.Text ?? string.Empty;
            string? folderContent = folderMembers is null ? draft?.FolderContent : EntryFolders.WriteMembers(folderMembers);
            UpdateDraft(new MemoDraft(openId, text, openId.HasValue ? null : draft?.NewMemoId ?? Guid.NewGuid(),
                openId.HasValue ? draft?.OriginalText ?? CurrentMemo()?.Text : null,
                currentKind, titleInput?.Text ?? string.Empty, currentKind == MemoKind.Script ? shell ?? EditorShell() : null,
                draft?.Color, draft?.Emphasized, folderContent));
        }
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
        MemoKind kind = EditorKind();
        draft = new MemoDraft(null, editor?.Text ?? original.Text, Guid.NewGuid(), Kind: kind, Title: titleInput?.Text,
            Shell: kind == MemoKind.Script ? EditorShell() : null, Color: original.Color, Emphasized: original.Emphasized);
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
        MemoKind kind = EditorKind();
        if (editor is null && folderMembers is null)
            return;

        string text = kind == MemoKind.Folder ? EntryFolders.WriteMembers(folderMembers ?? []) : editor!.Text;
        if (kind != MemoKind.Folder && string.IsNullOrWhiteSpace(text))
        {
            SetStatus($"请输入{EditorFieldName()}。");
            editor?.Focus();
            return;
        }
        string? title = titleInput?.Text.Trim();
        if (title?.IndexOfAny(['\r', '\n']) >= 0)
        {
            SetStatus("标题请填写一行。");
            titleInput?.Focus();
            return;
        }

        int index = Array.FindIndex(notes, note => note.Id == openId);
        // Rich Edit returns LF. Keep the original string when saving an unchanged note.
        text = Normalize(text);
        text = index >= 0 && text == Normalize(notes[index].Text)
            ? notes[index].Text
            : text.Replace("\n", "\r\n");
        Guid newId = draft?.NewMemoId is Guid id && id != Guid.Empty ? id : Guid.NewGuid();
        Memo? original = index >= 0 ? notes[index] : null;
        Memo memo = new(original?.Id ?? newId, text, kind, kind == MemoKind.Todo && original?.Completed == true,
            string.IsNullOrEmpty(title) ? null : title, kind == MemoKind.Script ? EditorShell() : ScriptShell.PowerShell,
            original?.Color ?? draft?.Color ?? MemoColor.Default, original?.Emphasized ?? draft?.Emphasized ?? false,
            Group: original?.Group, PartitionId: original?.PartitionId, BranchId: original?.BranchId);
        if (!ValidateTarget(memo) || !FlushDraft())
            return;
        Memo[] updated;
        if (kind == MemoKind.Folder && original?.Kind != MemoKind.Folder)
        {
            var ordered = notes.Where(entry => entry.Id != memo.Id).ToList();
            int firstRegular = ordered.FindIndex(entry => entry.Kind != MemoKind.Folder);
            ordered.Insert(firstRegular >= 0 ? firstRegular : ordered.Count, memo);
            updated = ordered.ToArray();
        }
        else
        {
            updated = index >= 0 ? (Memo[])notes.Clone() : [.. notes, memo];
            if (index >= 0)
                updated[index] = memo;
        }
        if (kind == MemoKind.Folder)
            EntryFolders.RemoveFromOtherFolders(updated, memo.Id, EntryFolders.ReadMembers(memo.Text).Append(memo.Id).ToHashSet());
        if (!TrySave(updated))
            return;

        bool draftCleared = ClearDraft();
        if (!draftCleared)
            UpdateDraft(null);
        openId = memo.Id;
        view = View.Notes;
        Render(revealId: memo.Id);
        FocusMemo(memo.Id);
        SetStatus(draftCleared ? "已保存" : "已保存条目，正在重试清理草稿。", transient: draftCleared);
    }

    private bool ValidateTarget(Memo entry)
    {
        if (entry.GetLauncherTarget() is not LauncherTarget target)
            return true;

        try
        {
            target.Resolve();
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or FormatException)
        {
            SetStatus(error.Message);
            editor?.Focus();
            return false;
        }
    }

    private static string Normalize(string text) => text.Replace("\r\n", "\n");

    private void CopySelection()
    {
        string? selection = body.Controls.OfType<MemoEditor>().FirstOrDefault()?.SelectedText;
        if (string.IsNullOrEmpty(selection))
        {
            SetStatus("请先选中要复制的文字。");
            return;
        }
        EntryActionResult result = EntryActions.Copy(selection, writeClipboard);
        if (result.Success)
            SetStatus(result.DisplayText, transient: true, accessibleName: "已复制选中文字");
        else
            SetStatus("剪贴板暂时不可用，请重试。");
    }
}
