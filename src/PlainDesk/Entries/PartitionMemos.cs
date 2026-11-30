namespace PlainDesk;

internal sealed class PartitionMemos(DisplayPartitions partitions)
{
    private readonly Dictionary<Guid, DesktopPartition> panes = (partitions.Layouts?.Values ?? Enumerable.Empty<DesktopPartition>())
        .SelectMany(root => root.Leaves()).Where(pane => pane.Kind == PartitionKind.Notes).ToDictionary(pane => pane.Id);
    private readonly Dictionary<string, Guid> legacy = new(partitions.LegacyGroupPanes ?? [], StringComparer.OrdinalIgnoreCase);

    public Guid? Owner(Memo memo)
    {
        Guid? owner = memo.PartitionId;
        if (!owner.HasValue && memo.Group is string group && legacy.TryGetValue(group, out Guid previousPane))
            owner = previousPane;

        return owner is Guid id && panes.ContainsKey(id) ? id : partitions.MainPane;
    }

    private bool IsInBranch(Memo memo, Guid pane, Guid? branch)
    {
        if (Owner(memo) != pane)
            return false;
        Guid? recorded = memo.PartitionId == pane ? panes.GetValueOrDefault(pane)?.FindBranch(memo.BranchId)?.Id : null;
        return recorded == branch;
    }

    public Memo[] Select(Memo[] entries, Guid pane, Guid? branch = null) =>
        entries.Where(memo => IsInBranch(memo, pane, branch)).ToArray();

    public Memo[] Select(Memo[] entries, DesktopPartition pane, Guid[]? favorites)
    {
        if (!pane.IsCollection)
            return pane.ShowsEntries ? Select(entries, pane.Id, pane.CurrentBranch()?.Id) : [];
        if (pane.ViewSource().EntryKind() is MemoKind kind)
            return entries.Where(memo => memo.Kind == kind).ToArray();

        var pinned = (favorites ?? []).ToHashSet();
        if (pinned.Count == 0)
            return [];
        var members = entries.Where(memo => memo.Kind == MemoKind.Folder && pinned.Contains(memo.Id))
            .SelectMany(memo => EntryFolders.ReadMembers(memo.Text)).ToHashSet();
        return entries.Where(memo => pinned.Contains(memo.Id) || (memo.Kind != MemoKind.Folder && members.Contains(memo.Id)))
            .ToArray();
    }

    public (Memo[] Entries, bool Conflict) Apply(Memo[] entries, Guid pane, Memo[] baseline, Memo[] desired, Guid? branch = null) =>
        Merge(entries, baseline, desired, memo => IsInBranch(memo, pane, branch),
            memo => memo with { PartitionId = pane, BranchId = branch, Group = null });

    public static (Memo[] Entries, bool Conflict) ApplyView(Memo[] entries, Memo[] baseline, Memo[] desired)
    {
        var before = baseline.ToDictionary(memo => memo.Id);
        Memo[] changes = desired.Where(memo => before.GetValueOrDefault(memo.Id) != memo).ToArray();
        if (changes.Length == 0)
            return (entries, false);
        var changedIds = changes.Select(memo => memo.Id).ToHashSet();
        return Merge(entries, baseline.Where(memo => changedIds.Contains(memo.Id)).ToArray(),
            changes, memo => changedIds.Contains(memo.Id), memo => memo);
    }

    private static (Memo[] Entries, bool Conflict) Merge(Memo[] entries, Memo[] baseline, Memo[] desired,
        Func<Memo, bool> inScope, Func<Memo, Memo> updateOwnership)
    {
        var before = baseline.ToDictionary(memo => memo.Id);
        var current = entries.ToDictionary(memo => memo.Id);
        var requested = desired.Select(memo => memo.Id).ToHashSet();
        var merged = new List<Memo>();
        bool conflict = false;

        foreach (Memo memo in desired)
        {
            before.TryGetValue(memo.Id, out Memo? original);
            current.TryGetValue(memo.Id, out Memo? latest);
            Memo owned = updateOwnership(memo);
            if (latest == original)
            {
                merged.Add(original == memo ? memo : owned);
            }
            else if (latest is not null && inScope(latest) && (latest == owned || latest == memo))
            {
                merged.Add(latest);
            }
            else if (memo == original)
            {
                if (latest is not null && inScope(latest))
                    merged.Add(latest);
            }
            else
            {
                if (latest is not null && inScope(latest))
                    merged.Add(latest);
                merged.Add(updateOwnership(memo with { Id = Guid.NewGuid() }));
                conflict = true;
            }
        }

        foreach (Memo memo in entries.Where(memo => inScope(memo) && !requested.Contains(memo.Id)))
        {
            if (!before.TryGetValue(memo.Id, out Memo? original))
                merged.Add(memo);
            else if (memo != original)
            {
                merged.Add(memo);
                conflict = true;
            }
        }

        var result = new List<Memo>(entries.Length);
        int index = 0;
        foreach (Memo memo in entries)
        {
            if (!inScope(memo))
                result.Add(memo);
            else if (index < merged.Count)
                result.Add(merged[index++]);
        }
        result.AddRange(merged.Skip(index));
        return (result.ToArray(), conflict);
    }
}
