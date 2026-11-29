using System.Drawing.Imaging;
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
        CheckDesktop();
        CheckArrangement();
        CheckQuickPanel();
        CheckLauncher(storage.Path);
        CheckExtensions(storage.Path);
        CheckPanel(args.FirstOrDefault());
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
        Console.WriteLine("PASS extension install, disable, enable, read-only display, uninstall and invalid-package isolation");
    }

    private static void CheckLauncher(string directory)
    {
        var app = new LauncherTarget("Check app", LauncherKind.Application, Environment.ProcessPath!);
        var folder = new LauncherTarget("Project folder", LauncherKind.Folder, directory);
        var url = new LauncherTarget("Documentation", LauncherKind.Website, "https://example.invalid/start");
        Require(app.Resolve().EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            && folder.Resolve() == directory && url.Resolve() == url.Address, "resolve applications, folders and websites");
        Expect<FormatException>(() => (url with { Address = "file:///C:/example" }).Resolve());
        using (var store = new NoteStore(directory))
        {
            store.SaveLauncherTargets([app, folder, url]);
            Require(store.ReadLauncherTargets().SequenceEqual([app, folder, url]), "persist user-configured launch targets");
        }

        LauncherTarget? selected = null;
        bool fail = true;
        using var panel = new QuickMemoPanel(_ => throw new InvalidOperationException("Unexpected memo copy"), _ => { },
            launch: target =>
            {
                if (fail)
                    throw new FileNotFoundException("test target moved");
                selected = target;
            });
        panel.SyncLauncherTargets([app, folder, url]);
        panel.SetLauncherMode(true);
        Descendants(panel).OfType<TextBox>().Single().Text = "example.invalid";
        var matches = Descendants(panel).OfType<ListBox>().Single();
        Require(matches.Items.Count == 1 && Equals(matches.Items[0], url), "search a configured target by address");
        panel.AcceptSelection();
        Require(Descendants(panel).OfType<Label>().Any(label => label.Text.StartsWith("无法打开", StringComparison.Ordinal)),
            "a failed launch stays actionable");
        fail = false;
        panel.AcceptSelection();
        Require(selected == url, "open the exact selected launcher target");
        Console.WriteLine("PASS persisted launcher targets, all three target kinds, search and open failure handling");
    }

    private static void CheckQuickPanel()
    {
        Memo[] notes = [Memo.Create("Unrelated"), Memo.Create("Title\n\tfull body needle")];
        string? copied = null;
        bool returned = false;
        using var quick = new QuickMemoPanel(text => copied = text, _ => returned = true);
        quick.SyncNotes(notes);
        Descendants(quick).OfType<TextBox>().Single().Text = "NEEDLE";
        Require(Descendants(quick).OfType<ListBox>().Single().Items.Count == 1, "search the full note body in the floating panel");
        quick.AcceptSelection();
        Require(copied == notes[1].Text && returned && !quick.Visible, "copy full memo and return focus");
        Console.WriteLine("PASS floating full-text search, exact clipboard payload and focus-return callback");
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
        Console.WriteLine("PASS composable desktop placement, width and narrow-screen layout");
    }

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

    private static void CheckStore(string folder)
    {
        string notesPath = Path.Combine(folder, "notes.json");
        string[] legacy = ["  原始备忘\r\n\t有缩进", "重复", "重复"];
        File.WriteAllText(notesPath, JsonSerializer.Serialize(legacy));
        Memo[] original;
        using (var store = new NoteStore(folder))
        {
            original = store.Read(() => throw new InvalidOperationException("Unexpected recovery"));
            Require(original.Select(memo => memo.Text).SequenceEqual(legacy), "legacy text and order");
            Require(original.Select(memo => memo.Id).Distinct().Count() == 3, "stable IDs for duplicate bodies");
            Require(store.Read(() => false).SequenceEqual(original), "IDs persisted during migration");
            store.Save([original[2], original[0], original[1]]);
            store.SaveDraft(new MemoDraft(original[0].Id, "未保存\n\t草稿  "));
            store.SavePreferences(new DesktopPreferences("monitor-test", 160, 520, false, 6));
        }
        using (var store = new NoteStore(folder))
        {
            Require(store.ReadDraft()?.Text == "未保存\n\t草稿  ", "draft survives reopening");
            Require(store.ReadPreferences() == new DesktopPreferences("monitor-test", 160, 520, false, 6), "preferences survive reopening");
            store.SaveDraft(null);
            Require(store.ReadDraft() is null, "draft clears");

            string previous = File.ReadAllText(Path.Combine(folder, "notes.backup.json"));
            string committed = File.ReadAllText(notesPath);
            string blocked = notesPath + ".tmp";
            Directory.CreateDirectory(blocked);
            Expect<Exception>(() => store.Save([]), error => error is IOException or UnauthorizedAccessException);
            Directory.Delete(blocked);
            Require(File.ReadAllText(notesPath) == committed, "failed save leaves the main file intact");

            File.WriteAllText(notesPath, "{ broken");
            Expect<OperationCanceledException>(() => store.Read(() => false));
            Require(File.ReadAllText(notesPath) == "{ broken", "declining recovery preserves the corrupt file");
            Memo[] restored = store.Read(() => true);
            Require(restored.SequenceEqual(original), "restore previous valid snapshot");
            Require(File.ReadAllText(Path.Combine(folder, "notes.backup.json")) == previous, "recovery preserves the backup");
            Require(Directory.GetFiles(folder, "notes.damaged-*.json").Single() is string damaged &&
                File.ReadAllText(damaged) == "{ broken", "recovery preserves the damaged original");

            File.WriteAllText(notesPath, "false");
            File.WriteAllText(Path.Combine(folder, "notes.backup.json"), "false");
            Expect<InvalidDataException>(() => store.Read(() => throw new InvalidOperationException("Bad backups cannot be offered")));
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

    private static void CheckPanel(string? capture)
    {
        string text = "第一行 PowerShell\r\n  Get-ChildItem\r\n\t第三行\r\n隐藏关键词";
        Memo[] records = [Memo.Create("第一条"), Memo.Create(text), Memo.Create("第三条")];
        Memo[] saved = records;
        MemoDraft? pending = null;
        DesktopPreferences preferences = new();
        string? copied = null;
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
            var search = Descendants(panel).OfType<TextBox>().Single();
            search.Text = "隐藏关键词";
            Require(Descendants(panel).OfType<MemoPreview>().Select(row => row.Text).SequenceEqual([text]), "search beyond preview");
            Click(panel, "全文");
            var reader = Descendants(panel).OfType<RichTextBox>().Single();
            Require(reader.ReadOnly && Normalize(reader.Text) == Normalize(text), "read-only full text includes hidden line");
            reader.Select(4, 10);
            Require(reader.SelectedText.Length == 10, "reader supports partial selection");
            Click(panel, "复制");
            Require(copied == reader.SelectedText, "copy only the selected part in the reader");
            Click(panel, "返回");
            search.Clear();
            Require(Descendants(panel).OfType<MemoPreview>().Select(row => row.Text).SequenceEqual(records.Select(memo => memo.Text)), "clearing search restores manual order");
            preferences = preferences with { Reference = ReferencePlacement.Right };
            panel.ApplyPreferences(preferences);
            var rowToFavorite = Descendants(panel).OfType<MemoPreview>().ElementAt(1);
            rowToFavorite.ContextMenuStrip!.Items[0].PerformClick();
            var favoriteList = Descendants(panel).OfType<ListBox>().Single();
            Require(favoriteList.Items.Count == 1 && preferences.Favorites?.Single() == records[1].Id,
                "pin a note into the visible reference region");
            var referenceRegion = Descendants(panel).OfType<ReferenceRegion>().Single();
            panel.SetReferenceOnOtherDisplay(true);
            Require(!referenceRegion.Visible, "hide the local reference region while it has a dedicated display");
            panel.SetReferenceOnOtherDisplay(false);
            Require(referenceRegion.Visible && favoriteList.Items.Count == 1, "restore the local reference region when the other display is absent");
            var previews = Descendants(panel).OfType<MemoPreview>().ToArray();
            previews[0].PerformClick();
            previews[1].PerformClick();
            Require(copied == text && previews[1].Parent!.Controls.OfType<Label>().Any(label => label.Text == "已复制") &&
                !previews[0].Parent!.Controls.OfType<Label>().Any(label => label.Text == "已复制"), "copy confirms the latest row and uses the full text");
            denyClipboard = true;
            previews[2].PerformClick();
            Require(previews[2].Parent!.Controls.OfType<Label>().Any(label => label.Text == "复制失败"), "clipboard failure is shown by the row");
            denyClipboard = false;

            Click(panel, "编辑", 1);
            var editor = Descendants(panel).OfType<RichTextBox>().Single();
            Require(editor.WordWrap && editor.ScrollBars == RichTextBoxScrollBars.Vertical, "editor wraps by default");
            var wrap = Descendants(panel).OfType<CheckBox>().Single();
            var tabs = Descendants(panel).OfType<NumericUpDown>().Single();
            int tabIndex = editor.Text.IndexOf('\t');
            int firstStop = editor.GetPositionFromCharIndex(tabIndex + 1).X - editor.GetPositionFromCharIndex(tabIndex).X;
            wrap.Checked = false;
            tabs.Value = 7;
            Require(!editor.WordWrap && editor.ScrollBars == RichTextBoxScrollBars.Both, "editor can scroll sideways");
            int secondStop = editor.GetPositionFromCharIndex(tabIndex + 1).X - editor.GetPositionFromCharIndex(tabIndex).X;
            Require(secondStop > firstStop && preferences.TabWidth == 7, $"Tab width changes in the native editor ({firstStop} → {secondStop})");
            Require(Normalize(editor.Text) == Normalize(text), "folding and tabs leave text intact");
            Click(panel, "删除");
            Require(saved.SequenceEqual([records[0], records[2]]), "delete note");
            Click(panel, "撤销删除");
            Require(saved.SequenceEqual(records), "undo restores original order and identity");

            Click(panel, "排序");
            Click(panel, "置顶", 2);
            Require(saved.SequenceEqual([records[2], records[0], records[1]]), "move to the top in one action");
            Click(panel, "完成");
            Click(panel, "编辑", 2);
            Click(panel, "复制为新备忘");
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

            panel.ApplyPreferences(preferences with { Reference = ReferencePlacement.Hidden });
            var before = Descendants(panel).OfType<MemoPreview>().First().Width;
            panel.ApplyPreferences(preferences with { TextSize = 160, ListWidth = 520, Reference = ReferencePlacement.Hidden });
            Require(Descendants(panel).OfType<MemoPreview>().First().Width < before, "list width updates immediately");
            Click(panel, "编辑", 1);
            Descendants(panel).OfType<RichTextBox>().Single().AppendText("取消内容");
            Require(panel.FlushDraft() && pending is not null, "persist changes before testing cancellation");
            Click(panel, "取消");
            Require(pending is null, "cancel clears editing draft");
            if (capture is not null)
            {
                using var image = new Bitmap(panel.Width, panel.Height);
                panel.DrawToBitmap(image, panel.ClientRectangle);
                image.Save(capture, ImageFormat.Png);
            }
        }
        pending = new MemoDraft(null, saved[^1].Text, saved[^1].Id);
        using (var panel = Open())
        {
            Require(Descendants(panel).OfType<MemoPreview>().Count() == saved.Length, "an already saved draft does not reopen or duplicate");
            Require(panel.FlushDraft() && pending is null, "clear stale draft left after a completed save");
        }
        Console.WriteLine("PASS search, reader, delete and undo, move-to-first, duplicate, resumed draft, font/width and native wrap/tab controls");

        DesktopPanel Open()
        {
            var panel = new DesktopPanel(saved, updated => saved = updated, pending, draft => pending = draft,
                preferences, updated => preferences = updated, text =>
                {
                    if (denyClipboard)
                        throw new System.Runtime.InteropServices.ExternalException("test clipboard unavailable");
                    copied = text;
                });
            host.Controls.Add(panel);
            panel.Show();
            panel.Fit(host.ClientSize, host.ClientRectangle, panel.DeviceDpi);
            Application.DoEvents();
            return panel;
        }
    }

    private static void Click(Control root, string name, int occurrence = 0) =>
        Descendants(root).OfType<Button>().Where(button => button.Text == name).ElementAt(occurrence).PerformClick();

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
