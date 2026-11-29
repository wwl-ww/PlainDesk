using System.Diagnostics;

namespace PlainDesk;

internal enum LauncherKind { Application, Folder, Website, File }

internal sealed record LauncherTarget(string Title, LauncherKind Kind, string Address)
{
    public override string ToString() => Title;

    public string Resolve()
    {
        if (string.IsNullOrWhiteSpace(Title) || string.IsNullOrWhiteSpace(Address))
            throw new FormatException("请填写名称和位置。");

        string address = Address.Trim();
        if (address.Contains('\r') || address.Contains('\n'))
            throw new FormatException("请输入单行网址或路径。");

        if (Kind == LauncherKind.Website)
        {
            if (!Uri.TryCreate(address, UriKind.Absolute, out Uri? url)
                || url.Scheme is not ("http" or "https") || string.IsNullOrWhiteSpace(url.Host))
                throw new FormatException("请输入 HTTP 或 HTTPS 网址。");
            return url.AbsoluteUri;
        }

        string path = address.Trim('"');
        if (Kind != LauncherKind.File || !Path.IsPathFullyQualified(path))
            path = Environment.ExpandEnvironmentVariables(path);
        if (!Path.IsPathFullyQualified(path))
            throw new FormatException("请输入完整路径。");
        if (Kind == LauncherKind.File)
            return File.Exists(path) ? path : throw new FileNotFoundException("找不到指定的文件。", path);
        if (Kind == LauncherKind.Folder && Directory.Exists(path))
            return path;
        string extension = Path.GetExtension(path);
        if (Kind == LauncherKind.Application && File.Exists(path)
            && (extension.Equals(".exe", StringComparison.OrdinalIgnoreCase)
                || extension.Equals(".lnk", StringComparison.OrdinalIgnoreCase)))
            return path;
        throw new FileNotFoundException("找不到指定的文件夹、应用或快捷方式。", path);
    }

    public static void Open(LauncherTarget target)
    {
        using var opened = Process.Start(new ProcessStartInfo(target.Resolve()) { UseShellExecute = true });
    }
}
