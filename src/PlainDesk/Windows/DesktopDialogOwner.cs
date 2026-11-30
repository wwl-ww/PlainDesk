namespace PlainDesk;

internal sealed class DesktopDialogOwner : NativeWindow, IDisposable
{
    public DesktopDialogOwner()
    {
        // The desktop surface belongs to Explorer's window tree. Modal dialogs need
        // an application-owned top-level window so they never disable that tree.
        CreateHandle(new CreateParams { Style = unchecked((int)0x80000000), ExStyle = 0x00000080 });
    }

    public void Dispose() => DestroyHandle();
}
