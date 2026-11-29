namespace PlainDesk;

internal readonly record struct WorkspaceLayout(Rectangle Notes, Rectangle Reference)
{
    public static WorkspaceLayout Arrange(Rectangle work, int dpi, DesktopPreferences preferences)
    {
        int Scale(int value) => (value * dpi + 48) / 96;
        int margin = Math.Clamp(work.Width / 24, Scale(20), Scale(44));
        Rectangle area = Rectangle.Inflate(work, -margin, -margin);
        int notesWidth = Math.Max(1, Math.Min(Scale(preferences.ListWidth), area.Width));
        var notes = new Rectangle(area.Location, new Size(notesWidth, Math.Max(1, area.Height)));
        if (preferences.Reference == ReferencePlacement.Hidden)
            return new WorkspaceLayout(notes, Rectangle.Empty);

        int gap = Scale(18);
        int minimumNotes = Scale(360);
        int minimumReference = Scale(200);
        if (area.Width < minimumNotes + minimumReference + gap)
        {
            int height = Math.Min(Scale(210), area.Height / 3);
            notes.Height = Math.Max(1, area.Height - height - gap);
            return new WorkspaceLayout(notes, new Rectangle(notes.Left, notes.Bottom + gap, notes.Width, height));
        }

        int referenceWidth = Math.Max(minimumReference, Math.Min(Scale(preferences.ReferenceWidth),
            area.Width - gap - minimumNotes));
        notes.Width = Math.Min(notesWidth, area.Width - gap - referenceWidth);
        var reference = new Rectangle(area.Location, new Size(referenceWidth, area.Height));
        if (preferences.Reference == ReferencePlacement.Left)
            notes.X = reference.Right + gap;
        else
            reference.X = notes.Right + gap;
        return new WorkspaceLayout(notes, reference);
    }
}
