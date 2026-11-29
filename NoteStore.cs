using System.Text.Json;

namespace PlainDesk;

internal sealed class NoteStore : IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly FileStream sessionLock;
    private readonly string path;

    public NoteStore(string directory)
    {
        Directory.CreateDirectory(directory);
        path = Path.Combine(directory, "notes.json");
        sessionLock = new FileStream(Path.Combine(directory, "notes.lock"), FileMode.OpenOrCreate,
            FileAccess.Write, FileShare.None);
    }

    public string[] Read()
    {
        if (!File.Exists(path))
            return [];

        using var file = File.OpenRead(path);
        var notes = JsonSerializer.Deserialize<string[]>(file);
        if (notes is null || Array.Exists(notes, string.IsNullOrWhiteSpace))
            throw new InvalidDataException("备忘文件应包含一组非空文本。");

        return notes;
    }

    public void Save(string[] notes)
    {
        string temporary = path + ".tmp";
        using (var file = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(file, notes, JsonOptions);
            file.Flush(flushToDisk: true);
        }

        File.Move(temporary, path, overwrite: true);
    }

    public void Dispose() => sessionLock.Dispose();
}

