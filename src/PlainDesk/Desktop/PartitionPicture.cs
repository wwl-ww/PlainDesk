using System.Runtime.InteropServices;
using static PlainDesk.DesktopTheme;

namespace PlainDesk;

internal sealed class PartitionPicture : PictureBox
{
    private string? path;
    private string message = "在分屏布局中选择图片。";

    public PartitionPicture()
    {
        SizeMode = PictureBoxSizeMode.Zoom;
        BackColor = Background;
        AccessibleName = "分区图片";
        AccessibleDescription = message;
        TabStop = false;
    }

    public void ShowFile(string? filename)
    {
        if (path == filename)
            return;
        path = filename;
        Image? previous = Image;
        Image = null;
        previous?.Dispose();
        message = "在分屏布局中选择图片。";
        if (!string.IsNullOrWhiteSpace(filename))
        {
            try
            {
                using var stream = new FileStream(filename, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using Image decoded = Image.FromStream(stream);
                Image = new Bitmap(decoded);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException
                or ExternalException or OutOfMemoryException or NotSupportedException)
            {
                message = "无法显示图片，请重新选择。";
            }
        }
        AccessibleDescription = Image is null ? message : Path.GetFileName(path);
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (Image is null)
            TextRenderer.DrawText(e.Graphics, message, Font, ClientRectangle, Muted,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis |
                TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            Image? previous = Image;
            Image = null;
            previous?.Dispose();
        }
        base.Dispose(disposing);
    }
}
