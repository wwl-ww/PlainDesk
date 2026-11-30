using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PlainDesk;

internal sealed class TextMemoStore(string directory)
{
    private sealed record Entry(Guid Id, string Name, string Hash, MemoKind Kind = MemoKind.Memo, bool Completed = false,
        string? Title = null, ScriptShell Shell = ScriptShell.PowerShell, MemoColor Color = MemoColor.Default, bool Emphasized = false,
        string? ReviewedScriptHash = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Group = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? PartitionId = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? BranchId = null)
    {
        public Memo ToMemo(string text, string hash) => new(Id, text, Kind, Completed, Title, Shell, Color, Emphasized,
            Kind == MemoKind.Script && (ReviewedScriptHash ?? Hash) != hash, Group, PartitionId, BranchId);
    }
    private sealed record FileMemo(Entry Entry, Memo Memo);
    internal sealed record SaveResult(Memo[] Notes, bool Conflict);

    private static readonly UTF8Encoding Utf8 = new(false, true);
    private static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase;
    private readonly string folder = Path.Combine(directory, "notes");
    private readonly string indexFile = Path.Combine(directory, "notes.index.json");
    private readonly string backup = Path.Combine(directory, "notes.text.backup.json");
    private Entry[] index = [];
    private readonly HashSet<string> unreadable = new(Names);

    public Memo[] Open(Func<Memo[]> loadLegacy, Func<bool> approveRestore)
    {
        Directory.CreateDirectory(folder);
        MemoWriteTransaction.Recover(directory);
        if (!File.Exists(indexFile))
        {
            if (File.Exists(backup))
                return Recover(approveRestore, null);

            var migrated = new List<FileMemo>();
            foreach (Memo memo in loadLegacy())
            {
                string name = NameFor(memo.Id);
                string path = InLibrary(name);
                if (File.Exists(path))
                    migrated.Add(FromFile(memo, name));
                else
                    migrated.Add(CreateFile(memo));
            }
            index = migrated.Select(file => file.Entry).ToArray();
            FileMemo[] notes = ReadDisk();
            AtomicFile.WriteJson(backup, notes.Select(file => file.Memo).ToArray());
            SaveIndex(notes, force: true);
            return notes.Select(file => file.Memo).ToArray();
        }

        try
        {
            index = JsonSerializer.Deserialize<Entry[]>(File.ReadAllText(indexFile, Utf8))
                ?? throw new InvalidDataException("备忘索引为空。");
            if (index.Any(entry => entry is null || entry.Id == Guid.Empty || !IsNoteName(entry.Name)
                    || string.IsNullOrWhiteSpace(entry.Hash) || !ValidType(entry.Kind, entry.Completed, entry.Shell, entry.Color))
                || index.Select(entry => entry.Id).Distinct().Count() != index.Length
                || index.Select(entry => entry.Name).Distinct(Names).Count() != index.Length)
                throw new InvalidDataException("备忘索引包含无效记录。");
            return Refresh();
        }
        catch (Exception error) when (error is JsonException or InvalidDataException or DecoderFallbackException)
        {
            return Recover(approveRestore, error);
        }
    }

    private Memo[] Recover(Func<bool> approveRestore, Exception? original)
    {
        Memo[] recovered;
        try
        {
            recovered = JsonSerializer.Deserialize<Memo[]>(File.ReadAllText(backup, Utf8))
                ?? throw new InvalidDataException("文本备份为空。");
            if (recovered.Any(note => note is null || note.Id == Guid.Empty || note.Text is null
                    || !ValidType(note.Kind, note.Completed, note.Shell, note.Color))
                || recovered.Select(note => note.Id).Distinct().Count() != recovered.Length)
                throw new InvalidDataException("文本备份包含无效记录。");
        }
        catch (Exception error) when (error is IOException or JsonException or InvalidDataException or DecoderFallbackException)
        {
            throw new InvalidDataException("备忘库和本地备份均无法读取。", original ?? error);
        }
        if (!approveRestore())
            throw new OperationCanceledException("保留现有文本备忘库。", original);

        string storedFolder = Path.Combine(directory, $"notes.recovery-{Guid.NewGuid():N}");
        Directory.Move(folder, storedFolder);
        Directory.CreateDirectory(folder);
        if (File.Exists(indexFile))
            File.Move(indexFile, Path.Combine(storedFolder, "notes.index.json"));
        SaveIndex(recovered.Select(memo => CreateFile(memo)).ToArray(), force: true);
        return recovered;
    }

    public Memo[] Refresh()
    {
        MemoWriteTransaction.Recover(directory);
        FileMemo[] files = ReadDisk();
        SaveIndex(files);
        return files.Select(file => file.Memo).ToArray();
    }

    public SaveResult Save(Memo[] baseline, Memo[] desired)
    {
        var next = desired.Select(memo => memo.Id).ToHashSet();
        if (next.Count != desired.Length || next.Contains(Guid.Empty))
            throw new IOException("无法保存包含重复或空条目 ID 的备忘列表。");

        MemoWriteTransaction.Recover(directory);
        var before = baseline.ToDictionary(memo => memo.Id);
        FileMemo[] current = ReadDisk();
        var disk = current.ToDictionary(file => file.Memo.Id);
        var result = new List<FileMemo>();
        bool conflict = false;
        using var transaction = new MemoWriteTransaction(directory);

        foreach (Memo memo in desired)
        {
            before.TryGetValue(memo.Id, out Memo? loaded);
            if (!disk.TryGetValue(memo.Id, out FileMemo? file))
            {
                if (index.Any(entry => entry.Id == memo.Id && unreadable.Contains(entry.Name)))
                {
                    if (loaded != memo)
                        throw new IOException("此正文文件的编码无法读取。请将它转换为 UTF-8 后重试。");
                    continue;
                }
                if (loaded != memo)
                {
                    result.Add(CreateFile(memo, transaction));
                    conflict |= loaded is not null;
                }
                continue;
            }

            if (memo.Text == loaded?.Text || memo.Text == file.Memo.Text)
            {
                bool needsReview = memo.Kind == MemoKind.Script &&
                    (memo.ScriptNeedsReview || (memo.Text != file.Memo.Text &&
                        (file.Memo.Kind != MemoKind.Script || file.Memo.ScriptNeedsReview)));
                result.Add(FromFile(memo with { Text = file.Memo.Text, ScriptNeedsReview = needsReview },
                    file.Entry.Name, file.Entry.ReviewedScriptHash));
                continue;
            }
            if (file.Memo.Text != loaded?.Text)
            {
                result.Add(file);
                result.Add(CreateFile(memo with { Id = Guid.NewGuid() }, transaction, conflict: true));
                conflict = true;
                continue;
            }

            string previous = transaction.Replace(file.Entry.Name, Utf8.GetBytes(memo.Text));
            string replaced = ReadText(previous);
            result.Add(FromFile(memo, file.Entry.Name));
            if (replaced != file.Memo.Text)
            {
                result.Add(CreateFile(file.Memo with { Id = Guid.NewGuid(), Text = replaced,
                    ScriptNeedsReview = file.Memo.Kind == MemoKind.Script }, transaction, conflict: true));
                conflict = true;
            }
        }

        foreach (FileMemo file in current.Where(file => !next.Contains(file.Memo.Id)))
        {
            if (!before.TryGetValue(file.Memo.Id, out Memo? loaded) || file.Memo.Text != loaded.Text)
            {
                result.Add(file);
                conflict |= loaded is not null;
                continue;
            }

            string receipt = transaction.Delete(file.Entry.Name);
            string removed = ReadText(receipt);
            Memo archived = file.Memo with { Text = removed };
            if (removed != file.Memo.Text)
            {
                archived = archived with { ScriptNeedsReview = archived.Kind == MemoKind.Script };
                result.Add(CreateFile(archived, transaction, conflict: true));
                conflict = true;
            }
            AtomicFile.WriteJson(Path.Combine(Path.GetDirectoryName(receipt)!, "memo.json"), archived);
        }

        Entry[] entries = BuildIndex(result);
        transaction.Commit(entries, current.Select(file => file.Memo).ToArray());
        index = entries;
        return new SaveResult(result.Select(file => file.Memo).ToArray(), conflict);
    }

    private FileMemo[] ReadDisk()
    {
        unreadable.Clear();
        var contents = new Dictionary<string, string>(Names);
        foreach (string path in Directory.EnumerateFiles(folder)
            .Where(path => IsNoteName(Path.GetFileName(path)) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) == 0)
            .OrderBy(path => path, Names))
        {
            string name = Path.GetFileName(path);
            try
            {
                contents.Add(name, ReadText(path));
            }
            catch (DecoderFallbackException)
            {
                unreadable.Add(name);
            }
        }
        var tracked = index.Select(entry => entry.Name).ToHashSet(Names);
        var untracked = contents.Where(pair => !tracked.Contains(pair.Key))
            .Select(pair => FromFile(Memo.Create(pair.Value), pair.Key)).ToArray();
        var missingHashes = index.Where(entry => !contents.ContainsKey(entry.Name))
            .GroupBy(entry => entry.Hash).ToDictionary(group => group.Key, group => group.Count());
        var result = new List<FileMemo>();
        foreach (Entry entry in index)
        {
            if (contents.Remove(entry.Name, out string? text))
            {
                string hash = HashText(text);
                Memo memo = entry.ToMemo(text, hash);
                result.Add(new FileMemo(entry with { Hash = hash,
                    ReviewedScriptHash = entry.Kind == MemoKind.Script ? entry.ReviewedScriptHash ?? entry.Hash : null }, memo));
                continue;
            }

            if (unreadable.Contains(entry.Name))
                continue;

            FileMemo[] matches = untracked.Where(file => file.Entry.Hash == entry.Hash).Take(2).ToArray();
            if (missingHashes[entry.Hash] == 1 && matches.Length == 1 && contents.Remove(matches[0].Entry.Name))
                result.Add(new FileMemo(entry with { Name = matches[0].Entry.Name },
                    entry.ToMemo(matches[0].Memo.Text, matches[0].Entry.Hash)));
        }

        result.AddRange(untracked.Where(file => contents.ContainsKey(file.Entry.Name)));
        return result.ToArray();
    }

    private FileMemo CreateFile(Memo memo, MemoWriteTransaction? transaction = null, bool conflict = false)
    {
        string prefix = conflict ? "conflict-" : string.Empty;
        string name = prefix + NameFor(memo.Id);
        string path = InLibrary(name);
        while (File.Exists(path) || transaction?.HasReceipt(name) == true)
        {
            name = $"{prefix}{memo.Id:N}-{Guid.NewGuid():N}.txt";
            path = InLibrary(name);
        }
        byte[] bytes = Utf8.GetBytes(memo.Text);
        if (transaction is null)
            AtomicFile.WriteBytes(path, bytes, overwrite: false);
        else
            transaction.Create(name, bytes);
        return FromFile(memo, name);
    }

    private void SaveIndex(IEnumerable<FileMemo> files, bool force = false)
    {
        Entry[] entries = BuildIndex(files);
        if (force || !index.SequenceEqual(entries))
            AtomicFile.WriteJson(indexFile, entries);
        index = entries;
    }

    private Entry[] BuildIndex(IEnumerable<FileMemo> files)
    {
        var entries = files.Select(file => file.Entry).ToList();
        for (int i = 0; i < index.Length; i++)
            if (unreadable.Contains(index[i].Name))
                entries.Insert(Math.Min(i, entries.Count), index[i]);
        return entries.ToArray();
    }

    private static FileMemo FromFile(Memo memo, string name, string? reviewedScriptHash = null)
    {
        string hash = HashText(memo.Text);
        string? reviewed = memo.Kind == MemoKind.Script ? (memo.ScriptNeedsReview ? reviewedScriptHash ?? "" : hash) : null;
        return new(new Entry(memo.Id, name, hash, memo.Kind, memo.Completed,
            memo.Title, memo.Shell, memo.Color, memo.Emphasized, reviewed, memo.Group, memo.PartitionId, memo.BranchId), memo);
    }

    private static string HashText(string text) => Convert.ToHexString(SHA256.HashData(Utf8.GetBytes(text)));

    private static bool ValidType(MemoKind kind, bool completed, ScriptShell shell, MemoColor color) =>
        Enum.IsDefined(kind) && Enum.IsDefined(shell) && Enum.IsDefined(color) && (!completed || kind == MemoKind.Todo);

    private static string NameFor(Guid id) => $"{id:N}.txt";
    private static bool IsNoteName(string? name) => !string.IsNullOrWhiteSpace(name) && Path.GetFileName(name) == name
        && Path.GetExtension(name).Equals(".txt", StringComparison.OrdinalIgnoreCase);
    private string InLibrary(string name) => Path.Combine(folder, name);
    private static string ReadText(string filename)
    {
        ReadOnlySpan<byte> bytes = File.ReadAllBytes(filename);
        foreach (Encoding encoding in BomEncodings)
        {
            if (bytes.StartsWith(encoding.Preamble))
                return encoding.GetString(bytes[encoding.Preamble.Length..]);
        }
        return Utf8.GetString(bytes);
    }

    private static readonly Encoding[] BomEncodings =
    [
        new UTF8Encoding(true, true), new UTF32Encoding(false, true, true), new UTF32Encoding(true, true, true),
        new UnicodeEncoding(false, true, true), new UnicodeEncoding(true, true, true)
    ];
}
