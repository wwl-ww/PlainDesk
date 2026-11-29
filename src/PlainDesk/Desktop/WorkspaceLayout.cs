namespace PlainDesk;

internal readonly record struct DesktopWorkspace(Size DisplaySize, Rectangle WorkArea, int Dpi,
    DesktopPreferences Preferences, bool ReferenceOnOtherDisplay, ExtensionManifest[] Extensions);

internal readonly record struct WorkspaceLayout(Rectangle Notes, Rectangle Reference)
{
    public static WorkspaceLayout Arrange(Rectangle work, int dpi, DesktopPreferences preferences, int notesRightGutter = 0)
    {
        int Scale(int value) => (value * dpi + 48) / 96;
        int margin = Math.Clamp(work.Width / 24, Scale(20), Scale(44));
        Rectangle area = Rectangle.Inflate(work, -margin, -margin);
        int rightInset = Math.Max(0, notesRightGutter - margin);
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
