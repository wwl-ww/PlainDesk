using System.Text.Json;

namespace PlainDesk;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        ApplicationConfiguration.Initialize();

        using var desktopInstance = new Mutex(initiallyOwned: false, WindowsDesktop.SessionMutexName, out bool firstInstance);
        if (!firstInstance || WindowsDesktop.HasRunningSurface())
        {
            desktopInstance.Dispose();
            MessageBox.Show("当前桌面已有 PlainDesk 正在运行。可以从系统托盘使用现有实例。",
                "PlainDesk", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        string directory = Environment.GetEnvironmentVariable("PLAINDESK_DATA_DIR")
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PlainDesk");

        try
        {
            using var store = new SessionStore(directory);
            bool ApproveRestore() => MessageBox.Show("主备忘库无法读取。要恢复上一份本地备份吗？\n\n现有异常数据会另存一份。",
                "PlainDesk", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
            var legacy = new LegacyNoteArchive(directory);
            var library = new TextMemoStore(directory);
            var notes = library.Open(() => legacy.Read(ApproveRestore), ApproveRestore);
            using var session = new DesktopSession(store, library, notes);
            Application.Run(session);
        }
        catch (OperationCanceledException)
        {
            // The user declined recovery.
        }
        catch (IOException error) when ((error.HResult & 0xffff) is 32 or 33)
        {
            MessageBox.Show("备忘文件正在使用。可以通过系统托盘打开或退出正在运行的 PlainDesk。",
                "PlainDesk", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
        {
            MessageBox.Show($"无法读取备忘。请检查备忘文件夹后重新打开。\n\n{directory}\n\n{error.Message}",
                "PlainDesk", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}

