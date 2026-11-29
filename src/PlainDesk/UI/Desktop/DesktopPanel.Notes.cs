using System.Runtime.InteropServices;
using System.Windows.Forms.Automation;
using static PlainDesk.DesktopTheme;

namespace PlainDesk;

internal sealed partial class DesktopPanel
{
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
        bool favorite = preferences.Favorites?.Contains(note.Id) == true;
        var context = new ContextMenuStrip();
        context.Items.Add(favorite ? "从常用移除" : "加入常用备忘", null, (_, _) => ToggleFavorite(note.Id));
        preview.ContextMenuStrip = context;
        preview.Disposed += (_, _) => context.Dispose();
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

    internal static void WriteClipboard(string text)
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
            Render(preserveScroll: true, revealId: id);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            SetStatus("无法保存常用备忘设置。");
        }
    }
}
