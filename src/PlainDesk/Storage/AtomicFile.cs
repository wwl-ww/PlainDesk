using System.Text.Json;

namespace PlainDesk;

internal static class AtomicFile
{
    private static readonly JsonSerializerOptions IndentedJson = new() { WriteIndented = true };

    public static void WriteJson<T>(string path, T value, JsonSerializerOptions? options = null,
        bool overwrite = true, string? previous = null) =>
        Write(path, stream => JsonSerializer.Serialize(stream, value, options ?? IndentedJson), overwrite, previous);

    public static void WriteBytes(string path, byte[] bytes, bool overwrite = true, string? previous = null) =>
        Write(path, stream => stream.Write(bytes), overwrite, previous);

    private static void Write(string path, Action<FileStream> write, bool overwrite, string? previous)
    {
        string temporary = path + ".tmp";
        using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            write(stream);
            stream.Flush(flushToDisk: true);
        }
        if (previous is null)
            File.Move(temporary, path, overwrite);
        else
            File.Replace(temporary, path, previous);
    }
}
