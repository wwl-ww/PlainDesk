using System.Drawing.Drawing2D;
using System.Windows.Forms.Automation;
using static PlainDesk.DesktopTheme;

namespace PlainDesk;

internal sealed partial class DesktopPanel : DesktopSurfaceForm
{
    private enum View { Notes, Editor, Reader, Order }
    private View readerReturnView;

    private const int PrimaryActionWidth = 88;
    private const int SecondaryActionWidth = 76;
    private const int HeaderActionGap = 8;
    private const int HeaderActionsWidth = PrimaryActionWidth + SecondaryActionWidth + HeaderActionGap;
    private const int HeaderRowHeight = 48;
    private const int HeaderStatusWidth = 135;
    private const int HeaderIconSize = 38;
    private const int HeaderIconGap = 4;

    private readonly Font headingFont = CreateMonoFont(14f, FontStyle.Bold);
    private readonly Font interfaceFont = new("Microsoft YaHei UI", 10f);
    private Font memoFont;
    private Font readingFont;
    private Font boldMemoFont;
    private Font boldReadingFont;
    private readonly Panel header = new BufferedSection();
    private readonly Panel body = new BufferedSection();
    private readonly Label rule = new();
    private readonly Label status = new();
    private readonly System.Windows.Forms.Timer statusTimer = new() { Interval = 1500 };
    private readonly System.Windows.Forms.Timer draftTimer = new() { Interval = 300 };
    private readonly System.Windows.Forms.Timer rowFeedbackTimer = new() { Interval = 1600 };
    private readonly Panel toolbar = new BufferedSection();
    private readonly Panel searchField = new BufferedSection();
    private readonly TextBox search = new();
    private readonly ToolTip iconTips = new() { InitialDelay = 400 };
    private readonly ReferenceRegion reference;
    private readonly Dictionary<Guid, EntryRow> rows = new();
    private readonly Func<Memo[], Memo[]> save;
    private readonly Action<MemoDraft?> saveDraft;
    private readonly Action<DesktopPreferences> savePreferences;
    private readonly Action<string> writeClipboard;
    private readonly Action<LauncherTarget> openTarget;
    private readonly Func<Memo, Task<int?>>? runScript;
    private readonly Func<Guid, Memo?>? readScript;
    private Memo[] notes;
    private DesktopPreferences preferences;
    private MemoDraft? draft;
    private bool draftDirty;
    private Guid? feedbackId;
    private EntryActionResult rowFeedback;
    private View view;
    private Guid? openId;
    private TextBoxBase? editor;
    private TextBox? titleInput;
    private Label? contentCaption;
    private int editorToolbarDpi;
    private ActionButton? primaryAction;
    private ActionButton? searchButton;
    private bool searchExpanded;
    private Label? emptyNotes;
    private (View View, int Dpi, int Width, bool SearchExpanded, bool CanSort, bool ExistingEntry, string? PartitionTitle,
        bool IsCollection, string? BranchTitle)? headerLayout;
    private string? partitionTitle;
    private string? branchTitle;
    private readonly Action<Control, Point>? openBranches;
    private Padding? contentPadding;
    private bool isCollection;
    private (View View, int Dpi, int TextSize)? notesLayout;
    private Rectangle workArea;
    private bool referenceOnOtherDisplay;
    private ExtensionManifest[] extensions = [];
    private int dpi = 96;

    public DesktopPanel(Memo[] notes, Func<Memo[], Memo[]> save, MemoDraft? recoveredDraft, Action<MemoDraft?> saveDraft,
        DesktopPreferences preferences, Action<DesktopPreferences> savePreferences, Action<string>? writeClipboard = null,
        Action<LauncherTarget>? openTarget = null, Func<Memo, Task<int?>>? runScript = null, Func<Guid, Memo?>? readScript = null,
        Action<Control, Point>? openBranches = null)
    {
        this.notes = notes;
        this.save = save;
        this.saveDraft = saveDraft;
        this.savePreferences = savePreferences;
        this.writeClipboard = writeClipboard ?? WriteClipboard;
        this.openTarget = openTarget ?? LauncherTarget.Open;
        this.runScript = runScript;
        this.readScript = readScript;
        this.openBranches = openBranches;
        reference = new ReferenceRegion(this.writeClipboard, ToggleTodo, this.openTarget, readScript, ReviewScript, runScript,
            SaveReferenceFolders) { Visible = false };
        this.preferences = preferences;
        memoFont = CreateMonoFont(preferences.TextSize / 10f);
        readingFont = new Font("Microsoft YaHei UI", preferences.TextSize / 10f);
        boldMemoFont = CreateMonoFont(preferences.TextSize / 10f, FontStyle.Bold);
        boldReadingFont = new Font("Microsoft YaHei UI", preferences.TextSize / 10f, FontStyle.Bold);

        if (recoveredDraft is { Text: not null })
        {
            Memo? saved = notes.FirstOrDefault(note => note.Id == (recoveredDraft.MemoId ?? recoveredDraft.NewMemoId));
            string recoveredText = recoveredDraft.Kind == MemoKind.Folder ? recoveredDraft.FolderContent ?? string.Empty : recoveredDraft.Text;
            if (saved is not null && Normalize(saved.Text) == Normalize(recoveredText)
                && (recoveredDraft.Kind is null || recoveredDraft.Kind == saved.Kind)
                && (recoveredDraft.Title is null || recoveredDraft.Title.Trim() == (saved.Title ?? string.Empty))
                && (recoveredDraft.Shell is null || recoveredDraft.Shell == saved.Shell)
                && (recoveredDraft.Color is null || recoveredDraft.Color == saved.Color)
                && (recoveredDraft.Emphasized is null || recoveredDraft.Emphasized == saved.Emphasized))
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

        Text = WindowsDesktop.MainSurfaceTitle;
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
        search.PlaceholderText = "搜索标题、内容或类型";
        search.AccessibleName = "全文搜索";
        search.BackColor = Surface;
        search.ForeColor = DesktopTheme.Text;
        search.BorderStyle = BorderStyle.None;
        search.TextChanged += (_, _) =>
        {
            expandedMemoId = null;
            Render();
        };
        search.GotFocus += (_, _) => searchField.Invalidate();
        search.LostFocus += (_, _) => searchField.Invalidate();
        searchField.Paint += (_, e) =>
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using var outline = RoundedRectangle(searchField.ClientRectangle, D(9));
            using var brush = new SolidBrush(Surface);
            e.Graphics.FillPath(brush, outline);
            if (search.Focused)
            {
                using var indicator = new SolidBrush(Accent);
                e.Graphics.FillRectangle(indicator, D(5), (searchField.Height - D(16)) / 2, D(2), D(16));
            }
        };
        searchField.Controls.Add(search);
        Controls.AddRange([header, rule, searchField, toolbar, body, memoActions, status, reference]);
        body.Paint += PaintEditorSurface;
        body.Scroll += (_, _) => QueueListScroll();
        body.MouseWheel += (_, _) => QueueListScroll();
        statusTimer.Tick += (_, _) =>
        {
            statusTimer.Stop();
            status.AccessibleName = null;
            status.Text = string.Empty;
        };
        draftTimer.Tick += (_, _) =>
        {
            draftTimer.Stop();
            FlushDraft();
        };
        rowFeedbackTimer.Tick += (_, _) =>
        {
            rowFeedbackTimer.Stop();
            Guid? previous = feedbackId;
            feedbackId = null;
            if (previous is Guid id)
                RestoreRowFeedback(id);
        };
        if (draftDirty)
            draftTimer.Start();
    }

    public bool IsEditing => view is View.Editor or View.Reader;
    public bool HasEditor => view == View.Editor;

    public DesktopWorkspace Workspace => new(ClientSize, workArea, dpi, preferences, referenceOnOtherDisplay, extensions,
        partitionTitle, contentPadding, isCollection, branchTitle);

    public void RefreshMemos(Memo[] updated)
    {
        var focused = ActiveControl is { Focused: true } active ? active : null;
        bool actionFocused = focused?.Parent == memoActions;
        Guid? focusedId = actionFocused ? expandedMemoId : (focused?.Parent?.Tag as Memo)?.Id;
        ActionIcon? focusedIcon = (focused as ActionButton)?.Icon;
        notes = updated;
        Render(preserveScroll: true, revealId: focusedId);
        if (focusedId is not Guid id)
            return;
        if (!rows.TryGetValue(id, out EntryRow? row))
        {
            if (search.Visible)
                search.Focus();
            else
                primaryAction?.Focus();
            return;
        }

        Control group = actionFocused ? memoActions : row;
        if (focusedIcon is not ActionIcon icon ||
            group.Controls.OfType<ActionButton>().FirstOrDefault(button => button.Icon == icon)?.Focus() != true)
            FocusMemo(id);
    }

    public void UpdateWorkspace(DesktopWorkspace next)
    {
        DesktopWorkspace previous = Workspace;
        ReferencePlacement oldPlacement = LocalReferencePlacement();
        workArea = next.WorkArea;
        dpi = next.Dpi;
        preferences = next.Preferences;
        referenceOnOtherDisplay = next.ReferenceOnOtherDisplay;
        extensions = next.Extensions;
        partitionTitle = next.PartitionTitle;
        branchTitle = next.BranchTitle;
        contentPadding = next.ContentPadding;
        isCollection = next.IsCollection;
        if (ClientSize != next.DisplaySize)
            ClientSize = next.DisplaySize;

        ReferencePlacement placement = LocalReferencePlacement();
        bool fontChanged = previous.Preferences.TextSize != preferences.TextSize;
        bool layoutChanged = previous.WorkArea != workArea || previous.Dpi != dpi || fontChanged ||
            previous.PartitionTitle != partitionTitle || previous.BranchTitle != branchTitle ||
            previous.ContentPadding != contentPadding || previous.IsCollection != isCollection ||
            previous.Preferences.ListWidth != preferences.ListWidth || oldPlacement != placement ||
            (placement != ReferencePlacement.Hidden && previous.Preferences.ReferenceWidth != preferences.ReferenceWidth);
        if (!layoutChanged)
        {
            if (placement != ReferencePlacement.Hidden)
            {
                if (!(previous.Preferences.Favorites ?? []).SequenceEqual(preferences.Favorites ?? [])
                    || !(previous.Preferences.OpenReferenceFolders ?? []).SequenceEqual(preferences.OpenReferenceFolders ?? []))
                    reference.ShowMemos(notes, preferences.Favorites, preferences.OpenReferenceFolders);
                if (!previous.Extensions.SequenceEqual(extensions))
                    reference.ShowExtensions(extensions);
            }
            if (previous.Preferences.Wrap != preferences.Wrap || previous.Preferences.TabWidth != preferences.TabWidth)
                (editor as MemoEditor ?? body.Controls.OfType<MemoEditor>().FirstOrDefault())
                    ?.ApplyDisplayOptions(preferences.Wrap, preferences.TabWidth);
            return;
        }

        if (!fontChanged)
        {
            Render(preserveScroll: true);
            return;
        }
        using var previousMemoFont = memoFont;
        using var previousReadingFont = readingFont;
        using var previousBoldMemoFont = boldMemoFont;
        using var previousBoldReadingFont = boldReadingFont;
        float size = preferences.TextSize / 10f;
        memoFont = CreateMonoFont(size);
        readingFont = new Font("Microsoft YaHei UI", size);
        boldMemoFont = CreateMonoFont(size, FontStyle.Bold);
        boldReadingFont = new Font("Microsoft YaHei UI", size, FontStyle.Bold);
        Render(preserveScroll: true);
    }

    private void Render(bool preserveScroll = false, Guid? revealId = null)
    {
        bool titleFocused = titleInput?.Focused == true;
        TextBoxBase? focusedInput = titleFocused ? titleInput : editor?.Focused == true ? editor : null;
        int caret = focusedInput?.SelectionStart ?? 0;
        int selectionLength = focusedInput?.SelectionLength ?? 0;
        int? pickedIndex = folderPicker?.Focused == true ? folderPicker.SelectedIndex : null;
        int scroll = preserveScroll ? -body.AutoScrollPosition.Y : 0;
        editor = null;
        folderPicker = null;
        folderMembers = null;
        titleInput = null;
        contentCaption = null;

        SuspendLayout();
        if (memoActionsAnchor is EntryRow previousAnchor && expandedMemoId != previousAnchor.Entry.Id)
            SetMemoActionExpanded(previousAnchor.Entry.Id, false);
        ClearMemoActions();
        body.SuspendLayout();
        var nextNotesLayout = (view, dpi, preferences.TextSize);
        if (notesLayout != nextNotesLayout)
        {
            ClearControls(body);
            rows.Clear();
            previews.Clear();
            emptyNotes = null;
            body.AutoScroll = false;
            body.AutoScrollMinSize = Size.Empty;
            body.Padding = Padding.Empty;
        }
        notesLayout = view is View.Notes or View.Order ? nextNotesLayout : null;

        WorkspaceLayout arrangement = WorkspaceLayout.Arrange(workArea, dpi, preferences with { Reference = LocalReferencePlacement() },
            D(MemoActionSize) + D(MemoActionGap) + D(4), contentPadding);
        reference.Visible = !arrangement.Reference.IsEmpty;
        if (!arrangement.Reference.IsEmpty)
        {
            reference.Bounds = arrangement.Reference;
            reference.ShowMemos(notes, preferences.Favorites, preferences.OpenReferenceFolders);
            reference.ShowExtensions(extensions);
        }
        int width = arrangement.Notes.Width;
        int left = arrangement.Notes.Left;
        int headerTop = arrangement.Notes.Top;
        bool statusInHeader = view != View.Editor && width >= D(650);
        int noteActionCount = isCollection ? 1 : notes.Length > 1 ? 3 : 2;
        int actionWidth = view == View.Notes
            ? noteActionCount * D(HeaderIconSize) + (noteActionCount - 1) * D(HeaderIconGap)
            : D(view == View.Reader && CurrentMemo()?.Kind == MemoKind.Tip ? PrimaryActionWidth : HeaderActionsWidth);
        int actionsLeft = Math.Max(0, width - actionWidth);
        int statusLeft = actionsLeft - D(HeaderStatusWidth + 12);
        int captionWidth = statusInHeader ? statusLeft - D(8) : actionsLeft - D(12);
        bool stackHeader = partitionTitle is not null && captionWidth < D(branchTitle is null ? 216 : 290);
        int headerHeight = D(HeaderRowHeight) * (stackHeader ? 2 : 1);
        int bodyTop = headerTop + headerHeight + D(14);
        searchField.Visible = view == View.Notes && searchExpanded;
        toolbar.Visible = view == View.Editor;
        if (view != View.Editor)
            ClearControls(toolbar);
        if (view == View.Notes && searchExpanded)
        {
            int fieldWidth = Math.Min(D(520), width);
            int fieldHeight = Math.Max(D(36), search.PreferredHeight + D(10));
            searchField.SetBounds(left + width - fieldWidth, bodyTop, fieldWidth, fieldHeight);
            search.SetBounds(D(12), (fieldHeight - search.PreferredHeight) / 2,
                Math.Max(1, fieldWidth - D(24)), search.PreferredHeight);
            bodyTop += fieldHeight + D(8);
        }
        else if (view == View.Editor)
        {
            int height = BuildEditorToolbar(width);
            toolbar.SetBounds(left, bodyTop - D(2), width, height);
            bodyTop += height + D(1);
        }
        int bodyLimit = Math.Max(D(38), arrangement.Notes.Bottom - bodyTop - D(29));
        header.SetBounds(left, headerTop, width, headerHeight);
        rule.SetBounds(left, header.Bottom + D(2), width, 1);
        var nextHeaderLayout = (view, dpi, width, view == View.Notes && searchExpanded,
            view == View.Notes && notes.Length > 1, view == View.Editor && openId.HasValue, partitionTitle, isCollection, branchTitle);
        if (headerLayout != nextHeaderLayout)
        {
            ClearControls(header);
            primaryAction = null;
            searchButton = null;
            BuildHeader(stackHeader ? width : captionWidth, actionsLeft);
            headerLayout = nextHeaderLayout;
        }

        int bodyHeight = view == View.Editor
            ? BuildEditor(width, bodyLimit)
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
            if (revealId is Guid id && view is View.Notes or View.Order)
                RevealListEntry(id);
        }
        RenderListRows();
        BuildMemoActions();
        TextBoxBase? newInput = titleFocused ? titleInput : focusedInput is not null ? editor : null;
        if (newInput is not null)
        {
            newInput.Select(caret, selectionLength);
            newInput.Focus();
        }
        else if (pickedIndex is int selected && folderPicker is not null)
        {
            folderPicker.SelectedIndex = Math.Min(selected, folderPicker.Items.Count - 1);
            folderPicker.Focus();
        }
    }

    private ReferencePlacement LocalReferencePlacement() => referenceOnOtherDisplay ? ReferencePlacement.Hidden
        : (preferences.ReferenceDisplayId is not null || extensions.Length != 0) && preferences.Reference == ReferencePlacement.Hidden
            ? ReferencePlacement.Right : preferences.Reference;

    private void BuildHeader(int captionWidth, int actionsLeft)
    {
        bool readingTip = view == View.Reader && CurrentMemo()?.Kind == MemoKind.Tip;
        string mode = view switch
        {
            View.Order => "调整顺序",
            View.Editor => openId.HasValue ? "编辑条目" : "新增条目",
            View.Reader => readingTip ? "生活贴士" : "查看全文",
            _ => string.Empty
        };
        if (partitionTitle is string name)
            mode = branchTitle is not null || mode.Length == 0 ? name : $"{name} · {mode}";
        var title = new PromptCaption(mode, headingFont, interfaceFont, D(12), branchTitle, openBranches);
        title.SetBounds(0, 0, Math.Max(0, captionWidth), D(HeaderRowHeight));
        header.Controls.Add(title);

        switch (view)
        {
            case View.Notes:
                BuildNotesHeader(actionsLeft);
                break;
            case View.Order:
                AddHeaderButton("完成", ActionIcon.Check, () => ChangeView(View.Notes), primary: true);
                break;
            case View.Editor:
                AddHeaderButton("取消", ActionIcon.Cancel, CancelEditor);
                AddHeaderButton("保存", ActionIcon.Check, SaveEditor, primary: true);
                break;
            case View.Reader:
                if (!readingTip)
                    AddHeaderButton("复制", ActionIcon.Copy, CopySelection);
                AddHeaderButton("返回", ActionIcon.Cancel, CloseReader, primary: true);
                break;
        }
    }

    private void BuildNotesHeader(int left)
    {
        searchButton = AddIcon(searchExpanded ? "关闭搜索" : "全文搜索",
            searchExpanded ? ActionIcon.Cancel : ActionIcon.Search, ToggleSearch);
        if (isCollection)
        {
            primaryAction = searchButton;
            return;
        }
        if (notes.Length > 1)
            AddIcon("排序", ActionIcon.Sort, () => ChangeView(View.Order));
        primaryAction = AddIcon("新增", ActionIcon.Add, () => OpenEditor(null), primary: true);

        ActionButton AddIcon(string label, ActionIcon icon, Action invoke, bool primary = false)
        {
            var button = MakeButton(label, icon, invoke, primary, iconOnly: true);
            int size = D(HeaderIconSize);
            button.SetBounds(left, HeaderActionTop(size), size, size);
            header.Controls.Add(button);
            left = button.Right + D(HeaderIconGap);
            return button;
        }
    }

    private void AddHeaderButton(string text, ActionIcon icon, Action action, bool primary = false)
    {
        var button = MakeButton(text, icon, action, primary);
        int width = D(primary ? PrimaryActionWidth : SecondaryActionWidth);
        int right = primary ? header.Width : header.Width - D(PrimaryActionWidth + HeaderActionGap);
        button.SetBounds(right - width, HeaderActionTop(D(38)), width, D(38));
        header.Controls.Add(button);
        if (primary)
            primaryAction = button;
    }

    private int HeaderActionTop(int height) => header.Height - D(HeaderRowHeight) + (D(HeaderRowHeight) - height) / 2;

    private ActionButton MakeButton(string text, ActionIcon icon, Action? action = null, bool primary = false,
        bool iconOnly = false, Color? tint = null)
    {
        var button = new ActionButton(text, icon, primary, D(12), D(2), D(16), D(7), iconOnly, tint);
        if (action is not null)
            button.Click += (_, _) => action();
        if (iconOnly)
        {
            button.AccessibleName = text;
            iconTips.SetToolTip(button, text);
            button.Disposed += (_, _) => iconTips.SetToolTip(button, null);
        }
        return button;
    }

    private void ToggleSearch()
    {
        expandedMemoId = null;
        searchExpanded = !searchExpanded;
        if (!searchExpanded && search.TextLength != 0)
            search.Clear();
        else
            Render();

        if (searchExpanded)
            search.Focus();
        else
            searchButton?.Focus();
    }

    protected override bool ProcessCmdKey(ref Message message, Keys keyData)
    {
        if (keyData == Keys.Escape && expandedMemoId is Guid id)
        {
            UpdateMemoActions(null, id);
            return true;
        }
        if (keyData == Keys.Escape && view == View.Reader)
        {
            CloseReader();
            return true;
        }
        if (view == View.Notes && searchExpanded && keyData == Keys.Escape)
        {
            ToggleSearch();
            return true;
        }
        if ((keyData == Keys.Apps || keyData == (Keys.Shift | Keys.F10)) &&
            (view is View.Notes or View.Order) && ActiveControl?.Tag is Memo note)
        {
            ToggleMemoActions(note.Id);
            return true;
        }
        return base.ProcessCmdKey(ref message, keyData);
    }

    protected override bool ProcessDialogKey(Keys keyData)
    {
        if (keyData == (Keys.Shift | Keys.Tab) && expandedMemoId is Guid id &&
            memoActions.Controls.Count > 0 && memoActions.Controls[0].Focused)
        {
            UpdateMemoActions(null, id);
            return true;
        }
        if (keyData is Keys.Tab or (Keys.Shift | Keys.Tab) && FocusNextListRow(keyData == Keys.Tab))
            return true;
        return base.ProcessDialogKey(keyData);
    }

    private void ChangeView(View next)
    {
        bool preserveScroll = view is View.Notes or View.Order && next is View.Notes or View.Order;
        Guid? editedNote = next == View.Notes || (view == View.Reader && next == View.Order) ? openId : null;
        expandedMemoId = null;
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
        if (rows.TryGetValue(id, out EntryRow? row))
            row.Preview.Focus();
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

    private void SetStatus(string message, bool transient = false, string? accessibleName = null)
    {
        statusTimer.Stop();
        status.ForeColor = transient ? Success : Warning;
        status.AccessibleName = accessibleName;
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

    private sealed class BufferedSection : Panel
    {
        public BufferedSection() => DoubleBuffered = true;

        protected override CreateParams CreateParams
        {
            get
            {
                var parameters = base.CreateParams;
                parameters.ExStyle |= WindowsDesktop.CompositedStyle;
                return parameters;
            }
        }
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
            rowFeedbackTimer.Dispose();
            iconTips.Dispose();
            headingFont.Dispose();
            interfaceFont.Dispose();
            memoFont.Dispose();
            readingFont.Dispose();
            boldMemoFont.Dispose();
            boldReadingFont.Dispose();
        }
    }
}
