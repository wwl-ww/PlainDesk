using System.Reflection;
using System.Runtime.InteropServices;
using PlainDesk;

internal static partial class Program
{
    private static void CheckSplitLayout(string? capture)
    {
        DesktopPartition first = DesktopPartition.Create("日常备忘");
        DesktopPartition second = DesktopPartition.Create("命令");
        foreach (int dpi in new[] { 96, 144, 192 })
        {
            var area = new Rectangle(-1600, 0, 1600, 1100);
            var geometry = new PartitionLayout(area, dpi);
            Size minimumPane = geometry.MinimumLeaf;
            var workAfterVerticalShrink = new Rectangle(0, 0, area.Width, minimumPane.Height - 1);
            var workAfterHorizontalShrink = new Rectangle(0, 0, minimumPane.Width - 1, area.Height);
            Require(!geometry.CanSplit(workAfterVerticalShrink, PartitionDirection.Left)
                && !geometry.CanSplit(workAfterHorizontalShrink, PartitionDirection.Below),
                $"do not offer splits that produce unusable panes after the display shrinks at {dpi} DPI");
            foreach (PartitionDirection direction in Enum.GetValues<PartitionDirection>())
            {
                var panes = new Dictionary<Guid, Rectangle>();
                DesktopPartition divided = first.Divide(direction).WithRatio(0);
                geometry.Arrange(divided, (pane, bounds) => panes.Add(pane.Id, bounds), divider =>
                {
                    double minimum = divider.RatioAt(divider.Container.Location);
                    Require(minimum > 0 && minimum < 1, $"clamp divider drag to a usable ratio at {dpi} DPI");
                });
                Require(panes.Count == 2 && panes.Values.All(bounds => area.Contains(bounds) &&
                    bounds.Width >= geometry.MinimumLeaf.Width && bounds.Height >= geometry.MinimumLeaf.Height) &&
                    !panes.Values.First().IntersectsWith(panes.Values.Last()),
                    $"preserve two distinct panes when splitting {direction} at {dpi} DPI");
                Require(divided.Remove(divided.Leaves().Single(pane => pane.Id != first.Id).Id) == first,
                    "removing the new pane retains the original pane identity");
            }
        }

        DisplayTarget primary = DisplayTarget.List().First(display => display.Screen.Primary);
        DisplayTarget other = DisplayTarget.List().FirstOrDefault(display => !display.Screen.Primary)
            ?? new DisplayTarget(primary.Screen, "test-second", "副屏");
        var initial = new DisplayPartitions(true, new Dictionary<string, DesktopPartition>
        {
            [primary.Id] = first,
            [other.Id] = second
        }, first.Id);
        DisplayPartitions? applied = null;
        using var editor = new WorkspaceLayoutEditor(initial, [primary, other], primary.Id,
            update => { applied = update; return true; }, primary.Id);
        using var dialog = new WorkspaceLayoutDialog(editor, primary.Screen);
        using var owner = new DesktopDialogOwner();
        var swap = Descendants(dialog).OfType<WorkspacePartitionButton>().Single(button => button.Text == "交换位置");
        using var menu = new DesktopMenu(swap, "交换位置");
        using var finish = new System.Windows.Forms.Timer { Interval = 100 };
        WorkspaceLayoutPreview? destination = null;
        var choice = new ToolStripMenuItem("候选分区");
        bool chosen = false;
        menu.BindChoice(choice, () => chosen = true);
        menu.Items.Add(choice);
        dialog.Load += (_, _) => dialog.Left = Screen.AllScreens.Max(screen => screen.Bounds.Right) + 120;
        dialog.Shown += (_, _) =>
        {
            var toggle = Descendants(dialog).OfType<WorkspaceToggle>().Single();
            Require(toggle.Width >= TextRenderer.MeasureText(toggle.Text, toggle.Font).Width + 35,
                "size the split mode switch to fit its entire label");
            var previews = Descendants(dialog).OfType<WorkspaceLayoutPreview>().ToArray();
            Require(previews.Length == 2 && previews.All(preview => preview.Visible && preview.Width > 0),
                "show both monitor layouts in the same dialog");
            destination = previews.Single(preview => !preview.PaneBounds(second.Id).IsEmpty);

            var input = Descendants(dialog).OfType<TextBox>().Single();
            Require(input.Text == first.Name && !editor.HasUnappliedChanges, "start with the selected pane and a clean draft");
            var source = Descendants(dialog).OfType<SettingsComboBox>().Single(combo => combo.AccessibleName == "内容来源");
            var newKind = Descendants(dialog).OfType<SettingsComboBox>().Single(combo => combo.AccessibleName == "新建分区类型");
            Require(!source.Visible && newKind.Items.Count == 4 && newKind.SelectedIndex == 0,
                "keep the selected ordinary pane intact while offering four choices for a newly split pane");
            menu.Show(swap, Point.Empty);
            choice.PerformClick();
            if (menu.Visible)
                menu.Close();
            finish.Start();
        };
        finish.Tick += (_, _) =>
        {
            finish.Stop();
            Require(chosen, "complete a native menu choice after closing the popup");
            var input = Descendants(dialog).OfType<TextBox>().Single();
            Point target = destination!.PointToScreen(new Point(destination.Width / 2, destination.Height / 2));
            var payload = new DataObject("PlainDesk.WorkspacePane", first.Id.ToString("N"));
            var drop = new DragEventArgs(payload, 0, target.X, target.Y, DragDropEffects.Move, DragDropEffects.None);
            typeof(WorkspaceLayoutPreview).GetMethod("OnDragDrop", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(destination, [drop]);
            Require(drop.Effect == DragDropEffects.Move && input.Text == first.Name, "move the selected pane across monitors by dragging");
            input.Text = "随手记";
            var newKind = Descendants(dialog).OfType<SettingsComboBox>().Single(combo => combo.AccessibleName == "新建分区类型");
            newKind.SelectedIndex = (int)PartitionKind.View;
            var direction = Descendants(dialog).OfType<WorkspacePartitionButton>().First(button =>
                button.Enabled && button.Text.EndsWith("拆分", StringComparison.Ordinal));
            direction.PerformClick();
            var source = Descendants(dialog).OfType<SettingsComboBox>().Single(combo => combo.AccessibleName == "内容来源");
            Require(source.Visible && source.Items.Count == 8, "show the seven types and favorites inside the new view pane");
            source.SelectedIndex = (int)PartitionContent.Script - 1;
            Require(editor.HasUnappliedChanges && applied is null, "stage changes until Apply");
            if (capture is not null)
                CaptureSettingsWindow(dialog, Path.ChangeExtension(capture, ".settings-layout.png"));
            Click(dialog, "应用分屏布局");
            Require(applied?.Layouts?.Count == 2 && applied.Layouts[primary.Id] == second &&
                applied.Layouts[other.Id].Leaves().Any(pane => pane == first with { Name = "随手记" }) &&
                applied.Layouts[other.Id].Leaves().Any(pane => pane.Id != first.Id && pane.IsCollection &&
                    pane.ViewSource() == PartitionContent.Script),
                "save the new collection as a separate view while keeping the existing ordinary panes");
        };
        dialog.ShowDialog(owner);
        Console.WriteLine("PASS split geometry at 100%, 150%, and 200%, two-preview dialog, native popup and staged cross-monitor edit");
    }

    private static void CheckPartitionPersistence(string directory)
    {
        CheckPartitionCollections(Path.Combine(directory, "collection"));
        DesktopPartition main = DesktopPartition.Create("主区");
        DesktopPartition other = DesktopPartition.Create("命令区");
        var layouts = new Dictionary<string, DesktopPartition> { ["MAIN"] = main, ["SECOND"] = other };
        var settings = new DisplayPartitions(true, layouts, main.Id,
            new Dictionary<string, Guid> { ["旧区"] = other.Id });
        var mainMemo = Memo.Create("原有备忘");
        var oldMemo = Memo.Create("旧分组条目") with { Group = "旧区" };
        var newMemo = Memo.Create("分区里新增");
        Memo[] baseline = [mainMemo, oldMemo];
        var draft = new MemoDraft(null, "这个分区有自己的草稿", Guid.NewGuid());

        using (var settingsStore = new SessionStore(directory))
        {
            settingsStore.SavePartitions(settings);
            settingsStore.SaveDraft(other.Id, draft);
            Require(settingsStore.ReadDraft(main.Id) is null && settingsStore.ReadDraft() is null, "keep partition drafts separate");
        }
        using var reopened = new SessionStore(directory);
        DisplayPartitions loaded = reopened.ReadPartitions();
        Require(loaded.Enabled && loaded.MainPane == main.Id && loaded.Layouts!["second"] == other &&
            reopened.ReadDraft(other.Id) == draft, "restore pane identity, position and drafts after opening the session again");
        var routing = new PartitionMemos(loaded);
        Require(routing.Select(baseline, main.Id).SequenceEqual([mainMemo]) &&
            routing.Select(baseline, other.Id).SequenceEqual([oldMemo]), "route old memos and the legacy group to their own panes");

        Memo changed = oldMemo with { Text = "分区编辑" };
        var merged = routing.Apply(baseline, other.Id, [oldMemo], [changed, newMemo]);
        Require(!merged.Conflict && merged.Entries[0] == mainMemo &&
            merged.Entries.Skip(1).All(memo => memo.PartitionId == other.Id && memo.Group is null),
            "a pane save records ownership for edited and new memos and leaves the other pane intact");
        var library = new TextMemoStore(directory);
        Memo[] stored = library.Open(() => baseline, () => false);
        library.Save(stored, merged.Entries);
        Memo[] afterRestart = new TextMemoStore(directory).Open(() => [], () => false);
        Require(afterRestart.SequenceEqual(merged.Entries), "retain pane ownership through the TXT index and restart");

        var editedElsewhere = oldMemo with { Text = "磁盘上的更新" };
        var conflict = routing.Apply([mainMemo, editedElsewhere], other.Id, [oldMemo], [changed]);
        Require(conflict.Conflict && conflict.Entries.Contains(editedElsewhere) &&
            conflict.Entries.Any(memo => memo.Text == changed.Text && memo.Id != oldMemo.Id && memo.PartitionId == other.Id),
            "keep the original and the conflicting local edit");

        reopened.SavePartitions(loaded with { Layouts = new Dictionary<string, DesktopPartition> { ["MAIN"] = main } });
        var removed = new PartitionMemos(reopened.ReadPartitions());
        Require(removed.Select(afterRestart, main.Id).Length == afterRestart.Length, "route a deleted pane's memos back to the main pane");

        DesktopPreferences snapshot = new(Favorites: [mainMemo.Id], OpenFolders: [main.Id]);
        DesktopPreferences current = snapshot with { TextSize = 130, Favorites = [mainMemo.Id, newMemo.Id], OpenFolders = [main.Id, other.Id] };
        DesktopPreferences changedPrefs = current.ApplyEntryChanges(snapshot, snapshot with { Favorites = [], OpenFolders = [] });
        Require(changedPrefs.TextSize == 130 && changedPrefs.Favorites!.SequenceEqual([newMemo.Id]) &&
            changedPrefs.OpenFolders!.SequenceEqual([other.Id]), "stale pane settings do not overwrite another pane's favorites or folder state");

        DesktopPartition split = main.Divide(PartitionDirection.Right);
        DesktopPartition independent = DesktopPartition.Create("独立分区");
        var invalid = DesktopPartition.Create().Divide(PartitionDirection.Below) with
        {
            Split = new PartitionSplit(false, 0.5, independent, main)
        };
        reopened.SavePartitions(loaded with
        {
            MainPane = split.Id,
            Layouts = new Dictionary<string, DesktopPartition>
            {
                ["MAIN"] = split,
                ["DUPLICATE"] = invalid,
                ["THIRD"] = independent
            }
        });
        var repaired = reopened.ReadPartitions();
        Require(repaired.Layouts!.Count == 2 && repaired.Layouts["MAIN"] == split &&
            repaired.Layouts["THIRD"] == independent && repaired.MainPane is null,
            "reject a display with duplicated pane identities without dropping a later valid display or keeping a divider as the main pane");
        Console.WriteLine("PASS per-pane drafts, TXT ownership, concurrent memo edit, removal fallback and shared entry settings");
    }

    private static void CheckPartitionCollections(string directory)
    {
        using var store = new SessionStore(directory);
        DesktopPartition first = DesktopPartition.Create();
        DesktopPartition other = DesktopPartition.Create();
        DesktopPartition view = DesktopPartition.Create(kind: PartitionKind.View) with { Content = PartitionContent.Script };
        var layouts = new Dictionary<string, DesktopPartition> { ["main"] = first, ["other"] = other, ["view"] = view };
        store.SavePartitions(new DisplayPartitions(true, layouts, first.Id));
        DisplayPartitions settings = store.ReadPartitions();
        Require(settings.Layouts!["view"] == view && view.Caption() == "脚本", "persist a collection and show its type as the default title");
        var routing = new PartitionMemos(settings);

        (PartitionContent Source, MemoKind Kind)[] formats =
        [
            (PartitionContent.Memo, MemoKind.Memo), (PartitionContent.Script, MemoKind.Script),
            (PartitionContent.Link, MemoKind.Link), (PartitionContent.Software, MemoKind.Software),
            (PartitionContent.File, MemoKind.File), (PartitionContent.Todo, MemoKind.Todo), (PartitionContent.Tip, MemoKind.Tip)
        ];
        Memo[] entries = formats.Select((format, index) => new Memo(Guid.NewGuid(), format.Kind.Label(), format.Kind,
            PartitionId: index % 2 == 0 ? first.Id : other.Id)).ToArray();
        Memo script = entries[1];
        Memo anotherScript = new(Guid.NewGuid(), "另一个脚本", MemoKind.Script, PartitionId: first.Id);
        var folder = new Memo(Guid.NewGuid(), EntryFolders.WriteMembers([script.Id]), MemoKind.Folder, PartitionId: other.Id);
        entries = [.. entries, anotherScript, folder];
        foreach (var (source, kind) in formats)
            Require(routing.Select(entries, view with { Content = source }, null).SequenceEqual(entries.Where(item => item.Kind == kind)),
                $"collect {kind} across independent panes without moving entries");
        Require(routing.Select(entries, first, null).All(memo => memo.PartitionId == first.Id), "retain the independent pane scope");
        Require(routing.Select(entries, view with { Content = PartitionContent.Favorites }, [folder.Id, anotherScript.Id])
            .SequenceEqual([script, anotherScript, folder]), "include favorite folders' original members and each matching entry once");

        var renamed = script with { Title = "统一命令" };
        Memo[] matches = routing.Select(entries, view, null);
        var saved = PartitionMemos.ApplyView(entries, matches, [renamed, anotherScript]);
        Require(!saved.Conflict && saved.Entries.SequenceEqual(entries.Select(memo => memo.Id == script.Id ? renamed : memo))
            && saved.Entries.Single(memo => memo.Id == script.Id).PartitionId == other.Id,
            "editing through a collection updates the original entry without moving other entries");

        AtomicFile.WriteJson(Path.Combine(directory, "workspaces.json"), new
        {
            Enabled = true,
            Layouts = new { old = new { first.Id, Content = 1, Key = "以前的分组" } }
        });
        DesktopPartition migrated = store.ReadPartitions().Layouts!["old"];
        Require(migrated.Content == PartitionContent.Own && migrated.Name == "以前的分组",
            "do not interpret the legacy group content field as a new type collection");

        DesktopPartition mixed = first.Divide(PartitionDirection.Below, PartitionKind.Blank);
        Guid blankId = mixed.Leaves().Single(pane => pane.Kind == PartitionKind.Blank).Id;
        mixed = mixed.Replace(first.Id, pane => pane.Divide(PartitionDirection.Right, PartitionKind.Image));
        DesktopPartition image = mixed.Leaves().Single(pane => pane.Kind == PartitionKind.Image);
        string file = Path.Combine(directory, "picture.png");
        using (var sample = new Bitmap(48, 24))
            sample.Save(file, System.Drawing.Imaging.ImageFormat.Png);
        mixed = mixed.Replace(image.Id, pane => pane with { ImagePath = file });
        store.SavePartitions(new DisplayPartitions(true, new() { ["main"] = mixed }, blankId));
        DisplayPartitions withSpecials = store.ReadPartitions();
        Require(withSpecials.MainPane is null && withSpecials.Layouts!["main"] == mixed &&
            new PartitionMemos(withSpecials).Select(entries, image, null).Length == 0,
            "round-trip blank and image panes without assigning them ordinary entries");
        using var picture = new PartitionPicture();
        picture.ShowFile(file);
        Require(picture.Image?.Size == new Size(48, 24) && picture.SizeMode == PictureBoxSizeMode.Zoom,
            "show an image with its original aspect ratio");
        File.Delete(file);
        picture.ShowFile(Path.Combine(directory, "missing.png"));
        Require(picture.Image is null && picture.AccessibleDescription?.Contains("无法显示图片") == true,
            "release the source image file and handle an unavailable one");
        Console.WriteLine("PASS seven global type collections, favorite folders, original-entry updates and legacy layouts");
    }

    private static void CheckSplitPanelPresentation()
    {
        using var host = new OffscreenHost
        {
            StartPosition = FormStartPosition.Manual,
            FormBorderStyle = FormBorderStyle.None,
            ShowInTaskbar = false,
            Location = new Point(Screen.AllScreens.Max(screen => screen.Bounds.Right) + 120, 60),
            Size = new Size(1000, 620)
        };
        host.Show();
        string[] titles = ["日常备忘", "常用命令"];
        for (int i = 0; i < titles.Length; i++)
        {
            var preferences = new DesktopPreferences();
            Memo first = Memo.Create("一");
            Guid outside = Guid.NewGuid();
            var folder = new Memo(Guid.NewGuid(), EntryFolders.WriteMembers([outside, first.Id]), MemoKind.Folder, Title: "资料");
            Memo[] notes = [first, folder];
            using var panel = new DesktopPanel(notes, updated => notes = updated, null, _ => { }, preferences, _ => { });
            Size size = new(440, 580);
            var bounds = new Rectangle(host.PointToScreen(new Point(i * 440, 0)), size);
            Require(panel.PlaceOnDesktop(host.Handle, bounds), "position a partition on the desktop host");
            panel.Show();
            int dpi = panel.DeviceDpi;
            int margin = WorkspaceLayout.DesktopMargin(host.Width, dpi);
            var padding = new Padding(i == 0 ? margin : 8, margin, 8, 8);
            panel.UpdateWorkspace(new DesktopWorkspace(size, new Rectangle(Point.Empty, size), dpi, preferences,
                true, [], titles[i], padding));

            var title = Descendants(panel).OfType<PromptCaption>().Single();
            Require(title.Text == $"PlainDesk {titles[i]}" && title.Parent!.Left == padding.Left && title.Parent.Top == margin,
                "each partition uses the brand and its own name with the original margin along the screen edge");
            var add = title.Parent!.Controls.OfType<ActionButton>().Single(button => button.Text == "新增");
            Require(!title.Bounds.IntersectsWith(add.Bounds), "keep the pane title clear of the add action");
            Require(panel.PresentDesktop(), "present the pane after applying its layout");
            if (i == 0)
            {
                var row = Descendants(panel).OfType<MemoPreview>().Single(preview => preview.Tag is Memo memo && memo.Id == folder.Id);
                row.Parent!.Controls.OfType<ActionButton>().Single(button => button.Icon == ActionIcon.More).PerformClick();
                Click(panel, "编辑文件夹");
                var picker = Descendants(panel).OfType<CheckedListBox>().Single();
                Require(picker.Items.Count == 1 && picker.GetItemChecked(0), "show only selectable entries from the current partition");
                TitleInput(panel).Text = "分区里的资料";
                Click(panel, "保存");
                Require(notes.Single(memo => memo.Id == folder.Id) == folder with { Title = "分区里的资料" },
                    "editing a folder in a partition preserves member IDs from other partitions");
            }
        }
        Console.WriteLine("PASS partition title, original outer margin and action clearance on the desktop host");
    }

    private static void CheckPartitionModeSwitch(string directory)
    {
        DisplayTarget primary = DisplayTarget.List().First(display => display.Screen.Primary);
        DesktopPartition main = DesktopPartition.Create("主区");
        DesktopPartition root = main.Divide(PartitionDirection.Right);
        DesktopPartition other = root.Leaves().Single(pane => pane.Id != main.Id);
        var draft = new MemoDraft(null, "切换布局后恢复的草稿", Guid.NewGuid());
        using var store = new SessionStore(directory);
        store.SavePartitions(new DisplayPartitions(true, new() { [primary.Id] = root }, main.Id));
        store.SaveDraft(other.Id, draft);
        var library = new TextMemoStore(directory);
        Memo[] notes = library.Open(() => [], () => false);
        using var host = new OffscreenHost
        {
            StartPosition = FormStartPosition.Manual, FormBorderStyle = FormBorderStyle.None, ShowInTaskbar = false,
            Location = new Point(Screen.AllScreens.Max(screen => screen.Bounds.Right) + 120, 60),
            Size = new Size(1200, 800)
        };
        host.Show();
        using var session = new DesktopSession(store, library, notes, () => host.Handle);
        Require(RereadEditor().Text == draft.Text, "open a pane draft on the native desktop host");

        DisplayPartitions original = store.ReadPartitions();
        var removeWhileDisabling = new DisplayPartitions(false, new() { [primary.Id] = main });
        Require(!session.ApplyWorkspaceSettings(original, removeWhileDisabling, out string? warning) &&
            warning is not null && store.ReadPartitions().Layouts![primary.Id] == root && store.ReadDraft(other.Id) == draft,
            "reject removing a pane with an active draft even when the same change disables split mode");

        Require(session.ApplyWorkspaceSettings(original, new DisplayPartitions(false, []), out _) &&
            Control.FromHandle(FindDesktopWindow(host.Handle, 0, null, WindowsDesktop.MainSurfaceTitle)) is DesktopPanel,
            "switch to the ordinary desktop while saving active drafts");
        Require(session.ApplyWorkspaceSettings(store.ReadPartitions(), new DisplayPartitions(true, []), out _) &&
            RereadEditor().Text == draft.Text, "reattach all partition panes and reopen the draft after turning split mode back on");
        Console.WriteLine("PASS draft protection when removing a pane and switching between ordinary and partition desktops");

        MemoEditor RereadEditor()
        {
            nint window = 0;
            while ((window = FindDesktopWindow(host.Handle, window, null, WindowsDesktop.MainSurfaceTitle)) != 0)
                if (Control.FromHandle(window) is DisplayWorkspace workspace &&
                    Descendants(workspace).OfType<MemoEditor>().FirstOrDefault() is MemoEditor input)
                    return input;
            throw new InvalidOperationException("The desktop host has no restored partition editor.");
        }
    }

    private static void CheckPartitionBranches(string directory)
    {
        DisplayTarget display = DisplayTarget.List().First(item => item.Screen.Primary);
        DesktopPartition pane = DesktopPartition.Create("日常备忘");
        var project = new PartitionBranch(Guid.NewGuid(), "项目命令");
        Memo original = Memo.Create("原有条目");
        using var store = new SessionStore(directory);
        store.SavePartitions(new DisplayPartitions(true, new() { [display.Id] = pane }, pane.Id));
        var library = new TextMemoStore(directory);
        Memo[] notes = library.Open(() => [original], () => false);
        using var host = new OffscreenHost
        {
            StartPosition = FormStartPosition.Manual, FormBorderStyle = FormBorderStyle.None, ShowInTaskbar = false,
            Location = new Point(Screen.AllScreens.Max(screen => screen.Bounds.Right) + 120, 60),
            Size = new Size(1200, 800)
        };
        host.Show();
        using var session = new DesktopSession(store, library, notes, () => host.Handle);
        DesktopPanel main = OwnedPanel();
        var title = Descendants(main).OfType<PromptCaption>().Single();
        Require(title.Text == "PlainDesk 日常备忘 main" && title.TabStop &&
            title.AccessibilityObject.DefaultAction == "切换分支" && VisibleNotes(main).SequenceEqual([original]),
            "show the three-part switchable caption and preserve legacy notes in main");
        Click(main, "新增");
        Descendants(main).OfType<MemoEditor>().Single().Text = "默认分支草稿";
        Require(main.FlushDraft(), "save the old branch's draft before switching");

        Require(session.UpdatePartitionBranch(display.Id, pane.Id,
            current => current with { Branches = [project], ActiveBranchId = project.Id }), "save and activate a new branch");
        DesktopPanel branch = OwnedPanel();
        Require(Descendants(branch).OfType<PromptCaption>().Single().Text == "PlainDesk 日常备忘 项目命令" &&
            !branch.HasEditor && !VisibleNotes(branch).Any(), "open the new branch without mixing main's entries or draft");
        Click(branch, "新增");
        Descendants(branch).OfType<MemoEditor>().Single().Text = "分支条目";
        Click(branch, "保存");
        Memo saved = VisibleNotes(branch).Single();
        Require(saved.Text == "分支条目" && saved.PartitionId == pane.Id && saved.BranchId == project.Id &&
            store.ReadPartitions().Layouts![display.Id].CurrentBranch() == project &&
            new TextMemoStore(directory).Open(() => [], () => false).SequenceEqual([original, saved]),
            "persist the active branch and save the new entry under its own ID");

        Require(session.UpdatePartitionBranch(display.Id, pane.Id, current => current with { ActiveBranchId = null }),
            "switch back to main");
        DesktopPanel restored = OwnedPanel();
        Require(restored.HasEditor && Descendants(restored).OfType<MemoEditor>().Single().Text == "默认分支草稿" &&
            store.ReadDraft(pane.Id, project.Id) is null, "restore the correct independent draft after switching back");
        Click(restored, "取消");
        Require(VisibleNotes(restored).SequenceEqual([original]), "keep the other branch's entries out of main");
        Console.WriteLine("PASS partition branch title, independent entries and drafts, and persisted branch switching");

        DesktopPanel OwnedPanel()
        {
            nint handle = 0;
            while ((handle = FindDesktopWindow(host.Handle, handle, null, WindowsDesktop.MainSurfaceTitle)) != 0)
                if (Control.FromHandle(handle) is DisplayWorkspace workspace &&
                    Descendants(workspace).OfType<DesktopPanel>()
                        .FirstOrDefault(panel => panel.Workspace.PartitionTitle == pane.Name) is DesktopPanel panel)
                    return panel;
            throw new InvalidOperationException("The partition for branch switching is missing.");
        }

        static IEnumerable<Memo> VisibleNotes(DesktopPanel panel) =>
            Descendants(panel).OfType<MemoPreview>().Select(preview => preview.Tag).OfType<Memo>();
    }

    [DllImport("user32.dll", EntryPoint = "FindWindowExW", CharSet = CharSet.Unicode)]
    private static extern nint FindDesktopWindow(nint parent, nint after, string? className, string? title);
}
