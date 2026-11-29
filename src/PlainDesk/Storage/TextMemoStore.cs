using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace PlainDesk;

internal sealed class TextMemoStore(string directory)
{
    private sealed record Entry(Guid Id, string Name, string Hash, MemoKind Kind = MemoKind.Memo, bool Completed = false,
        string? Title = null, ScriptShell Shell = ScriptShell.PowerShell, MemoColor Color = MemoColor.Default, bool Emphasized = false)
    {
        public Memo ToMemo(string text) => new(Id, text, Kind, Completed, Title, Shell, Color, Emphasized);
    }
    private sealed record FileMemo(Entry Entry, Memo Memo);
    internal sealed record SaveResult(Memo[] Notes, bool Conflict);

    private static readonly UTF8Encoding Utf8 = new(false, true);
    private static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase;
    private readonly string folder = Path.Combine(directory, "notes");
    private readonly string indexFile = Path.Combine(directory, "notes.index.json");
    private readonly string backup = Path.Combine(directory, "notes.text.backup.json");
    private Entry[] index = [];

    public Memo[] Open(Func<Memo[]> loadLegacy, Func<bool> approveRestore)
    {
        Directory.CreateDirectory(folder);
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
                    migrated.Add(FromFile(memo with { Text = ReadText(path) }, name));
                else
                    migrated.Add(CreateFile(memo));
            }
            index = migrated.Select(file => file.Entry).ToArray();
            FileMemo[] notes = ReadDisk();
            WriteJson(backup, notes.Select(file => file.Memo).ToArray());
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
        FileMemo[] files = ReadDisk();
        SaveIndex(files);
        return files.Select(file => file.Memo).ToArray();
    }

    public SaveResult Save(Memo[] baseline, Memo[] desired)
    {
        var before = baseline.ToDictionary(memo => memo.Id);
        var next = desired.Select(memo => memo.Id).ToHashSet();
        FileMemo[] current = ReadDisk();
        var disk = current.ToDictionary(file => file.Memo.Id);
        var result = new List<FileMemo>();
        bool conflict = false;
        WriteJson(backup, current.Select(file => file.Memo).ToArray());

        foreach (Memo memo in desired)
        {
            before.TryGetValue(memo.Id, out Memo? loaded);
            if (!disk.TryGetValue(memo.Id, out FileMemo? file))
            {
                if (loaded != memo)
                {
                    result.Add(CreateFile(memo));
                    conflict |= loaded is not null;
                }
                continue;
            }

            if (memo.Text == loaded?.Text || memo.Text == file.Memo.Text)
            {
                result.Add(new FileMemo(file.Entry with
                {
                    Kind = memo.Kind, Completed = memo.Completed, Title = memo.Title, Shell = memo.Shell,
                    Color = memo.Color, Emphasized = memo.Emphasized
                }, memo with { Text = file.Memo.Text }));
                continue;
            }
            if (file.Memo.Text != loaded?.Text)
            {
                result.Add(file);
                result.Add(CreateFile(memo with { Id = Guid.NewGuid() }, conflict: true));
                conflict = true;
                continue;
            }

            string previous = InLibrary($"{Guid.NewGuid():N}.tmp");
            WriteBytes(InLibrary(file.Entry.Name), Utf8.GetBytes(memo.Text), previous: previous);
            string replaced = ReadText(previous);
            result.Add(FromFile(memo, file.Entry.Name));
            if (replaced != file.Memo.Text)
            {
                result.Add(CreateFile(file.Memo with { Id = Guid.NewGuid(), Text = replaced }, conflict: true));
                conflict = true;
            }
            File.Delete(previous);
        }

        foreach (FileMemo file in current.Where(file => !next.Contains(file.Memo.Id)))
        {
            if (!before.TryGetValue(file.Memo.Id, out Memo? loaded) || file.Memo.Text != loaded.Text)
            {
                result.Add(file);
                conflict |= loaded is not null;
                continue;
            }

            string receipt = InLibrary($"{Guid.NewGuid():N}.tmp");
            File.Move(InLibrary(file.Entry.Name), receipt);
            string removed = ReadText(receipt);
            if (removed != file.Memo.Text)
            {
                result.Add(CreateFile(file.Memo with { Text = removed }, conflict: true));
                conflict = true;
            }
            File.Delete(receipt);
        }

        SaveIndex(result);
        return new SaveResult(result.Select(file => file.Memo).ToArray(), conflict);
    }

    private FileMemo[] ReadDisk()
    {
        var contents = Directory.EnumerateFiles(folder)
            .Where(path => IsNoteName(Path.GetFileName(path)) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) == 0)
            .OrderBy(path => path, Names)
            .ToDictionary(path => Path.GetFileName(path), path => ReadText(path), Names);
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
                result.Add(FromFile(entry.ToMemo(text), entry.Name));
                continue;
            }

            FileMemo[] matches = untracked.Where(file => file.Entry.Hash == entry.Hash).Take(2).ToArray();
            if (missingHashes[entry.Hash] == 1 && matches.Length == 1 && contents.Remove(matches[0].Entry.Name))
                result.Add(new FileMemo(entry with { Name = matches[0].Entry.Name },
                    entry.ToMemo(matches[0].Memo.Text)));
        }

        result.AddRange(untracked.Where(file => contents.ContainsKey(file.Entry.Name)));
        return result.ToArray();
    }

    private FileMemo CreateFile(Memo memo, bool conflict = false)
    {
        string prefix = conflict ? "conflict-" : string.Empty;
        string name = prefix + NameFor(memo.Id);
        string path = InLibrary(name);
        while (File.Exists(path))
        {
            name = $"{prefix}{memo.Id:N}-{Guid.NewGuid():N}.txt";
            path = InLibrary(name);
        }
        WriteBytes(path, Utf8.GetBytes(memo.Text), overwrite: false);
        return FromFile(memo, name);
    }

    private void SaveIndex(IEnumerable<FileMemo> files, bool force = false)
    {
        Entry[] entries = files.Select(file => file.Entry).ToArray();
        if (force || !index.SequenceEqual(entries))
            WriteJson(indexFile, entries);
        index = entries;
    }

    private static FileMemo FromFile(Memo memo, string name) =>
        new(new Entry(memo.Id, name, Convert.ToHexString(SHA256.HashData(Utf8.GetBytes(memo.Text))), memo.Kind, memo.Completed,
            memo.Title, memo.Shell, memo.Color, memo.Emphasized), memo);

    private static bool ValidType(MemoKind kind, bool completed, ScriptShell shell, MemoColor color) =>
        Enum.IsDefined(kind) && Enum.IsDefined(shell) && Enum.IsDefined(color) && (!completed || kind == MemoKind.Todo);

    private static string NameFor(Guid id) => $"{id:N}.txt";
    private static bool IsNoteName(string? name) => !string.IsNullOrWhiteSpace(name) && Path.GetFileName(name) == name
        && Path.GetExtension(name).Equals(".txt", StringComparison.OrdinalIgnoreCase);
    private string InLibrary(string name) => Path.Combine(folder, name);
    private static string ReadText(string filename) => File.ReadAllText(filename, Utf8);
    private static void WriteJson<T>(string filename, T value) => WriteBytes(filename,
        JsonSerializer.SerializeToUtf8Bytes(value, new JsonSerializerOptions { WriteIndented = true }));

    private static void WriteBytes(string filename, byte[] bytes, bool overwrite = true, string? previous = null)
    {
        string temporary = filename + ".tmp";
        using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            stream.Write(bytes);
            stream.Flush(flushToDisk: true);
        }
        if (previous is null)
            File.Move(temporary, filename, overwrite);
        else
            File.Replace(temporary, filename, previous);
    }
}
