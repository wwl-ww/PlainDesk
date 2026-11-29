using System.Runtime.InteropServices;

namespace PlainDesk;

internal sealed class MemoEditor : RichTextBox
{
    private const uint SetTextMode = 0x0400 + 89;
    private const int PlainText = 1;

    public MemoEditor()
    {
        Multiline = true;
        AcceptsTab = true;
        DetectUrls = false;
        ScrollBars = RichTextBoxScrollBars.Vertical;
        WordWrap = true;
        MaxLength = int.MaxValue;
        AccessibleName = "备忘正文";
        BackColor = DesktopTheme.Surface;
        ForeColor = DesktopTheme.Text;
        BorderStyle = BorderStyle.None;
        Dock = DockStyle.Fill;
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        // The Rich Edit control must be empty when switching to plain-text mode.
        SendMessage(Handle, SetTextMode, PlainText, 0);
        base.OnHandleCreated(e);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint SendMessage(nint window, uint message, nint wParam, nint lParam);
}
