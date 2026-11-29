using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using static PlainDesk.DesktopTheme;

namespace PlainDesk;

internal sealed partial class DesktopPanel
{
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
                UpdateDraft(new MemoDraft(openId, editor.Text, openId.HasValue ? null : draft?.NewMemoId ?? Guid.NewGuid(),
                    openId.HasValue ? draft?.OriginalText ?? CurrentMemo()?.Text : null));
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

    private static string Normalize(string text) => text.Replace("\r\n", "\n");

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
}
