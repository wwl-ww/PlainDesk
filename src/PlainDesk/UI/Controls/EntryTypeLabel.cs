using static PlainDesk.DesktopTheme;

namespace PlainDesk;

internal sealed class EntryTypeLabel : Label
{
    private readonly int iconSize;
    private readonly int rightInset;

    public EntryTypeLabel(Memo entry, int iconSize, int rightInset, bool expanded = false)
    {
        this.iconSize = iconSize;
        this.rightInset = rightInset;
        AccessibleName = entry.Kind switch
        {
            MemoKind.Script => $"{entry.Shell.Label()} 脚本",
            MemoKind.Todo => entry.Completed ? "待办，已完成" : "待办，未完成",
            MemoKind.Folder => expanded ? "文件夹，已展开" : "文件夹，已折叠",
            _ => entry.Kind.Label()
        };
        ForeColor = entry.Completed ? Success : Muted;
        Icon = expanded && entry.Kind == MemoKind.Folder ? ActionIcon.EntryFolderOpen : IconFor(entry.Kind, entry.Completed, entry.Shell);
    }

    public ActionIcon Icon { get; }

    internal static ActionIcon IconFor(MemoKind kind, bool completed = false, ScriptShell shell = ScriptShell.PowerShell) => kind switch
    {
        MemoKind.Script when shell == ScriptShell.Cmd => ActionIcon.Terminal,
        MemoKind.Script => ActionIcon.Code,
        MemoKind.Link => ActionIcon.Link,
        MemoKind.Software => ActionIcon.Window,
        MemoKind.File => ActionIcon.Folder,
        MemoKind.Folder => ActionIcon.EntryFolder,
        MemoKind.Todo when completed => ActionIcon.CheckboxChecked,
        MemoKind.Todo => ActionIcon.Checkbox,
        MemoKind.Tip => ActionIcon.Bulb,
        _ => ActionIcon.Note
    };

    protected override void OnPaint(PaintEventArgs e)
    {
        int iconLeft = Math.Max(0, Width - iconSize - rightInset);
        int iconTop = Math.Max(0, (Height - iconSize) / 2);
        ActionGlyphs.Draw(e.Graphics, Icon, new Point(iconLeft, iconTop), iconSize, ForeColor);
    }
}
