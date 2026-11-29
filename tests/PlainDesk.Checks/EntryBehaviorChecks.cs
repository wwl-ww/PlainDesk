using System.Diagnostics;
using System.Reflection;
using PlainDesk;

internal static partial class Program
{
    private static void CheckFolderEntries(string directory)
    {
        using var session = new SessionStore(directory);
        var library = new TextMemoStore(directory);
        Memo memo = Memo.Create("完整正文");
        var todo = Memo.Create("安排一次发布") with { Kind = MemoKind.Todo, Title = "发布准备" };
        var tip = Memo.Create("休息一下") with { Kind = MemoKind.Tip };
        Memo[] saved = library.Save(library.Open(() => [], () => false), [memo, todo, tip]).Notes;
        var preferences = new DesktopPreferences(Reference: ReferencePlacement.Right);
        string? copied = null;
        using var host = new OffscreenHost
        {
            StartPosition = FormStartPosition.Manual, FormBorderStyle = FormBorderStyle.None, ShowInTaskbar = false,
            Location = new Point(Screen.AllScreens.Max(screen => screen.Bounds.Right) + 120, 60), Size = new Size(1300, 850)
        };
        using var panel = new DesktopPanel(saved, updated => saved = library.Save(saved, updated).Notes,
            null, session.SaveDraft, preferences, update => { preferences = update; session.SavePreferences(update); },
            text => copied = text);
        host.Controls.Add(panel);
        host.Show();
        panel.Show();
        panel.UpdateWorkspace(panel.Workspace with { DisplaySize = host.ClientSize, WorkArea = host.ClientRectangle, Dpi = panel.DeviceDpi });
        Application.DoEvents();

        Click(panel, "新增");
        Click(panel, "文件夹");
        var picker = Descendants(panel).OfType<CheckedListBox>().Single();
        Require(picker.Items.Count == 3, "folder editor offers original entries");
        picker.SetItemChecked(1, true);
        picker.SetItemChecked(0, true);
        Require(panel.FlushDraft() && EntryFolders.ReadMembers(session.ReadDraft()?.FolderContent).SequenceEqual([todo.Id, memo.Id]),
            "folder drafts keep the selected entries in order");
        Click(panel, "保存");
        Memo folder = saved.Single(note => note.Kind == MemoKind.Folder);
        Require(Reopen().Single(note => note.Id == folder.Id) == folder && folder.Title is null
            && Row(folder.Id)?.Text == todo.Title && Row(memo.Id) is null && Row(todo.Id) is null,
            "saving a collapsed folder keeps its content and uses its first member as the title");

        Click(panel, "排序");
        Require(Descendants(panel).OfType<MemoPreview>().First().Tag is Memo { Kind: MemoKind.Folder },
            "the default order puts the new folder ahead of the existing standalone entry");
        Row(folder.Id)!.Parent!.Controls.OfType<ActionButton>().Single(button => button.Icon == ActionIcon.Down).PerformClick();
        Click(panel, "完成");
        Click(panel, "排序");
        Require(Descendants(panel).OfType<MemoPreview>().First().Tag is Memo first && first.Id == tip.Id
            && Reopen()[^1].Id == folder.Id, "a manual order still takes precedence after reopening the order view");
        Click(panel, "完成");

        Row(folder.Id)!.PerformClick();
        Require(Row(todo.Id)?.Left > 0 && Row(memo.Id)?.Left > 0 && session.ReadPreferences().OpenFolders?.Contains(folder.Id) == true,
            "opening a folder inserts its indented members and saves the open state");
        Row(todo.Id)!.PerformClick();
        Row(memo.Id)!.PerformClick();
        Require(copied == memo.Text && Reopen().Single(note => note.Id == todo.Id).Completed,
            "entries inside a folder keep their own actions");

        preferences = preferences with { Favorites = [folder.Id, memo.Id] };
        SetPreferences(panel, preferences);
        var reference = Descendants(panel).OfType<ReferenceRegion>().Single();
        var list = Descendants(reference).OfType<ListBox>().Single();
        Require(list.Items.Count == 1, "a separately favorited member stays inside its favorite folder");
        list.SelectedIndex = 0;
        typeof(Control).GetMethod("OnKeyDown", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(list, [new KeyEventArgs(Keys.Enter)]);
        Require(list.Items.Count == 3 && session.ReadPreferences().OpenReferenceFolders?.Contains(folder.Id) == true,
            "the reference list expands the folder without duplicating its members");

        UseFolderAction("编辑文件夹");
        picker = Descendants(panel).OfType<CheckedListBox>().Single();
        Require(picker.CheckedItems.Count == 2 && picker.Items[0]?.ToString()?.Contains(todo.Title!) == true,
            "editing a folder restores the member order");
        picker.SetItemChecked(0, false);
        TitleInput(panel).Text = "发布";
        Click(panel, "保存");
        Require(Row(todo.Id)?.Left == 0 && Row(memo.Id)?.Left > 0, "removing a member makes its original row available again");

        UseFolderAction("删除文件夹");
        Require(Reopen().Select(note => note.Id).SequenceEqual([memo.Id, todo.Id, tip.Id])
            && Row(memo.Id)?.Left == 0 && session.ReadPreferences().Favorites?.Contains(memo.Id) == true,
            "deleting a folder keeps its original entries");
        Console.WriteLine("PASS folder editor, default and manual order, persistence, desktop and favorites disclosure, and member actions");

        Memo[] Reopen() => new TextMemoStore(directory).Open(() => [], () => false);
        MemoPreview? Row(Guid id) => Descendants(panel).OfType<MemoPreview>().FirstOrDefault(row => row.Tag is Memo note && note.Id == id);
        void UseFolderAction(string name)
        {
            Row(folder.Id)!.Parent!.Controls.OfType<ActionButton>().Single(button => button.Icon == ActionIcon.More).PerformClick();
            Click(panel, name);
        }
    }

    private static void CheckEntryActions(string directory, string? capture)
    {
        Directory.CreateDirectory(directory);
        string folder = Directory.CreateDirectory(Path.Combine(directory, "验收资料 sample")).FullName;
        Memo[] expected =
        [
            new(Guid.NewGuid(), "exit /b 0", MemoKind.Script, Title: "CMD 条目", Shell: ScriptShell.Cmd),
            new(Guid.NewGuid(), "exit 7", MemoKind.Script, Title: "PowerShell 条目"),
            new(Guid.NewGuid(), "https://example.invalid/entry", MemoKind.Link, Title: "链接标题"),
            new(Guid.NewGuid(), Environment.ProcessPath!, MemoKind.Software, Title: "软件标题"),
            new(Guid.NewGuid(), folder, MemoKind.File, Title: "文件夹标题"),
            new(Guid.NewGuid(), "备忘首行\r\n\t保留缩进  ", MemoKind.Memo),
            new(Guid.NewGuid(), "核对一项内容\r\n保留附注", MemoKind.Todo, Title: "待办标题"),
            new(Guid.NewGuid(), "累了就休息一下。\r\n明天可以接着做。", MemoKind.Tip, Title: "慢慢来")
        ];
        string[] fieldNames = ["CMD 命令", "PowerShell 命令", "链接网址", "软件或快捷方式路径", "文件夹路径", "备忘正文", "待办事项", "生活贴士"];
        var library = new TextMemoStore(directory);
        Memo[] saved = library.Save(library.Open(() => [], () => false), expected).Notes;
        DesktopPreferences preferences = new();
        string? copied = null;
        (LauncherKind Kind, string Target)? opened = null;
        var runs = new List<(Memo Entry, TaskCompletionSource<int?> Completion)>();

        using var host = new OffscreenHost
        {
            StartPosition = FormStartPosition.Manual, FormBorderStyle = FormBorderStyle.None, ShowInTaskbar = false,
            Location = new Point(Screen.AllScreens.Max(screen => screen.Bounds.Right) + 120, 60), Size = new Size(1300, 850)
        };
        using var panel = new DesktopPanel(saved, update => saved = library.Save(saved, update).Notes, null, _ => { },
            preferences, update => preferences = update, text => copied = text, target => opened = (target.Kind, target.Resolve()),
            entry =>
            {
                var done = new TaskCompletionSource<int?>(TaskCreationOptions.RunContinuationsAsynchronously);
                runs.Add((entry, done));
                return done.Task;
            }, id => library.Refresh().FirstOrDefault(entry => entry.Id == id));
        host.Controls.Add(panel);
        host.Show();
        panel.Show();
        panel.UpdateWorkspace(panel.Workspace with { DisplaySize = host.ClientSize, WorkArea = host.ClientRectangle, Dpi = panel.DeviceDpi });
        Application.DoEvents();

        for (int i = 0; i < expected.Length; i++)
        {
            Memo entry = expected[i];
            var row = Row(i);
            var badge = row.Parent!.Controls.OfType<EntryTypeLabel>().Single();
            Require(row.Text == entry.PreviewText() && badge.Text.Length == 0 && badge.AccessibleName?.Length > 0,
                $"{fieldNames[i]} title or fallback, icon-only badge and accessible name");
            ClickRowAction(panel, $"编辑{entry.Kind.Label()}", i);
            var input = ContentInput(panel);
            bool address = entry.Kind is MemoKind.Link or MemoKind.Software or MemoKind.File;
            Require(input.AccessibleName == fieldNames[i] && (input is TextBox { Multiline: false }) == address
                && TitleInput(panel).Text == (entry.Title ?? string.Empty) && Normalize(input.Text) == Normalize(entry.Text),
                $"{fieldNames[i]} has the correct field type and restores title and content");
            string pickerLabel = entry.Kind == MemoKind.File ? "选择文件夹" : "选择文件";
            bool hasPicker = Descendants(panel).OfType<ActionButton>().Any(button => button.Visible && button.Text == pickerLabel);
            Require(hasPicker == (entry.Kind is MemoKind.File or MemoKind.Software), $"{fieldNames[i]} picker visibility");
            if (entry.Kind == MemoKind.Script)
            {
                var interpreters = Descendants(panel).OfType<ActionButton>().Where(button => button.Tag is ScriptShell).ToArray();
                Require(interpreters.Length == 2 && interpreters.Select(button => button.Icon).Distinct().Count() == 2
                    && interpreters.Single(button => button.Primary).Tag is ScriptShell selected && selected == entry.Shell,
                    "the script editor shows distinct interpreter icons and restores the selected interpreter");
            }
            if (capture is not null)
                CapturePanel(panel, Path.ChangeExtension(capture, $".audit-{i + 1}.png"));
            if (hasPicker)
            {
                var normal = panel.Workspace;
                panel.UpdateWorkspace(normal with { WorkArea = new Rectangle(0, 0, 335, 620), Dpi = 144 });
                var picker = Descendants(panel).OfType<ActionButton>().Single(button => button.Text == pickerLabel);
                var caption = Descendants(panel).OfType<Label>().Single(label => label.Text == fieldNames[i]);
                Require(!picker.Bounds.IntersectsWith(caption.Bounds) && picker.Bottom <= ContentInput(panel).Parent!.Top,
                    $"{fieldNames[i]} caption and picker do not overlap in a narrow scaled editor");
                panel.UpdateWorkspace(normal);
            }
            Click(panel, "取消");

            Click(panel, "新增");
            Click(panel, entry.Kind.Label());
            if (entry.Kind == MemoKind.Script)
                Click(panel, entry.Shell.Label());
            Require(ContentInput(panel).AccessibleName == fieldNames[i] && ContentInput(panel).Text.Length == 0
                && TitleInput(panel).Text.Length == 0, $"new {fieldNames[i]} starts with an empty title and content");
            Click(panel, "取消");

            ClickRowAction(panel, "只读查看全文", i);
            var reader = Descendants(panel).OfType<MemoEditor>().Single();
            Require(reader.ReadOnly && Normalize(reader.Text) == Normalize(entry.Text), $"{fieldNames[i]} reader shows full content");
            Click(panel, "返回");
            if (entry.Kind == MemoKind.Tip)
            {
                var menu = OpenRowActions(panel, i);
                Require(menu.All(button => button.Icon != ActionIcon.Copy), "the tip menu is for reading and managing the tip");
                menu.Single(button => button.Icon == ActionIcon.Read).PerformClick();
                Click(panel, "返回");
                continue;
            }
            ClickRowAction(panel, $"复制整条{entry.Kind.Label()}", i);
            Require(copied == entry.Text && runs.Count == 0 && opened is null,
                $"{fieldNames[i]} menu copies content without executing or opening it");
        }

        for (int i = 2; i <= 4; i++)
        {
            Row(i).PerformClick();
            LauncherTarget target = expected[i].GetLauncherTarget()!;
            Require(opened == (target.Kind, target.Resolve()) && HasFeedback(i, "✓", "已打开"), $"{fieldNames[i]} opens its resolved target");
        }
        string moved = folder + ".moved";
        Directory.Move(folder, moved);
        Row(4).PerformClick();
        Require(HasFeedback(4, "×", "找不到指定的文件夹。"), "a folder moved since saving reports an open failure");
        Directory.Move(moved, folder);

        Row(5).PerformClick();
        Require(copied == expected[5].Text && HasFeedback(5, "✓", "已复制"), "memo copies its original text and indentation");
        Row(6).PerformClick();
        Require(HasFeedback(6, "✓", "已完成") && Reopen()[6].Completed, "todo completes and persists");
        Row(6).PerformClick();
        Require(HasFeedback(6, "✓", "已恢复") && !Reopen()[6].Completed, "todo reopens and persists");
        Row(7).PerformClick();
        RequireTipReader(panel);
        Require(Descendants(panel).OfType<Label>().Any(label => label.Text == expected[7].Title)
            && !Descendants(panel).OfType<ActionButton>().Any(button => button.Text == "复制"),
            "the desktop tip reader shows its title and only offers navigation");
        Click(panel, "返回");
        Click(panel, "排序");
        Row(7).PerformClick();
        RequireTipReader(panel);
        Click(panel, "返回");
        Click(panel, "完成");

        Row(0).PerformClick();
        Row(1).PerformClick();
        Require(runs[0].Entry == expected[0] && runs[1].Entry == expected[1]
            && HasFeedback(0, "…", "运行中") && HasFeedback(1, "…", "运行中"), "both interpreters get their content and display running independently");
        runs[0].Completion.SetResult(0);
        runs[1].Completion.SetResult(7);
        AwaitUi(() => HasFeedback(0, "✓", "执行成功") && HasFeedback(1, "×", "执行失败（退出码 7）"), "both scripts show their independent results");
        ClickRowAction(panel, "复制整条脚本", 0);
        Require(HasFeedback(0, "✓", "已复制"), "copy shows its own temporary feedback");
        AwaitUi(() => HasFeedback(0, "✓", "执行成功"), "script results return after temporary copy feedback expires");
        Row(0).PerformClick();
        Row(0).PerformClick();
        runs[2].Completion.SetResult(2);
        runs[3].Completion.SetResult(null);
        AwaitUi(() => HasFeedback(0, "×", "执行中断，未收到结果"), "running the same script twice keeps the newest result");

        preferences = preferences with { Reference = ReferencePlacement.Right, Favorites = expected.Select(entry => entry.Id).ToArray() };
        SetPreferences(panel, preferences);
        var reference = Descendants(panel).OfType<ReferenceRegion>().Single();
        var list = Descendants(reference).OfType<ListBox>().Single();
        var status = Descendants(reference).OfType<Label>().Single(label => label.Dock == DockStyle.Bottom);
        var keyDown = typeof(Control).GetMethod("OnKeyDown", BindingFlags.Instance | BindingFlags.NonPublic)!;
        Require(list.Items.Count == expected.Length && list.Items[0]?.ToString()?.Contains("CMD 条目") == true,
            "all entry types and their titles are visible in the reference region");
        for (int i = 0; i < expected.Length; i++)
        {
            list.SelectedIndex = i;
            keyDown.Invoke(list, [new KeyEventArgs(Keys.Enter)]);
            Memo entry = expected[i];
            if (entry.Kind == MemoKind.Script)
            {
                Require(status.Text == "运行中" && runs[^1].Entry == entry, "reference activates the selected script");
                runs[^1].Completion.SetResult(0);
                AwaitUi(() => status.Text == "执行成功", "reference shows the completed script result");
                reference.ShowMemos(Reopen(), preferences.Favorites);
                Require(status.Text == "执行成功", "reference retains the result through refresh");
            }
            else if (entry.GetLauncherTarget() is LauncherTarget target)
                Require(opened == (target.Kind, target.Resolve()) && status.Text == "已打开", $"reference opens the selected {entry.Kind}");
            else if (entry.Kind == MemoKind.Todo)
                Require(Reopen()[i].Completed && status.Text == "已完成", "reference completes and saves the selected task");
            else if (entry.Kind == MemoKind.Tip)
            {
                MemoEditor reader = RequireTipReader(reference);
                Require(!list.Visible && Descendants(reference).OfType<Label>().Any(label => label.Text == entry.Title),
                    "reference opens the titled tip in place");
                Require(PressKey(reader, Keys.Escape) && list.Visible && list.SelectedIndex == i,
                    "Escape returns to the same reference entry");
            }
            else
                Require(copied == entry.Text && status.AccessibleName == "已复制", $"reference copies the selected {entry.Kind}");
        }

        if (capture is not null)
            CapturePanel(panel, Path.ChangeExtension(capture, ".audit-final.png"));
        Console.WriteLine("PASS seven types and both shells in editor, desktop, row menu and reference; persistence, failed opens and script feedback");

        MemoPreview Row(int index) => Descendants(panel).OfType<MemoPreview>().ElementAt(index);
        Memo[] Reopen() => new TextMemoStore(directory).Open(() => [], () => false);
        MemoEditor RequireTipReader(Control area)
        {
            MemoEditor reader = Descendants(area).OfType<MemoEditor>().Single();
            Require(reader.Visible && reader.ReadOnly && reader.WordWrap && reader.AccessibleName == "贴士正文"
                && Normalize(reader.Text) == Normalize(expected[7].Text) && copied == expected[5].Text,
                "reading a tip shows the full text and leaves the clipboard untouched");
            return reader;
        }
        bool HasFeedback(int index, string glyph, string name) => Row(index).Parent!.Controls.OfType<Label>()
            .Any(label => label.Visible && label.Text == glyph && label.AccessibleName == name);
    }

    private static void AwaitUi(Func<bool> condition, string description)
    {
        var time = Stopwatch.StartNew();
        do
        {
            Application.DoEvents();
            if (condition())
                return;
            Thread.Sleep(10);
        } while (time.Elapsed < TimeSpan.FromSeconds(5));
        Require(condition(), description);
    }
}
