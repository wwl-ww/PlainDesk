namespace PlainDesk;

internal sealed class MemoEditor : RichTextBox
{
    private const int PasteMessage = 0x0302;
    private bool applyingDisplayOptions;

    public MemoEditor()
    {
        Multiline = true;
        AcceptsTab = true;
        DetectUrls = false;
        ScrollBars = RichTextBoxScrollBars.Vertical;
        WordWrap = true;
        MaxLength = int.MaxValue;
        AccessibleName = "备忘正文";
        BackColor = DesktopTheme.Surface;
        ForeColor = DesktopTheme.Text;
        BorderStyle = BorderStyle.None;
        Dock = DockStyle.Fill;
    }

    protected override void WndProc(ref Message message)
    {
        if (message.Msg == PasteMessage)
        {
            PastePlainText();
            return;
        }
        base.WndProc(ref message);
    }

    protected override bool ProcessCmdKey(ref Message message, Keys keyData)
    {
        if (keyData == (Keys.Control | Keys.V) || keyData == (Keys.Shift | Keys.Insert))
        {
            PastePlainText();
            return true;
        }
        return base.ProcessCmdKey(ref message, keyData);
    }

    private void PastePlainText()
    {
        if (!ReadOnly)
            Paste(DataFormats.GetFormat(DataFormats.UnicodeText));
    }

    protected override void OnTextChanged(EventArgs e)
    {
        if (!applyingDisplayOptions)
            base.OnTextChanged(e);
    }

    public void ApplyDisplayOptions(bool wrap, int tabWidth)
    {
        string text = Text;
        int start = SelectionStart;
        int length = SelectionLength;
        applyingDisplayOptions = true;
        try
        {
            WordWrap = wrap;
            ScrollBars = wrap ? RichTextBoxScrollBars.Vertical : RichTextBoxScrollBars.Both;
            if (Text != text)
                Text = text;
            int space = Math.Max(1, TextRenderer.MeasureText(new string(' ', tabWidth), Font, Size.Empty,
                TextFormatFlags.NoPadding | TextFormatFlags.SingleLine).Width);
            SelectAll();
            SelectionTabs = Enumerable.Range(1, 32).Select(index => index * space).ToArray();
            Select(start, length);
        }
        finally
        {
            applyingDisplayOptions = false;
        }
    }
}
