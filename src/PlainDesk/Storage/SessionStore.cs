using System.Text.Json;

namespace PlainDesk;

internal sealed class SessionStore : IDisposable
{
    private readonly FileStream sessionLock;
    private readonly string directory;

    public SessionStore(string directory)
    {
        Directory.CreateDirectory(directory);
        this.directory = directory;
        sessionLock = new FileStream(Path.Combine(directory, "notes.lock"), FileMode.OpenOrCreate,
            FileAccess.Write, FileShare.None);
    }

    public string DataDirectory => directory;

    public MemoDraft? ReadDraft() => ReadOptional<MemoDraft>("draft.json");
    public MemoDraft? ReadDraft(Guid pane, Guid? branch = null) => ReadOptional<MemoDraft>(PaneDraftName(pane, branch));

    public void SaveDraft(MemoDraft? draft) => SaveDraftFile("draft.json", draft);
    public void SaveDraft(Guid pane, MemoDraft? draft, Guid? branch = null) => SaveDraftFile(PaneDraftName(pane, branch), draft);

    private static string PaneDraftName(Guid pane, Guid? branch) =>
        branch is Guid id ? $"draft-{pane:N}-{id:N}.json" : $"draft-{pane:N}.json";

    private void SaveDraftFile(string name, MemoDraft? draft)
    {
        string filename = Path.Combine(directory, name);
        if (draft is null)
            File.Delete(filename);
        else
            AtomicFile.WriteJson(filename, draft);
    }

    public DesktopPreferences ReadPreferences()
    {
        var preferences = ReadOptional<DesktopPreferences>("preferences.json") ?? new();
        return preferences with
        {
            TextSize = Math.Clamp(preferences.TextSize, 90, 180),
            ListWidth = Math.Clamp(preferences.ListWidth, 420, 1200),
            TabWidth = Math.Clamp(preferences.TabWidth, 2, 8),
            Reference = Enum.IsDefined(preferences.Reference) ? preferences.Reference : ReferencePlacement.Hidden,
            ReferenceWidth = Math.Clamp(preferences.ReferenceWidth, 220, 520)
        };
    }

    public void SavePreferences(DesktopPreferences preferences) => AtomicFile.WriteJson(Path.Combine(directory, "preferences.json"), preferences);

    public DisplayPartitions ReadPartitions()
    {
        var partitions = ReadOptional<DisplayPartitions>("workspaces.json") ?? new();
        if (partitions.Layouts is null)
            return partitions with { MainPane = null };

        var layouts = new Dictionary<string, DesktopPartition>(StringComparer.OrdinalIgnoreCase);
        var assignedIds = new HashSet<Guid>();
        foreach (var (display, root) in partitions.Layouts)
        {
            var ids = new HashSet<Guid>();
            if (!string.IsNullOrWhiteSpace(display) && ValidPartition(root, ids) && !assignedIds.Overlaps(ids)
                && layouts.TryAdd(display, root))
                assignedIds.UnionWith(ids);
        }
        Guid? main = layouts.Values.SelectMany(root => root.Leaves())
            .Any(pane => pane.Id == partitions.MainPane && pane.Kind == PartitionKind.Notes)
            ? partitions.MainPane : null;
        partitions = partitions with { Layouts = layouts, MainPane = main };
        return partitions.LegacyGroupPanes is null ? ImportLegacyPartitions(partitions, layouts) : partitions;
    }

    private DisplayPartitions ImportLegacyPartitions(DisplayPartitions partitions, Dictionary<string, DesktopPartition> layouts)
    {
        var previous = ReadOptional<LegacyPartitions>("workspaces.json");
        var groupPanes = new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase);
        Guid? main = partitions.MainPane;
        foreach (var (display, root) in layouts.ToArray())
        {
            LegacyPane? old = previous?.Layouts?.GetValueOrDefault(display);
            if (old is null)
                continue;

            var oldMemos = new Dictionary<Guid, LegacyPane>();
            foreach (LegacyPane pane in old.Leaves().Where(pane => pane.Content == 1))
                oldMemos.TryAdd(pane.Id, pane);

            foreach (DesktopPartition pane in root.Leaves())
            {
                if (!oldMemos.TryGetValue(pane.Id, out LegacyPane? entry))
                    continue;
                if (string.IsNullOrWhiteSpace(entry.Key))
                    main ??= pane.Id;
                else
                    groupPanes.TryAdd(entry.Key, pane.Id);
            }

            layouts[display] = root.MapPanes(pane =>
            {
                if (!string.IsNullOrWhiteSpace(pane.Name) || !oldMemos.TryGetValue(pane.Id, out LegacyPane? entry)
                    || string.IsNullOrWhiteSpace(entry.Key))
                    return pane;
                return pane with { Name = entry.Key };
            });
        }
        return partitions with { MainPane = main, LegacyGroupPanes = groupPanes };
    }

    private sealed record LegacyPartitions(Dictionary<string, LegacyPane>? Layouts = null);

    private sealed record LegacySplit(LegacyPane? First = null, LegacyPane? Second = null);

    private sealed record LegacyPane(Guid Id, int Content = 0, string? Key = null, LegacySplit? Split = null)
    {
        public IEnumerable<LegacyPane> Leaves() => Split is null ? [this]
            : (Split.First?.Leaves() ?? []).Concat(Split.Second?.Leaves() ?? []);
    }

    private static bool ValidPartition(DesktopPartition? node, HashSet<Guid> ids)
    {
        if (node is null || node.Id == Guid.Empty || !ids.Add(node.Id))
            return false;
        return node.Split is null || ValidPartition(node.Split.First, ids) && ValidPartition(node.Split.Second, ids);
    }

    public void SavePartitions(DisplayPartitions partitions) =>
        AtomicFile.WriteJson(Path.Combine(directory, "workspaces.json"), partitions);

    private T? ReadOptional<T>(string name) where T : class
    {
        try
        {
            using var file = File.OpenRead(Path.Combine(directory, name));
            return JsonSerializer.Deserialize<T>(file);
        }
        catch (Exception error) when (error is FileNotFoundException or JsonException)
        {
            return null;
        }
    }

    public void Dispose() => sessionLock.Dispose();
}
