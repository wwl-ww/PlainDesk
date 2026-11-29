namespace PlainDesk;

internal enum MemoKind { Memo, Script, Link, Software, Todo, Tip, File }
internal enum ScriptShell { PowerShell, Cmd }
internal enum MemoColor { Default, Blue, Purple, Green, Gold, Red }

internal static class MemoKinds
{
    public static string Label(this MemoKind kind) => kind switch
    {
        MemoKind.Script => "脚本",
        MemoKind.Link => "链接",
        MemoKind.Software => "软件",
        MemoKind.File => "文件",
        MemoKind.Todo => "待办",
        MemoKind.Tip => "贴士",
        _ => "备忘"
    };

    public static string Label(this ScriptShell shell) => shell == ScriptShell.Cmd ? "CMD" : "PowerShell";
}

internal sealed record Memo(Guid Id, string Text, MemoKind Kind = MemoKind.Memo, bool Completed = false, string? Title = null,
    ScriptShell Shell = ScriptShell.PowerShell, MemoColor Color = MemoColor.Default, bool Emphasized = false)
{
    public static Memo Create(string text) => new(Guid.NewGuid(), text);

    public bool Matches(string query) => Text.Contains(query, StringComparison.OrdinalIgnoreCase)
        || Title?.Contains(query, StringComparison.OrdinalIgnoreCase) == true
        || Kind == MemoKind.Script && Shell.Label().Contains(query, StringComparison.OrdinalIgnoreCase)
        || Kind.Label().Contains(query, StringComparison.OrdinalIgnoreCase);

    public string TypeLabel() => Kind switch
    {
        MemoKind.Script => Shell.Label(),
        MemoKind.Todo => Completed ? "✓ 待办" : "□ 待办",
        _ => Kind.Label()
    };

    public string ActionLabel() => Kind switch
    {
        MemoKind.Script => $"运行 {Shell.Label()} 脚本",
        MemoKind.Link => "打开链接",
        MemoKind.Software => "打开软件",
        MemoKind.File => "打开文件",
        MemoKind.Todo => Completed ? "恢复待办" : "完成待办",
        _ => $"复制{Kind.Label()}"
    };

    public string PreviewText()
    {
        string preview = string.IsNullOrWhiteSpace(Title) ? Text : Title;
        ReadOnlySpan<char> remaining = preview;
        int lineEnd;
        while ((lineEnd = remaining.IndexOfAny('\r', '\n')) >= 0 && remaining[..lineEnd].IsWhiteSpace())
            remaining = remaining[(lineEnd + 1)..];
        return remaining.Length == preview.Length ? preview : remaining.ToString();
    }

    public string ListLabel()
    {
        using var lines = new StringReader(PreviewText());
        while (lines.ReadLine() is string line)
        {
            if (!string.IsNullOrWhiteSpace(line))
                return $"[{TypeLabel()}] {line.Trim()}";
        }
        return $"[{TypeLabel()}] （无内容）";
    }

    public LauncherTarget? GetLauncherTarget() => Kind switch
    {
        MemoKind.Link => new(Kind.Label(), LauncherKind.Website, Text),
        MemoKind.Software => new(Kind.Label(), LauncherKind.Application, Text),
        MemoKind.File => new(Kind.Label(), LauncherKind.File, Text),
        _ => null
    };

    public static Memo[] ToggleTodo(Memo[] entries, Guid id)
    {
        int index = Array.FindIndex(entries, entry => entry.Id == id && entry.Kind == MemoKind.Todo);
        if (index < 0)
            throw new InvalidOperationException("待办已移除或类型已改变。");
        var updated = (Memo[])entries.Clone();
        updated[index] = entries[index] with { Completed = !entries[index].Completed };
        return updated;
    }
}

internal sealed record MemoDraft(Guid? MemoId, string Text, Guid? NewMemoId = null, string? OriginalText = null,
    MemoKind? Kind = null, string? Title = null, ScriptShell? Shell = null,
    MemoColor? Color = null, bool? Emphasized = null);

internal enum ReferencePlacement { Hidden, Left, Right }

internal sealed record DesktopPreferences(string? DisplayId = null, int TextSize = 115, int ListWidth = 740,
    bool Wrap = true, int TabWidth = 4, ReferencePlacement Reference = ReferencePlacement.Hidden,
    int ReferenceWidth = 320, Guid[]? Favorites = null, string? ReferenceDisplayId = null);
