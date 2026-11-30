using System.Runtime.InteropServices;
using Microsoft.Win32;
using PlainDesk;

internal static partial class Program
{
    private static void CheckDesktop()
    {
        DisplayTarget[] connected = DisplayTarget.List();
        var primary = connected.First(display => display.Screen.Primary);
        DisplayTarget selected = connected.FirstOrDefault(display => !display.Screen.Primary)
            ?? new DisplayTarget(primary.Screen, "test-second", "备用屏");
        Require(DisplayTarget.Select([primary, selected], selected.Id) == selected, "choose the requested display");
        Require(DisplayTarget.Select([primary], selected.Id) == primary, "fall back while disconnected");
        Require(DisplayTarget.Select([primary, selected], selected.Id) == selected, "return to the original display on reconnect");
        var screenPreferences = new DesktopPreferences(ReferenceDisplayId: selected.Id);
        Require(DisplayTarget.Assign([primary], screenPreferences) == (primary, null), "keep the primary assignment while the reference display is absent");
        if (selected.Screen.DeviceName != primary.Screen.DeviceName)
            Require(DisplayTarget.Assign([primary, selected], screenPreferences) == (primary, selected), "assign both displays independently");
        Require(DisplayTarget.Assign([primary], screenPreferences with { ReferenceDisplayId = primary.Id }).Reference is null,
            "avoid putting two full-screen surfaces on the same monitor");
        CheckPendingDesktopBinding(connected, primary);

        string path = $@"Software\PlainDeskChecks-{Guid.NewGuid():N}";
        try
        {
            using RegistryKey user = Registry.CurrentUser.CreateSubKey(path);
            Require(!LoginStartup.IsRegistered(user), "login startup defaults to off");
            const string exe = @"C:\Example Folder\PlainDesk.exe";
            LoginStartup.Set(user, exe, true);
            Require(LoginStartup.IsRegistered(user), "login startup registration");
            using (var key = user.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run"))
                Require(key?.GetValue("PlainDesk") as string == $"\"{exe}\"", "quote the executable path");
            LoginStartup.Set(user, exe, false);
            Require(!LoginStartup.IsRegistered(user), "remove login startup registration");
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(path, throwOnMissingSubKey: false);
        }
        Console.WriteLine("PASS display choice, disconnect/reconnect selection and isolated login-startup registration");
    }

    private static void CheckPendingDesktopBinding(DisplayTarget[] displays, DisplayTarget primary)
    {
        using var directory = new TemporaryDirectory(Directory.CreateTempSubdirectory("PlainDesk-layout-retry-").FullName);
        using var store = new SessionStore(directory.Path);
        var library = new TextMemoStore(directory.Path);
        Memo[] notes = library.Open(() => [], () => false);
        using var session = new DesktopSession(store, library, notes, () => 0);

        DisplayPartitions disabled = store.ReadPartitions();
        Require(session.ApplyWorkspaceSettings(disabled, new DisplayPartitions(true, []), out _),
            "enable split mode while the desktop host is temporarily unavailable");
        DisplayPartitions enabled = store.ReadPartitions();
        Require(enabled.Enabled && displays.All(display => enabled.Layouts!.ContainsKey(display.Id)) &&
            enabled.MainPane == enabled.Layouts![primary.Id].Id,
            "persist the required display layouts in the same write as enabling split mode");

        DesktopPartition renamed = enabled.Layouts![primary.Id] with { Name = "恢复连接后显示" };
        var update = new DisplayPartitions(true, new() { [primary.Id] = renamed });
        string settings = Path.Combine(directory.Path, "workspaces.json");
        using (File.Open(settings, FileMode.Open, FileAccess.Read, FileShare.Read))
            Require(!session.ApplyWorkspaceSettings(enabled, update, out _), "report an unsuccessful layout write without applying it");
        Require(store.ReadPartitions().Layouts![primary.Id] != renamed &&
            session.SelectPartitionNotes([Memo.Create("原有备忘")], enabled.MainPane!.Value).Length == 1,
            "keep the previous layout and entry routing after a failed write");
        Require(session.ApplyWorkspaceSettings(enabled, update, out _) && store.ReadPartitions().Layouts![primary.Id] == renamed,
            "retry the same change successfully after the settings file is unlocked");
        Console.WriteLine("PASS atomic startup layout without a desktop host and retry after a settings write failure");
    }

    private static void CheckArrangement()
    {
        var preferences = new DesktopPreferences(Reference: ReferencePlacement.Right, ReferenceWidth: 300);
        var work = new Rectangle(0, 0, 1440, 900);
        WorkspaceLayout right = WorkspaceLayout.Arrange(work, 96, preferences);
        WorkspaceLayout left = WorkspaceLayout.Arrange(work, 96, preferences with { Reference = ReferencePlacement.Left, ReferenceWidth = 380 });
        Require(right.Reference.Left > right.Notes.Right && right.Reference.Width == 300, "compose a reference region on the right");
        Require(left.Notes.Left > left.Reference.Right && left.Reference.Width == 380, "place and resize the reference region on the left");
        var narrow = WorkspaceLayout.Arrange(new Rectangle(0, 0, 500, 800), 96, preferences);
        Require(narrow.Reference.Top > narrow.Notes.Bottom && narrow.Reference.Width == narrow.Notes.Width, "stack the regions on narrow displays");
        foreach (int dpi in new[] { 96, 144, 192 })
        {
            int gutter = 50 * dpi / 96;
            foreach (var placement in Enum.GetValues<ReferencePlacement>())
            {
                foreach (int width in new[] { 480, 1280, 1920 })
                {
                    var surface = new Rectangle(0, 0, width, 900);
                    var layout = WorkspaceLayout.Arrange(surface, dpi, preferences with { Reference = placement, ListWidth = 1200 }, gutter);
                    Require(layout.Notes.Right + gutter <= surface.Right, $"keep space on the desktop for the action column at {dpi} DPI");
                    Require(layout.Reference.IsEmpty || layout.Reference.Right <= layout.Notes.Left ||
                        layout.Reference.Top >= layout.Notes.Bottom || layout.Reference.Left >= layout.Notes.Right + gutter,
                        $"keep the action column clear of reference content at {dpi} DPI");
                }
            }
        }
        Console.WriteLine("PASS composable layout and right-side action clearance at 100%, 150% and 200% scaling");
    }

    private static void CheckWorkspacePresentation()
    {
        using var host = new OffscreenHost
        {
            StartPosition = FormStartPosition.Manual, FormBorderStyle = FormBorderStyle.None, ShowInTaskbar = false,
            Location = new Point(Screen.AllScreens.Max(screen => screen.Bounds.Right) + 120, 60), Size = new Size(1100, 780)
        };
        host.Show();
        Require(!WindowsDesktop.HasDesktopPanel(host.Handle), "an empty host does not block PlainDesk startup");
        var preferences = new DesktopPreferences();
        const string draftText = "恢复草稿\r\nDraft from disk";
        var draft = new MemoDraft(null, draftText, Guid.NewGuid());
        using var panel = new DesktopPanel([], updated => updated, draft, _ => { }, preferences, _ => { });
        var bounds = new Rectangle(host.PointToScreen(new Point(20, 20)), new Size(1000, 710));
        Require(panel.PlaceOnDesktop(host.Handle, bounds), "prepare the native geometry of a new desktop surface");
        Require(WindowsDesktop.HasDesktopPanel(host.Handle), "an existing PlainDesk surface blocks an overlapping launch");
        panel.Show();
        Require(HasOpacity(panel.Handle, 0), "a shown desktop remains transparent before the first complete frame");
        var workspace = new DesktopWorkspace(bounds.Size, new Rectangle(Point.Empty, bounds.Size), panel.DeviceDpi, preferences, false, []);
        panel.UpdateWorkspace(workspace);
        var input = Descendants(panel).OfType<MemoEditor>().Single();
        Require(Normalize(input.Text) == Normalize(draftText) && HasOpacity(panel.Handle, 0),
            "the native recovered draft has been laid out while the surface is still transparent");
        Require(WindowsDesktop.IsDesktopWindow(host.Handle, host.Handle) &&
            WindowsDesktop.IsDesktopWindow(input.Handle, host.Handle), "the desktop and its native descendants count as desktop foreground");
        Require(panel.PresentDesktop() && HasOpacity(panel.Handle, 255), "reveal the finished first frame");
        Application.DoEvents();

        using var repaint = new FullPaintObserver(panel);
        for (int i = 0; i < 3; i++)
        {
            Require(panel.PlaceOnDesktop(host.Handle, bounds), "repeat the ordinary desktop synchronization");
            panel.UpdateWorkspace(workspace);
            Require(panel.PresentDesktop(), "keep the existing presentation");
        }
        Application.DoEvents();
        Require(repaint.Count == 0 && repaint.PositionChanges == 0 &&
            ReferenceEquals(input, Descendants(panel).OfType<MemoEditor>().Single()),
            "unchanged reconnect ticks do not move, repaint or rebuild the open editor");

        using var settings = new PreferencesDialog(preferences, [], updated =>
            panel.UpdateWorkspace(workspace with { Preferences = updated }))
        {
            StartPosition = FormStartPosition.Manual,
            Location = host.Location
        };
        Require(!WindowsDesktop.IsDesktopWindow(settings.Handle, host.Handle), "an ordinary top-level dialog is outside the desktop surface");
        settings.Shown += (_, _) =>
        {
            Descendants(settings).OfType<CheckBox>().Single().Checked = false;
            var tabWidth = Descendants(settings).OfType<ComboBox>().Single(control => control.AccessibleName == "Tab 宽度");
            tabWidth.SelectedIndex = 5;
            Click(settings, "应用");
        };
        settings.ShowDialog(host);
        Application.DoEvents();
        // RichEdit can recreate its own native handle when its display options change.
        Require(repaint.Count == 0 && repaint.PositionChanges == 0 &&
            ReferenceEquals(input, Descendants(panel).OfType<MemoEditor>().Single()) && !input.WordWrap &&
            Normalize(input.Text) == Normalize(draftText) && panel.Workspace.Preferences.TabWidth == 7,
            "applying editor options through settings preserves the draft and avoids repainting the desktop");

        using var replacement = new OffscreenHost
        {
            StartPosition = FormStartPosition.Manual, FormBorderStyle = FormBorderStyle.None, ShowInTaskbar = false,
            Location = new Point(host.Right + 20, host.Top), Size = host.Size
        };
        replacement.Show();
        var replacementBounds = new Rectangle(replacement.PointToScreen(new Point(20, 20)), bounds.Size);
        nint handle = panel.Handle;
        Require(panel.PlaceOnDesktop(replacement.Handle, replacementBounds) && HasOpacity(handle, 255),
            "an already drawn desktop surface stays opaque when the shell host changes");
        Require(panel.PresentDesktop() && panel.Handle == handle && ReferenceEquals(input, Descendants(panel).OfType<MemoEditor>().Single()) &&
            !WindowsDesktop.HasDesktopPanel(host.Handle) && WindowsDesktop.HasDesktopPanel(replacement.Handle),
            "reattach the existing surface and draft without leaving a second hosted window");
        Console.WriteLine("PASS first frame, duplicate-surface detection, desktop foreground, reattachment and modal settings");
    }

    private static bool HasOpacity(nint window, byte expected) =>
        GetLayeredWindowAttributes(window, 0, out byte alpha, out uint flags) && flags == 2 && alpha == expected;

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetLayeredWindowAttributes(nint window, nint colorKey, out byte alpha, out uint flags);
}
