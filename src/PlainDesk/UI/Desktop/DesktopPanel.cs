using System.Windows.Forms.Automation;
using static PlainDesk.DesktopTheme;

namespace PlainDesk;

internal sealed partial class DesktopPanel : Form
{
    private enum View { Notes, Editor, Reader, Order }

    private const int PrimaryActionWidth = 88;
    private const int SecondaryActionWidth = 76;
    private const int HeaderActionGap = 8;
    private const int HeaderActionsWidth = PrimaryActionWidth + SecondaryActionWidth + HeaderActionGap;
    private const int HeaderStatusWidth = 135;

    private readonly Font headingFont = CreateMonoFont(14f, FontStyle.Bold);
    private readonly Font interfaceFont = new("Microsoft YaHei UI", 10f);
    private Font memoFont;
    private Font readingFont;
    private readonly Panel header = new();
    private readonly Panel body = new();
    private readonly Label rule = new();
    private readonly Label status = new();
    private readonly System.Windows.Forms.Timer statusTimer = new() { Interval = 1500 };
    private readonly System.Windows.Forms.Timer draftTimer = new() { Interval = 300 };
    private readonly System.Windows.Forms.Timer copyTimer = new() { Interval = 1600 };
    private readonly Panel toolbar = new();
    private readonly Label searchLabel = new();
    private readonly TextBox search = new();
    private readonly ReferenceRegion reference;
    private readonly Dictionary<Guid, Control> rows = new();
    private readonly Dictionary<Guid, Label> copyLabels = new();
    private readonly Func<Memo[], Memo[]> save;
    private readonly Action<MemoDraft?> saveDraft;
    private readonly Action<DesktopPreferences> savePreferences;
    private readonly Action<string> writeClipboard;
    private Memo[] notes;
    private DesktopPreferences preferences;
    private MemoDraft? draft;
    private bool draftDirty;
    private (Memo Note, int Index)? deleted;
    private Guid? copiedId;
    private bool copySucceeded;
    private View view;
    private Guid? openId;
    private MemoEditor? editor;
    private ActionButton? primaryAction;
    private Rectangle workArea;
    private bool referenceOnOtherDisplay;
    private ExtensionManifest[] extensions = [];
    private int dpi = 96;

    public DesktopPanel(Memo[] notes, Func<Memo[], Memo[]> save, MemoDraft? recoveredDraft, Action<MemoDraft?> saveDraft,
        DesktopPreferences preferences, Action<DesktopPreferences> savePreferences, Action<string>? writeClipboard = null)
    {
        this.notes = notes;
        this.save = save;
        this.saveDraft = saveDraft;
        this.savePreferences = savePreferences;
        this.writeClipboard = writeClipboard ?? WriteClipboard;
        reference = new ReferenceRegion(this.writeClipboard) { Visible = false };
        this.preferences = preferences;
        memoFont = CreateMonoFont(preferences.TextSize / 10f);
        readingFont = new Font("Microsoft YaHei UI", preferences.TextSize / 10f);

        if (recoveredDraft is { Text: not null })
        {
            Memo? saved = notes.FirstOrDefault(note => note.Id == (recoveredDraft.MemoId ?? recoveredDraft.NewMemoId));
            if (saved is not null && Normalize(saved.Text) == Normalize(recoveredDraft.Text))
            {
                draftDirty = true;
            }
            else
            {
                bool editedExternally = saved is not null && recoveredDraft.OriginalText is not null
                    && Normalize(saved.Text) != Normalize(recoveredDraft.OriginalText);
                openId = editedExternally ? null : notes.FirstOrDefault(note => note.Id == recoveredDraft.MemoId)?.Id;
                draft = recoveredDraft with { MemoId = openId, NewMemoId = saved is null ? recoveredDraft.NewMemoId : null };
                view = View.Editor;
            }
        }

        Text = "PlainDesk";
        AccessibleName = "PlainDesk 桌面";
        ShowInTaskbar = false;
        TopLevel = false;
        FormBorderStyle = FormBorderStyle.None;
        AutoScaleMode = AutoScaleMode.None;
        BackColor = Background;
        ForeColor = DesktopTheme.Text;
        Font = interfaceFont;

        status.AutoEllipsis = true;
        status.ForeColor = Accent;
        status.TextAlign = ContentAlignment.MiddleLeft;
        status.AccessibleRole = AccessibleRole.StatusBar;
        status.LiveSetting = AutomationLiveSetting.Polite;
        rule.BackColor = Divider;
        search.PlaceholderText = "搜索完整备忘";
        search.AccessibleName = "全文搜索";
        search.BackColor = Surface;
        search.ForeColor = DesktopTheme.Text;
        search.BorderStyle = BorderStyle.FixedSingle;
        search.TextChanged += (_, _) => Render();
        searchLabel.Text = "搜索";
        searchLabel.ForeColor = Muted;
        searchLabel.TextAlign = ContentAlignment.MiddleLeft;
        Controls.AddRange([header, rule, searchLabel, search, toolbar, body, status, reference]);
        body.Paint += PaintEditorSurface;
        statusTimer.Tick += (_, _) =>
        {
            statusTimer.Stop();
            status.Text = string.Empty;
        };
        draftTimer.Tick += (_, _) =>
        {
            draftTimer.Stop();
            FlushDraft();
        };
        copyTimer.Tick += (_, _) =>
        {
            copyTimer.Stop();
            if (copiedId is Guid id && copyLabels.TryGetValue(id, out Label? label))
                label.Text = string.Empty;
            copiedId = null;
        };
        if (draftDirty)
            draftTimer.Start();
    }

    protected override bool ShowWithoutActivation => true;

    public bool IsEditing => view is View.Editor or View.Reader;

    public void SyncExtensions(ExtensionManifest[] active)
    {
        if (extensions.SequenceEqual(active))
            return;
        extensions = active;
        if (!workArea.IsEmpty)
            Render(preserveScroll: true);
    }

    public void SetReferenceOnOtherDisplay(bool attached)
    {
        if (referenceOnOtherDisplay == attached)
            return;
        referenceOnOtherDisplay = attached;
        if (!workArea.IsEmpty)
            Render(preserveScroll: true);
    }

    public void RefreshMemos(Memo[] updated)
    {
        notes = updated;
        Render(preserveScroll: true);
    }

    public void Fit(Size displaySize, Rectangle workspace, int deviceDpi)
    {
        if (ClientSize == displaySize && workArea == workspace && dpi == deviceDpi)
            return;

        ClientSize = displaySize;
        workArea = workspace;
        dpi = deviceDpi;
        Render(preserveScroll: true);
    }

    public void ApplyPreferences(DesktopPreferences updated)
    {
        preferences = updated;
        if (Math.Abs(memoFont.Size - updated.TextSize / 10f) < 0.001f)
        {
            Render(preserveScroll: true);
            return;
        }
        using var previousMemoFont = memoFont;
        using var previousReadingFont = readingFont;
        memoFont = CreateMonoFont(updated.TextSize / 10f);
        readingFont = new Font("Microsoft YaHei UI", updated.TextSize / 10f);
        Render(preserveScroll: true);
    }

    private void Render(bool preserveScroll = false, Guid? revealId = null)
    {
        bool editorFocused = editor?.Focused == true;
        int caret = editor?.SelectionStart ?? 0;
        int selectionLength = editor?.SelectionLength ?? 0;
        int scroll = preserveScroll ? -body.AutoScrollPosition.Y : 0;
        editor = null;
        primaryAction = null;

        SuspendLayout();
        body.SuspendLayout();
        ClearControls(header);
        ClearControls(toolbar);
        ClearControls(body);
        rows.Clear();
        copyLabels.Clear();
        body.AutoScroll = false;
        body.AutoScrollMinSize = Size.Empty;
        body.Padding = Padding.Empty;

        var placement = referenceOnOtherDisplay ? ReferencePlacement.Hidden
            : (preferences.ReferenceDisplayId is not null || extensions.Length != 0) && preferences.Reference == ReferencePlacement.Hidden
                ? ReferencePlacement.Right : preferences.Reference;
        WorkspaceLayout arrangement = WorkspaceLayout.Arrange(workArea, dpi, preferences with { Reference = placement });
        reference.Visible = !arrangement.Reference.IsEmpty;
        if (!arrangement.Reference.IsEmpty)
        {
            reference.Bounds = arrangement.Reference;
            reference.ShowMemos(notes, preferences.Favorites);
            reference.ShowExtensions(extensions);
        }
        int width = arrangement.Notes.Width;
        int left = arrangement.Notes.Left;
        int headerTop = arrangement.Notes.Top;
        int headerHeight = D(48);
        int bodyTop = headerTop + headerHeight + D(14);
        search.Visible = view == View.Notes;
        searchLabel.Visible = view == View.Notes;
        toolbar.Visible = view is View.Editor or View.Notes;
        if (view == View.Notes)
        {
            searchLabel.SetBounds(left + D(3), bodyTop + D(4), D(47), search.PreferredHeight);
            search.SetBounds(left + D(50), bodyTop + D(4), width - D(deleted.HasValue ? 148 : 50), search.PreferredHeight);
            if (deleted.HasValue)
            {
                toolbar.SetBounds(left + width - D(90), bodyTop, D(90), D(34));
                AddToolbarButton("撤销删除", ActionIcon.Undo, 0, 90, UndoDelete);
            }
            bodyTop += D(43);
        }
        else if (view == View.Editor)
        {
            toolbar.SetBounds(left, bodyTop - D(2), width, D(68));
            BuildEditorToolbar(width);
            bodyTop += D(69);
        }
        int bodyLimit = Math.Max(D(38), arrangement.Notes.Bottom - bodyTop - D(29));
        bool statusInHeader = view != View.Editor && width >= D(650);
        int statusLeft = width - D(HeaderActionsWidth + HeaderStatusWidth + 12);

        header.SetBounds(left, headerTop, width, headerHeight);
        rule.SetBounds(left, header.Bottom + D(2), width, 1);
        BuildHeader(statusInHeader ? statusLeft - D(8) : width - D(HeaderActionsWidth + 12));

        int bodyHeight = view == View.Editor
            ? BuildEditor(bodyLimit)
            : view == View.Reader ? BuildReader(bodyLimit) : BuildNotes(width, bodyLimit);
        body.SetBounds(left, bodyTop, width, bodyHeight);
        status.TextAlign = statusInHeader ? ContentAlignment.MiddleRight : ContentAlignment.MiddleLeft;
        if (statusInHeader)
        {
            status.SetBounds(left + statusLeft, headerTop + D(12), D(HeaderStatusWidth), D(24));
            status.BringToFront();
        }
        else
        {
            status.SetBounds(left, bodyTop + bodyHeight + D(6), width, D(24));
        }

        body.ResumeLayout();
        ResumeLayout();

        if (body.AutoScroll)
        {
            body.AutoScrollPosition = new Point(0, scroll);
            if (revealId is Guid id && rows.TryGetValue(id, out Control? row))
                body.ScrollControlIntoView(row);
        }
        if (editorFocused && editor is not null)
        {
            editor.Select(caret, selectionLength);
            editor.Focus();
        }
    }

    private void BuildHeader(int captionWidth)
    {
        string mode = view switch
        {
            View.Order => "调整顺序",
            View.Editor => openId.HasValue ? "编辑备忘" : "新增备忘",
            View.Reader => "查看全文",
            _ => string.Empty
        };
        var title = new PromptCaption(mode, headingFont, interfaceFont, D(12));
        title.SetBounds(0, 0, captionWidth, header.Height);
        header.Controls.Add(title);

        switch (view)
        {
            case View.Notes:
                if (notes.Length > 1)
                    AddHeaderButton("排序", ActionIcon.Sort, () => ChangeView(View.Order));
                AddHeaderButton("新增", ActionIcon.Add, () => OpenEditor(null), primary: true);
                break;
            case View.Order:
                AddHeaderButton("完成", ActionIcon.Check, () => ChangeView(View.Notes), primary: true);
                break;
            case View.Editor:
                AddHeaderButton("取消", ActionIcon.Cancel, CancelEditor);
                AddHeaderButton("保存", ActionIcon.Check, SaveEditor, primary: true);
                break;
            case View.Reader:
                AddHeaderButton("复制", ActionIcon.Copy, CopySelection);
                AddHeaderButton("返回", ActionIcon.Cancel, ReturnToNotes, primary: true);
                break;
        }
    }

    private void AddHeaderButton(string text, ActionIcon icon, Action action, bool primary = false)
    {
        var button = MakeButton(text, icon, action, primary);
        int width = D(primary ? PrimaryActionWidth : SecondaryActionWidth);
        int right = primary ? header.Width : header.Width - D(PrimaryActionWidth + HeaderActionGap);
        button.SetBounds(right - width, (header.Height - D(38)) / 2, width, D(38));
        header.Controls.Add(button);
        if (primary)
            primaryAction = button;
    }

    private void AddToolbarButton(string text, ActionIcon icon, int left, int width, Action action, int top = 0)
    {
        var button = MakeButton(text, icon, action);
        button.SetBounds(D(left), D(top), D(width), D(32));
        toolbar.Controls.Add(button);
    }

    private ActionButton MakeButton(string text, ActionIcon icon, Action action, bool primary = false)
    {
        var button = new ActionButton(text, icon, primary, D(12), D(2), D(16), D(7));
        button.Click += (_, _) => action();
        return button;
    }

    private void ChangeView(View next)
    {
        bool preserveScroll = view is View.Notes or View.Order && next is View.Notes or View.Order;
        Guid? editedNote = next == View.Notes ? openId : null;
        view = next;
        SetStatus(string.Empty);
        Render(preserveScroll, editedNote);
        if (editedNote is Guid id)
            FocusMemo(id);
        else if (next != View.Editor)
            primaryAction?.Focus();
    }

    private void FocusMemo(Guid id)
    {
        if (rows.TryGetValue(id, out Control? row))
            row.Controls.OfType<MemoPreview>().First().Focus();
    }

    private bool TrySave(Memo[] updated)
    {
        try
        {
            notes = save(updated);
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Text.DecoderFallbackException)
        {
            SetStatus("保存失败。请检查备忘文件夹权限后重试。");
            return false;
        }
    }

    private void SetStatus(string message, bool transient = false)
    {
        statusTimer.Stop();
        status.ForeColor = transient ? Success : Warning;
        if (message.Length > 0 && status.Text == message)
            status.AccessibilityObject.RaiseLiveRegionChanged();
        else
            status.Text = message;
        if (transient)
            statusTimer.Start();
    }

    private int D(int value) => (value * dpi + 48) / 96;

    private static void ClearControls(Control parent)
    {
        while (parent.Controls.Count > 0)
            parent.Controls[0].Dispose();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !IsDisposed)
            FlushDraft();
        base.Dispose(disposing);
        if (disposing)
        {
            statusTimer.Dispose();
            draftTimer.Dispose();
            copyTimer.Dispose();
            headingFont.Dispose();
            interfaceFont.Dispose();
            memoFont.Dispose();
            readingFont.Dispose();
        }
    }
}
