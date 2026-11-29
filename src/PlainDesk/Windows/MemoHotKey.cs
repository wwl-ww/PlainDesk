using System.Runtime.InteropServices;

namespace PlainDesk;

internal sealed class MemoHotKey : NativeWindow, IDisposable
{
    private const int HotKeyMessage = 0x0312;
    private const int Id = 1;
    private readonly Action activate;

    public MemoHotKey(Action activate)
    {
        this.activate = activate;
        CreateHandle(new CreateParams { Caption = "PlainDesk hotkey", ExStyle = 0x80 });
        Registered = RegisterHotKey(Handle, Id, 0x0001 | 0x0002 | 0x4000, (uint)Keys.K);
    }

    public bool Registered { get; }

    protected override void WndProc(ref Message message)
    {
        if (message.Msg == HotKeyMessage && message.WParam == Id)
            activate();
        base.WndProc(ref message);
    }

    public void Dispose()
    {
        if (Registered)
            UnregisterHotKey(Handle, Id);
        DestroyHandle();
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(nint window, int id, uint modifiers, uint key);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(nint window, int id);
}
