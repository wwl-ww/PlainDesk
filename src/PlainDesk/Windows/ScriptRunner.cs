using System.Diagnostics;
using System.Text;

namespace PlainDesk;

internal static class ScriptRunner
{
    public static void Launch(Memo entry) => _ = Start(entry, keepOpen: true);

    internal static Task<int> Start(Memo entry, bool keepOpen)
    {
        if (entry.Kind != MemoKind.Script || string.IsNullOrWhiteSpace(entry.Text))
            throw new FormatException("请输入脚本命令。");

        bool cmd = entry.Shell == ScriptShell.Cmd;
        string scriptPath = Path.Combine(Path.GetTempPath(), $"PlainDesk-{Guid.NewGuid():N}{(cmd ? ".cmd" : ".ps1")}");
        try
        {
            string source = entry.Text;
            // CMD starts in its normal code page, so switch before it reads any non-ASCII text.
            if (cmd)
                source = "@chcp 65001 >nul\r\n" + source.ReplaceLineEndings("\r\n");
            // Windows PowerShell uses the BOM to recognize that a local script is UTF-8.
            File.WriteAllText(scriptPath, source, new UTF8Encoding(encoderShouldEmitUTF8Identifier: !cmd));
            var start = new ProcessStartInfo
            {
                FileName = Path.Combine(Environment.SystemDirectory, cmd ? "cmd.exe" : @"WindowsPowerShell\v1.0\powershell.exe"),
                UseShellExecute = false,
                CreateNoWindow = !keepOpen
            };
            if (cmd)
            {
                start.Environment["PLAINDESK_SCRIPT_FILE"] = scriptPath;
                start.Arguments = $"/D /V:OFF /S {(keepOpen ? "/K" : "/C")} \"\"%PLAINDESK_SCRIPT_FILE%\"\"";
            }
            else
            {
                start.ArgumentList.Add("-NoLogo");
                start.ArgumentList.Add("-NoProfile");
                if (keepOpen)
                    start.ArgumentList.Add("-NoExit");
                start.ArgumentList.Add("-File");
                start.ArgumentList.Add(scriptPath);
            }
            Process process = Process.Start(start) ?? throw new InvalidOperationException("无法启动命令解释器。");
            return WaitForExit(process, scriptPath);
        }
        catch
        {
            DeleteTemporaryFile(scriptPath);
            throw;
        }
    }

    private static async Task<int> WaitForExit(Process process, string scriptPath)
    {
        using (process)
        {
            try
            {
                await process.WaitForExitAsync().ConfigureAwait(false);
                return process.ExitCode;
            }
            finally
            {
                DeleteTemporaryFile(scriptPath);
            }
        }
    }

    private static void DeleteTemporaryFile(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // Script execution has finished. Temporary directory cleanup can remove the file.
        }
    }
}
