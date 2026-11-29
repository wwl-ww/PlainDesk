using System.Runtime.InteropServices;

namespace PlainDesk;

internal sealed record DisplayTarget(Screen Screen, string Id, string Label)
{
    public static DisplayTarget[] List() => Screen.AllScreens.Select((screen, index) =>
    {
        var device = new DisplayDevice { Size = Marshal.SizeOf<DisplayDevice>() };
        bool available = EnumDisplayDevices(screen.DeviceName, 0, ref device, 1);
        string name = available && !string.IsNullOrWhiteSpace(device.Name) ? device.Name : $"显示器 {index + 1}";
        string id = available && !string.IsNullOrWhiteSpace(device.Id) ? device.Id : screen.DeviceName;
        string label = $"{name} · {screen.Bounds.Width}×{screen.Bounds.Height}";
        if (screen.Primary)
            label += " · 主屏";
        return new DisplayTarget(screen, id, label);
    }).ToArray();

    public static Screen? Select(string? requested) => Select(List(), requested)?.Screen;

    internal static DisplayTarget? Select(DisplayTarget[] displays, string? requested) =>
        displays.FirstOrDefault(item => string.Equals(item.Id, requested, StringComparison.OrdinalIgnoreCase))
        ?? displays.FirstOrDefault(item => item.Screen.Primary)
        ?? displays.FirstOrDefault();

    internal static (DisplayTarget? Main, DisplayTarget? Reference) Assign(DisplayTarget[] displays,
        DesktopPreferences preferences)
    {
        DisplayTarget? main = Select(displays, preferences.DisplayId);
        DisplayTarget? reference = displays.FirstOrDefault(display =>
            string.Equals(display.Id, preferences.ReferenceDisplayId, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(display.Screen.DeviceName, main?.Screen.DeviceName, StringComparison.OrdinalIgnoreCase));
        return (main, reference);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumDisplayDevices(string adapter, uint index, ref DisplayDevice device, uint flags);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DisplayDevice
    {
        public int Size;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Name;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Id;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceKey;
    }
}
