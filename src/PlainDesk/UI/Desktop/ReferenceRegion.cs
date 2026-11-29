using System.Runtime.InteropServices;

namespace PlainDesk;

internal sealed class ReferenceRegion : UserControl
{
    private readonly Action<string> copy;
    private readonly ListBox items = new();
    private readonly Label title = new();
    private readonly Label status = new();
    private readonly System.Windows.Forms.Timer feedback = new() { Interval = 1600 };
    private sealed record Entry(Memo Memo)
    {
        public override string ToString() => Memo.Text.Split(['\r', '\n'], 2)[0];
    }

    public ReferenceRegion(Action<string> copy)
    {
        this.copy = copy;
        BackColor = DesktopTheme.Surface;
        ForeColor = DesktopTheme.Text;
        Padding = new Padding(12);
        AccessibleName = "常用备忘区域";
        title.Text = "常用备忘";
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
        items.AccessibleName = "常用备忘";
        items.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left && items.IndexFromPoint(e.Location) != ListBox.NoMatches)
                CopySelected();
        };
        items.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                CopySelected();
            }
        };
        feedback.Tick += (_, _) =>
        {
            feedback.Stop();
            ResetFeedback();
        };
        Controls.AddRange([items, status, title]);
    }

    public void ShowMemos(IEnumerable<Memo> notes, Guid[]? favorites)
    {
        var selected = favorites?.ToHashSet() ?? [];
        var updated = notes.Where(note => selected.Contains(note.Id)).ToArray();
        if (items.Items.Cast<Entry>().Select(item => item.Memo).SequenceEqual(updated))
        {
            if (!feedback.Enabled)
                ResetFeedback();
            return;
        }
        Guid? focused = (items.SelectedItem as Entry)?.Memo.Id;
        items.BeginUpdate();
        items.Items.Clear();
        items.Items.AddRange(updated.Select(note => new Entry(note)).ToArray());
        items.SelectedIndex = Array.FindIndex(updated, note => note.Id == focused);
        items.EndUpdate();
        ResetFeedback();
    }

    private void ResetFeedback()
    {
        status.ForeColor = DesktopTheme.Muted;
        status.Text = items.Items.Count == 0 ? "右击备忘，将它加入常用。" : string.Empty;
    }

    private void CopySelected()
    {
        if (items.SelectedItem is not Entry item)
            return;
        try
        {
            copy(item.Memo.Text);
            status.ForeColor = DesktopTheme.Success;
            status.Text = "已复制";
        }
        catch (ExternalException)
        {
            status.ForeColor = DesktopTheme.Warning;
            status.Text = "复制失败";
        }
        feedback.Stop();
        feedback.Start();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            feedback.Dispose();
        base.Dispose(disposing);
    }
}
