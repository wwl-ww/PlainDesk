namespace PlainDesk;

internal sealed class QuickMemoPanel : Form
{
    private readonly Action<string> copy;
    private readonly Action<nint> restoreFocus;
    private readonly TextBox search = new();
    private readonly ListBox results = new();
    private readonly Label feedback = new();
    private readonly Button accept;
    private readonly Button mode = new();
    private readonly Action<LauncherTarget> launch;
    private readonly Action<Guid>? toggleTodo;
    private Memo[] memos = [];
    private LauncherTarget[] targets = [];
    private bool launching;
    private nint previousWindow;

    private sealed record Result(Memo Memo)
    {
        public override string ToString() => Memo.ListLabel();
    }

    public QuickMemoPanel(Action<string> copy, Action<nint>? restoreFocus = null,
        Action<LauncherTarget>? launch = null, Action<QuickMemoPanel>? configure = null, Action<Guid>? toggleTodo = null)
    {
        this.copy = copy;
        this.restoreFocus = restoreFocus ?? WindowFocus.Restore;
        this.launch = launch ?? LauncherTarget.Open;
        this.toggleTodo = toggleTodo;
        Text = "PlainDesk 浮动面板";
        AccessibleName = Text;
        ClientSize = new Size(580, 360);
        StartPosition = FormStartPosition.Manual;
        FormBorderStyle = FormBorderStyle.FixedToolWindow;
        ShowInTaskbar = false;
        TopMost = true;
        BackColor = DesktopTheme.Background;
        ForeColor = DesktopTheme.Text;
        Padding = new Padding(14);

        search.Dock = DockStyle.Top;
        search.PlaceholderText = "搜索标题、内容或类型";
        search.AccessibleName = "搜索条目";
        search.BackColor = DesktopTheme.Surface;
        search.ForeColor = DesktopTheme.Text;
        search.TextChanged += (_, _) => UpdateResults();

        results.Dock = DockStyle.Fill;
        results.IntegralHeight = false;
        results.BorderStyle = BorderStyle.None;
        results.BackColor = DesktopTheme.Surface;
        results.ForeColor = DesktopTheme.Text;
        results.AccessibleName = "匹配的条目";
        results.DoubleClick += (_, _) => AcceptSelection();

        accept = new Button { Text = "复制并收起", AutoSize = true, Dock = DockStyle.Right,
            BackColor = DesktopTheme.Accent, ForeColor = DesktopTheme.AccentInk, FlatStyle = FlatStyle.Flat };
        accept.Click += (_, _) => AcceptSelection();
        results.SelectedIndexChanged += (_, _) => UpdateAccept();
        var footer = new Panel { Dock = DockStyle.Bottom, Height = 38 };
        feedback.Dock = DockStyle.Fill;
        feedback.TextAlign = ContentAlignment.MiddleLeft;
        feedback.ForeColor = DesktopTheme.Muted;
        footer.Controls.AddRange([feedback, accept]);
        mode.Text = "切到启动器（F2）";
        mode.AutoSize = true;
        mode.Click += (_, _) => SetLauncherMode(!launching);
        var modes = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 34 };
        modes.Controls.Add(mode);
        if (configure is not null)
        {
            var manage = new Button { Text = "管理启动项", AutoSize = true };
            manage.Click += (_, _) => configure(this);
            modes.Controls.Add(manage);
        }
        Controls.AddRange([results, footer, search, modes]);
    }

    public void Present(Memo[] notes, nint previous)
    {
        previousWindow = previous;
        search.Clear();
        SetLauncherMode(false);
        SyncNotes(notes);
        Rectangle work = previous != 0 ? Screen.FromHandle(previous).WorkingArea : Screen.FromPoint(Cursor.Position).WorkingArea;
        Location = new Point(work.Left + Math.Max(0, (work.Width - Width) / 2),
            work.Top + Math.Max(0, (work.Height - Height) / 4));
        Show();
        Activate();
        search.Focus();
    }

    public void SyncNotes(Memo[] notes)
    {
        memos = notes;
        UpdateResults();
    }

    public void SyncLauncherTargets(LauncherTarget[] updated)
    {
        targets = updated;
        if (launching)
            UpdateResults();
    }

    internal void SetLauncherMode(bool enabled)
    {
        launching = enabled;
        search.PlaceholderText = enabled ? "搜索应用、文件夹和网址" : "搜索标题、内容或类型";
        search.AccessibleName = enabled ? "搜索启动项" : "搜索条目";
        mode.Text = enabled ? "切到条目（F2）" : "切到启动器（F2）";
        results.AccessibleName = enabled ? "匹配的启动项" : "匹配的条目";
        UpdateResults();
        search.Focus();
    }

    public void Dismiss()
    {
        Hide();
        restoreFocus(previousWindow);
    }

    internal static IEnumerable<Memo> FindMatches(Memo[] notes, string text)
    {
        string query = text.Trim();
        return notes.Where(note => note.Matches(query));
    }

    private void UpdateResults()
    {
        string query = search.Text.Trim();
        object[] matches = launching
            ? targets.Where(target => target.Title.Contains(query, StringComparison.OrdinalIgnoreCase)
                || target.Address.Contains(query, StringComparison.OrdinalIgnoreCase)).ToArray()
            : FindMatches(memos, search.Text).Select(note => new Result(note)).ToArray();
        results.BeginUpdate();
        results.Items.Clear();
        results.Items.AddRange(matches);
        if (matches.Length > 0)
            results.SelectedIndex = 0;
        results.EndUpdate();
        feedback.Text = matches.Length > 0 ? string.Empty : launching
            ? (targets.Length == 0 ? "通过「管理启动项」添加目标。" : "没有匹配的启动项。")
            : "没有匹配的条目";
        UpdateAccept();
    }

    private void UpdateAccept()
    {
        accept.Enabled = results.SelectedItem is not null;
        accept.Text = results.SelectedItem is Result selection ? selection.Memo.ActionLabel() : launching ? "打开" : "选择条目";
    }

    internal void AcceptSelection()
    {
        if (results.SelectedItem is LauncherTarget target)
        {
            try
            {
                launch(target);
                Hide();
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or FormatException
                or ArgumentException or System.ComponentModel.Win32Exception)
            {
                feedback.Text = $"无法打开「{target.Title}」。{error.Message}";
            }
            return;
        }
        if (results.SelectedItem is not Result selection)
            return;
        EntryActionResult result = EntryActions.Activate(selection.Memo, copy, launch, toggleTodo);
        if (!result.Success)
            feedback.Text = result.Message;
        else if (selection.Memo.Kind == MemoKind.Script || selection.Memo.GetLauncherTarget() is not null)
            Hide();
        else
            Dismiss();
    }

    protected override bool ProcessCmdKey(ref Message message, Keys keyData)
    {
        switch (keyData)
        {
            case Keys.Escape:
                Dismiss();
                return true;
            case Keys.Enter:
                AcceptSelection();
                return true;
            case Keys.F2:
                SetLauncherMode(!launching);
                return true;
            case Keys.Up:
            case Keys.Down:
                if (search.Focused && results.Items.Count > 0)
                {
                    int offset = keyData == Keys.Up ? -1 : 1;
                    results.SelectedIndex = Math.Clamp(results.SelectedIndex + offset, 0, results.Items.Count - 1);
                    return true;
                }
                break;
        }
        return base.ProcessCmdKey(ref message, keyData);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            Dismiss();
        }
        base.OnFormClosing(e);
    }
}
