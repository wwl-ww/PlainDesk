using System.Drawing.Imaging;
using System.Diagnostics;
using System.Reflection;
using PlainDesk;

internal static partial class Program
{
    private static void CheckDesktopTargets()
    {
        var app = new LauncherTarget("Check app", LauncherKind.Application, Environment.ProcessPath!);
        var url = new LauncherTarget("Documentation", LauncherKind.Website, "https://example.invalid/start");
        Require(app.Resolve().EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && url.Resolve() == url.Address,
            "desktop application and website entries resolve their addresses");
        Expect<FormatException>(() => (url with { Address = "file:///C:/example" }).Resolve());
        Console.WriteLine("PASS desktop application and website address validation");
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

        CheckIncrementalRendering();
        CheckSearchAndEditor();
        CheckTypedEditor();
        CheckAuditRegressions();

        void CheckAuditRegressions()
        {
            Memo[] previous = saved;
            saved = Enumerable.Range(0, 250)
                .Select(index => Memo.Create($"桌面条目 {index}\r\n匹配内容 {index}\r\n{new string('中', 300)}"))
                .ToArray();
            try
            {
                using var panel = Open();
                var first = Descendants(panel).OfType<MemoPreview>().First();
                Control row = first.Parent!;
                var list = (Panel)row.Parent!;
                Require(list.Controls.Count < 40, "a 250-entry list only realizes rows near the viewport");

                ActionButton firstAction = OpenRowActions(panel, 0)[0];
                var dialogKey = typeof(Control).GetMethod("ProcessDialogKey", BindingFlags.Instance | BindingFlags.NonPublic)!;
                Require(firstAction.Focus() &&
                    (bool)dialogKey.Invoke(firstAction, [Keys.Shift | Keys.Tab])! &&
                    row.Controls.OfType<ActionButton>().Single(button => button.Icon == ActionIcon.More).Focused,
                    "Shift+Tab from the side column returns to the same row trigger");
                OpenRowActions(panel, 0)[0].PerformClick();
                Require(PressKey(ContentInput(panel), Keys.Escape) &&
                    Descendants(panel).OfType<MemoPreview>().First().Focused, "Escape exits full-text view and refocuses its row");

                Click(panel, "全文搜索");
                var input = Descendants(panel).OfType<TextBox>().Single(control => control.AccessibleName == "全文搜索");
                first = Descendants(panel).OfType<MemoPreview>().First();
                var timer = Stopwatch.StartNew();
                input.Text = "匹配内容";
                Application.DoEvents();
                timer.Stop();
                Require(ReferenceEquals(first, Descendants(panel).OfType<MemoPreview>().First()) &&
                    first.Text.StartsWith("匹配内容"), "all-match search reuses the row while updating its excerpt");
                Require(first.Focus(), "focus a search result before scrolling away");
                SendMessage(list.Handle, 0x0115, 7, 0); // WM_VSCROLL, SB_BOTTOM
                Application.DoEvents();
                Require(Descendants(panel).OfType<MemoPreview>().Last().Tag is Memo last && last.Id == saved[^1].Id,
                    "scrolling to the end materializes the 250th search match");

                Click(panel, "新增");
                Click(panel, "脚本");
                var narrow = new Rectangle(0, 0, 640, 800);
                panel.UpdateWorkspace(panel.Workspace with { DisplaySize = narrow.Size, WorkArea = narrow, Dpi = 192 });
                ActionButton[] interpreters = Descendants(panel).OfType<ActionButton>()
                    .Where(button => button.Tag is ScriptShell).ToArray();
                Require(interpreters.Length == 2 && interpreters.All(button =>
                    button.Left >= 0 && button.Right <= button.Parent!.ClientSize.Width) &&
                    !((Panel)interpreters[0].Parent!).HorizontalScroll.Visible,
                    "CMD and PowerShell fit at 640 pixels and 200% DPI without horizontal scrolling");
                foreach (MemoColor color in Enum.GetValues<MemoColor>())
                    foreach (Color background in new[] { DesktopTheme.Background, DesktopTheme.Hover })
                        Require(Contrast(DesktopTheme.MemoInk(color), background) >= 4.5,
                            $"memo text in {color} meets 4.5:1 in its normal, hover and focus states");
                Console.WriteLine($"PASS keyboard, narrow layout, contrast, windowed 250-row search ({timer.ElapsedMilliseconds} ms)");
            }
            finally
            {
                saved = previous;
            }
        }

        void CheckIncrementalRendering()
        {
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
        }

        void CheckSearchAndEditor()
        {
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
                Require(previews[2].Parent!.Controls.OfType<Label>().Any(label => label.Text == "×" && label.AccessibleName == "复制失败"),
                    "clipboard failure has a visual icon and an accessible description");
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
        }

        void CheckTypedEditor()
        {
            saved = [Memo.Create("https://example.invalid/reference")];
            using (var panel = Open())
            {
                ClickRowAction(panel, "编辑备忘");
                var types = Descendants(panel).OfType<ActionButton>().Where(button => button.Tag is MemoKind).ToArray();
                Require(types.Length == 8 && types.Single(button => button.AccessibleDescription == "当前类型").Tag is MemoKind.Memo
                    && types.Any(button => button.AccessibleName == "软件（快捷方式）")
                    && types.Any(button => button.AccessibleName == "文件夹"), "show eight named type buttons and select the existing type");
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
                Require(scriptPreview.Text == "构建脚本" && typeLabel.Icon == ActionIcon.Code && typeLabel.Text.Length == 0 && scriptPreview.Left == 0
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
                Add(MemoKind.Tip, "今天也可以只完成一件小事。");
                string? clipboardBeforeTip = copied;
                Descendants(panel).OfType<MemoPreview>().ElementAt(4).PerformClick();
                Require(saved[4].Kind == MemoKind.Tip && copied == clipboardBeforeTip
                    && Descendants(panel).OfType<MemoEditor>().Single().Text == saved[4].Text,
                    "a tip opens for reading without changing the clipboard");
                Click(panel, "返回");
                string path = Directory.CreateDirectory(Path.Combine(directory, "会议资料 example")).FullName;
                Add(MemoKind.File, path);
                RunEntry(5);
                Require(saved[5].Kind == MemoKind.File && opened?.Kind == LauncherKind.Folder && opened.Resolve() == path,
                    "clicking a folder entry opens its exact directory");
                Require(Descendants(panel).OfType<MemoPreview>().ElementAt(5).Text == path, "a blank folder title uses the full path");
                Expect<DirectoryNotFoundException>(() => (opened! with { Address = path + ".missing" }).Resolve());
                string legacyFile = Path.Combine(directory, "原有文件.txt");
                File.WriteAllText(legacyFile, "保留原文件");
                ClickRowAction(panel, "编辑文件", 5);
                ContentInput(panel).Text = legacyFile;
                Click(panel, "保存");
                Require(saved[5].Text == path && Descendants(panel).OfType<Label>().Any(label => label.Text == "请选择文件夹。"),
                    "a folder entry rejects a file without replacing the saved path");
                Click(panel, "取消");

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
                var typeLabels = Descendants(panel).OfType<EntryTypeLabel>().ToArray();
                Require(typeLabels.Select(label => label.Icon).SequenceEqual(
                    [ActionIcon.Link, ActionIcon.Terminal, ActionIcon.Window, ActionIcon.Checkbox, ActionIcon.Bulb, ActionIcon.Folder, ActionIcon.Note]),
                    "each type has its own icon and reopening a task clears its checkmark");
                Require(typeLabels.All(label => label.Text.Length == 0 && !string.IsNullOrWhiteSpace(label.AccessibleName)),
                    "row type indicators use icons with accessible names and no visible text");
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
                        == (kind == MemoKind.Software), "only software offers a file picker");
                    Require(Descendants(panel).OfType<ActionButton>().Any(button => button.Text == "选择文件夹" && button.Visible)
                        == (kind == MemoKind.File), "only folder entries offer a folder picker");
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
        }

        DesktopPanel Open()
        {
            var panel = new DesktopPanel(saved, updated => saved = updated, pending, draft => pending = draft,
                preferences, updated => preferences = updated, text =>
                {
                    if (denyClipboard)
                        throw new System.Runtime.InteropServices.ExternalException("test clipboard unavailable");
                    copied = text;
                }, target => opened = target, entry => { startedScript = entry; return Task.FromResult<int?>(0); });
            host.Controls.Add(panel);
            panel.Show();
            panel.UpdateWorkspace(panel.Workspace with { DisplaySize = host.ClientSize, WorkArea = host.ClientRectangle, Dpi = panel.DeviceDpi });
            Application.DoEvents();
            return panel;
        }
    }

    private static double Contrast(Color first, Color second)
    {
        double a = Luminance(first);
        double b = Luminance(second);
        return (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);

        static double Luminance(Color color) =>
            0.2126 * Linear(color.R) + 0.7152 * Linear(color.G) + 0.0722 * Linear(color.B);

        static double Linear(byte value)
        {
            double channel = value / 255.0;
            return channel <= 0.04045 ? channel / 12.92 : Math.Pow((channel + 0.055) / 1.055, 2.4);
        }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern nint SendMessage(nint window, uint message, nint wParam, nint lParam);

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
        ActionIcon[] expected = [ActionIcon.Read, ActionIcon.Edit, ActionIcon.Copy, ActionIcon.Palette,
            ActionIcon.Bold, ActionIcon.Star, ActionIcon.Trash];
        if (trigger.Tag is Memo { Kind: MemoKind.Tip })
            expected = expected.Where(icon => icon != ActionIcon.Copy).ToArray();
        Require(trigger.Text == "收起条目操作" && actions.Visible &&
            options.Select(button => button.Icon).SequenceEqual(expected), "the selected row expands its available actions");
        Require(options.All(button => button.AccessibleName == button.Text && button.Left == options[0].Left) &&
            options.Zip(options.Skip(1)).All(pair => pair.First.Bottom <= pair.Second.Top),
            "row actions have accessible names and stack vertically");
        Require(actions.Left >= trigger.Parent!.Parent!.Right && Descendants(root).OfType<MemoPreview>().SequenceEqual(rows),
            "expand outside the list without recreating it");
        return options;
    }
}
