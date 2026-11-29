using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

namespace PlainDesk;

internal readonly record struct EntryActionResult(string Message, bool Success, bool Copied = false, bool Pending = false)
{
    public static EntryActionResult ScriptRunning => new("运行中", true, Pending: true);
    public string DisplayText => Copied ? "✓" : Message;
}

internal static class EntryActions
{
    public static EntryActionResult Activate(Memo entry, Action<string> copy, Action<LauncherTarget> open, Action<Guid>? toggleTodo,
        Func<Memo, Task<int?>>? runScript = null, Func<Guid, Memo?>? readScript = null, Action<Memo>? reviewScript = null,
        Action<EntryActionResult>? scriptFinished = null)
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
                Task<int?> completion = runScript is null ? ScriptRunner.Start(entry, keepOpen: true) : runScript(entry);
                _ = ReportScriptResult(completion, scriptFinished);
                return EntryActionResult.ScriptRunning;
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
            catch (Exception error) when (target.Kind == LauncherKind.Folder && error is FormatException or DirectoryNotFoundException)
            {
                return new(error.Message, false);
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

        return entry.Kind == MemoKind.Memo ? Copy(entry.Text, copy) : new("无法打开条目", false);
    }

    private static async Task ReportScriptResult(Task<int?> completion, Action<EntryActionResult>? scriptFinished)
    {
        EntryActionResult result;
        try
        {
            result = (await completion.ConfigureAwait(false)) switch
            {
                0 => new("执行成功", true),
                int code => new($"执行失败（退出码 {code}）", false),
                _ => new("执行中断，未收到结果", false)
            };
        }
        catch (Exception error) when (error is InvalidOperationException or Win32Exception)
        {
            result = new("无法取得执行结果", false);
        }
        scriptFinished?.Invoke(result);
    }

    public static Action<EntryActionResult> PostScriptFeedback(Control owner, Action<EntryActionResult> apply) => result =>
    {
        // Queue even a synchronous completion so it follows the click's initial running state.
        if (owner.IsDisposed || !owner.IsHandleCreated)
            return;
        try
        {
            owner.BeginInvoke(() =>
            {
                if (!owner.IsDisposed)
                    apply(result);
            });
        }
        catch (InvalidOperationException) when (owner.IsDisposed || owner.Disposing || !owner.IsHandleCreated)
        {
        }
    };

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
