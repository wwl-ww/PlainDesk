using System.Security.Cryptography;

namespace PlainDesk;

internal sealed class MemoWriteTransaction : IDisposable
{
    private readonly string root;
    private readonly string pending;
    private readonly string notes;
    private bool committed;

    public MemoWriteTransaction(string root)
    {
        this.root = root;
        pending = Path.Combine(root, "notes.pending");
        notes = Path.Combine(root, "notes");
        Directory.CreateDirectory(pending);
    }

    public bool HasReceipt(string name) => File.Exists(Path.Combine(pending, "previous", name)) ||
        Deletions(pending).Any(item => File.Exists(Path.Combine(item, name)));

    public void Create(string name, byte[] bytes)
    {
        string staged = Path.Combine(Directory.CreateDirectory(Path.Combine(pending, "new")).FullName, name);
        AtomicFile.WriteBytes(staged, bytes, overwrite: false);
        AtomicFile.WriteBytes(staged + ".ready", SHA256.HashData(bytes));
        File.Move(staged, Path.Combine(notes, name));
    }

    public string Replace(string name, byte[] bytes)
    {
        string receipt = Path.Combine(Directory.CreateDirectory(Path.Combine(pending, "previous")).FullName, name);
        string hashes = Directory.CreateDirectory(Path.Combine(pending, "replacement-hashes")).FullName;
        AtomicFile.WriteBytes(Path.Combine(hashes, name), SHA256.HashData(bytes));
        AtomicFile.WriteBytes(Path.Combine(notes, name), bytes, previous: receipt);
        return receipt;
    }

    public string Delete(string name)
    {
        string archive = Directory.CreateDirectory(Path.Combine(pending, "deleted", Guid.NewGuid().ToString("N"))).FullName;
        string receipt = Path.Combine(archive, name);
        File.Move(Path.Combine(notes, name), receipt);
        return receipt;
    }

    public void Commit<T>(T entries, Memo[] backup)
    {
        string staged = Path.Combine(pending, "index.next");
        AtomicFile.WriteJson(staged, entries);
        AtomicFile.WriteJson(Path.Combine(pending, "backup.next"), backup);
        AtomicFile.WriteBytes(Path.Combine(pending, "ready"), []);
        // The presence of index.next distinguishes rollback from a completed index switch after a crash.
        File.Move(staged, Path.Combine(root, "notes.index.json"), overwrite: true);
        committed = true;
        try
        {
            Recover(root);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // The save is already committed. The next open or save retries publishing its receipts.
        }
    }

    public void Dispose()
    {
        if (!committed)
            Recover(root);
    }

    public static void Recover(string root)
    {
        string pending = Path.Combine(root, "notes.pending");
        if (!Directory.Exists(pending))
            return;

        if (File.Exists(Path.Combine(pending, "ready")) && !File.Exists(Path.Combine(pending, "index.next")))
        {
            foreach (string deleted in Deletions(pending))
            {
                string recycle = Directory.CreateDirectory(Path.Combine(root, "recycle")).FullName;
                Directory.Move(deleted, Path.Combine(recycle, Path.GetFileName(deleted)));
            }
            string backup = Path.Combine(pending, "backup.next");
            if (File.Exists(backup))
                File.Move(backup, Path.Combine(root, "notes.text.backup.json"), overwrite: true);
        }
        else
        {
            RollBack(root, pending);
        }

        // Remove the transaction from recovery atomically before deleting its bookkeeping.
        string finished = Path.Combine(root, $"notes.finished-{Guid.NewGuid():N}");
        Directory.Move(pending, finished);
        Directory.Delete(finished, recursive: true);
    }

    private static void RollBack(string root, string pending)
    {
        string notes = Path.Combine(root, "notes");
        string created = Path.Combine(pending, "new");
        string interruptedFolder = Directory.CreateDirectory(Path.Combine(pending, "rollback")).FullName;
        foreach (string marker in Files(created, "*.txt.ready"))
        {
            string name = Path.GetFileNameWithoutExtension(marker);
            string path = Path.Combine(notes, name);
            string interrupted = Path.Combine(interruptedFolder, name);
            if (!File.Exists(Path.Combine(created, name)) && File.Exists(path) && !File.Exists(interrupted))
                File.Move(path, interrupted);
        }
        foreach (string receipt in Files(Path.Combine(pending, "previous"), "*.txt"))
            Restore(receipt);
        foreach (string deleted in Deletions(pending))
            foreach (string receipt in Files(deleted, "*.txt"))
                Restore(receipt);

        foreach (string interrupted in Files(interruptedFolder, "*.txt"))
        {
            string name = Path.GetFileName(interrupted);
            string expected = Path.Combine(created, name + ".ready");
            if (!File.Exists(expected))
                expected = Path.Combine(pending, "replacement-hashes", name);
            if (!File.Exists(expected) ||
                !SHA256.HashData(File.ReadAllBytes(interrupted)).AsSpan().SequenceEqual(File.ReadAllBytes(expected)))
            {
                // An external editor saved after the last transaction write. Keep its version too.
                File.Move(interrupted, Path.Combine(notes, $"conflict-{Guid.NewGuid():N}.txt"));
            }
        }

        void Restore(string receipt)
        {
            string name = Path.GetFileName(receipt);
            string path = Path.Combine(notes, name);
            if (File.Exists(path))
                File.Replace(receipt, path, Path.Combine(interruptedFolder, name));
            else
                File.Move(receipt, path);
        }
    }

    private static IEnumerable<string> Deletions(string pending)
    {
        string folder = Path.Combine(pending, "deleted");
        return Directory.Exists(folder) ? Directory.EnumerateDirectories(folder) : [];
    }

    private static IEnumerable<string> Files(string folder, string pattern) =>
        Directory.Exists(folder) ? Directory.EnumerateFiles(folder, pattern) : [];
}
