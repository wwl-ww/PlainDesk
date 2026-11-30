namespace PlainDesk;

internal enum ReferencePlacement { Hidden, Left, Right }

internal sealed record DesktopPreferences(string? DisplayId = null, int TextSize = 115, int ListWidth = 740,
    bool Wrap = true, int TabWidth = 4, ReferencePlacement Reference = ReferencePlacement.Hidden,
    int ReferenceWidth = 320, Guid[]? Favorites = null, string? ReferenceDisplayId = null,
    Guid[]? OpenFolders = null, Guid[]? OpenReferenceFolders = null)
{
    public DesktopPreferences ApplyEntryChanges(DesktopPreferences previous, DesktopPreferences updated) => this with
    {
        Favorites = MergeIds(Favorites, previous.Favorites, updated.Favorites),
        OpenFolders = MergeIds(OpenFolders, previous.OpenFolders, updated.OpenFolders),
        OpenReferenceFolders = MergeIds(OpenReferenceFolders, previous.OpenReferenceFolders, updated.OpenReferenceFolders)
    };

    private static Guid[]? MergeIds(Guid[]? current, Guid[]? previous, Guid[]? updated)
    {
        ReadOnlySpan<Guid> before = previous;
        if (before.SequenceEqual(updated))
            return current;
        return (current ?? []).Except((previous ?? []).Except(updated ?? []))
            .Union((updated ?? []).Except(previous ?? [])).ToArray();
    }
}
