using System.Windows.Forms.Automation;
using static PlainDesk.DesktopTheme;

namespace PlainDesk;

internal sealed partial class DesktopPanel
{
    private const int TypeIconWidth = 32;
    private readonly Dictionary<Guid, (object Token, EntryActionResult Result)> scriptRuns = new();
    private const int WindowedListThreshold = 64;
    private const int OverscanRows = 2;
    private readonly Dictionary<Guid, CachedPreview> previews = new();
    private EntryListRow[] listEntries = [];
    private Memo[]? folderNotes;
    private EntryFolders? folderLayout;
    private string listQuery = string.Empty;
    private int listWidth;
    private int listToolsWidth;
    private int listRowHeight;
    private bool listScrollQueued;

    private sealed record CachedPreview(string Source, int Width, bool Bold, MemoPreviewLayout Layout);

    private EntryFolders Folders
    {
        get
        {
            if (folderLayout is null || folderNotes != notes)
            {
                folderLayout = new EntryFolders(notes);
                folderNotes = notes;
            }
            return folderLayout;
        }
    }

    private int BuildNotes(int width, int limit)
    {
        listQuery = view == View.Order ? string.Empty : search.Text.Trim();
        listEntries = Folders.List(view == View.Order ? null : preferences.OpenFolders, query: listQuery);
        var entryIds = notes.Select(note => note.Id).ToHashSet();
        foreach (Guid id in previews.Keys.Where(id => !entryIds.Contains(id)).ToArray())
            previews.Remove(id);
        if (scriptRuns.Count > 0)
        {
            var scriptIds = notes.Where(note => note.Kind == MemoKind.Script).Select(note => note.Id).ToHashSet();
            foreach (Guid id in scriptRuns.Keys.Where(id => !scriptIds.Contains(id)).ToArray())
                scriptRuns.Remove(id);
        }

        if (listEntries.Length == 0)
        {
            foreach (Guid id in rows.Keys.ToArray())
                RemoveNoteRow(id);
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
            emptyNotes.Text = notes.Length == 0 && !isCollection ? "点「新增」创建条目。" : "没有匹配的条目。";
            return Math.Min(D(73), limit);
        }

        emptyNotes?.Dispose();
        emptyNotes = null;
        using Graphics graphics = CreateGraphics();
        int regular = MeasureMemo(graphics, listEntries[0].Memo with { Emphasized = false }, " ", width).Height;
        int bold = MeasureMemo(graphics, listEntries[0].Memo with { Emphasized = true }, " ", width).Height;
        listRowHeight = Math.Max(D(46), Math.Max(regular, bold) + D(20));
        int totalHeight = listRowHeight * listEntries.Length;
        listWidth = Math.Max(1, width - (totalHeight > limit ? SystemInformation.VerticalScrollBarWidth : 0));
        listToolsWidth = D(TypeIconWidth) + D(view == View.Order ? 126 : 50);
        SetListScroll(totalHeight > limit ? totalHeight : 0);
        return Math.Min(totalHeight, limit);
    }

    private void RenderListRows()
    {
        if (view is not (View.Notes or View.Order) || listEntries.Length == 0)
            return;

        int offset = -body.AutoScrollPosition.Y;
        bool windowed = listEntries.Length > WindowedListThreshold;
        int start = windowed ? Math.Max(0, offset / listRowHeight - OverscanRows) : 0;
        int end = windowed
            ? Math.Min(listEntries.Length, (offset + body.ClientSize.Height + listRowHeight - 1) / listRowHeight + OverscanRows)
            : listEntries.Length;
        var realized = new HashSet<Guid>();
        using Graphics graphics = CreateGraphics();
        body.SuspendLayout();
        try
        {
            for (int i = start; i < end; i++)
            {
                EntryListRow item = listEntries[i];
                Memo note = item.Memo;
                realized.Add(note.Id);
                string content = item.FolderTitle ?? SearchPreview(note, listQuery);
                int previewWidth = listWidth - listToolsWidth - (item.IsMember ? D(18) : 0);
                if (!previews.TryGetValue(note.Id, out CachedPreview? cached)
                    || cached.Source != content || cached.Width != previewWidth || cached.Bold != note.Emphasized)
                {
                    cached = new CachedPreview(content, previewWidth, note.Emphasized,
                        MeasureMemo(graphics, note, content, previewWidth));
                    previews[note.Id] = cached;
                }

                Point location = new(0, i * listRowHeight - offset);
                if (!rows.TryGetValue(note.Id, out EntryRow? row) || row.Entry != note || row.IsMember != item.IsMember
                    || row.FolderExpanded != item.Expanded ||
                    row.Width != listWidth || row.Height != listRowHeight)
                {
                    RemoveNoteRow(note.Id);
                    row = BuildRow(item, content, listWidth, listToolsWidth, listRowHeight, cached.Layout);
                    row.Location = location;
                    body.Controls.Add(row);
                    rows.Add(note.Id, row);
                }
                else
                {
                    row.Location = location;
                    row.Preview.UpdateContent(content, cached.Layout, PreviewAction(note, view == View.Order, item.Expanded));
                }
                row.TabIndex = i;
                if (view == View.Order)
                {
                    foreach (ActionButton button in row.Controls.OfType<ActionButton>())
                        button.Enabled = button.Icon == ActionIcon.Down ? i + 1 < listEntries.Length : i > 0;
                }
            }

            foreach (Guid id in rows.Keys.Where(id => !realized.Contains(id)).ToArray())
            {
                if (expandedMemoId == id)
                {
                    expandedMemoId = null;
                    ClearMemoActions();
                }
                RemoveNoteRow(id);
            }
            for (int i = start; i < end; i++)
            {
                EntryRow row = rows[listEntries[i].Memo.Id];
                if (body.Controls.GetChildIndex(row) != i - start)
                    body.Controls.SetChildIndex(row, i - start);
            }
        }
        finally
        {
            body.ResumeLayout();
        }
    }

    private void QueueListScroll()
    {
        if (listScrollQueued || listEntries.Length <= WindowedListThreshold ||
            view is not (View.Notes or View.Order) || !IsHandleCreated)
            return;
        listScrollQueued = true;
        BeginInvoke(() =>
        {
            listScrollQueued = false;
            RenderListRows();
        });
    }

    private void RevealListEntry(Guid id)
    {
        if (!body.AutoScroll || listRowHeight == 0)
            return;
        int index = Array.FindIndex(listEntries, entry => entry.Memo.Id == id);
        if (index < 0)
            return;
        int offset = -body.AutoScrollPosition.Y;
        int top = index * listRowHeight;
        int next = Math.Clamp(offset, Math.Max(0, top + listRowHeight - body.ClientSize.Height), top);
        if (offset != next)
            body.AutoScrollPosition = new Point(0, next);
    }

    private bool FocusNextListRow(bool forward)
    {
        if (view is not (View.Notes or View.Order) || listEntries.Length <= WindowedListThreshold ||
            ActiveControl?.Parent is not EntryRow row || ActiveControl is not Control active)
            return false;
        Control[] tabStops = row.Controls.Cast<Control>().Where(control => control.TabStop && control.Enabled)
            .OrderBy(control => control.TabIndex).ToArray();
        int next = row.TabIndex + (forward ? 1 : -1);
        if (next < 0 || next >= listEntries.Length || tabStops.Length == 0 ||
            active != (forward ? tabStops[^1] : tabStops[0]))
            return false;

        Guid id = listEntries[next].Memo.Id;
        RevealListEntry(id);
        RenderListRows();
        var candidates = rows[id].Controls.Cast<Control>().Where(control => control.TabStop && control.Enabled)
            .OrderBy(control => control.TabIndex);
        if (forward)
            candidates.First().Focus();
        else
            candidates.Last().Focus();
        return true;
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

    private MemoPreviewLayout MeasureMemo(Graphics graphics, Memo note, string content, int memoWidth) =>
        MemoPreviewLayout.Measure(graphics, content, Math.Max(1, memoWidth - 2 * D(12)), D(3),
            note.Emphasized ? boldMemoFont : memoFont, note.Emphasized ? boldReadingFont : readingFont);

    private int RowHeight(MemoPreviewLayout layout) => Math.Max(D(46), layout.Height + D(20));

    private Font NoteFont(string text) => HasCjkText(text) ? readingFont : memoFont;

    private EntryRow BuildRow(EntryListRow item, string content, int width, int toolsWidth, int contentHeight,
        MemoPreviewLayout layout)
    {
        Memo note = item.Memo;
        bool ordering = view == View.Order;
        var typeLabel = new EntryTypeLabel(note, D(16), D(5), item.Expanded);
        var preview = new MemoPreview(content, layout, D(12), PreviewAction(note, ordering, item.Expanded));
        var row = new EntryRow(item, preview, typeLabel) { Size = new Size(width, contentHeight), BackColor = Background, Tag = note };
        var separator = new Label { BackColor = Divider, TabStop = false };
        separator.SetBounds(0, contentHeight - 1, width, 1);
        int contentWidth = Math.Max(1, width - toolsWidth);
        typeLabel.SetBounds(contentWidth, (contentHeight - D(20)) / 2, D(TypeIconWidth), D(20));
        row.Controls.Add(typeLabel);
        if (!ordering && note.Kind is MemoKind.Todo or MemoKind.Folder)
        {
            typeLabel.Cursor = Cursors.Hand;
            typeLabel.Click += (_, _) => ActivateEntry(row.Entry);
        }
        preview.ApplyAppearance(note, layout);
        int indent = item.IsMember ? D(18) : 0;
        preview.SetBounds(indent, 0, Math.Max(1, contentWidth - indent), contentHeight - 1);
        preview.Click += (_, _) =>
        {
            if (ordering && row.Entry.Kind == MemoKind.Folder)
                OpenEditor(row.Entry.Id);
            else if (ordering && row.Entry.Kind != MemoKind.Tip)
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
                TextAlign = ContentAlignment.MiddleRight, Padding = new Padding(0, 0, D(5), 0), Visible = false
            };
            feedback.SetBounds(typeLabel.Left, typeLabel.Bottom, typeLabel.Width, D(18));
            row.Controls.Add(feedback);
            row.Feedback = feedback;
            if (feedbackId == note.Id)
                LayoutRowMetadata(row, rowFeedback);
            else if (scriptRuns.TryGetValue(note.Id, out var scriptRun))
                LayoutRowMetadata(row, scriptRun.Result);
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
            MemoPreviewLayout layout = MeasureMemo(graphics, entry, preview.Text, preview.Width);
            if (layout.Height + D(20) <= row.Height)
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
        var updated = notes.Where(note => note.Id != id).ToArray();
        EntryFolders.RemoveFromOtherFolders(updated, null, [id]);
        Memo deleted = notes[index];
        Memo[] children = deleted.Kind == MemoKind.Folder ? Folders.MembersOf(id) : [];
        if (!TrySave(updated))
            return;
        if (deleted.Kind == MemoKind.Folder)
            RemoveFolderPreferences(id, children);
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
        Guid fromId = listEntries[from].Memo.Id;
        Guid toId = listEntries[to].Memo.Id;
        from = updated.FindIndex(note => note.Id == fromId);
        to = updated.FindIndex(note => note.Id == toId);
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

    private static string PreviewAction(Memo entry, bool ordering, bool expanded) => entry.Kind switch
    {
        MemoKind.Folder when ordering => "编辑文件夹",
        MemoKind.Folder when expanded => "折叠文件夹",
        MemoKind.Tip or MemoKind.Folder => entry.ActionLabel(),
        _ => ordering ? $"复制{entry.Kind.Label()}" : entry.ActionLabel()
    };

    private void ToggleFolder(Guid id)
    {
        Guid[] opened = preferences.OpenFolders ?? [];
        bool searching = listQuery.Length > 0;
        bool collapse = !searching && opened.Contains(id);
        Guid[] next = collapse ? opened.Where(folder => folder != id).ToArray()
            : opened.Contains(id) ? opened : [.. opened, id];
        try
        {
            var updated = preferences with { OpenFolders = next };
            savePreferences(updated);
            preferences = updated;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            SetStatus("无法保存文件夹状态。");
            return;
        }
        expandedMemoId = null;
        if (searching)
            search.Clear();
        Render(preserveScroll: true, revealId: id);
        FocusMemo(id);
    }

    private void SaveReferenceFolders(Guid[] opened)
    {
        var updated = preferences with { OpenReferenceFolders = opened };
        savePreferences(updated);
        preferences = updated;
    }

    private void RemoveFolderPreferences(Guid id, Memo[] children)
    {
        Guid[] favorites = preferences.Favorites ?? [];
        Guid[] opened = preferences.OpenFolders ?? [];
        Guid[] referenceOpened = preferences.OpenReferenceFolders ?? [];
        if (!favorites.Contains(id) && !opened.Contains(id) && !referenceOpened.Contains(id))
            return;
        var updated = preferences with
        {
            Favorites = favorites.Contains(id) ? favorites.Where(favorite => favorite != id)
                .Concat(children.Select(child => child.Id)).Distinct().ToArray() : preferences.Favorites,
            OpenFolders = opened.Where(folder => folder != id).ToArray(),
            OpenReferenceFolders = referenceOpened.Where(folder => folder != id).ToArray()
        };
        try
        {
            savePreferences(updated);
            preferences = updated;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // The entries stay in the library even when the favorites settings cannot be written.
        }
    }

    private void ActivateEntry(Memo entry)
    {
        if (entry.Kind == MemoKind.Folder)
        {
            ToggleFolder(entry.Id);
            return;
        }
        if (entry.Kind == MemoKind.Tip)
        {
            OpenReader(entry.Id);
            return;
        }

        object? runToken = entry.Kind == MemoKind.Script ? new object() : null;
        EntryActionResult result = EntryActions.Activate(entry, writeClipboard, openTarget, ToggleTodo, runScript,
            readScript, ReviewScript, runToken is null ? null : EntryActions.PostScriptFeedback(this,
                finished => CompleteScriptRun(entry.Id, runToken, finished)));
        if (runToken is not null)
        {
            scriptRuns[entry.Id] = (runToken, result);
            if (feedbackId == entry.Id)
            {
                feedbackId = null;
                rowFeedbackTimer.Stop();
            }
            RestoreRowFeedback(entry.Id);
            return;
        }
        ShowRowFeedback(entry.Id, result);
        if (result.Success && entry.Kind == MemoKind.Todo)
            FocusMemo(entry.Id);
    }

    private void CompleteScriptRun(Guid id, object runToken, EntryActionResult result)
    {
        if (IsDisposed || !scriptRuns.TryGetValue(id, out var active) || active.Token != runToken)
            return;
        scriptRuns[id] = (runToken, result);
        if (feedbackId != id)
            RestoreRowFeedback(id);
    }

    public void ReviewScript(Memo current)
    {
        if (view == View.Editor)
        {
            SetStatus("请先完成当前编辑，再核对外部修改的脚本。");
            return;
        }
        notes = notes.Select(note => note.Id == current.Id ? current : note).ToArray();
        OpenEditor(current.Id);
        SetStatus("脚本已在外部修改。核对正文后保存，再点击运行。");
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
        if (feedbackId is Guid previous && previous != id)
            RestoreRowFeedback(previous);
        feedbackId = id;
        rowFeedback = result;
        if (rows.TryGetValue(id, out EntryRow? row) && row.Feedback is not null)
            LayoutRowMetadata(row, result);
        else
            SetStatus(result.DisplayText, transient: result.Success, accessibleName: result.Copied ? result.Message : null);
        rowFeedbackTimer.Stop();
        rowFeedbackTimer.Start();
    }

    private void RestoreRowFeedback(Guid id)
    {
        if (rows.TryGetValue(id, out EntryRow? row))
            LayoutRowMetadata(row, scriptRuns.TryGetValue(id, out var scriptRun) ? scriptRun.Result : null);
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
        feedback.ForeColor = result?.Pending == true ? Accent : result?.Success == true ? Success : Warning;
        feedback.AccessibleName = result?.Message;
        feedback.Text = result is { } action ? (action.Pending ? "…" : action.Success ? "✓" : "×") : string.Empty;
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
            reference.ShowMemos(notes, preferences.Favorites, preferences.OpenReferenceFolders);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            SetStatus("无法保存常用条目设置。");
        }
        UpdateMemoActions(null, id);
    }

    private sealed class EntryRow(EntryListRow entry, MemoPreview preview, EntryTypeLabel typeLabel) : Panel
    {
        public Memo Entry { get; private set; } = entry.Memo;
        public bool IsMember { get; } = entry.IsMember;
        public bool FolderExpanded { get; } = entry.Expanded;
        public MemoPreview Preview { get; } = preview;
        public EntryTypeLabel TypeLabel { get; } = typeLabel;
        public Label? Feedback;
        public ActionButton? MenuTrigger;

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
