using System.Text.Json;
using PlainDesk;

internal static partial class Program
{
    private static void CheckTextStore(string root)
    {
        Memo[] old = [Memo.Create("中文\r\n\t原始缩进  "), Memo.Create("参考")];
        var store = new TextMemoStore(root);
        Require(store.Open(() => old, () => false).SequenceEqual(old), "migrate text records and order");
        string notesFolder = System.IO.Path.Combine(root, "notes");
        string first = System.IO.Path.Combine(notesFolder, $"{old[0].Id:N}.txt");
        Require(File.ReadAllText(first) == old[0].Text, "store full plain UTF-8 text");
        string renamed = System.IO.Path.Combine(notesFolder, " renamed by Notepad.txt");
        File.Move(first, renamed);
        Require(store.Refresh().SequenceEqual(old), "an external rename preserves identity and order");
        File.WriteAllText(renamed, "external text");
        Memo[] updated = store.Refresh();
        Require(updated[0] == old[0] with { Text = "external text" }, "read an external text edit");
        File.WriteAllText(renamed, "simultaneous disk edit");
        var committed = store.Save(updated, [updated[0] with { Text = "application edit" }, updated[1]]);
        Require(committed.Conflict && committed.Notes.Select(note => note.Text).SequenceEqual(
            ["simultaneous disk edit", "application edit", "参考"]), "keep both simultaneous edits");
        Require(File.ReadAllText(renamed) == "simultaneous disk edit", "preserve the external file");
        File.WriteAllText(System.IO.Path.Combine(notesFolder, "created.txt"), "added externally");
        Require(store.Refresh().Last().Text == "added externally", "recognize new external files");
        File.WriteAllText(System.IO.Path.Combine(root, "notes.index.json"), "{ malformed");
        Expect<OperationCanceledException>(() => new TextMemoStore(root).Open(() => [], () => false));
        Memo[] restored = new TextMemoStore(root).Open(() => [], () => true);
        Require(restored.Select(memo => memo.Text).SequenceEqual(["simultaneous disk edit", "参考"]), "restore last text backup");
        Require(Directory.EnumerateDirectories(root, "notes.recovery-*").Count() == 1, "preserve the previous TXT folder");
        Console.WriteLine("PASS TXT migration, external rename/edit, conflict preservation and recovery");
    }

    private static void CheckTypedStorage(string root)
    {
        string folder = Directory.CreateDirectory(Path.Combine(root, "notes")).FullName;
        string index = Path.Combine(root, "notes.index.json");
        Memo old = Memo.Create("原有备忘\r\n\t保留缩进");
        const string name = "old.txt";
        File.WriteAllText(Path.Combine(folder, name), old.Text);
        File.WriteAllText(index, JsonSerializer.Serialize(new[] { new { old.Id, Name = name,
            Hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(old.Text))) } }));
        var store = new TextMemoStore(root);
        Memo[] baseline = store.Open(() => [], () => false);
        Require(baseline.SequenceEqual([old]), "old index defaults to memo and retains the original identity and contents");

        Memo script = Memo.Create("  echo hello\r\n\trem line two") with
        {
            Kind = MemoKind.Script, Title = "构建脚本", Shell = ScriptShell.Cmd, Color = MemoColor.Purple, Emphasized = true
        };
        Memo file = Memo.Create(Path.Combine(root, "会议资料 example.txt")) with { Kind = MemoKind.File };
        File.WriteAllText(file.Text, "这份文件独立于备忘库。");
        Memo todo = Memo.Create("检查文本文件") with { Kind = MemoKind.Todo };
        Memo[] entries = store.Save(baseline, [old, script, file, todo]).Notes;
        Require(entries.SequenceEqual([old, script, file, todo]), "save types with the ordered entries");
        File.Move(Path.Combine(folder, $"{script.Id:N}.txt"), Path.Combine(folder, "script.txt"));
        store = new TextMemoStore(root);
        Require(store.Open(() => [], () => false).SequenceEqual(entries), "reopen a typed entry after an external rename");

        File.WriteAllText(Path.Combine(folder, $"{todo.Id:N}.txt"), "外部修改后的待办");
        Memo[] completed = Memo.ToggleTodo(entries, todo.Id);
        completed[^1] = completed[^1] with { Title = "本周检查", Color = MemoColor.Green, Emphasized = true };
        Memo[] done = store.Save(entries, completed).Notes;
        Require(done[^1] == completed[^1] with { Text = "外部修改后的待办" }, "merge title and completion with an external text edit");
        store = new TextMemoStore(root);
        Require(store.Open(() => [], () => false).SequenceEqual(done), "restore the completed state from the index");

        File.WriteAllText(Path.Combine(folder, "script.txt"), "external edit");
        var conflict = store.Save(done, [done[0], done[1] with { Text = "application edit" }, done[2], done[3]]);
        Require(conflict.Conflict && conflict.Notes.Where(entry => entry.Kind == MemoKind.Script)
            .Select(entry => (entry.Title, entry.Shell, entry.Color, entry.Emphasized, entry.Text))
            .SequenceEqual([(script.Title, script.Shell, script.Color, true, "external edit"),
                (script.Title, script.Shell, script.Color, true, "application edit")]),
            "both conflict versions retain their title, shell and appearance");
        File.WriteAllText(index, "{ invalid");
        Memo[] restored = new TextMemoStore(root).Open(() => [], () => true);
        Require(restored[^1] == done[^1] && restored[1] == script with { Text = "external edit", ScriptNeedsReview = true }
            && restored[2] == file, "backup restores type, shell, file path, completion state and appearance");
        Console.WriteLine("PASS entry metadata, appearance, legacy compatibility, rename, concurrent text edit and recovery");
    }

    private static void CheckTextSaveRecovery(string root)
    {
        CheckPartitionSaveIsolation(Path.Combine(root, "partition-conflict"));
        Memo old = Memo.Create("原文") with { Title = "原标题" };
        Memo deleted = Memo.Create("删除后仍可恢复");
        Memo script = Memo.Create("echo reviewed") with { Kind = MemoKind.Script };
        var store = new TextMemoStore(root);
        Memo[] loaded = store.Open(() => [old, deleted, script], () => false);
        string NotePath(Memo memo) => Path.Combine(root, "notes", $"{memo.Id:N}.txt");
        string index = Path.Combine(root, "notes.index.json");
        Memo extra = Memo.Create("本次新增");
        Memo changed = old with { Text = "新正文", Title = "新标题" };
        using (File.Open(index, FileMode.Open, FileAccess.Read, FileShare.Read))
            Expect<UnauthorizedAccessException>(() => store.Save(loaded, [changed, extra, script]));
        Require(new TextMemoStore(root).Open(() => [], () => false).SequenceEqual(loaded),
            "an index lock rolls back an edit, an addition and a deletion together");
        Require(!File.Exists(NotePath(extra)) && !Directory.Exists(Path.Combine(root, "recycle")),
            "an unsuccessful save publishes neither a new file nor a recycle receipt");

        var interrupted = new MemoWriteTransaction(root);
        interrupted.Replace(Path.GetFileName(NotePath(old)), System.Text.Encoding.UTF8.GetBytes("interrupted"));
        interrupted.Delete(Path.GetFileName(NotePath(deleted)));
        store = new TextMemoStore(root);
        Require(store.Open(() => [], () => false).SequenceEqual(loaded), "opening rolls back an interrupted write");
        interrupted.Dispose();

        byte[] invalidUtf8 = [0xc4, 0xe3, 0xba, 0xc3]; // “你好” in GBK
        File.WriteAllBytes(NotePath(old), invalidUtf8);
        store = new TextMemoStore(root);
        Memo[] healthy = store.Open(() => [], () => throw new InvalidOperationException("No whole-library recovery expected."));
        Require(healthy.SequenceEqual([deleted, script]) && File.ReadAllBytes(NotePath(old)).SequenceEqual(invalidUtf8),
            "an unreadable TXT is isolated in place without dropping the other entries");
        healthy = store.Save(healthy, [script]).Notes;
        healthy = store.Save(healthy, [script, extra]).Notes;
        string recycled = Directory.EnumerateDirectories(Path.Combine(root, "recycle")).Single();
        Require(File.ReadAllText(Path.Combine(recycled, Path.GetFileName(NotePath(deleted)))) == deleted.Text &&
            JsonSerializer.Deserialize<Memo>(File.ReadAllText(Path.Combine(recycled, "memo.json"))) == deleted,
            "a later save preserves the deleted entry's original text and metadata");
        File.WriteAllText(NotePath(old), old.Text);
        Require(store.Refresh().First() == old, "fixing a damaged tracked TXT restores its ID, title and list position");

        File.WriteAllText(NotePath(script), "echo external");
        Memo? launched = null;
        Memo? offered = null;
        EntryActionResult blocked = EntryActions.Activate(script, _ => { }, _ => { }, null,
            runScript: memo => { launched = memo; return Task.FromResult<int?>(0); },
            readScript: id => store.Refresh().Single(memo => memo.Id == id),
            reviewScript: memo => offered = memo);
        Require(!blocked.Success && launched is null && offered is { ScriptNeedsReview: true, Text: "echo external" },
            "script activation checks live text before launching a cached row");
        Memo[] reopened = new TextMemoStore(root).Open(() => [], () => false);
        Require(reopened.Single(memo => memo.Id == script.Id).ScriptNeedsReview, "script review requirement survives restart");
        Memo[] approved = store.Save(reopened, reopened.Select(memo => memo with { ScriptNeedsReview = false }).ToArray()).Notes;
        Require(new TextMemoStore(root).Open(() => [], () => false).SequenceEqual(approved),
            "explicitly saving the current script approves exactly the saved text");

        var overlap = new MemoWriteTransaction(root);
        overlap.Replace(Path.GetFileName(NotePath(old)), System.Text.Encoding.UTF8.GetBytes("app write"));
        File.WriteAllText(NotePath(old), "external write during interruption");
        overlap.Dispose();
        Require(store.Refresh().First() == old &&
            Directory.EnumerateFiles(Path.Combine(root, "notes"), "conflict-*.txt").Any(path =>
                File.ReadAllText(path) == "external write during interruption"),
            "rollback preserves a concurrent external write separately from the restored record");
        Console.WriteLine("PASS locked-index rollback, interrupted write recovery, unreadable TXT, durable recycle and changed-script review");
    }

    private static void CheckPartitionSaveIsolation(string root)
    {
        DesktopPartition first = DesktopPartition.Create("日常备忘");
        DesktopPartition second = DesktopPartition.Create("临时记录");
        var layouts = new Dictionary<string, DesktopPartition> { ["MAIN"] = first, ["SECOND"] = second };
        var routing = new PartitionMemos(new DisplayPartitions(true, layouts, first.Id));
        Memo existing = Memo.Create("主区已有条目") with { PartitionId = first.Id };
        Memo resumedDraft = new(existing.Id, "另一分区恢复的草稿");

        var merged = routing.Apply([existing], second.Id, [], [resumedDraft]);
        Require(merged.Conflict && merged.Entries.Length == 2 && merged.Entries[0] == existing,
            "a new draft with a stale ID does not overwrite or duplicate an ID in another pane");
        Memo preserved = merged.Entries[1];
        Require(preserved.Id != existing.Id && preserved.PartitionId == second.Id && preserved.Text == resumedDraft.Text,
            "keep the recovered draft under a new ID in the correct pane");
        var retry = routing.Apply(merged.Entries, second.Id, [], [preserved with { PartitionId = null }]);
        Require(!retry.Conflict && retry.Entries.SequenceEqual(merged.Entries),
            "a retry of an identical saved draft keeps the same entry");

        var store = new TextMemoStore(root);
        Memo[] loaded = store.Open(() => [existing], () => false);
        string index = Path.Combine(root, "notes.index.json");
        string previous = File.ReadAllText(index);
        Expect<IOException>(() => store.Save(loaded, [existing, resumedDraft]), error => error.Message.Contains("ID"));
        Require(File.ReadAllText(index) == previous && new TextMemoStore(root).Open(() => [], () => false).SequenceEqual(loaded),
            "reject duplicate IDs without replacing the TXT index or changing existing notes");
        Memo[] committed = store.Save(loaded, merged.Entries).Notes;
        Require(new TextMemoStore(root).Open(() => [], () => false).SequenceEqual(committed),
            "successfully reopen both isolated entries after resolving the conflict");
        Console.WriteLine("PASS split draft ID conflicts, idempotent saves and duplicate-ID rollback");
    }

    private static void CheckStore(string folder)
    {
        var archive = new LegacyNoteArchive(folder);
        string notesPath = Path.Combine(folder, "notes.json");
        string[] legacy = ["  原始备忘\r\n\t有缩进", "重复", "重复"];
        File.WriteAllText(notesPath, JsonSerializer.Serialize(legacy));
        Memo[] original;
        using (var store = new SessionStore(folder))
        {
            original = archive.Read(() => throw new InvalidOperationException("Unexpected recovery"));
            Require(original.Select(memo => memo.Text).SequenceEqual(legacy), "legacy text and order");
            Require(original.Select(memo => memo.Id).Distinct().Count() == 3, "stable IDs for duplicate bodies");
            Require(archive.Read(() => false).SequenceEqual(original), "IDs persisted during migration");
            archive.Save([original[2], original[0], original[1]]);
            store.SaveDraft(new MemoDraft(original[0].Id, "未保存\n\t草稿  ", Title: "草稿标题"));
            store.SavePreferences(new DesktopPreferences("monitor-test", 160, 520, false, 6));
        }
        using (var store = new SessionStore(folder))
        {
            Require(store.ReadDraft() is { Text: "未保存\n\t草稿  ", Title: "草稿标题" }, "draft and title survive reopening");
            Require(store.ReadPreferences() == new DesktopPreferences("monitor-test", 160, 520, false, 6), "preferences survive reopening");
            store.SaveDraft(null);
            Require(store.ReadDraft() is null, "draft clears");

            string previous = File.ReadAllText(Path.Combine(folder, "notes.backup.json"));
            string committed = File.ReadAllText(notesPath);
            string blocked = notesPath + ".tmp";
            Directory.CreateDirectory(blocked);
            Expect<Exception>(() => archive.Save([]), error => error is IOException or UnauthorizedAccessException);
            Directory.Delete(blocked);
            Require(File.ReadAllText(notesPath) == committed, "failed save leaves the main file intact");

            File.WriteAllText(notesPath, "{ broken");
            Expect<OperationCanceledException>(() => archive.Read(() => false));
            Require(File.ReadAllText(notesPath) == "{ broken", "declining recovery preserves the corrupt file");
            Memo[] restored = archive.Read(() => true);
            Require(restored.SequenceEqual(original), "restore previous valid snapshot");
            Require(File.ReadAllText(Path.Combine(folder, "notes.backup.json")) == previous, "recovery preserves the backup");
            Require(Directory.GetFiles(folder, "notes.damaged-*.json").Single() is string damaged &&
                File.ReadAllText(damaged) == "{ broken", "recovery preserves the damaged original");

            File.WriteAllText(notesPath, "false");
            File.WriteAllText(Path.Combine(folder, "notes.backup.json"), "false");
            Expect<InvalidDataException>(() => archive.Read(() => throw new InvalidOperationException("Bad backups cannot be offered")));
        }
        Console.WriteLine("PASS migration, stable IDs, draft and settings persistence, failed save and verified backup recovery");
    }
}
