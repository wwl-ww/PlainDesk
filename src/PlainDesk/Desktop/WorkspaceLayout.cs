namespace PlainDesk;

internal readonly record struct DesktopWorkspace(Size DisplaySize, Rectangle WorkArea, int Dpi,
    DesktopPreferences Preferences, bool ReferenceOnOtherDisplay, ExtensionManifest[] Extensions,
    string? PartitionTitle = null, Padding? ContentPadding = null, bool IsCollection = false, string? BranchTitle = null);

internal readonly record struct WorkspaceLayout(Rectangle Notes, Rectangle Reference)
{
    public static int DesktopMargin(int width, int dpi) =>
        Math.Clamp(width / 24, (20 * dpi + 48) / 96, (44 * dpi + 48) / 96);

    public static WorkspaceLayout Arrange(Rectangle work, int dpi, DesktopPreferences preferences, int notesRightGutter = 0,
        Padding? contentPadding = null)
    {
        int Scale(int value) => (value * dpi + 48) / 96;
        Padding padding = contentPadding ?? new Padding(DesktopMargin(work.Width, dpi));
        var area = new Rectangle(work.Left + padding.Left, work.Top + padding.Top,
            work.Width - padding.Horizontal, work.Height - padding.Vertical);
        int rightInset = Math.Max(0, notesRightGutter - padding.Right);
        int preferredNotesWidth = Scale(preferences.ListWidth);
        var notes = new Rectangle(area.Location, new Size(Math.Max(1, Math.Min(preferredNotesWidth, area.Width - rightInset)),
            Math.Max(1, area.Height)));
        if (preferences.Reference == ReferencePlacement.Hidden)
            return new WorkspaceLayout(notes, Rectangle.Empty);

        int gap = Scale(18);
        bool referenceOnLeft = preferences.Reference == ReferencePlacement.Left;
        int horizontalGap = referenceOnLeft ? gap : Math.Max(gap, notesRightGutter);
        int horizontalWidth = referenceOnLeft ? area.Width - rightInset : area.Width;
        int minimumNotes = Scale(360);
        int minimumReference = Scale(200);
        if (horizontalWidth < minimumNotes + minimumReference + horizontalGap)
        {
            int height = Math.Min(Scale(210), area.Height / 3);
            notes.Height = Math.Max(1, area.Height - height - gap);
            return new WorkspaceLayout(notes, new Rectangle(notes.Left, notes.Bottom + gap, notes.Width, height));
        }

        int referenceWidth = Math.Max(minimumReference, Math.Min(Scale(preferences.ReferenceWidth),
            horizontalWidth - horizontalGap - minimumNotes));
        notes.Width = Math.Min(preferredNotesWidth, horizontalWidth - horizontalGap - referenceWidth);
        var reference = new Rectangle(area.Location, new Size(referenceWidth, area.Height));
        if (referenceOnLeft)
            notes.X = reference.Right + horizontalGap;
        else
            reference.X = notes.Right + horizontalGap;
        return new WorkspaceLayout(notes, reference);
    }
}
