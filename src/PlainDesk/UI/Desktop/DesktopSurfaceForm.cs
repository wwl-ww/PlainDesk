namespace PlainDesk;

internal abstract class DesktopSurfaceForm : Form
{
    private const int UpdateUiStateMessage = 0x0128;

    protected DesktopSurfaceForm() => DoubleBuffered = true;

    protected override bool ShowWithoutActivation => true;

    protected override void WndProc(ref Message message)
    {
        if (message.Msg == UpdateUiStateMessage)
        {
            // The desktop frame has no focus or mnemonic cues. Let Windows propagate the
            // state to native children without WinForms invalidating the entire desktop.
            DefWndProc(ref message);
            return;
        }
        base.WndProc(ref message);
    }
}
