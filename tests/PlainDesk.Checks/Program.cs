internal static partial class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
        Application.SetHighDpiMode(HighDpiMode.SystemAware);
        Application.EnableVisualStyles();
        using var storage = new TemporaryDirectory(Directory.CreateTempSubdirectory("PlainDesk-check-").FullName);
        CheckStore(storage.Path);
        using var textStorage = new TemporaryDirectory(Directory.CreateTempSubdirectory("PlainDesk-check-text-").FullName);
        CheckTextStore(textStorage.Path);
        CheckTypedStorage(Path.Combine(textStorage.Path, "typed"));
        CheckTextSaveRecovery(Path.Combine(textStorage.Path, "audit"));
        CheckDesktop();
        CheckArrangement();
        CheckSplitLayout(args.FirstOrDefault());
        CheckPartitionPersistence(Path.Combine(storage.Path, "partitions"));
        CheckSplitPanelPresentation();
        CheckPartitionModeSwitch(Path.Combine(storage.Path, "partition-mode"));
        CheckWorkspacePresentation();
        CheckPreferences(args.FirstOrDefault());
        CheckDesktopTargets();
        CheckExtensions(storage.Path);
        CheckPanel(args.FirstOrDefault(), storage.Path);
        CheckEntryActions(Path.Combine(storage.Path, "entry-actions"), args.FirstOrDefault());
        CheckFolderEntries(Path.Combine(storage.Path, "folders"));
        CheckPartitionBranches(Path.Combine(storage.Path, "partition-branches"));
    }
}
