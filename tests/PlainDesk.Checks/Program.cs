using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Win32;
using PlainDesk;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        Application.SetHighDpiMode(HighDpiMode.SystemAware);
        Application.EnableVisualStyles();
        using var storage = new TemporaryDirectory(Directory.CreateTempSubdirectory("PlainDesk-check-").FullName);
        CheckStore(storage.Path);
        using var textStorage = new TemporaryDirectory(Directory.CreateTempSubdirectory("PlainDesk-check-text-").FullName);
        CheckTextStore(textStorage.Path);
        CheckTypedStorage(Path.Combine(textStorage.Path, "typed"));
        CheckDesktop();
        CheckArrangement();
        CheckWorkspacePresentation();
        CheckPreferences();
        CheckDesktopTargets();
        CheckExtensions(storage.Path);
        CheckPanel(args.FirstOrDefault(), storage.Path);
    }

    private static void CheckExtensions(string directory)
    {
        var catalog = new ExtensionCatalog(directory);
        string package = Path.Combine(directory, "reference-card.json");
        var manifest = new ExtensionManifest(1, "test-reference", "文字扩展", "text-region", "第一行\n第二行");
        var json = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        File.WriteAllText(package, JsonSerializer.Serialize(manifest, json));
        catalog.Install(package);
        Require(catalog.Read().Active.SequenceEqual([manifest]), "install and load a read-only text extension");
        Expect<InvalidDataException>(() => catalog.Install(package));

        var installed = catalog.Read().Installed.Single();
        catalog.SetEnabled(installed, false);
        Require(catalog.Read().Active.Length == 0, "disable an extension without losing its manifest");
        catalog.SetEnabled(catalog.Read().Installed.Single(), true);
        string damaged = Path.Combine(directory, "extensions", "extension-invalid.json");
        File.WriteAllText(damaged, "{ invalid");
        var inventory = catalog.Read();
        Require(inventory.Errors.Length == 1 && inventory.Active.SequenceEqual([manifest]), "isolate the invalid extension");

        using var region = new ReferenceRegion(_ => { });
        region.ShowMemos([Memo.Create("Core memo")], []);
        region.ShowExtensions(inventory.Active);
        var text = Descendants(region).OfType<TextBox>().Single();
        Require(text.ReadOnly && Normalize(text.Text) == manifest.Text, "render extension content as a read-only region");
        catalog.Uninstall(inventory.Installed.Single());
        Require(catalog.Read().Installed.Length == 0 && catalog.Read().Errors.Length == 1, "uninstall the intended extension only");
        File.WriteAllText(package, JsonSerializer.Serialize(manifest with { ApiVersion = 999 }, json));
        Expect<InvalidDataException>(() => catalog.Install(package));

        string? chosen = null;
        ExtensionManifest[] visible = [];
        using var manager = new ExtensionManager(catalog, active => visible = active, _ => chosen)
        {
            StartPosition = FormStartPosition.Manual,
            Location = new Point(Screen.AllScreens.Max(screen => screen.Bounds.Right) + 120, 60)
        };
        manager.Show();
        Application.DoEvents();
        using var repaint = new FullPaintObserver(manager);
        var list = Descendants(manager).OfType<ListBox>().Single();
        ClickWithoutFlash("安装 JSON 扩展");
        Require(list.Items.Count == 0, "canceling the extension picker does not change the inventory");
        chosen = package;
        ClickWithoutFlash("安装 JSON 扩展");
        Require(visible.Length == 0 && list.Items.Count == 0, "reject an invalid package through the install button");
        File.WriteAllText(package, JsonSerializer.Serialize(manifest, json));
        ClickWithoutFlash("安装 JSON 扩展");
        Require(visible.SequenceEqual([manifest]) && list.Items.Count == 1, "install through the extension manager");
        list.SelectedIndex = 0;
        var toggle = Descendants(manager).OfType<Button>().Single(button => button.Text == "停用");
        int enableTransitions = 0;
        toggle.EnabledChanged += (_, _) => enableTransitions++;
        ClickWithoutFlash("停用");
        Require(visible.Length == 0 && toggle.Enabled && enableTransitions == 0, "disable without a transient disabled button");
        ClickWithoutFlash("启用");
        Require(visible.SequenceEqual([manifest]) && toggle.Enabled && enableTransitions == 0, "enable without a transient disabled button");
        ClickWithoutFlash("卸载");
        Require(visible.Length == 0 && list.Items.Count == 0, "uninstall through the extension manager");
        Console.WriteLine("PASS extension actions, invalid packages, and read-only extension display without whole-dialog repaint");

        void ClickWithoutFlash(string text)
        {
            Application.DoEvents();
            int before = repaint.Count;
            Click(manager, text);
            Application.DoEvents();
            Require(repaint.Count == before, $"no whole-dialog repaint during {text}");
        }
    }

    private static void CheckDesktopTargets()
    {
        var app = new LauncherTarget("Check app", LauncherKind.Application, Environment.ProcessPath!);
        var url = new LauncherTarget("Documentation", LauncherKind.Website, "https://example.invalid/start");
        Require(app.Resolve().EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && url.Resolve() == url.Address,
            "desktop application and website entries resolve their addresses");
        Expect<FormatException>(() => (url with { Address = "file:///C:/example" }).Resolve());
        Console.WriteLine("PASS desktop application and website address validation");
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

    private static void CheckPreferences()
    {
        DesktopPreferences? saved = null;
        using var settings = new PreferencesDialog(new DesktopPreferences(), DisplayTarget.List(), updated => saved = updated)
        {
            StartPosition = FormStartPosition.Manual,
            Location = new Point(Screen.AllScreens.Max(screen => screen.Bounds.Right) + 120, 60)
        };
        settings.Show();
        using var largeFont = new Font(settings.Font.FontFamily, settings.Font.SizeInPoints * 1.5f);
        CheckLabels();
        settings.Font = largeFont;
        settings.ClientSize = new Size(settings.ClientSize.Width, 290);
        CheckLabels();

        void CheckLabels()
        {
            var table = Descendants(settings).OfType<TableLayoutPanel>().Single();
            var labels = table.Controls.OfType<Label>().ToArray();
            Require(labels.Length == 8 && labels.All(label => label.Height >= label.GetPreferredSize(Size.Empty).Height &&
                label.Right < table.Width && label.Bottom <= table.Height) &&
                labels.Zip(labels.Skip(1)).All(pair => pair.First.Bottom <= pair.Second.Top),
                "all setting labels fit without overlapping at the current font size");
            var footer = Descendants(settings).OfType<Button>().Single(button => button.Text == "应用").Parent!;
            Require(settings.ClientRectangle.Contains(footer.Bounds) && table.Parent!.Bottom <= footer.Top && saved is null,
                "settings actions stay visible below the scrollable fields without committing anything");
        }
        Console.WriteLine("PASS settings labels, larger fonts and a fixed footer in short windows");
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

    private static void CheckTextStore(string root)
    {
        Memo[] old = [Memo.Create("中文\r\n\t原始缩进  "), Memo.Create("参考")];
        var store = new TextMemoStore(root);
        Require(store.Open(() => old, () => false).SequenceEqual(old), "migrate text records and order");
        string notesFolder = System.IO.Path.Combine(root, "notes");
        string first = System.IO.Path.Combine(notesFolder, $"{old[0].Id:N}.txt");
        Require(File.ReadAllText(first) == old[0].Text, "store full plain UTF-8 text");
        string renamed = System.IO.Path.Combine(notesFolder, " renamed by Notepad.txt");
        File.Move(first, renamed);
        Require(store.Refresh().SequenceEqual(old), "an external rename preserves identity and order");
        File.WriteAllText(renamed, "external text");
        Memo[] updated = store.Refresh();
        Require(updated[0] == old[0] with { Text = "external text" }, "read an external text edit");
        File.WriteAllText(renamed, "simultaneous disk edit");
        var committed = store.Save(updated, [updated[0] with { Text = "application edit" }, updated[1]]);
        Require(committed.Conflict && committed.Notes.Select(note => note.Text).SequenceEqual(
            ["simultaneous disk edit", "application edit", "参考"]), "keep both simultaneous edits");
        Require(File.ReadAllText(renamed) == "simultaneous disk edit", "preserve the external file");
        File.WriteAllText(System.IO.Path.Combine(notesFolder, "created.txt"), "added externally");
        Require(store.Refresh().Last().Text == "added externally", "recognize new external files");
        File.WriteAllText(System.IO.Path.Combine(root, "notes.index.json"), "{ malformed");
        Expect<OperationCanceledException>(() => new TextMemoStore(root).Open(() => [], () => false));
        Memo[] restored = new TextMemoStore(root).Open(() => [], () => true);
        Require(restored.Select(memo => memo.Text).SequenceEqual(["simultaneous disk edit", "参考"]), "restore last text backup");
        Require(Directory.EnumerateDirectories(root, "notes.recovery-*").Count() == 1, "preserve the previous TXT folder");
        Console.WriteLine("PASS TXT migration, external rename/edit, conflict preservation and recovery");
    }

    private static void CheckTypedStorage(string root)
    {
        string folder = Directory.CreateDirectory(Path.Combine(root, "notes")).FullName;
        string index = Path.Combine(root, "notes.index.json");
        Memo old = Memo.Create("原有备忘\r\n\t保留缩进");
        const string name = "old.txt";
        File.WriteAllText(Path.Combine(folder, name), old.Text);
        File.WriteAllText(index, JsonSerializer.Serialize(new[] { new { old.Id, Name = name,
            Hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(old.Text))) } }));
        var store = new TextMemoStore(root);
        Memo[] baseline = store.Open(() => [], () => false);
        Require(baseline.SequenceEqual([old]), "old index defaults to memo and retains the original identity and contents");

        Memo script = Memo.Create("  echo hello\r\n\trem line two") with
        {
            Kind = MemoKind.Script, Title = "构建脚本", Shell = ScriptShell.Cmd, Color = MemoColor.Purple, Emphasized = true
        };
        Memo file = Memo.Create(Path.Combine(root, "会议资料 example.txt")) with { Kind = MemoKind.File };
        File.WriteAllText(file.Text, "这份文件独立于备忘库。");
        Memo todo = Memo.Create("检查文本文件") with { Kind = MemoKind.Todo };
        Memo[] entries = store.Save(baseline, [old, script, file, todo]).Notes;
        Require(entries.SequenceEqual([old, script, file, todo]), "save types with the ordered entries");
        File.Move(Path.Combine(folder, $"{script.Id:N}.txt"), Path.Combine(folder, "script.txt"));
        store = new TextMemoStore(root);
        Require(store.Open(() => [], () => false).SequenceEqual(entries), "reopen a typed entry after an external rename");

        File.WriteAllText(Path.Combine(folder, $"{todo.Id:N}.txt"), "外部修改后的待办");
        Memo[] completed = Memo.ToggleTodo(entries, todo.Id);
        completed[^1] = completed[^1] with { Title = "本周检查", Color = MemoColor.Green, Emphasized = true };
        Memo[] done = store.Save(entries, completed).Notes;
        Require(done[^1] == completed[^1] with { Text = "外部修改后的待办" }, "merge title and completion with an external text edit");
        store = new TextMemoStore(root);
        Require(store.Open(() => [], () => false).SequenceEqual(done), "restore the completed state from the index");

        File.WriteAllText(Path.Combine(folder, "script.txt"), "external edit");
        var conflict = store.Save(done, [done[0], done[1] with { Text = "application edit" }, done[2], done[3]]);
        Require(conflict.Conflict && conflict.Notes.Where(entry => entry.Kind == MemoKind.Script)
            .Select(entry => (entry.Title, entry.Shell, entry.Color, entry.Emphasized, entry.Text))
            .SequenceEqual([(script.Title, script.Shell, script.Color, true, "external edit"),
                (script.Title, script.Shell, script.Color, true, "application edit")]),
            "both conflict versions retain their title, shell and appearance");
        File.WriteAllText(index, "{ invalid");
        Memo[] restored = new TextMemoStore(root).Open(() => [], () => true);
        Require(restored[^1] == done[^1] && restored[1] == script with { Text = "external edit" }
            && restored[2] == file, "backup restores type, shell, file path, completion state and appearance");
        Console.WriteLine("PASS entry metadata, appearance, legacy compatibility, rename, concurrent text edit and recovery");
    }

    private static void CheckStore(string folder)
    {
        var archive = new LegacyNoteArchive(folder);
        string notesPath = Path.Combine(folder, "notes.json");
        string[] legacy = ["  原始备忘\r\n\t有缩进", "重复", "重复"];
        File.WriteAllText(notesPath, JsonSerializer.Serialize(legacy));
        Memo[] original;
        using (var store = new SessionStore(folder))
        {
            original = archive.Read(() => throw new InvalidOperationException("Unexpected recovery"));
            Require(original.Select(memo => memo.Text).SequenceEqual(legacy), "legacy text and order");
            Require(original.Select(memo => memo.Id).Distinct().Count() == 3, "stable IDs for duplicate bodies");
            Require(archive.Read(() => false).SequenceEqual(original), "IDs persisted during migration");
            archive.Save([original[2], original[0], original[1]]);
            store.SaveDraft(new MemoDraft(original[0].Id, "未保存\n\t草稿  ", Title: "草稿标题"));
            store.SavePreferences(new DesktopPreferences("monitor-test", 160, 520, false, 6));
        }
        using (var store = new SessionStore(folder))
        {
            Require(store.ReadDraft() is { Text: "未保存\n\t草稿  ", Title: "草稿标题" }, "draft and title survive reopening");
            Require(store.ReadPreferences() == new DesktopPreferences("monitor-test", 160, 520, false, 6), "preferences survive reopening");
            store.SaveDraft(null);
            Require(store.ReadDraft() is null, "draft clears");

            string previous = File.ReadAllText(Path.Combine(folder, "notes.backup.json"));
            string committed = File.ReadAllText(notesPath);
            string blocked = notesPath + ".tmp";
            Directory.CreateDirectory(blocked);
            Expect<Exception>(() => archive.Save([]), error => error is IOException or UnauthorizedAccessException);
            Directory.Delete(blocked);
            Require(File.ReadAllText(notesPath) == committed, "failed save leaves the main file intact");

            File.WriteAllText(notesPath, "{ broken");
            Expect<OperationCanceledException>(() => archive.Read(() => false));
            Require(File.ReadAllText(notesPath) == "{ broken", "declining recovery preserves the corrupt file");
            Memo[] restored = archive.Read(() => true);
            Require(restored.SequenceEqual(original), "restore previous valid snapshot");
            Require(File.ReadAllText(Path.Combine(folder, "notes.backup.json")) == previous, "recovery preserves the backup");
            Require(Directory.GetFiles(folder, "notes.damaged-*.json").Single() is string damaged &&
                File.ReadAllText(damaged) == "{ broken", "recovery preserves the damaged original");

            File.WriteAllText(notesPath, "false");
            File.WriteAllText(Path.Combine(folder, "notes.backup.json"), "false");
            Expect<InvalidDataException>(() => archive.Read(() => throw new InvalidOperationException("Bad backups cannot be offered")));
        }
        Console.WriteLine("PASS migration, stable IDs, draft and settings persistence, failed save and verified backup recovery");
    }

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

    private static void CheckPanel(string? capture, string directory)
    {
        string text = "第一行 PowerShell\r\n  Get-ChildItem\r\n\t第三行\r\n隐藏关键词";
        Memo[] records = [Memo.Create("第一条"), Memo.Create(text), Memo.Create("第三条")];
        Memo[] saved = records;
        MemoDraft? pending = null;
        DesktopPreferences preferences = new();
        string? copied = null;
        LauncherTarget? opened = null;
        Memo? startedScript = null;
        bool denyClipboard = false;
        using var host = new OffscreenHost
        {
            StartPosition = FormStartPosition.Manual, FormBorderStyle = FormBorderStyle.None, ShowInTaskbar = false,
            Location = new Point(Screen.AllScreens.Max(screen => screen.Bounds.Right) + 120, 60), Size = new Size(1300, 820)
        };
        host.Show();
        Require(Screen.AllScreens.All(screen => !screen.Bounds.IntersectsWith(host.Bounds)), "isolated rendering host stays off screen");

        using (var panel = Open())
        {
            Require(WindowsDesktop.Attach(panel.Handle, host.Handle), "use the layered child window style of the desktop");
            Memo task = new(Guid.NewGuid(), "待办正文", MemoKind.Todo);
            panel.RefreshMemos([.. records, task]);
            SetPreferences(panel, preferences with { Reference = ReferencePlacement.Right });
            var caption = Descendants(panel).OfType<PromptCaption>().Single();
            MemoPreview[] previews = Descendants(panel).OfType<MemoPreview>().ToArray();
            previews[0].Focus();
            Application.DoEvents();
            using var repaint = new FullPaintObserver(panel);
            panel.Invalidate();
            panel.Update();
            Require(repaint.Count > 0, "the offscreen paint observer detects a deliberate whole-surface repaint");

            Act(() => previews[0].PerformClick(), "copy a memo");
            Act(() => Require(PressKey(previews[0], Keys.Apps), "the keyboard context-menu key opens row actions"),
                "open row actions from the keyboard");
            var firstAction = Descendants(panel).OfType<ActionButton>().Single(button => button.Text == "只读查看全文");
            Act(() => Require(PressKey(firstAction, Keys.Escape), "Escape closes the row actions"), "dismiss row actions from the keyboard");
            ActionButton[] taskActions = [];
            Act(() => taskActions = OpenRowActions(panel, 3), "open a task's actions");
            Act(() => taskActions.Single(button => button.Text == "加入常用条目").PerformClick(), "favorite a task");
            Act(() => previews[3].PerformClick(), "complete a task");
            Require(previews.Take(3).SequenceEqual(Descendants(panel).OfType<MemoPreview>().Take(3)) &&
                ReferenceEquals(caption, Descendants(panel).OfType<PromptCaption>().Single()),
                "a task change preserves the caption and unrelated rows");

            Act(() => panel.UpdateWorkspace(panel.Workspace with { Extensions = [new(1, "paint-check", "本地扩展", "text-region", "参考")] }),
                "add an extension to the existing reference region");
            Require(previews.Take(3).SequenceEqual(Descendants(panel).OfType<MemoPreview>().Take(3)),
                "extension changes only update the reference region");

            Act(() => Click(panel, "全文搜索"), "open search");
            var search = Descendants(panel).OfType<TextBox>().Single(input => input.AccessibleName == "全文搜索");
            Act(() => search.Text = "第一行", "filter the note list");
            var match = Descendants(panel).OfType<MemoPreview>().Single();
            Act(() => search.Text = "第一行 ", "refine a query with unchanged results");
            Require(ReferenceEquals(match, Descendants(panel).OfType<MemoPreview>().Single()),
                "repeated search results retain the rendered row");
            Act(() => Require(PressKey(search, Keys.Escape), "Escape closes search"), "close search from the keyboard");
            Act(() => Click(panel, "排序"), "open ordering");
            MemoPreview[] ordered = Descendants(panel).OfType<MemoPreview>().ToArray();
            Act(() => Click(panel, "移到最前", 1), "reorder a note");
            Require(ReferenceEquals(Descendants(panel).OfType<MemoPreview>().First(), ordered[1]),
                "reordering moves the existing row and its native controls");
            Act(() => Click(panel, "完成"), "finish ordering");
            Act(() => OpenRowActions(panel, 0).Single(button => button.Text == "上色").PerformClick(), "open color choices");
            Act(() => Click(panel, "淡紫色"), "change one row's color");
            Act(() => ClickRowAction(panel, "强调"), "emphasize one row");
            Act(() => ClickRowAction(panel, "只读查看全文"), "open the reader");
            Descendants(panel).OfType<MemoEditor>().Single().Select(0, 2);
            Act(() => Click(panel, "复制"), "copy a reader selection");
            Act(() => Click(panel, "返回"), "return from the reader");
            Act(() => Click(panel, "新增"), "open the editor");
            Act(() => Click(panel, "脚本"), "change editor type");
            var commandInput = Descendants(panel).OfType<MemoEditor>().Single();
            var headingInput = TitleInput(panel);
            var interpreter = Descendants(panel).OfType<ActionButton>().Single(button => button.Text == "CMD");
            if (interpreter.Primary)
                interpreter = Descendants(panel).OfType<ActionButton>().Single(button => button.Text == "PowerShell");
            Act(interpreter.PerformClick, "switch script interpreter");
            Require(ReferenceEquals(commandInput, Descendants(panel).OfType<MemoEditor>().Single()) && ReferenceEquals(headingInput, TitleInput(panel)),
                "switching interpreters preserves the title and command controls");
            Act(() => Click(panel, "取消"), "cancel the editor");
            Act(() =>
            {
                Click(panel, "新增");
                Descendants(panel).OfType<MemoEditor>().Single().Text = "要保存的条目";
                Click(panel, "保存");
            }, "create and save a memo");
            Act(() => ClickRowAction(panel, "删除备忘", 4), "delete the new memo");
            Act(() => SetPreferences(panel, preferences with { TextSize = 140, ListWidth = 660 }), "apply desktop settings");

            var localReference = Descendants(panel).OfType<ReferenceRegion>().Single();
            Control header = Descendants(panel).OfType<PromptCaption>().Single().Parent!;
            int newCaptions = 0;
            header.ControlAdded += (_, e) => { if (e.Control is PromptCaption) newCaptions++; };
            DesktopWorkspace previousLayout = panel.Workspace;
            Act(() => panel.UpdateWorkspace(previousLayout with
            {
                ReferenceOnOtherDisplay = true,
                WorkArea = Rectangle.Inflate(previousLayout.WorkArea, -35, -10),
                Dpi = 192,
                Preferences = previousLayout.Preferences with { Reference = ReferencePlacement.Left, ListWidth = 485 }
            }), "apply a combined DPI, layout, settings and reference-screen update");
            Require(!localReference.Visible && newCaptions == 1, "simultaneous desktop changes build one final header");
            Act(() => panel.UpdateWorkspace(previousLayout), "restore the reference region after disconnect");
            Require(localReference.Visible && newCaptions == 2, "the fallback renders once and restores the local reference region");

            Memo[] many = Enumerable.Range(0, 30).Select(index => Memo.Create($"可滚动条目 {index}")).ToArray();
            Act(() => panel.RefreshMemos(many), "refresh the desktop list");
            var firstRow = Descendants(panel).OfType<MemoPreview>().First().Parent!;
            var list = (Panel)firstRow.Parent!;
            list.AutoScrollPosition = new Point(0, 200);
            Point scroll = list.AutoScrollPosition;
            Require(scroll.Y < 0, "the fixture has an active native scroll position");
            Memo[] updated = (Memo[])many.Clone();
            updated[20] = many[20] with { Text = "外部修改" };
            Act(() => panel.RefreshMemos(updated), "refresh a row while scrolled");
            Require(list.AutoScrollPosition == scroll && ReferenceEquals(firstRow, Descendants(panel).OfType<MemoPreview>().First().Parent),
                "an external edit retains the viewport and unchanged rows");

            saved = records;
            preferences = new DesktopPreferences();
            Console.WriteLine("PASS common desktop actions avoid whole-surface repaint and preserve unaffected controls");

            void Act(Action action, string description)
            {
                Application.DoEvents();
                int before = repaint.Count;
                action();
                Application.DoEvents();
                Require(repaint.Count == before, $"no whole-surface repaint when attempting to {description}");
            }
        }

        using (var reference = new ReferenceDesktop(_ => { }))
        {
            Screen screen = Screen.PrimaryScreen!;
            var placement = new DesktopPreferences(Favorites: [records[0].Id]);
            Require(reference.UpdateScreen(host.Handle, screen, placement, records, []),
                "attach an isolated reference desktop and show its populated first frame");
            Application.DoEvents();
            var list = Descendants(reference).OfType<ListBox>().Single();
            Require(list.Items.Count == 1, "the reference window shows the favorite at startup");
            using var repaint = new FullPaintObserver(reference);
            ExtensionManifest[] extensions = [new(1, "reference-paint-check", "资料屏扩展", "text-region", "参考正文")];
            Require(reference.UpdateScreen(host.Handle, screen, placement with { Favorites = [records[1].Id] }, records, extensions),
                "update favorites and extension content in the isolated reference window");
            Application.DoEvents();
            Require(repaint.Count == 0 && ReferenceEquals(list, Descendants(reference).OfType<ListBox>().Single()) &&
                list.Items.Cast<object>().Single().ToString()!.Contains("第一行 PowerShell"),
                "reference changes keep the list handle and avoid whole-surface repaint");
        }

        using (var panel = Open())
        {
            foreach (int dpi in new[] { 96, 144, 192 })
            {
                var work = new Rectangle(0, 0, 900, dpi == 192 ? 290 : 560);
                panel.UpdateWorkspace(panel.Workspace with { DisplaySize = work.Size, WorkArea = work, Dpi = dpi });
                ActionButton[] options = OpenRowActions(panel, 0);
                var column = options[0].Parent!;
                Require(work.Contains(column.Bounds) && options.All(button => column.ClientRectangle.Contains(button.Bounds)),
                    $"the entire action column fits the work area at {dpi} DPI");
                Require(options[0].Focus() && PressKey(options[0], Keys.Escape) && !column.Visible &&
                    Descendants(panel).OfType<ActionButton>().First(button => button.Icon == ActionIcon.More).Focused,
                    "Escape closes the action column and returns focus to its trigger");
            }
        }

        using (var panel = Open())
        {
            Memo preproduction = Memo.Create("上线检查 Release checklist\r\n共同关键词：预发布");
            Memo production = Memo.Create("上线检查 Release checklist\r\n" + new string('中', 80) + "共同关键词：生产");
            Memo blankHeading = Memo.Create("\r\n\t\r\n只有这一行有内容");
            panel.RefreshMemos([preproduction, production, blankHeading]);
            Require(Descendants(panel).OfType<MemoPreview>().Last().Text == "只有这一行有内容",
                "an entry with leading blank lines shows its first meaningful content");
            Click(panel, "全文搜索");
            var input = Descendants(panel).OfType<TextBox>().Single();
            input.Text = "共同关键词";
            MemoPreview[] matches = Descendants(panel).OfType<MemoPreview>().ToArray();
            Require(matches.Length == 2 && matches[0].Text.StartsWith("共同关键词：预发布") &&
                matches[1].Text.StartsWith("…") && matches[1].Text.Contains("共同关键词：生产") &&
                matches.All(result => result.Text.EndsWith("上线检查 Release checklist")),
                "matching lines distinguish identical headings and bring a late match into view");
            matches[1].PerformClick();
            Require(copied == production.Text, "search excerpts preserve the original clipboard payload");

            Require(matches[1].Focus(), "focus the production entry before an external refresh");
            Memo edited = production with { Text = "上线检查 Release checklist\r\n共同关键词：生产更新" };
            panel.RefreshMemos([edited, preproduction]);
            var selected = Descendants(panel).OfType<MemoPreview>().First();
            Require(selected.Focused && selected.Text.StartsWith("共同关键词：生产更新"),
                "an external refresh preserves focus on the same result even when it moves");
            panel.RefreshMemos([preproduction]);
            Require(input.Focused && input.Text == "共同关键词", "a vanishing result returns focus to the current query");
        }

        using (var panel = Open())
        {
            var search = Descendants(panel).OfType<TextBox>().Single();
            var searchToggle = Descendants(panel).OfType<ActionButton>().Single(button => button.Icon == ActionIcon.Search);
            var actions = searchToggle.Parent!.Controls.OfType<ActionButton>().ToArray();
            Require(actions.Select(button => button.Icon).SequenceEqual([ActionIcon.Search, ActionIcon.Sort, ActionIcon.Add]) &&
                actions.All(button => button.Top == searchToggle.Top && button.AccessibleName == button.Text) &&
                actions.Zip(actions.Skip(1)).All(pair => pair.Second.Left - pair.First.Right <= searchToggle.Width / 4),
                "search, sort and add form a single compact group in the header");
            Require(!search.Visible && searchToggle.AccessibleName == "全文搜索", "search starts behind its named icon");
            searchToggle.PerformClick();
            Require(search.Visible, "search icon reveals the input");
            search.Text = "隐藏关键词";
            Require(Descendants(panel).OfType<MemoPreview>().Single().Text.StartsWith("隐藏关键词"), "show the matching line beyond the preview");
            ClickRowAction(panel, "只读查看全文");
            var reader = Descendants(panel).OfType<RichTextBox>().Single();
            Require(reader.ReadOnly && Normalize(reader.Text) == Normalize(text), "read-only full text includes hidden line");
            reader.Select(4, 10);
            Require(reader.SelectedText.Length == 10, "reader supports partial selection");
            Click(panel, "复制");
            Require(copied == reader.SelectedText, "copy only the selected part in the reader");
            Click(panel, "返回");
            Click(panel, "关闭搜索");
            Require(!search.Visible && search.TextLength == 0 &&
                Descendants(panel).OfType<MemoPreview>().Select(row => row.Text).SequenceEqual(records.Select(memo => memo.Text)),
                "closing search clears the query and restores manual order");
            preferences = preferences with { Reference = ReferencePlacement.Right };
            SetPreferences(panel, preferences);
            ClickRowAction(panel, "加入常用备忘", 1);
            var favoriteList = Descendants(panel).OfType<ListBox>().Single();
            Require(favoriteList.Items.Count == 1 && preferences.Favorites?.Single() == records[1].Id,
                "pin a note into the visible reference region");
            var referenceRegion = Descendants(panel).OfType<ReferenceRegion>().Single();
            panel.UpdateWorkspace(panel.Workspace with { ReferenceOnOtherDisplay = true });
            Require(!referenceRegion.Visible, "hide the local reference region while it has a dedicated display");
            panel.UpdateWorkspace(panel.Workspace with { ReferenceOnOtherDisplay = false });
            Require(referenceRegion.Visible && favoriteList.Items.Count == 1, "restore the local reference region when the other display is absent");
            var previews = Descendants(panel).OfType<MemoPreview>().ToArray();
            previews[0].PerformClick();
            ClickRowAction(panel, "复制整条备忘", 1);
            Require(Descendants(panel).OfType<MemoPreview>().SequenceEqual(previews), "copying through the menu keeps the list controls intact");
            Require(copied == text && previews[1].Parent!.Controls.OfType<Label>().Any(label => label.Text == "✓" && label.AccessibleName == "已复制") &&
                !previews[0].Parent!.Controls.OfType<Label>().Any(label => label.AccessibleName == "已复制"),
                "copy confirms the latest row and uses the full text");
            denyClipboard = true;
            previews[2].PerformClick();
            Require(previews[2].Parent!.Controls.OfType<Label>().Any(label => label.Text == "复制失败"), "clipboard failure is shown by the row");
            denyClipboard = false;

            ActionButton[] options = OpenRowActions(panel, 1);
            options.Single(button => button.Text == "上色").PerformClick();
            var colors = Descendants(panel).OfType<ActionButton>().Where(button => button.Icon == ActionIcon.Swatch).ToArray();
            Require(colors.Length == 6 && colors.All(button => button.Visible && button.AccessibleName == button.Text), "open six named color choices");
            colors.Single(button => button.Text == "淡紫色").PerformClick();
            ClickRowAction(panel, "强调", 1);
            Require(saved[1] == records[1] with { Color = MemoColor.Purple, Emphasized = true } &&
                previews[1].ForeColor == DesktopTheme.Lavender && Descendants(panel).OfType<MemoPreview>().SequenceEqual(previews),
                "color and emphasis persist without changing content, identity or list controls");
            if (capture is not null)
            {
                OpenRowActions(panel, 1);
                CapturePanel(panel, Path.ChangeExtension(capture, ".actions.png"));
                Descendants(panel).OfType<ActionButton>().Single(button => button.Text == "收起条目操作").PerformClick();
            }
            ClickRowAction(panel, "取消强调", 1);
            OpenRowActions(panel, 1).Single(button => button.Text == "上色").PerformClick();
            Click(panel, "恢复默认颜色");
            Require(saved.SequenceEqual(records), "restore the original appearance independently of the content");

            ClickRowAction(panel, "编辑备忘", 1);
            var editor = Descendants(panel).OfType<RichTextBox>().Single();
            Require(editor.WordWrap && editor.ScrollBars == RichTextBoxScrollBars.Vertical, "editor wraps by default");
            int tabIndex = editor.Text.IndexOf('\t');
            int firstStop = editor.GetPositionFromCharIndex(tabIndex + 1).X - editor.GetPositionFromCharIndex(tabIndex).X;
            preferences = preferences with { Wrap = false, TabWidth = 7 };
            SetPreferences(panel, preferences);
            editor = Descendants(panel).OfType<RichTextBox>().Single();
            Require(!editor.WordWrap && editor.ScrollBars == RichTextBoxScrollBars.Both, "editor can scroll sideways");
            int secondStop = editor.GetPositionFromCharIndex(tabIndex + 1).X - editor.GetPositionFromCharIndex(tabIndex).X;
            Require(secondStop > firstStop && preferences.TabWidth == 7, $"Tab width changes in the native editor ({firstStop} → {secondStop})");
            Require(Normalize(editor.Text) == Normalize(text), "folding and tabs leave text intact");
            Click(panel, "取消");
            ClickRowAction(panel, "删除备忘", 1);
            Require(saved.SequenceEqual([records[0], records[2]]), "delete note");
            saved = records;
            panel.RefreshMemos(saved);

            Click(panel, "排序");
            Click(panel, "移到最前", 2);
            Require(saved.SequenceEqual([records[2], records[0], records[1]]), "move to the top in one action");
            Click(panel, "完成");
            ClickRowAction(panel, "编辑备忘", 2);
            Click(panel, "复制为新条目");
            var copy = Descendants(panel).OfType<RichTextBox>().Single();
            Require(Normalize(copy.Text) == Normalize(text) && pending?.MemoId is null && pending?.NewMemoId is not null, "duplicating opens an independent draft");
            copy.AppendText("\n  继续编辑  ");
            Require(panel.FlushDraft(), "flush draft before exit");
        }

        using (var panel = Open())
        {
            var editor = Descendants(panel).OfType<RichTextBox>().Single();
            Require(editor.Text.EndsWith("  继续编辑  ", StringComparison.Ordinal), "reopen a saved draft");
            Click(panel, "保存");
            Require(saved.Count(memo => memo.Id == records[1].Id && memo.Text == text) == 1, "duplicate leaves original intact");
            Require(saved.Length == 4 && saved[^1].Text.EndsWith("  继续编辑  ", StringComparison.Ordinal) && pending is null, "save new independent record and clear draft");

            SetPreferences(panel, preferences with { Reference = ReferencePlacement.Hidden });
            var before = Descendants(panel).OfType<MemoPreview>().First().Width;
            SetPreferences(panel, preferences with { TextSize = 160, ListWidth = 520, Reference = ReferencePlacement.Hidden });
            Require(Descendants(panel).OfType<MemoPreview>().First().Width < before, "list width updates immediately");
            ClickRowAction(panel, "编辑备忘", 1);
            Descendants(panel).OfType<RichTextBox>().Single().AppendText("取消内容");
            Require(panel.FlushDraft() && pending is not null, "persist changes before testing cancellation");
            Click(panel, "取消");
            Require(pending is null, "cancel clears editing draft");
        }
        pending = new MemoDraft(null, saved[^1].Text, saved[^1].Id);
        using (var panel = Open())
        {
            Require(Descendants(panel).OfType<MemoPreview>().Count() == saved.Length, "an already saved draft does not reopen or duplicate");
            Require(panel.FlushDraft() && pending is null, "clear stale draft left after a completed save");
        }
        Console.WriteLine("PASS search, reader, delete, move-to-first, duplicate, resumed draft, font/width and native wrap/tab controls");

        saved = [Memo.Create("https://example.invalid/reference")];
        using (var panel = Open())
        {
            ClickRowAction(panel, "编辑备忘");
            var types = Descendants(panel).OfType<ActionButton>().Where(button => button.Tag is MemoKind).ToArray();
            Require(types.Length == 7 && types.Single(button => button.AccessibleDescription == "当前类型").Tag is MemoKind.Memo
                && types.Any(button => button.AccessibleName == "软件（快捷方式）"), "show seven named type buttons and select the existing type");
            Click(panel, "链接");
            Require(ContentInput(panel) is TextBox { Multiline: false, AccessibleName: "链接网址" }, "link uses a dedicated single-line URL field");
            TitleInput(panel).Text = "项目资料";
            Require(panel.FlushDraft() && pending is { Kind: MemoKind.Link, Title: "项目资料" }, "persist the selected type and title in a draft");
        }
        using (var panel = Open())
        {
            using var entryPaints = new FullPaintObserver(panel);
            Require(ContentInput(panel).AccessibleName == "链接网址" && TitleInput(panel).Text == "项目资料", "restore both the draft type and title");
            Click(panel, "保存");
            RunEntry(0);
            Require(saved[0].Kind == MemoKind.Link && opened?.Kind == LauncherKind.Website && opened.Address == saved[0].Text,
                "clicking a link opens its URL");

            Add(MemoKind.Script, "  Write-Output 'one'\r\n\t# next line", "构建脚本");
            RunEntry(1);
            Require(startedScript == saved[1] && startedScript.Shell == ScriptShell.PowerShell,
                "clicking a script runs its complete text with the selected shell");
            ClickRowAction(panel, "复制整条脚本", 1);
            Require(copied == saved[1].Text, "the row menu copies the complete script without launching it");
            var scriptPreview = Descendants(panel).OfType<MemoPreview>().ElementAt(1);
            var scriptRow = scriptPreview.Parent!;
            var typeLabel = scriptRow.Controls.OfType<EntryTypeLabel>().Single();
            var feedback = scriptRow.Controls.OfType<Label>().Single(label => label.AccessibleName == "已复制");
            var more = scriptRow.Controls.OfType<ActionButton>().Single(button => button.Icon == ActionIcon.More);
            Require(scriptPreview.Text == "构建脚本" && typeLabel.Icon == ActionIcon.Code && scriptPreview.Left == 0
                && scriptPreview.Right <= typeLabel.Left && typeLabel.Right <= more.Left
                && feedback.Left == typeLabel.Left && feedback.Right == typeLabel.Right && feedback.Bottom <= scriptRow.Height,
                "preview starts on the left and the type and feedback share the right-side space");
            Add(MemoKind.Software, Environment.ProcessPath!);
            RunEntry(2);
            Require(saved[2].Kind == MemoKind.Software && opened?.Kind == LauncherKind.Application && opened.Address == saved[2].Text,
                "software uses the existing launcher");
            Add(MemoKind.Todo, "核对更新");
            RunEntry(3);
            Require(saved[3].Completed && Descendants(panel).OfType<EntryTypeLabel>()
                .Any(label => label.Icon == ActionIcon.CheckboxChecked && label.AccessibleName == "待办，已完成"),
                "a completed task is saved and marked in the list");
            RunEntry(3);
            Require(!saved[3].Completed, "the task can be reopened");
            Add(MemoKind.Tip, "检查路径时先复制原文");
            RunEntry(4);
            Require(saved[4].Kind == MemoKind.Tip && copied == saved[4].Text, "tip action copies its text");
            const string filename = "会议资料 example.txt";
            string path = Path.Combine(directory, filename);
            File.WriteAllText(path, "文件正文");
            Add(MemoKind.File, path);
            RunEntry(5);
            Require(saved[5].Kind == MemoKind.File && opened?.Kind == LauncherKind.File && opened.Resolve() == path,
                "clicking a file uses the full, exact path for its associated application");
            Require(Descendants(panel).OfType<MemoPreview>().ElementAt(5).Text == path, "a blank file title uses the full path");
            Expect<FileNotFoundException>(() => (opened! with { Address = directory }).Resolve());
            Expect<FileNotFoundException>(() => (opened! with { Address = path + ".missing" }).Resolve());

            Click(panel, "全文搜索");
            var search = Descendants(panel).OfType<TextBox>().Single();
            search.Text = "项目资料";
            Require(Descendants(panel).OfType<MemoPreview>().Single().Text == saved[0].Title, "desktop search includes the title");
            search.Text = "next line";
            string matchingLine = Descendants(panel).OfType<MemoPreview>().Single().Text;
            Require(matchingLine.StartsWith("# next line") && matchingLine.EndsWith(saved[1].Title!),
                "desktop search shows the matching content alongside its title");
            Click(panel, "关闭搜索");
            ClickRowAction(panel, "编辑脚本", 1);
            Click(panel, "CMD");
            Require(TitleInput(panel).Text == "构建脚本" && ContentInput(panel).AccessibleName == "CMD 命令"
                && panel.FlushDraft() && pending?.Shell == ScriptShell.Cmd, "switching shells preserves title and records the shell in the draft");
            ContentInput(panel).Text = "echo one\r\nrem next line";
            Click(panel, "保存");
            RunEntry(1);
            Require(startedScript == saved[1] && startedScript.Shell == ScriptShell.Cmd, "CMD scripts use the CMD runner");
            Click(panel, "新增");
            TitleInput(panel).Text = "待转换";
            ContentInput(panel).Text = "第一行\n第二行";
            Click(panel, "链接");
            Require(TitleInput(panel).Text == "待转换" && Normalize(ContentInput(panel).Text) == "第一行\n第二行",
                "changing type preserves the title and multiline content for correction");
            ContentInput(panel).Text = "file:///C:/invalid";
            Click(panel, "保存");
            Require(saved.Length == 6 && Descendants(panel).OfType<Label>().Any(label => label.Text.Contains("HTTPS 网址。")),
                "validate the address with the existing launcher rules");
            Click(panel, "取消");
            ClickRowAction(panel, "编辑链接");
            TitleInput(panel).Clear();
            Require(panel.FlushDraft() && pending?.Title == string.Empty, "clearing a title is represented in drafts");
            Click(panel, "保存");
            Require(saved[0].Title is null && Descendants(panel).OfType<MemoPreview>().First().Text == saved[0].Text,
                "clearing a title restores the content on the desktop");
            panel.RefreshMemos([.. saved, Memo.Create("会议记录\r\n把下周需要核对的资料列在这里。")]);
            Require(Descendants(panel).OfType<EntryTypeLabel>().Select(label => label.Icon).SequenceEqual(
                [ActionIcon.Link, ActionIcon.Code, ActionIcon.Window, ActionIcon.Checkbox, ActionIcon.Bulb, ActionIcon.Paperclip, ActionIcon.Note]),
                "each type has its own icon and reopening a task clears its checkmark");
            using Graphics graphics = panel.CreateGraphics();
            var preview = MemoPreviewLayout.Measure(graphics, "首行\r\n保留在内容里", 500, 0, panel.Font, panel.Font);
            Require(preview.Line.HasValue && preview.IsTruncated, "the desktop uses one line even when the content has several");
            var narrowPreview = MemoPreviewLayout.Measure(graphics, "\U0001F642正文", 1, 0, panel.Font, panel.Font);
            Require(narrowPreview.IsTruncated && narrowPreview.Line?.Runs.Single().Text == "\U0001F642",
                "a narrow preview truncates after a full first character");
            if (capture is not null)
            {
                SetPreferences(panel, preferences with { TextSize = 115, ListWidth = 740, Reference = ReferencePlacement.Hidden });
                CapturePanel(panel, capture);
            }

            void RunEntry(int index)
            {
                Application.DoEvents();
                int before = entryPaints.Count;
                int positionsBefore = entryPaints.PositionChanges;
                var entry = Descendants(panel).OfType<MemoPreview>().ElementAt(index);
                entry.PerformClick();
                Application.DoEvents();
                Require(entryPaints.Count == before && entryPaints.PositionChanges == positionsBefore,
                    $"dispatch entry action {index} without moving or repainting the desktop");
            }
            void Add(MemoKind kind, string text, string? title = null)
            {
                Click(panel, "新增");
                Click(panel, kind.Label());
                Require((ContentInput(panel) is TextBox { Multiline: false }) == (kind is MemoKind.Software or MemoKind.File),
                    "the editor uses an input appropriate to the selected kind");
                Require(Descendants(panel).OfType<ActionButton>().Any(button => button.Text == "选择文件" && button.Visible)
                    == (kind is MemoKind.Software or MemoKind.File), "only path-based entries offer a file picker");
                TitleInput(panel).Text = title ?? string.Empty;
                ContentInput(panel).Text = text;
                if (capture is not null && kind is MemoKind.Script or MemoKind.File)
                    CapturePanel(panel, Path.ChangeExtension(capture, $".{kind.ToString().ToLowerInvariant()}.png"));
                Click(panel, "保存");
            }
        }
        pending = new MemoDraft(saved[0].Id, saved[0].Text, OriginalText: saved[0].Text, Kind: saved[0].Kind, Title: "只改标题");
        using (var panel = Open())
        {
            Require(TitleInput(panel).Text == "只改标题", "a title-only draft is restored even if its content and type match the saved entry");
            Click(panel, "保存");
            Require(saved[0].Title == "只改标题", "save the recovered title");
        }
        Console.WriteLine("PASS desktop type-specific fields, one-line title and fallback, draft recovery, copy/open actions and search");

        DesktopPanel Open()
        {
            var panel = new DesktopPanel(saved, updated => saved = updated, pending, draft => pending = draft,
                preferences, updated => preferences = updated, text =>
                {
                    if (denyClipboard)
                        throw new System.Runtime.InteropServices.ExternalException("test clipboard unavailable");
                    copied = text;
                }, target => opened = target, entry => startedScript = entry);
            host.Controls.Add(panel);
            panel.Show();
            panel.UpdateWorkspace(panel.Workspace with { DisplaySize = host.ClientSize, WorkArea = host.ClientRectangle, Dpi = panel.DeviceDpi });
            Application.DoEvents();
            return panel;
        }
    }

    private static void SetPreferences(DesktopPanel panel, DesktopPreferences updated) =>
        panel.UpdateWorkspace(panel.Workspace with { Preferences = updated });

    private static TextBox TitleInput(Control root) => Descendants(root).OfType<TextBox>().Single(input => input.AccessibleName == "标题");

    private static TextBoxBase ContentInput(Control root) => Descendants(root).OfType<TextBoxBase>()
        .Single(input => input.Visible && input.AccessibleName is not ("标题" or "全文搜索"));

    private static void CapturePanel(Control panel, string path)
    {
        using var image = new Bitmap(panel.Width, panel.Height);
        panel.DrawToBitmap(image, panel.ClientRectangle);
        image.Save(path, ImageFormat.Png);
    }

    private static void Click(Control root, string name, int occurrence = 0) =>
        Descendants(root).OfType<Button>().Where(button => button.Text == name).ElementAt(occurrence).PerformClick();

    private static void ClickRowAction(Control root, string name, int occurrence = 0)
    {
        OpenRowActions(root, occurrence).Single(item => item.AccessibleName == name).PerformClick();
        Require(!Descendants(root).OfType<ActionButton>().Any(button => button.Text == "收起条目操作"),
            "the row closes when an action is selected");
    }

    private static ActionButton[] OpenRowActions(Control root, int occurrence)
    {
        var trigger = Descendants(root).OfType<ActionButton>().Where(button => button.Icon == ActionIcon.More).ElementAt(occurrence);
        var rows = Descendants(root).OfType<MemoPreview>().ToArray();
        trigger.PerformClick();
        var actions = Descendants(root).OfType<Panel>().Single(panel => panel.AccessibleName == "条目操作");
        var options = actions.Controls.OfType<ActionButton>().ToArray();
        Require(trigger.Text == "收起条目操作" && actions.Visible &&
            options.Select(button => button.Icon).SequenceEqual([ActionIcon.Read, ActionIcon.Edit, ActionIcon.Copy,
                ActionIcon.Palette, ActionIcon.Bold, ActionIcon.Star, ActionIcon.Trash]), "the selected row expands its seven actions");
        Require(options.All(button => button.AccessibleName == button.Text && button.Left == options[0].Left) &&
            options.Zip(options.Skip(1)).All(pair => pair.First.Bottom <= pair.Second.Top),
            "row actions have accessible names and stack vertically");
        Require(actions.Left >= trigger.Parent!.Parent!.Right && Descendants(root).OfType<MemoPreview>().SequenceEqual(rows),
            "expand outside the list without recreating it");
        return options;
    }

    private static IEnumerable<Control> Descendants(Control root)
    {
        foreach (Control child in root.Controls)
        {
            yield return child;
            foreach (Control descendant in Descendants(child))
                yield return descendant;
        }
    }

    private static string Normalize(string value) => value.Replace("\r\n", "\n");

    private static bool PressKey(Control control, Keys key)
    {
        var message = Message.Create(control.Handle, 0x0100, (nint)key, 0); // WM_KEYDOWN
        return control.PreProcessMessage(ref message);
    }

    private static void Require(bool condition, string label)
    {
        if (!condition)
            throw new InvalidOperationException(label);
    }

    private static void Expect<T>(Action action, Func<T, bool>? filter = null) where T : Exception
    {
        try
        {
            action();
        }
        catch (T error) when (filter is null || filter(error))
        {
            return;
        }
        throw new InvalidOperationException($"Expected {typeof(T).Name}.");
    }

    private sealed class OffscreenHost : Form
    {
        protected override bool ShowWithoutActivation => true;

        protected override void WndProc(ref Message message)
        {
            // Match the native desktop host, which lets Windows propagate keyboard cues.
            if (message.Msg == 0x0128) // WM_UPDATEUISTATE
                DefWndProc(ref message);
            else
                base.WndProc(ref message);
        }
    }

    private sealed class FullPaintObserver : NativeWindow, IDisposable
    {
        private readonly Control surface;
        public int Count { get; private set; }
        public int PositionChanges { get; private set; }

        public FullPaintObserver(Control surface)
        {
            this.surface = surface;
            AssignHandle(surface.Handle);
        }

        protected override void WndProc(ref Message message)
        {
            if (message.Msg == 0x0047) // WM_WINDOWPOSCHANGED
                PositionChanges++;
            if (message.Msg == 0x000F && GetUpdateRect(Handle, out var dirty, false) &&
                dirty.Left == 0 && dirty.Top == 0 && dirty.Right == surface.ClientSize.Width && dirty.Bottom == surface.ClientSize.Height)
                Count++;
            base.WndProc(ref message);
        }

        public void Dispose() => ReleaseHandle();

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetUpdateRect(nint window, out PaintRectangle bounds, [MarshalAs(UnmanagedType.Bool)] bool erase);

        [StructLayout(LayoutKind.Sequential)]
        private struct PaintRectangle
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }
    }

    private sealed record TemporaryDirectory(string Path) : IDisposable
    {
        public void Dispose()
        {
            string full = System.IO.Path.GetFullPath(Path);
            if (System.IO.Path.GetDirectoryName(full) == System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetTempPath())
                && System.IO.Path.GetFileName(full).StartsWith("PlainDesk-check-", StringComparison.Ordinal))
                Directory.Delete(full, recursive: true);
        }
    }
}
