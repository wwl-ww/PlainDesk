using System.Text.Json;

namespace PlainDesk;

internal sealed class LegacyNoteArchive(string directory)
{
    private readonly string path = Path.Combine(directory, "notes.json");
    private readonly string backup = Path.Combine(directory, "notes.backup.json");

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

            AtomicFile.WriteJson(path, recovered, previous: File.Exists(path) ? DamagedPath() : null);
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
        AtomicFile.WriteJson(path, notes, previous: previous);
    }

    private string DamagedPath() => Path.Combine(directory, $"notes.damaged-{Guid.NewGuid():N}.json");
}
