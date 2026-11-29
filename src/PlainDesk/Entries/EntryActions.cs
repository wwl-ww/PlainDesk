using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

namespace PlainDesk;

internal readonly record struct EntryActionResult(string Message, bool Success, bool Copied = false)
{
    public string DisplayText => Copied ? "✓" : Message;
}

internal static class EntryActions
{
    public static EntryActionResult Activate(Memo entry, Action<string> copy, Action<LauncherTarget> open, Action<Guid>? toggleTodo,
        Action<Memo>? runScript = null, Func<Guid, Memo?>? readScript = null, Action<Memo>? reviewScript = null)
    {
        if (entry.Kind == MemoKind.Script)
        {
            try
            {
                if (readScript is not null)
                {
                    Memo? current = readScript(entry.Id);
                    if (current is null || current.Kind != MemoKind.Script)
                        return new("脚本已移除或无法读取", false);
                    entry = current;
                }
                if (entry.ScriptNeedsReview)
                {
                    reviewScript?.Invoke(entry);
                    return new("外部修改，请核对脚本", false);
                }
                (runScript ?? ScriptRunner.Launch)(entry);
                return new("已启动", true);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or FormatException
                or ArgumentException or Win32Exception or InvalidOperationException)
            {
                return new("启动失败", false);
            }
        }

        if (entry.GetLauncherTarget() is LauncherTarget target)
        {
            try
            {
                open(target);
                return new("已打开", true);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or FormatException
                or ArgumentException or Win32Exception or InvalidOperationException)
            {
                return new("打开失败", false);
            }
        }

        if (entry.Kind == MemoKind.Todo)
        {
            try
            {
                if (toggleTodo is null)
                    return new("无法保存", false);
                toggleTodo(entry.Id);
                return new(entry.Completed ? "已恢复" : "已完成", true);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException
                or DecoderFallbackException or InvalidOperationException)
            {
                return new("保存失败", false);
            }
        }

        return Copy(entry.Text, copy);
    }

    public static EntryActionResult Copy(string text, Action<string> copy)
    {
        try
        {
            copy(text);
            return new("已复制", true, Copied: true);
        }
        catch (ExternalException)
        {
            return new("复制失败", false);
        }
    }
}
