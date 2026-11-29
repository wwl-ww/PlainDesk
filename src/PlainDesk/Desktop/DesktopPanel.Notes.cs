using System.Windows.Forms.Automation;
using static PlainDesk.DesktopTheme;

namespace PlainDesk;

internal sealed partial class DesktopPanel
{
    private const int TypeLabelWidth = 60;
    private int BuildNotes(int width, int limit)
    {
        string query = view == View.Order ? string.Empty : search.Text.Trim();
        Memo[] visible = query.Length == 0
            ? notes
            : notes.Where(note => note.Matches(query)).ToArray();
        if (rows.Count > 0)
        {
            var visibleIds = visible.Select(note => note.Id).ToHashSet();
            foreach (Guid id in rows.Keys.Where(id => !visibleIds.Contains(id)).ToArray())
                RemoveNoteRow(id);
        }
        if (visible.Length == 0)
        {
            SetListScroll(0);
            if (emptyNotes is null)
            {
                emptyNotes = new Label
                {
                    BackColor = Background, ForeColor = Muted, TextAlign = ContentAlignment.MiddleLeft,
                    Padding = new Padding(D(12), 0, D(8), 0), Dock = DockStyle.Fill
                };
                body.Controls.Add(emptyNotes);
            }
            emptyNotes.Text = notes.Length == 0 ? "点「新增」创建条目。" : "没有匹配的条目。";
            return Math.Min(D(73), limit);
        }
        emptyNotes?.Dispose();
        emptyNotes = null;

        int toolsWidth = D(TypeLabelWidth) + D(view == View.Order ? 126 : 50);
        using Graphics graphics = CreateGraphics();
        string[] previews = visible.Select(note => SearchPreview(note, query)).ToArray();
        MemoPreview.ContentLayout[] layouts = MeasureRows(width - toolsWidth);
        int total = layouts.Sum(RowHeight);
        if (total > limit)
        {
            width -= SystemInformation.VerticalScrollBarWidth;
            layouts = MeasureRows(width - toolsWidth);
            total = layouts.Sum(RowHeight);
        }

        int scrollHeight = total > limit ? total : 0;
        if (scrollHeight == 0)
            SetListScroll(0);
        int top = body.AutoScrollPosition.Y;
        for (int i = 0; i < visible.Length; i++)
        {
            Memo note = visible[i];
            int height = RowHeight(layouts[i]);
            if (!rows.TryGetValue(note.Id, out EntryRow? row) || row.Entry != note ||
                row.Width != width || row.Height != height || row.Preview.Text != previews[i])
            {
                RemoveNoteRow(note.Id);
                row = BuildRow(note, previews[i], width, toolsWidth, height, layouts[i]);
                row.Location = new Point(0, top);
                body.Controls.Add(row);
                rows.Add(note.Id, row);
            }
            else
            {
                row.Location = new Point(0, top);
            }
            row.TabIndex = i;
            if (view == View.Order)
            {
                foreach (ActionButton button in row.Controls.OfType<ActionButton>())
                    button.Enabled = button.Icon == ActionIcon.Down ? i + 1 < visible.Length : i > 0;
            }
            if (body.Controls.GetChildIndex(row) != i)
                body.Controls.SetChildIndex(row, i);
            top += height;
        }

        SetListScroll(scrollHeight);
        return Math.Min(total, limit);

        MemoPreview.ContentLayout[] MeasureRows(int memoWidth) =>
            visible.Select((note, index) => MeasureMemo(graphics, note, previews[index], memoWidth)).ToArray();
    }

    private void RemoveNoteRow(Guid id)
    {
        if (rows.Remove(id, out EntryRow? row))
            row.Dispose();
    }

    private void SetListScroll(int contentHeight)
    {
        if (contentHeight == 0 && body.AutoScroll)
            body.AutoScrollPosition = Point.Empty;
        var minSize = new Size(0, contentHeight);
        if (body.AutoScrollMinSize != minSize)
            body.AutoScrollMinSize = minSize;
        if (body.AutoScroll != (contentHeight > 0))
            body.AutoScroll = contentHeight > 0;
    }

    private static string SearchPreview(Memo note, string query)
    {
        string preview = note.PreviewText();
        if (query.Length == 0)
            return preview;

        string heading = preview.Split(['\r', '\n'], 2)[0].Trim();
        using var lines = new StringReader(note.Text);
        while (lines.ReadLine() is string line)
        {
            line = line.Trim();
            int match = line.IndexOf(query, StringComparison.OrdinalIgnoreCase);
            if (match < 0)
                continue;

            int start = Math.Max(0, match - 12);
            if (start > 0 && char.IsLowSurrogate(line[start]))
                start--;
            string excerpt = start == 0 ? line : "…" + line[start..];
            if (line != heading)
                return heading.Length == 0 ? excerpt : $"{excerpt}  ·  {heading}";
            preview = excerpt;
        }
        return preview;
    }

    private MemoPreview.ContentLayout MeasureMemo(Graphics graphics, Memo note, string content, int memoWidth) =>
        MemoPreview.Measure(graphics, content, Math.Max(1, memoWidth - 2 * D(12)), D(3),
            note.Emphasized ? boldMemoFont : memoFont, note.Emphasized ? boldReadingFont : readingFont);

    private int RowHeight(MemoPreview.ContentLayout layout) => Math.Max(D(46), layout.Height + D(20));

    private Font NoteFont(string text) => HasCjkText(text) ? readingFont : memoFont;

    private EntryRow BuildRow(Memo note, string content, int width, int toolsWidth, int contentHeight,
        MemoPreview.ContentLayout layout)
    {
        bool ordering = view == View.Order;
        var typeLabel = new EntryTypeLabel(note, D(16), D(5));
        var preview = new MemoPreview(content, layout, D(12), ordering ? $"复制{note.Kind.Label()}" : note.ActionLabel());
        var row = new EntryRow(note, preview, typeLabel) { Size = new Size(width, contentHeight), BackColor = Background, Tag = note };
        var separator = new Label { BackColor = Divider, TabStop = false };
        separator.SetBounds(0, contentHeight - 1, width, 1);
        int contentWidth = Math.Max(1, width - toolsWidth);
        typeLabel.SetBounds(contentWidth, (contentHeight - D(20)) / 2, D(TypeLabelWidth), D(20));
        row.Controls.Add(typeLabel);
        if (!ordering && note.Kind == MemoKind.Todo)
        {
            typeLabel.Cursor = Cursors.Hand;
            typeLabel.Click += (_, _) => ActivateEntry(row.Entry);
        }
        preview.ApplyAppearance(note, layout);
        preview.SetBounds(0, 0, contentWidth, contentHeight - 1);
        preview.Click += (_, _) =>
        {
            if (ordering)
                Copy(row.Entry);
            else
                ActivateEntry(row.Entry);
        };
        preview.Tag = note;
        preview.MouseUp += (_, e) =>
        {
            if (e.Button == MouseButtons.Right)
                ToggleMemoActions(note.Id);
        };
        row.Controls.Add(preview);

        if (ordering)
        {
            AddRowButton("移到最前", ActionIcon.Top, 122, () => MoveNote(row.TabIndex, 0, ActionIcon.Top));
            AddRowButton("上移备忘", ActionIcon.Up, 82, () => MoveNote(row.TabIndex, row.TabIndex - 1, ActionIcon.Up));
            AddRowButton("下移备忘", ActionIcon.Down, 42, () => MoveNote(row.TabIndex, row.TabIndex + 1, ActionIcon.Down));
        }
        else
        {
            var feedback = new Label
            {
                AutoEllipsis = true, LiveSetting = AutomationLiveSetting.Polite,
                TextAlign = ContentAlignment.MiddleRight, Visible = false
            };
            feedback.SetBounds(typeLabel.Left, typeLabel.Bottom, typeLabel.Width, D(18));
            row.Controls.Add(feedback);
            row.Feedback = feedback;
            if (feedbackId == note.Id)
                LayoutRowMetadata(row, rowFeedback);
            bool expanded = expandedMemoId == note.Id;
            var more = MakeButton(MemoActionLabel(expanded), ActionIcon.More, () => ToggleMemoActions(note.Id),
                iconOnly: true, tint: Accent);
            more.Emphasized = expanded;
            more.Tag = note;
            more.SetBounds(width - D(MemoActionInset), (contentHeight - D(MemoActionSize)) / 2,
                D(MemoActionSize), D(MemoActionSize));
            row.Controls.Add(more);
            row.MenuTrigger = more;
        }

        row.Controls.Add(separator);
        return row;

        void AddRowButton(string label, ActionIcon icon, int inset, Action action)
        {
            var button = MakeButton(label, icon, action, iconOnly: true);
            button.SetBounds(width - D(inset), (contentHeight - D(38)) / 2, D(38), D(38));
            row.Controls.Add(button);
        }
    }

    private void ChangeMemoAppearance(Guid id, Func<Memo, Memo> change)
    {
        int index = Array.FindIndex(notes, note => note.Id == id);
        if (index < 0)
            return;
        Memo entry = change(notes[index]);
        if (entry == notes[index])
        {
            UpdateMemoActions(null, id);
            return;
        }

        var updated = (Memo[])notes.Clone();
        updated[index] = entry;
        if (!TrySave(updated))
            return;

        if (notes.SequenceEqual(updated) && rows.TryGetValue(id, out EntryRow? row))
        {
            MemoPreview preview = row.Preview;
            using Graphics graphics = preview.CreateGraphics();
            MemoPreview.ContentLayout layout = MeasureMemo(graphics, entry, preview.Text, preview.Width);
            if (RowHeight(layout) == row.Height)
            {
                row.UpdateEntry(entry);
                preview.ApplyAppearance(entry, layout);
                UpdateMemoActions(null, id);
                return;
            }
        }

        expandedMemoId = null;
        Render(preserveScroll: true, revealId: id);
        FocusMemo(id);
    }

    private void DeleteMemo(Guid id)
    {
        int index = Array.FindIndex(notes, note => note.Id == id);
        if (index < 0)
            return;
        if (!TrySave(notes.Where(note => note.Id != id).ToArray()))
            return;
        expandedMemoId = null;
        openId = null;
        view = View.Notes;
        string query = search.Text.Trim();
        Memo? next = notes.Skip(index).FirstOrDefault(note => note.Matches(query))
            ?? notes.Take(index).LastOrDefault(note => note.Matches(query));
        Render(preserveScroll: true, revealId: next?.Id);
        if (next is not null)
            FocusMemo(next.Id);
        else if (searchExpanded)
            search.Focus();
        else
            primaryAction?.Focus();
        SetStatus("已删除。", transient: true);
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

    private void ActivateEntry(Memo entry)
    {
        EntryActionResult result = EntryActions.Activate(entry, writeClipboard, openTarget, ToggleTodo, runScript);
        ShowRowFeedback(entry.Id, result);
        if (result.Success && entry.Kind == MemoKind.Todo)
            FocusMemo(entry.Id);
    }

    private void ToggleTodo(Guid id)
    {
        notes = save(Memo.ToggleTodo(notes, id));
        Render(preserveScroll: true, revealId: id);
    }

    private void Copy(Memo note) => ShowRowFeedback(note.Id, EntryActions.Copy(note.Text, writeClipboard));

    internal static void WriteClipboard(string text)
    {
        var data = new DataObject();
        data.SetData(DataFormats.UnicodeText, false, text);
        Clipboard.SetDataObject(data, copy: true, retryTimes: 4, retryDelay: 40);
    }

    private void ShowRowFeedback(Guid id, EntryActionResult result)
    {
        if (feedbackId is Guid previous && previous != id && rows.TryGetValue(previous, out EntryRow? priorRow))
            LayoutRowMetadata(priorRow);
        feedbackId = id;
        rowFeedback = result;
        if (rows.TryGetValue(id, out EntryRow? row) && row.Feedback is not null)
            LayoutRowMetadata(row, result);
        else
            SetStatus(result.DisplayText, transient: result.Success, accessibleName: result.Copied ? result.Message : null);
        rowFeedbackTimer.Stop();
        rowFeedbackTimer.Start();
    }

    private static void LayoutRowMetadata(EntryRow row, EntryActionResult? result = null)
    {
        if (row.Feedback is not Label feedback)
            return;
        EntryTypeLabel type = row.TypeLabel;
        bool copied = result?.Copied == true;
        int stackHeight = type.Height + (result.HasValue && !copied ? feedback.Height : 0);
        type.Top = (row.Height - stackHeight) / 2;
        type.Visible = !copied;
        feedback.Top = copied ? (row.Height - feedback.Height) / 2 : type.Bottom;
        feedback.ForeColor = result?.Success == true ? Success : Warning;
        feedback.AccessibleName = copied ? result?.Message : null;
        feedback.Text = result?.DisplayText ?? string.Empty;
        feedback.Visible = result.HasValue;
    }

    private void ToggleFavorite(Guid id)
    {
        Guid[] favorites = preferences.Favorites ?? [];
        DesktopPreferences updated = preferences with
        {
            Favorites = favorites.Contains(id) ? favorites.Where(favorite => favorite != id).ToArray() : [.. favorites, id]
        };
        try
        {
            savePreferences(updated);
            preferences = updated;
            reference.ShowMemos(notes, preferences.Favorites);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            SetStatus("无法保存常用条目设置。");
        }
        UpdateMemoActions(null, id);
    }

    private sealed class EntryRow(Memo entry, MemoPreview preview, EntryTypeLabel typeLabel) : Panel
    {
        public Memo Entry { get; private set; } = entry;
        public MemoPreview Preview { get; } = preview;
        public EntryTypeLabel TypeLabel { get; } = typeLabel;
        public Label? Feedback { get; set; }
        public ActionButton? MenuTrigger { get; set; }

        public void UpdateEntry(Memo updated)
        {
            Entry = updated;
            Tag = updated;
            Preview.Tag = updated;
            if (MenuTrigger is not null)
                MenuTrigger.Tag = updated;
        }
    }
}
