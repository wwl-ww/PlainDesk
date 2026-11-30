using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace PlainDesk;

internal static class ScriptRunner
{
    internal static Task<int?> Start(Memo entry, bool keepOpen)
    {
        if (entry.Kind != MemoKind.Script || string.IsNullOrWhiteSpace(entry.Text))
            throw new FormatException("请输入脚本命令。");

        bool cmd = entry.Shell == ScriptShell.Cmd;
        string folder = Directory.CreateTempSubdirectory("PlainDesk-script-").FullName;
        string scriptPath = Path.Combine(folder, cmd ? "script.cmd" : "script.ps1");
        string wrapperPath = Path.Combine(folder, "run.cmd");
        string resultPath = Path.Combine(folder, "result.txt");
        try
        {
            string source = entry.Text;
            // CMD starts in its normal code page, so switch before it reads any non-ASCII text.
            if (cmd)
                source = "@chcp 65001 >nul\r\n" + source.ReplaceLineEndings("\r\n");
            // Windows PowerShell uses the BOM to recognize that a local script is UTF-8.
            File.WriteAllText(scriptPath, source, new UTF8Encoding(encoderShouldEmitUTF8Identifier: !cmd));
            string launchShell = cmd
                ? "\"%PLAINDESK_SCRIPT_SHELL%\" /D /V:OFF /S /C \"\"%PLAINDESK_SCRIPT_FILE%\"\""
                : "\"%PLAINDESK_SCRIPT_SHELL%\" -NoLogo -NoProfile -File \"%PLAINDESK_SCRIPT_FILE%\"";
            // The child interpreter exits independently of the console that displays its output.
            var wrapper = new StringBuilder("@echo off\r\nsetlocal EnableExtensions DisableDelayedExpansion\r\nset \"ERRORLEVEL=\"\r\n")
                .Append(launchShell).Append("\r\nset \"PLAINDESK_SCRIPT_EXIT=%ERRORLEVEL%\"\r\n")
                .Append(">\"%PLAINDESK_SCRIPT_RESULT%\" echo %PLAINDESK_SCRIPT_EXIT%\r\n")
                .Append("echo(\r\necho Exit code: %PLAINDESK_SCRIPT_EXIT%\r\n");
            if (keepOpen)
                wrapper.Append("pause\r\n");
            wrapper.Append("exit /b %PLAINDESK_SCRIPT_EXIT%\r\n");
            File.WriteAllText(wrapperPath, wrapper.ToString(), Encoding.ASCII);

            var start = new ProcessStartInfo
            {
                FileName = Path.Combine(Environment.SystemDirectory, "cmd.exe"),
                Arguments = "/D /V:OFF /S /C \"\"%PLAINDESK_SCRIPT_WRAPPER%\"\"",
                UseShellExecute = false,
                CreateNoWindow = !keepOpen
            };
            start.Environment["PLAINDESK_SCRIPT_WRAPPER"] = wrapperPath;
            start.Environment["PLAINDESK_SCRIPT_FILE"] = scriptPath;
            start.Environment["PLAINDESK_SCRIPT_RESULT"] = resultPath;
            start.Environment["PLAINDESK_SCRIPT_SHELL"] = cmd ? start.FileName
                : Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
            Process process = Process.Start(start) ?? throw new InvalidOperationException("无法启动命令解释器。");
            var completion = new TaskCompletionSource<int?>(TaskCreationOptions.RunContinuationsAsynchronously);
            _ = ObserveScript(process, folder, scriptPath, wrapperPath, resultPath, completion);
            return completion.Task;
        }
        catch
        {
            DeleteTemporaryFiles(folder, scriptPath, wrapperPath, resultPath);
            throw;
        }
    }

    private static async Task ObserveScript(Process process, string folder, string scriptPath, string wrapperPath,
        string resultPath, TaskCompletionSource<int?> completion)
    {
        using (process)
        {
            try
            {
                while (!process.HasExited)
                {
                    if (ReadExitCode(resultPath) is int code)
                    {
                        completion.TrySetResult(code);
                        break;
                    }
                    await Task.Delay(120).ConfigureAwait(false);
                }
                await process.WaitForExitAsync().ConfigureAwait(false);
                completion.TrySetResult(ReadExitCode(resultPath));
            }
            catch (Exception error) when (error is InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                completion.TrySetException(error);
            }
            finally
            {
                DeleteTemporaryFiles(folder, scriptPath, wrapperPath, resultPath);
            }
        }
    }

    private static int? ReadExitCode(string path)
    {
        try
        {
            return int.TryParse(File.ReadAllText(path), NumberStyles.Integer, CultureInfo.InvariantCulture, out int code)
                ? code : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static void DeleteTemporaryFiles(string folder, params string[] files)
    {
        try
        {
            foreach (string file in files)
                File.Delete(file);
            Directory.Delete(folder);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // Temporary directory cleanup can remove the files if the console still has a handle open.
        }
    }
}
