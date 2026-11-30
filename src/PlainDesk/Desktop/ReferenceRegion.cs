namespace PlainDesk;

internal sealed class ReferenceRegion : UserControl
{
    private readonly Func<Memo, Action<EntryActionResult>, EntryActionResult> activate;
    private readonly Action<Guid[]>? saveOpenFolders;
    private readonly ListBox items = new();
    private readonly Label title = new();
    private readonly Label status = new();
    private readonly Panel tipPanel = new() { Dock = DockStyle.Fill, Visible = false };
    private MemoEditor? tipText;
    private readonly FlowLayoutPanel extensionArea = new();
    private readonly System.Windows.Forms.Timer feedback = new() { Interval = 1600 };
    private int activation;
    private Guid? scriptFeedbackId;
    private Memo? readingTip;
    private ExtensionManifest[] extensions = [];
    private Memo[] sourceNotes = [];
    private Guid[]? favorites;
    private Guid[]? openFolders;
    private EntryFolders folders = new([]);

    private sealed record Entry(EntryListRow Row)
    {
        public Memo Memo => Row.Memo;

        public override string ToString()
        {
            if (Row.FolderTitle is string title)
                return $"{(Row.Expanded ? "▾" : "▸")} {title}";
            string label = Memo.ListLabel();
            return Row.IsMember ? $"    {label}" : label;
        }
    }

    public ReferenceRegion(Action<string> copy, Action<Guid>? toggleTodo = null, Action<LauncherTarget>? open = null,
        Func<Guid, Memo?>? readScript = null, Action<Memo>? reviewScript = null, Func<Memo, Task<int?>>? runScript = null,
        Action<Guid[]>? saveOpenFolders = null)
    {
        this.saveOpenFolders = saveOpenFolders;
        activate = (entry, finished) => EntryActions.Activate(entry, copy, open ?? LauncherTarget.Open, toggleTodo,
            runScript, readScript, reviewScript, finished);
        DoubleBuffered = true;
        BackColor = DesktopTheme.Surface;
        ForeColor = DesktopTheme.Text;
        Padding = new Padding(12);
        AccessibleName = "常用条目区域";
        title.Text = "常用条目";
        title.Dock = DockStyle.Top;
        title.Height = 32;
        title.TextAlign = ContentAlignment.MiddleLeft;
        title.AutoEllipsis = true;
        title.UseMnemonic = false;
        status.TextAlign = ContentAlignment.MiddleLeft;
        status.Dock = DockStyle.Bottom;
        status.Height = 30;
        items.Dock = DockStyle.Fill;
        items.IntegralHeight = false;
        items.BorderStyle = BorderStyle.None;
        items.BackColor = BackColor;
        items.ForeColor = ForeColor;
        items.AccessibleName = "常用条目";
        items.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left && items.IndexFromPoint(e.Location) != ListBox.NoMatches)
                ActivateSelected();
        };
        items.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter || (e.KeyCode == Keys.Space && items.SelectedItem is Entry { Memo.Kind: MemoKind.Folder }))
            {
                e.SuppressKeyPress = true;
                ActivateSelected();
            }
        };
        var closeTip = new ActionButton("返回常用条目", ActionIcon.Cancel, primary: false, radius: 7,
            focusStroke: 1, iconSize: 14, iconGap: 6) { Dock = DockStyle.Bottom, Height = 36 };
        closeTip.Click += (_, _) => CloseTip(restoreFocus: true);
        tipPanel.Controls.Add(closeTip);
        feedback.Tick += (_, _) =>
        {
            feedback.Stop();
            ResetFeedback();
        };
        extensionArea.Dock = DockStyle.Bottom;
        extensionArea.FlowDirection = FlowDirection.TopDown;
        extensionArea.WrapContents = false;
        extensionArea.AutoScroll = true;
        extensionArea.Visible = false;
        extensionArea.AccessibleName = "扩展文字区域";
        Resize += (_, _) => ArrangeExtensions();
        Controls.AddRange([items, tipPanel, extensionArea, status, title]);
        ResetFeedback();
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var parameters = base.CreateParams;
            parameters.ExStyle |= WindowsDesktop.CompositedStyle;
            return parameters;
        }
    }

    public void ShowExtensions(ExtensionManifest[] active)
    {
        if (extensions.SequenceEqual(active))
            return;

        extensions = active;
        extensionArea.SuspendLayout();
        while (extensionArea.Controls.Count > 0)
            extensionArea.Controls[0].Dispose();
        foreach (ExtensionManifest extension in active)
        {
            var region = new Panel { Height = 120, Margin = new Padding(0, 6, 0, 8) };
            var heading = new Label { Text = extension.Title, Dock = DockStyle.Top, Height = 26, ForeColor = DesktopTheme.Accent };
            var content = new TextBox { Text = extension.Text.ReplaceLineEndings("\r\n"),
                ReadOnly = true, Multiline = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill,
                BorderStyle = BorderStyle.None, BackColor = DesktopTheme.Background, ForeColor = DesktopTheme.Text,
                AccessibleName = extension.Title };
            region.Controls.AddRange([content, heading]);
            extensionArea.Controls.Add(region);
        }
        extensionArea.Visible = active.Length != 0;
        ArrangeExtensions();
        extensionArea.ResumeLayout();
    }

    private void ArrangeExtensions()
    {
        extensionArea.Height = Math.Min(extensions.Length * 134, Math.Max(0, ClientSize.Height / 2));
        foreach (Control region in extensionArea.Controls)
            region.Width = Math.Max(1, ClientSize.Width - Padding.Horizontal - SystemInformation.VerticalScrollBarWidth);
    }

    public void ShowMemos(Memo[] notes, Guid[]? favorites, Guid[]? opened = null)
    {
        if (sourceNotes == notes && this.favorites == favorites && openFolders == opened)
            return;
        if (sourceNotes != notes)
        {
            sourceNotes = notes;
            folders = new EntryFolders(notes);
        }
        this.favorites = favorites;
        openFolders = opened;
        UpdateRows();
    }

    private void UpdateRows()
    {
        EntryListRow[] updated = folders.List(openFolders, favorites, onlyFavorites: true);
        if (items.Items.Cast<Entry>().Select(item => item.Row).SequenceEqual(updated))
            return;
        Guid? focused = (items.SelectedItem as Entry)?.Memo.Id;
        int top = items.TopIndex;
        items.BeginUpdate();
        try
        {
            items.Items.Clear();
            items.Items.AddRange(updated.Select(row => new Entry(row)).ToArray());
            items.SelectedIndex = Array.FindIndex(updated, row => row.Memo.Id == focused);
            if (items.Items.Count > 0)
                items.TopIndex = Math.Clamp(top, 0, items.Items.Count - 1);
        }
        finally
        {
            items.EndUpdate();
        }
        if (readingTip is Memo current)
        {
            Memo? updatedTip = updated.FirstOrDefault(row => row.Memo.Id == current.Id && row.Memo.Kind == MemoKind.Tip).Memo;
            if (updatedTip is null)
                CloseTip(restoreFocus: tipPanel.ContainsFocus);
            else if (updatedTip != current)
                ShowTip(updatedTip);
        }
        if (scriptFeedbackId is Guid id && !updated.Any(row => row.Memo.Id == id && row.Memo.Kind == MemoKind.Script))
        {
            scriptFeedbackId = null;
            activation++;
        }
        if (scriptFeedbackId is null)
            ResetFeedback();
    }

    private void ResetFeedback()
    {
        status.ForeColor = DesktopTheme.Muted;
        status.AccessibleName = null;
        status.Text = items.Items.Count == 0 ? "右击条目，将它加入常用。" : string.Empty;
    }

    private void ActivateSelected()
    {
        if (items.SelectedItem is not Entry item)
            return;
        if (item.Memo.Kind == MemoKind.Folder)
        {
            Guid id = item.Memo.Id;
            Guid[] opened = openFolders ?? [];
            Guid[] next = item.Row.Expanded ? opened.Where(folder => folder != id).ToArray() : [.. opened, id];
            try
            {
                saveOpenFolders?.Invoke(next);
                openFolders = next;
                UpdateRows();
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                SetFeedback(new("无法保存文件夹状态。", false));
            }
            return;
        }
        int current = ++activation;
        scriptFeedbackId = item.Memo.Kind == MemoKind.Script ? item.Memo.Id : null;
        if (item.Memo.Kind == MemoKind.Tip)
        {
            feedback.Stop();
            ResetFeedback();
            ShowTip(item.Memo);
            tipText?.Focus();
            return;
        }
        EntryActionResult result = activate(item.Memo, EntryActions.PostScriptFeedback(this, finished =>
        {
            if (activation == current)
                SetFeedback(finished);
        }));
        SetFeedback(result);
    }

    private void ShowTip(Memo tip)
    {
        if (tipText is null)
        {
            tipText = new MemoEditor { ReadOnly = true, AcceptsTab = false, AccessibleName = "贴士正文" };
            tipPanel.Controls.Add(tipText);
            tipText.BringToFront();
        }
        readingTip = tip;
        title.Text = string.IsNullOrWhiteSpace(tip.Title) ? "生活贴士" : tip.Title;
        tipText.Text = tip.Text;
        tipText.SelectionStart = 0;
        items.Hide();
        tipPanel.Show();
    }

    private void CloseTip(bool restoreFocus)
    {
        readingTip = null;
        title.Text = "常用条目";
        tipPanel.Hide();
        tipText?.Dispose();
        tipText = null;
        items.Show();
        if (restoreFocus)
            items.Focus();
    }

    protected override bool ProcessCmdKey(ref Message message, Keys keyData)
    {
        if (keyData == Keys.Escape && readingTip is not null)
        {
            CloseTip(restoreFocus: true);
            return true;
        }
        return base.ProcessCmdKey(ref message, keyData);
    }

    private void SetFeedback(EntryActionResult result)
    {
        status.ForeColor = result.Pending ? DesktopTheme.Accent : result.Success ? DesktopTheme.Success : DesktopTheme.Warning;
        status.AccessibleName = result.Copied ? result.Message : null;
        status.Text = result.DisplayText;
        feedback.Stop();
        if (scriptFeedbackId is null)
            feedback.Start();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            feedback.Dispose();
        base.Dispose(disposing);
    }
}
