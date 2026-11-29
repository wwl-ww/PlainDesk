using System.Text.Json;

namespace PlainDesk;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        ApplicationConfiguration.Initialize();

        string directory = Environment.GetEnvironmentVariable("PLAINDESK_DATA_DIR")
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PlainDesk");

        try
        {
            using var store = new NoteStore(directory);
            using var session = new DesktopSession(store);
            Application.Run(session);
        }
        catch (IOException error) when ((error.HResult & 0xffff) is 32 or 33)
        {
            MessageBox.Show("备忘文件正在使用。可以通过系统托盘打开或退出正在运行的 PlainDesk。",
                "PlainDesk", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            MessageBox.Show($"无法读取备忘。请检查备忘文件夹后重新打开。\n\n{directory}\n\n{error.Message}",
                "PlainDesk", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}

