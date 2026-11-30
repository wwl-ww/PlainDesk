using static PlainDesk.DesktopTheme;

namespace PlainDesk;

internal sealed partial class DesktopPanel
{
    private const int MemoActionSize = 38;
    private const int MemoActionInset = 44;
    private const int MemoActionGap = 8;
    private static readonly (MemoColor Color, string Label)[] MemoColors =
    [
        (MemoColor.Default, "恢复默认颜色"), (MemoColor.Blue, "蓝色"), (MemoColor.Purple, "淡紫色"),
        (MemoColor.Green, "青绿色"), (MemoColor.Gold, "暖黄色"), (MemoColor.Red, "柔红色")
    ];

    private readonly Panel memoActions = new BufferedSection { AccessibleName = "条目操作", AccessibleRole = AccessibleRole.Grouping, Visible = false };
    private Guid? expandedMemoId;
    private bool choosingMemoColor;
    private EntryRow? memoActionsAnchor;

    private void BuildMemoActions()
    {
        if (expandedMemoId is not Guid id || !rows.TryGetValue(id, out EntryRow? row))
        {
            expandedMemoId = null;
            choosingMemoColor = false;
            return;
        }

        Memo note = row.Entry;
        bool copyable = note.Kind is not (MemoKind.Tip or MemoKind.Folder);
        bool canEdit = !isCollection || note.Kind != MemoKind.Folder;
        bool canMoveToFolder = !isCollection && note.Kind != MemoKind.Folder && notes.Any(entry => entry.Kind == MemoKind.Folder);
        int buttonCount = choosingMemoColor ? 7 : 4 + (canEdit ? 1 : 0) + (isCollection ? 0 : 1) +
            (copyable ? 1 : 0) + (canMoveToFolder ? 1 : 0);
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
            if (note.Kind == MemoKind.Folder)
                AddAction(row.FolderExpanded ? "折叠文件夹" : "展开文件夹",
                    row.FolderExpanded ? ActionIcon.EntryFolderOpen : ActionIcon.EntryFolder, Accent, () => ToggleFolder(id));
            else
                AddAction("只读查看全文", ActionIcon.Read, Accent, () => OpenReader(id));
            if (canEdit)
                AddAction($"编辑{note.Kind.Label()}", ActionIcon.Edit, Lavender, () => OpenEditor(id));
            if (copyable)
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
            if (canMoveToFolder)
                AddAction("移入或移出文件夹", ActionIcon.EntryFolder, Accent, () => ShowFolderDestinations(id));
            if (!isCollection)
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

    private void ShowFolderDestinations(Guid entryId)
    {
        var menu = new DesktopMenu(memoActions, "移动到文件夹", themed: false);
        Guid? selected = Folders.ParentOf(entryId);
        if (selected.HasValue)
            AddDestination("移出文件夹", null);
        foreach (Memo folder in notes.Where(entry => entry.Kind == MemoKind.Folder))
            AddDestination(Folders.TitleOf(folder), folder.Id);
        menu.Show(memoActions, new Point(0, memoActions.Height));

        void AddDestination(string label, Guid? folderId)
        {
            var item = new ToolStripMenuItem(label) { Checked = folderId == selected, Enabled = folderId != selected };
            menu.BindChoice(item, () => MoveEntryToFolder(entryId, folderId));
            menu.Items.Add(item);
        }
    }

    private void MoveEntryToFolder(Guid id, Guid? folderId)
    {
        if (!notes.Any(entry => entry.Id == id && entry.Kind != MemoKind.Folder))
            return;
        Memo[] updated = (Memo[])notes.Clone();
        if (folderId is Guid target)
        {
            int index = Array.FindIndex(updated, note => note.Id == target && note.Kind == MemoKind.Folder);
            if (index < 0)
                return;
            Memo folder = updated[index];
            Guid[] members = EntryFolders.ReadMembers(folder.Text);
            if (!members.Contains(id))
                updated[index] = folder with { Text = EntryFolders.WriteMembers([.. members, id]) };
        }
        EntryFolders.RemoveFromOtherFolders(updated, folderId, [id]);
        if (!TrySave(updated))
            return;
        Guid focus = folderId ?? id;
        expandedMemoId = null;
        Render(preserveScroll: true, revealId: focus);
        FocusMemo(focus);
        SetStatus(folderId.HasValue ? "已移入文件夹。" : "已移出文件夹。", transient: true);
    }

    private void RepositionMemoActions(object? sender, EventArgs e)
    {
        if (memoActionsAnchor is not EntryRow row)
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
        rows.TryGetValue(id, out EntryRow? row) ? row.MenuTrigger : null;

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
}
