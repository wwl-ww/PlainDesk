using Microsoft.Win32;

namespace PlainDesk;

internal static class LoginStartup
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Entry = "PlainDesk";

    public static bool IsRegistered(RegistryKey user)
    {
        using var key = user.OpenSubKey(RunKey);
        return key?.GetValue(Entry) is string { Length: > 0 };
    }

    public static void Set(RegistryKey user, string executable, bool enabled)
    {
        if (!enabled)
        {
            using var existing = user.OpenSubKey(RunKey, writable: true);
            existing?.DeleteValue(Entry, throwOnMissingValue: false);
            return;
        }

        string command = $"\"{executable}\"";
        if (command.Length > 260)
            throw new IOException("应用路径太长，无法注册登录启动。");
        using var key = user.CreateSubKey(RunKey);
        key.SetValue(Entry, command, RegistryValueKind.String);
    }
}
