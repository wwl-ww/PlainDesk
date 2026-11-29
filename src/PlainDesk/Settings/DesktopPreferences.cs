namespace PlainDesk;

internal enum ReferencePlacement { Hidden, Left, Right }

internal sealed record DesktopPreferences(string? DisplayId = null, int TextSize = 115, int ListWidth = 740,
    bool Wrap = true, int TabWidth = 4, ReferencePlacement Reference = ReferencePlacement.Hidden,
    int ReferenceWidth = 320, Guid[]? Favorites = null, string? ReferenceDisplayId = null,
    Guid[]? OpenFolders = null, Guid[]? OpenReferenceFolders = null);
