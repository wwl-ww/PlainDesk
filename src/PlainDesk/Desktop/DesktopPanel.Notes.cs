using System.Windows.Forms.Automation;
using static PlainDesk.DesktopTheme;

namespace PlainDesk;

internal sealed partial class DesktopPanel
{
    private const int MemoActionSize = 38;
    private const int MemoActionInset = 44;
    private const int MemoActionGap = 8;
    private const int TypeLabelWidth = 60;
    private static readonly (MemoColor Color, string Label)[] MemoColors =
    [
        (MemoColor.Default, "恢复默认颜色"), (MemoColor.Blue, "蓝色"), (MemoColor.Purple, "淡紫色"),
        (MemoColor.Green, "青绿色"), (MemoColor.Gold, "暖黄色"), (MemoColor.Red, "柔红色")
    ];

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
            if (!rows.TryGetValue(note.Id, out Control? row) || !Equals(row.Tag, note) ||
                row.Width != width || row.Height != height ||
                row.Controls.OfType<MemoPreview>().First().Text != previews[i])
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
        rowMetadata.Remove(id);
        if (rows.Remove(id, out Control? row))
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

    private Control BuildRow(Memo note, string content, int width, int toolsWidth, int contentHeight,
        MemoPreview.ContentLayout layout)
    {
        var row = new Panel { Size = new Size(width, contentHeight), BackColor = Background, Tag = note };
        var separator = new Label { BackColor = Divider, TabStop = false };
        separator.SetBounds(0, contentHeight - 1, width, 1);
        int contentWidth = Math.Max(1, width - toolsWidth);
        var typeLabel = new EntryTypeLabel(note, D(16), D(5));
        typeLabel.SetBounds(contentWidth, (contentHeight - D(20)) / 2, D(TypeLabelWidth), D(20));
        row.Controls.Add(typeLabel);
        bool ordering = view == View.Order;
        if (!ordering && note.Kind == MemoKind.Todo)
        {
            typeLabel.Cursor = Cursors.Hand;
            typeLabel.Click += (_, _) => ActivateEntry(note);
        }
        var preview = new MemoPreview(content, layout, D(12), ordering ? $"复制{note.Kind.Label()}" : note.ActionLabel());
        preview.ApplyAppearance(note, layout);
        preview.SetBounds(0, 0, contentWidth, contentHeight - 1);
        preview.Click += (_, _) =>
        {
            var current = (Memo)preview.Tag!;
            if (ordering)
                Copy(current);
            else
                ActivateEntry(current);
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
            var labels = (typeLabel, feedback, contentHeight);
            rowMetadata.Add(note.Id, labels);
            if (feedbackId == note.Id)
                LayoutRowMetadata(labels, rowFeedback);
            bool expanded = expandedMemoId == note.Id;
            var more = MakeButton(MemoActionLabel(expanded), ActionIcon.More, () => ToggleMemoActions(note.Id),
                iconOnly: true, tint: Accent);
            more.Emphasized = expanded;
            more.Tag = note;
            more.SetBounds(width - D(MemoActionInset), (contentHeight - D(MemoActionSize)) / 2,
                D(MemoActionSize), D(MemoActionSize));
            row.Controls.Add(more);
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

    private void BuildMemoActions()
    {
        if (expandedMemoId is not Guid id || !rows.TryGetValue(id, out Control? row) || row.Tag is not Memo note)
        {
            expandedMemoId = null;
            choosingMemoColor = false;
            return;
        }

        const int buttonCount = 7;
        int gaps = buttonCount - 1;
        int spacing = Math.Clamp((workArea.Height - buttonCount * D(24)) / gaps, 0, D(2));
        int size = Math.Clamp((workArea.Height - gaps * spacing) / buttonCount, 1, D(MemoActionSize));
        int top = 0;
        if (choosingMemoColor)
        {
            AddAction("返回条目操作", ActionIcon.Cancel, Muted, () => UpdateMemoActions(id, id));
            foreach (var (color, label) in MemoColors)
                AddAction(label, ActionIcon.Swatch, MemoInk(color),
                    () => ChangeMemoAppearance(id, current => current with { Color = color }), color == note.Color);
        }
        else
        {
            bool favorite = preferences.Favorites?.Contains(note.Id) == true;
            AddAction("只读查看全文", ActionIcon.Read, Accent, () => OpenReader(id));
            AddAction($"编辑{note.Kind.Label()}", ActionIcon.Edit, Lavender, () => OpenEditor(id));
            AddAction($"复制整条{note.Kind.Label()}", ActionIcon.Copy, Success, () =>
            {
                UpdateMemoActions(null, id);
                Copy(note);
            });
            AddAction("上色", ActionIcon.Palette, note.Color == MemoColor.Default ? Lavender : MemoInk(note.Color),
                () => UpdateMemoActions(id, id, chooseColor: true), note.Color != MemoColor.Default);
            AddAction(note.Emphasized ? "取消强调" : "强调", ActionIcon.Bold, Warning,
                () => ChangeMemoAppearance(id, current => current with { Emphasized = !current.Emphasized }), note.Emphasized);
            AddAction(favorite ? "从常用移除" : note.Kind == MemoKind.Memo ? "加入常用备忘" : "加入常用条目",
                ActionIcon.Star, Warning, () => ToggleFavorite(id), favorite);
            AddAction($"删除{note.Kind.Label()}", ActionIcon.Trash, Danger, () => DeleteMemo(id));
        }
        memoActions.Size = new Size(size, top - spacing);
        memoActionsAnchor = row;
        row.LocationChanged += RepositionMemoActions;
        RepositionMemoActions(row, EventArgs.Empty);

        void AddAction(string label, ActionIcon icon, Color tint, Action invoke, bool selected = false)
        {
            var button = MakeButton(label, icon, invoke, iconOnly: true, tint: tint);
            button.Emphasized = selected;
            button.SetBounds(0, top, size, size);
            memoActions.Controls.Add(button);
            top = button.Bottom + spacing;
        }
    }

    private void RepositionMemoActions(object? sender, EventArgs e)
    {
        if (memoActionsAnchor is not Control row)
            return;
        int anchor = body.Top + row.Top + (row.Height - memoActions.Width) / 2;
        int maxTop = Math.Max(workArea.Top, workArea.Bottom - memoActions.Height);
        memoActions.Location = new Point(body.Right + D(MemoActionGap), Math.Clamp(anchor, workArea.Top, maxTop));
        memoActions.Visible = body.ClientRectangle.IntersectsWith(row.Bounds);
    }

    private void ClearMemoActions()
    {
        if (memoActionsAnchor is not null)
            memoActionsAnchor.LocationChanged -= RepositionMemoActions;
        memoActionsAnchor = null;
        memoActions.Hide();
        ClearControls(memoActions);
    }

    private void ToggleMemoActions(Guid id) => UpdateMemoActions(expandedMemoId == id ? null : id, id);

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

        if (notes.SequenceEqual(updated) && rows.TryGetValue(id, out Control? row) &&
            row.Controls.OfType<MemoPreview>().FirstOrDefault() is MemoPreview preview)
        {
            using Graphics graphics = preview.CreateGraphics();
            MemoPreview.ContentLayout layout = MeasureMemo(graphics, entry, preview.Text, preview.Width);
            if (RowHeight(layout) == row.Height)
            {
                row.Tag = entry;
                preview.Tag = entry;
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

    private void UpdateMemoActions(Guid? expanded, Guid focusId, bool chooseColor = false)
    {
        if (expandedMemoId is Guid previous)
            SetMemoActionExpanded(previous, false);
        expandedMemoId = expanded;
        choosingMemoColor = chooseColor;
        ClearMemoActions();
        BuildMemoActions();
        if (expandedMemoId is Guid opened)
            SetMemoActionExpanded(opened, true);
        if (expanded.HasValue && memoActions.Controls.Count > 0 && memoActions.Controls[0].Focus())
            return;
        if (MemoActionTrigger(focusId)?.Focus() == true)
            return;
        FocusMemo(focusId);
    }

    private ActionButton? MemoActionTrigger(Guid id) =>
        rows.TryGetValue(id, out Control? row)
            ? row.Controls.OfType<ActionButton>().FirstOrDefault(button => button.Icon == ActionIcon.More)
            : null;

    private static string MemoActionLabel(bool expanded) => expanded ? "收起条目操作" : "更多条目操作";

    private void SetMemoActionExpanded(Guid id, bool expanded)
    {
        if (MemoActionTrigger(id) is not ActionButton button)
            return;
        string label = MemoActionLabel(expanded);
        button.Emphasized = expanded;
        button.Text = label;
        button.AccessibleName = label;
        iconTips.SetToolTip(button, label);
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
        if (feedbackId is Guid previous && previous != id && rowMetadata.TryGetValue(previous, out var priorLabels))
            LayoutRowMetadata(priorLabels);
        feedbackId = id;
        rowFeedback = result;
        if (rowMetadata.TryGetValue(id, out var labels))
            LayoutRowMetadata(labels, result);
        else
            SetStatus(result.DisplayText, transient: result.Success, accessibleName: result.Copied ? result.Message : null);
        rowFeedbackTimer.Stop();
        rowFeedbackTimer.Start();
    }

    private static void LayoutRowMetadata((Label Type, Label Feedback, int ContentHeight) labels, EntryActionResult? result = null)
    {
        bool copied = result?.Copied == true;
        int stackHeight = labels.Type.Height + (result.HasValue && !copied ? labels.Feedback.Height : 0);
        labels.Type.Top = (labels.ContentHeight - stackHeight) / 2;
        labels.Type.Visible = !copied;
        labels.Feedback.Top = copied ? (labels.ContentHeight - labels.Feedback.Height) / 2 : labels.Type.Bottom;
        labels.Feedback.ForeColor = result?.Success == true ? Success : Warning;
        labels.Feedback.AccessibleName = copied ? result?.Message : null;
        labels.Feedback.Text = result?.DisplayText ?? string.Empty;
        labels.Feedback.Visible = result.HasValue;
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
}
