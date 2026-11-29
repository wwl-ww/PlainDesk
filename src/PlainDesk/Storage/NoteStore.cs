using System.Text.Json;

namespace PlainDesk;

internal sealed class NoteStore : IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly FileStream sessionLock;
    private readonly string directory;
    private readonly string path;
    private readonly string backup;

    public NoteStore(string directory)
    {
        Directory.CreateDirectory(directory);
        this.directory = directory;
        path = Path.Combine(directory, "notes.json");
        backup = Path.Combine(directory, "notes.backup.json");
        sessionLock = new FileStream(Path.Combine(directory, "notes.lock"), FileMode.OpenOrCreate,
            FileAccess.Write, FileShare.None);
    }

    public string DataDirectory => directory;

    public Memo[] Read(Func<bool> approveRestore)
    {
        try
        {
            var (notes, legacy) = ReadNotes(path);
            if (legacy)
                Save(notes);
            return notes;
        }
        catch (FileNotFoundException) when (!File.Exists(backup))
        {
            return [];
        }
        catch (Exception error) when (error is FileNotFoundException or InvalidDataException or JsonException)
        {
            Memo[] recovered;
            try
            {
                recovered = ReadNotes(backup).Notes;
            }
            catch (Exception backupError) when (backupError is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
            {
                throw new InvalidDataException("主文件和备份均无法读取。", error);
            }
            if (!approveRestore())
                throw new OperationCanceledException("保留现有备忘文件。", error);

            Write(path, recovered, File.Exists(path) ? DamagedPath() : null);
            return recovered;
        }
    }

    private static (Memo[] Notes, bool Legacy) ReadNotes(string filename)
    {
        using var file = File.OpenRead(filename);
        using var json = JsonDocument.Parse(file);
        if (json.RootElement.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("备忘文件应包含一组记录。");

        var notes = new List<Memo>();
        var ids = new HashSet<Guid>();
        bool legacy = json.RootElement.GetArrayLength() != 0
            && json.RootElement[0].ValueKind == JsonValueKind.String;
        foreach (JsonElement entry in json.RootElement.EnumerateArray())
        {
            Memo? memo = legacy ? Memo.Create(entry.Deserialize<string>()!) : entry.Deserialize<Memo>();
            if (memo is null || memo.Id == Guid.Empty || !ids.Add(memo.Id) || string.IsNullOrWhiteSpace(memo.Text))
                throw new InvalidDataException("备忘记录或标识无效。");
            notes.Add(memo);
        }
        return (notes.ToArray(), legacy);
    }

    public void Save(Memo[] notes)
    {
        string? previous;
        try
        {
            ReadNotes(path);
            previous = backup;
        }
        catch (FileNotFoundException)
        {
            previous = null;
        }
        catch (Exception error) when (error is InvalidDataException or JsonException)
        {
            previous = DamagedPath();
        }
        Write(path, notes, previous);
    }

    private string DamagedPath() => Path.Combine(directory, $"notes.damaged-{Guid.NewGuid():N}.json");

    public MemoDraft? ReadDraft() => ReadOptional<MemoDraft>("draft.json");

    public void SaveDraft(MemoDraft? draft)
    {
        string filename = Path.Combine(directory, "draft.json");
        if (draft is null)
            File.Delete(filename);
        else
            Write(filename, draft);
    }

    public DesktopPreferences ReadPreferences()
    {
        var preferences = ReadOptional<DesktopPreferences>("preferences.json") ?? new();
        return preferences with
        {
            TextSize = Math.Clamp(preferences.TextSize, 90, 180),
            ListWidth = Math.Clamp(preferences.ListWidth, 420, 1200),
            TabWidth = Math.Clamp(preferences.TabWidth, 2, 8),
            Reference = Enum.IsDefined(preferences.Reference) ? preferences.Reference : ReferencePlacement.Hidden,
            ReferenceWidth = Math.Clamp(preferences.ReferenceWidth, 220, 520)
        };
    }

    public void SavePreferences(DesktopPreferences preferences) => Write(Path.Combine(directory, "preferences.json"), preferences);

    public LauncherTarget[] ReadLauncherTargets() => ReadOptional<LauncherTarget[]>("launcher.json")
        ?.Where(target => target is not null && !string.IsNullOrEmpty(target.Title) && !string.IsNullOrEmpty(target.Address)
            && target.Kind is LauncherKind.Application or LauncherKind.Folder or LauncherKind.Website).ToArray() ?? [];

    public void SaveLauncherTargets(LauncherTarget[] targets) => Write(Path.Combine(directory, "launcher.json"), targets);

    private T? ReadOptional<T>(string name) where T : class
    {
        try
        {
            using var file = File.OpenRead(Path.Combine(directory, name));
            return JsonSerializer.Deserialize<T>(file);
        }
        catch (Exception error) when (error is FileNotFoundException or JsonException)
        {
            return null;
        }
    }

    private static void Write<T>(string filename, T value, string? previous = null)
    {
        string temporary = filename + ".tmp";
        using (var file = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(file, value, JsonOptions);
            file.Flush(flushToDisk: true);
        }

        if (previous is null)
            File.Move(temporary, filename, overwrite: true);
        else
            File.Replace(temporary, filename, previous);
    }

    public void Dispose() => sessionLock.Dispose();
}
