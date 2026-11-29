using System.Runtime.InteropServices;

namespace PlainDesk;

internal sealed class QuickMemoPanel : Form
{
    private readonly Action<string> copy;
    private readonly Action<nint> restoreFocus;
    private readonly TextBox search = new();
    private readonly ListBox results = new();
    private readonly Label feedback = new();
    private Memo[] memos = [];
    private nint previousWindow;

    private sealed record Result(Memo Memo)
    {
        public override string ToString()
        {
            string first = Memo.Text.Split(['\r', '\n'], 2)[0];
            return first.Length == 0 ? "（首行空白）" : first;
        }
    }

    public QuickMemoPanel(Action<string> copy, Action<nint>? restoreFocus = null)
    {
        this.copy = copy;
        this.restoreFocus = restoreFocus ?? WindowFocus.Restore;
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
        search.PlaceholderText = "搜索完整备忘";
        search.AccessibleName = "搜索备忘";
        search.BackColor = DesktopTheme.Surface;
        search.ForeColor = DesktopTheme.Text;
        search.TextChanged += (_, _) => UpdateResults();

        results.Dock = DockStyle.Fill;
        results.IntegralHeight = false;
        results.BorderStyle = BorderStyle.None;
        results.BackColor = DesktopTheme.Surface;
        results.ForeColor = DesktopTheme.Text;
        results.AccessibleName = "匹配的备忘";
        results.DoubleClick += (_, _) => AcceptSelection();

        var accept = new Button { Text = "复制并收起", AutoSize = true, Dock = DockStyle.Right,
            BackColor = DesktopTheme.Accent, ForeColor = DesktopTheme.AccentInk, FlatStyle = FlatStyle.Flat };
        accept.Click += (_, _) => AcceptSelection();
        var footer = new Panel { Dock = DockStyle.Bottom, Height = 38 };
        feedback.Dock = DockStyle.Fill;
        feedback.TextAlign = ContentAlignment.MiddleLeft;
        feedback.ForeColor = DesktopTheme.Muted;
        footer.Controls.AddRange([feedback, accept]);
        Controls.AddRange([results, footer, search]);
    }

    public void Present(Memo[] notes, nint previous)
    {
        previousWindow = previous;
        search.Clear();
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

    public void Dismiss()
    {
        Hide();
        restoreFocus(previousWindow);
    }

    internal static IEnumerable<Memo> FindMatches(Memo[] notes, string text)
    {
        string query = text.Trim();
        return notes.Where(note => query.Length == 0 || note.Text.Contains(query, StringComparison.OrdinalIgnoreCase));
    }

    private void UpdateResults()
    {
        Result[] matches = FindMatches(memos, search.Text).Select(note => new Result(note)).ToArray();
        results.BeginUpdate();
        results.Items.Clear();
        results.Items.AddRange(matches);
        if (matches.Length > 0)
            results.SelectedIndex = 0;
        results.EndUpdate();
        feedback.Text = matches.Length == 0 ? "没有匹配的备忘" : string.Empty;
    }

    internal void AcceptSelection()
    {
        if (results.SelectedItem is not Result selection)
            return;
        try
        {
            copy(selection.Memo.Text);
            Dismiss();
        }
        catch (ExternalException)
        {
            feedback.Text = "剪贴板暂时不可用，请重试。";
        }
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
