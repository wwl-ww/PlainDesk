namespace PlainDesk;

internal sealed class PartitionMemos(DisplayPartitions partitions)
{
    private readonly HashSet<Guid> panes = (partitions.Layouts?.Values ?? Enumerable.Empty<DesktopPartition>())
        .SelectMany(root => root.Leaves()).Select(pane => pane.Id).ToHashSet();
    private readonly Dictionary<string, Guid> legacy = new(partitions.LegacyGroupPanes ?? [], StringComparer.OrdinalIgnoreCase);

    public Guid? Owner(Memo memo)
    {
        Guid? owner = memo.PartitionId;
        if (!owner.HasValue && memo.Group is string group && legacy.TryGetValue(group, out Guid previousPane))
            owner = previousPane;

        return owner is Guid id && panes.Contains(id) ? id : partitions.MainPane;
    }

    public Memo[] Select(Memo[] entries, Guid pane) => entries.Where(memo => Owner(memo) == pane).ToArray();

    public (Memo[] Entries, bool Conflict) Apply(Memo[] entries, Guid pane, Memo[] baseline, Memo[] desired)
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
            Memo owned = Own(memo);
            if (latest == original)
            {
                merged.Add(original == memo ? memo : owned);
            }
            else if (latest == owned || latest == memo && Owner(memo) == pane)
            {
                merged.Add(latest);
            }
            else if (memo == original)
            {
                if (latest is not null && Owner(latest) == pane)
                    merged.Add(latest);
            }
            else
            {
                if (latest is not null && Owner(latest) == pane)
                    merged.Add(latest);
                merged.Add(Own(memo with { Id = Guid.NewGuid() }));
                conflict = true;
            }
        }

        foreach (Memo memo in entries.Where(memo => Owner(memo) == pane && !requested.Contains(memo.Id)))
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
            if (Owner(memo) != pane)
                result.Add(memo);
            else if (index < merged.Count)
                result.Add(merged[index++]);
        }
        result.AddRange(merged.Skip(index));
        return (result.ToArray(), conflict);

        Memo Own(Memo memo) => memo with { PartitionId = pane, Group = null };
    }
}
