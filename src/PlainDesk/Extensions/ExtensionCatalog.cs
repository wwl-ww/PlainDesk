using System.Text.Json;

namespace PlainDesk;

internal sealed record ExtensionManifest(int ApiVersion, string Id, string Title, string Type, string Text);
internal sealed record InstalledExtension(ExtensionManifest Manifest, bool Enabled);
internal sealed record ExtensionInventory(InstalledExtension[] Installed, string[] Errors)
{
    public ExtensionManifest[] Active => Installed.Where(item => item.Enabled).Select(item => item.Manifest).ToArray();
}

internal sealed class ExtensionCatalog(string directory)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private const int PackageLimit = 256 * 1024;
    private readonly string folder = Path.Combine(directory, "extensions");

    public ExtensionInventory Read()
    {
        var installed = new List<InstalledExtension>();
        var errors = new List<string>();
        try
        {
            if (!Directory.Exists(folder))
                return new ExtensionInventory([], []);
            foreach (string file in Directory.EnumerateFiles(folder, "extension-*.json").OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    var item = ReadPackage<InstalledExtension>(file);
                    Validate(item.Manifest);
                    if (!string.Equals(file, Location(item.Manifest.Id), StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("扩展文件名与 ID 不一致。");
                    installed.Add(item);
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
                {
                    errors.Add($"{Path.GetFileName(file)}：{error.Message}");
                }
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            errors.Add($"无法读取扩展目录：{error.Message}");
        }
        return new ExtensionInventory(installed.ToArray(), errors.ToArray());
    }

    public void Install(string path)
    {
        var package = ReadPackage<ExtensionManifest>(path);
        Validate(package);
        Directory.CreateDirectory(folder);
        if (File.Exists(Location(package.Id)))
            throw new InvalidDataException("这个扩展已安装。");
        Write(new InstalledExtension(package, true), overwrite: false);
    }

    public void SetEnabled(InstalledExtension current, bool enabled)
    {
        Validate(current.Manifest);
        if (!File.Exists(Location(current.Manifest.Id)))
            throw new FileNotFoundException("找不到已安装的扩展。");
        Write(current with { Enabled = enabled });
    }

    public void Uninstall(InstalledExtension current)
    {
        Validate(current.Manifest);
        File.Delete(Location(current.Manifest.Id));
    }

    private string Location(string id) => Path.Combine(folder, $"extension-{id}.json");

    private void Write(InstalledExtension item, bool overwrite = true)
    {
        string file = Location(item.Manifest.Id);
        string staging = file + ".tmp";
        using (var stream = new FileStream(staging, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(stream, item, Json);
            stream.Flush(flushToDisk: true);
        }
        File.Move(staging, file, overwrite);
    }

    private static T ReadPackage<T>(string file) where T : class
    {
        if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException("请选择实际的 JSON 文件。");
        using var stream = File.OpenRead(file);
        if (stream.Length > PackageLimit)
            throw new InvalidDataException("扩展文件超过 256 KB。");
        return JsonSerializer.Deserialize<T>(stream, Json) ?? throw new InvalidDataException("扩展文件缺少内容。");
    }

    private static void Validate(ExtensionManifest? manifest)
    {
        if (manifest is null || manifest.ApiVersion != 1 || manifest.Type != "text-region")
            throw new InvalidDataException("请选择 apiVersion 为 1 的 text-region 扩展。");
        if (string.IsNullOrWhiteSpace(manifest.Id) || manifest.Id.Length > 48
            || !manifest.Id.All(ch => ch is >= 'a' and <= 'z' or >= '0' and <= '9' or '-'))
            throw new InvalidDataException("扩展 ID 仅使用小写字母、数字和连字符。");
        if (string.IsNullOrWhiteSpace(manifest.Title) || manifest.Title.Length > 80
            || string.IsNullOrWhiteSpace(manifest.Text) || manifest.Text.Length > 20_000)
            throw new InvalidDataException("扩展需要名称和正文，正文最多 20000 字符。");
    }
}
