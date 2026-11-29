namespace PlainDesk;

internal readonly record struct EntryListRow(Memo Memo, bool IsMember = false, string? FolderTitle = null, bool Expanded = false);

internal sealed class EntryFolders
{
    private readonly Memo[] notes;
    private readonly Dictionary<Guid, Guid> parents = [];
    private readonly Dictionary<Guid, Memo[]> members = [];

    public EntryFolders(Memo[] notes)
    {
        this.notes = notes;
        Memo[] folders = notes.Where(note => note.Kind == MemoKind.Folder).ToArray();
        if (folders.Length == 0)
            return;

        var candidates = notes.Where(note => note.Kind != MemoKind.Folder).ToDictionary(note => note.Id);
        foreach (Memo folder in folders)
        {
            var children = new List<Memo>();
            foreach (Guid id in ReadMembers(folder.Text))
                if (candidates.TryGetValue(id, out Memo? member) && parents.TryAdd(id, folder.Id))
                    children.Add(member);
            members.Add(folder.Id, children.ToArray());
        }
    }

    public Guid? ParentOf(Guid entryId) => parents.TryGetValue(entryId, out Guid parentId) ? parentId : null;

    public Memo[] MembersOf(Guid folderId) => members.GetValueOrDefault(folderId) ?? [];

    public string TitleOf(Memo folder)
    {
        if (!string.IsNullOrWhiteSpace(folder.Title))
            return folder.Title;
        Memo? first = MembersOf(folder.Id).FirstOrDefault();
        string? caption = first?.PreviewText().Split(['\r', '\n'], 2)[0].Trim();
        return string.IsNullOrEmpty(caption) ? folder.Kind.Label() : caption;
    }

    public EntryListRow[] List(Guid[]? opened = null, Guid[]? favorites = null, string query = "", bool onlyFavorites = false)
    {
        var expanded = opened?.ToHashSet();
        var selected = favorites?.ToHashSet();
        var rows = new List<EntryListRow>();
        foreach (Memo memo in notes)
        {
            if (onlyFavorites && selected?.Contains(memo.Id) != true)
                continue;

            if (memo.Kind == MemoKind.Folder)
            {
                string title = TitleOf(memo);
                if (query.Length > 0 && !memo.Matches(query) && !title.Contains(query, StringComparison.OrdinalIgnoreCase))
                    continue;
                bool isExpanded = query.Length == 0 && expanded?.Contains(memo.Id) == true;
                rows.Add(new(memo, FolderTitle: title, Expanded: isExpanded));
                if (isExpanded)
                    foreach (Memo child in MembersOf(memo.Id))
                        rows.Add(new(child, IsMember: true));
            }
            else if (query.Length > 0 ? memo.Matches(query)
                : !parents.TryGetValue(memo.Id, out Guid folderId) || (onlyFavorites && selected?.Contains(folderId) != true))
            {
                rows.Add(new(memo));
            }
        }
        return rows.ToArray();
    }

    // A folder body stores the IDs of its original entries in display order.
    public static Guid[] ReadMembers(string? text)
    {
        var ids = new List<Guid>();
        var seen = new HashSet<Guid>();
        using var lines = new StringReader(text ?? string.Empty);
        while (lines.ReadLine() is string line)
            if (Guid.TryParse(line, out Guid id) && id != Guid.Empty && seen.Add(id))
                ids.Add(id);
        return ids.ToArray();
    }

    public static string WriteMembers(IEnumerable<Guid> ids) =>
        string.Join("\r\n", ids.Select(id => id.ToString("D")));

    public static void RemoveFromOtherFolders(Memo[] notes, Guid? targetFolder, HashSet<Guid> removed)
    {
        for (int index = 0; index < notes.Length; index++)
        {
            Memo memo = notes[index];
            if (memo.Kind != MemoKind.Folder || memo.Id == targetFolder)
                continue;
            Guid[] ids = ReadMembers(memo.Text);
            Guid[] remaining = ids.Where(id => !removed.Contains(id)).ToArray();
            if (remaining.Length != ids.Length)
                notes[index] = memo with { Text = WriteMembers(remaining) };
        }
    }
}
