using System.Text.Json;

namespace PlainDesk;

internal sealed class SessionStore : IDisposable
{
    private readonly FileStream sessionLock;
    private readonly string directory;

    public SessionStore(string directory)
    {
        Directory.CreateDirectory(directory);
        this.directory = directory;
        sessionLock = new FileStream(Path.Combine(directory, "notes.lock"), FileMode.OpenOrCreate,
            FileAccess.Write, FileShare.None);
    }

    public string DataDirectory => directory;

    public MemoDraft? ReadDraft() => ReadOptional<MemoDraft>("draft.json");

    public void SaveDraft(MemoDraft? draft)
    {
        string filename = Path.Combine(directory, "draft.json");
        if (draft is null)
            File.Delete(filename);
        else
            AtomicFile.WriteJson(filename, draft);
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

    public void SavePreferences(DesktopPreferences preferences) => AtomicFile.WriteJson(Path.Combine(directory, "preferences.json"), preferences);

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

    public void Dispose() => sessionLock.Dispose();
}
