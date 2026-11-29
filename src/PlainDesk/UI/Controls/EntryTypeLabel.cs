using static PlainDesk.DesktopTheme;

namespace PlainDesk;

internal sealed class EntryTypeLabel : Label
{
    private const TextFormatFlags TextFlags = TextFormatFlags.SingleLine | TextFormatFlags.NoPadding
        | TextFormatFlags.NoPrefix | TextFormatFlags.VerticalCenter;
    private readonly int iconSize;
    private readonly int iconGap;

    public EntryTypeLabel(Memo entry, int iconSize, int iconGap)
    {
        this.iconSize = iconSize;
        this.iconGap = iconGap;
        Text = entry.Kind == MemoKind.Script ? (entry.Shell == ScriptShell.Cmd ? "CMD" : "PS") : entry.Kind.Label();
        AccessibleName = entry.Kind switch
        {
            MemoKind.Script => $"{entry.Shell.Label()} 脚本",
            MemoKind.Todo => entry.Completed ? "待办，已完成" : "待办，未完成",
            _ => Text
        };
        ForeColor = entry.Completed ? Success : Muted;
        Icon = IconFor(entry.Kind, entry.Completed);
    }

    public ActionIcon Icon { get; }

    internal static ActionIcon IconFor(MemoKind kind, bool completed = false) => kind switch
    {
        MemoKind.Script => ActionIcon.Code,
        MemoKind.Link => ActionIcon.Link,
        MemoKind.Software => ActionIcon.Window,
        MemoKind.File => ActionIcon.Paperclip,
        MemoKind.Todo when completed => ActionIcon.CheckboxChecked,
        MemoKind.Todo => ActionIcon.Checkbox,
        MemoKind.Tip => ActionIcon.Bulb,
        _ => ActionIcon.Note
    };

    protected override void OnPaint(PaintEventArgs e)
    {
        int measuredWidth = TextRenderer.MeasureText(e.Graphics, Text, Font, Size.Empty, TextFlags).Width;
        int textWidth = Math.Min(measuredWidth + Math.Max(1, iconGap / 2), Math.Max(0, Width - iconSize - iconGap));
        int iconLeft = Math.Max(0, Width - textWidth - iconGap - iconSize);
        int iconTop = Math.Max(0, (Height - iconSize) / 2);
        ActionButton.DrawIcon(e.Graphics, Icon, new Point(iconLeft, iconTop), iconSize, ForeColor);
        var textBounds = new Rectangle(Width - textWidth, 0, textWidth, Height);
        TextRenderer.DrawText(e.Graphics, Text, Font, textBounds, ForeColor, TextFlags | TextFormatFlags.Right);
    }
}
