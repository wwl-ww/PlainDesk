namespace PlainDesk;

internal sealed class ReferenceRegion : UserControl
{
    private readonly Func<Memo, Action<EntryActionResult>, EntryActionResult> activate;
    private readonly ListBox items = new();
    private readonly Label title = new();
    private readonly Label status = new();
    private readonly FlowLayoutPanel extensionArea = new();
    private readonly System.Windows.Forms.Timer feedback = new() { Interval = 1600 };
    private int activation;
    private Guid? scriptFeedbackId;
    private ExtensionManifest[] extensions = [];
    private sealed record Entry(Memo Memo)
    {
        public override string ToString() => Memo.ListLabel();
    }

    public ReferenceRegion(Action<string> copy, Action<Guid>? toggleTodo = null, Action<LauncherTarget>? open = null,
        Func<Guid, Memo?>? readScript = null, Action<Memo>? reviewScript = null, Func<Memo, Task<int?>>? runScript = null)
    {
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
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                ActivateSelected();
            }
        };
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
        Controls.AddRange([items, extensionArea, status, title]);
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

    public void ShowMemos(IEnumerable<Memo> notes, Guid[]? favorites)
    {
        var selected = favorites?.ToHashSet() ?? [];
        var updated = notes.Where(note => selected.Contains(note.Id)).ToArray();
        if (items.Items.Cast<Entry>().Select(item => item.Memo).SequenceEqual(updated))
        {
            if (scriptFeedbackId is null && !feedback.Enabled)
                ResetFeedback();
            return;
        }
        Guid? focused = (items.SelectedItem as Entry)?.Memo.Id;
        items.BeginUpdate();
        items.Items.Clear();
        items.Items.AddRange(updated.Select(note => new Entry(note)).ToArray());
        items.SelectedIndex = Array.FindIndex(updated, note => note.Id == focused);
        items.EndUpdate();
        if (scriptFeedbackId is Guid id && !updated.Any(note => note.Id == id && note.Kind == MemoKind.Script))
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
        int current = ++activation;
        scriptFeedbackId = item.Memo.Kind == MemoKind.Script ? item.Memo.Id : null;
        EntryActionResult result = activate(item.Memo, EntryActions.PostScriptFeedback(this, finished =>
        {
            if (activation == current)
                SetFeedback(finished);
        }));
        SetFeedback(result);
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
