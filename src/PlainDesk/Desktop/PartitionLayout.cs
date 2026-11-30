using System.Text.Json.Serialization;

namespace PlainDesk;

internal enum PartitionDirection { Left, Right, Above, Below }
internal enum PartitionKind { Notes, View, Blank, Image }
internal enum PartitionContent { Own, Memo, Script, Link, Software, File, Todo, Tip, Favorites }
internal sealed record PartitionBranch(Guid Id, string Name);

internal static class PartitionContents
{
    public static string Label(this PartitionKind kind) => kind switch
    {
        PartitionKind.View => "视图分区",
        PartitionKind.Blank => "空白分区",
        PartitionKind.Image => "图片分区",
        _ => "普通分区"
    };

    public static MemoKind? EntryKind(this PartitionContent content) => content switch
    {
        PartitionContent.Memo => MemoKind.Memo,
        PartitionContent.Script => MemoKind.Script,
        PartitionContent.Link => MemoKind.Link,
        PartitionContent.Software => MemoKind.Software,
        PartitionContent.File => MemoKind.File,
        PartitionContent.Todo => MemoKind.Todo,
        PartitionContent.Tip => MemoKind.Tip,
        _ => null
    };

    public static string Label(this PartitionContent content) =>
        content.EntryKind()?.Label() ?? (content == PartitionContent.Favorites ? "收藏" : "独立条目");
}

internal sealed record DesktopPartition(Guid Id, PartitionSplit? Split = null, string? Name = null,
    [property: JsonPropertyName("Source")]
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] PartitionContent Content = PartitionContent.Own,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] PartitionKind Kind = PartitionKind.Notes,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ImagePath = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PartitionBranch[]? Branches = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? ActiveBranchId = null)
{
    public const string DefaultBranchName = "main";

    public static DesktopPartition Create(string? name = null, PartitionKind kind = PartitionKind.Notes) =>
        new(Guid.NewGuid(), Name: name, Content: kind == PartitionKind.View ? PartitionContent.Memo : PartitionContent.Own, Kind: kind);

    [JsonIgnore]
    public bool IsCollection => Kind == PartitionKind.View;

    [JsonIgnore]
    public bool ShowsEntries => Kind is not (PartitionKind.Blank or PartitionKind.Image);

    public PartitionContent ViewSource() => Content == PartitionContent.Favorites || Content.EntryKind().HasValue
        ? Content : PartitionContent.Memo;

    public string DefaultCaption() => Kind switch
    {
        PartitionKind.View => ViewSource().Label(),
        PartitionKind.Blank or PartitionKind.Image => Kind.Label(),
        _ => "备忘"
    };

    public string Caption() => string.IsNullOrWhiteSpace(Name) ? DefaultCaption() : Name.Trim();

    public PartitionBranch? FindBranch(Guid? id) => id is Guid branchId && branchId != Guid.Empty
        ? Branches?.FirstOrDefault(branch => branch?.Id == branchId) : null;

    public PartitionBranch? CurrentBranch() => FindBranch(ActiveBranchId);

    public DesktopPartition? ParentOf(Guid id)
    {
        if (Split is null)
            return null;
        if (Split.First.Id == id || Split.Second.Id == id)
            return this;
        return Split.First.ParentOf(id) ?? Split.Second.ParentOf(id);
    }

    public IEnumerable<DesktopPartition> Leaves()
    {
        if (Split is null)
            return [this];
        return Split.First.Leaves().Concat(Split.Second.Leaves());
    }

    public DesktopPartition Replace(Guid id, Func<DesktopPartition, DesktopPartition> change)
    {
        if (Id == id)
            return change(this);
        return Split is null ? this : this with
        {
            Split = Split with { First = Split.First.Replace(id, change), Second = Split.Second.Replace(id, change) }
        };
    }

    public DesktopPartition? Remove(Guid id)
    {
        if (Id == id)
            return null;
        if (Split is null)
            return this;
        DesktopPartition? first = Split.First.Remove(id);
        DesktopPartition? second = Split.Second.Remove(id);
        if (first is null || second is null)
            return first ?? second;
        return this with { Split = Split with { First = first, Second = second } };
    }

    public DesktopPartition Divide(PartitionDirection direction, PartitionKind addedKind = PartitionKind.Notes)
    {
        var added = Create(kind: addedKind);
        bool starts = direction is PartitionDirection.Left or PartitionDirection.Above;
        bool sideBySide = direction is PartitionDirection.Left or PartitionDirection.Right;
        return new DesktopPartition(Guid.NewGuid(), Split:
            new PartitionSplit(sideBySide, 0.5, starts ? added : this, starts ? this : added));
    }

    public DesktopPartition WithRatio(double ratio) => Split is null ? this : this with { Split = Split with { Ratio = ratio } };

    public DesktopPartition MapPanes(Func<DesktopPartition, DesktopPartition> change) =>
        Split is null ? change(this) : this with
        {
            Split = Split with { First = Split.First.MapPanes(change), Second = Split.Second.MapPanes(change) }
        };
}

internal sealed record PartitionSplit(bool SideBySide, double Ratio, DesktopPartition First, DesktopPartition Second);
internal sealed record DisplayPartitions(bool Enabled = false, Dictionary<string, DesktopPartition>? Layouts = null,
    Guid? MainPane = null, Dictionary<string, Guid>? LegacyGroupPanes = null);

internal readonly record struct PartitionDivider(Guid Id, Rectangle Bounds, Rectangle Container, bool SideBySide,
    int Length, int MinimumFirst, int MinimumSecond)
{
    public double RatioAt(Point point)
    {
        int offset = SideBySide ? point.X - Container.Left : point.Y - Container.Top;
        if (Length <= 0 || MinimumFirst + MinimumSecond > Length)
            return 0.5;
        return (double)Math.Clamp(offset, MinimumFirst, Length - MinimumSecond) / Length;
    }
}

internal sealed class PartitionLayout(Rectangle area, int dpi)
{
    private int Scale(int value) => (value * dpi + 48) / 96;
    private int Gutter => Scale(9);

    public bool CanSplit(Rectangle bounds, PartitionDirection direction)
    {
        Size minimum = MinimumLeaf;
        return direction is PartitionDirection.Left or PartitionDirection.Right
            ? bounds.Width >= 2 * minimum.Width + Gutter && bounds.Height >= minimum.Height
            : bounds.Height >= 2 * minimum.Height + Gutter && bounds.Width >= minimum.Width;
    }

    public void Arrange(DesktopPartition root, Action<DesktopPartition, Rectangle> placePane,
        Action<PartitionDivider> placeDivider) => Arrange(root, area, placePane, placeDivider);

    private void Arrange(DesktopPartition node, Rectangle bounds, Action<DesktopPartition, Rectangle> placePane,
        Action<PartitionDivider> placeDivider)
    {
        if (node.Split is not PartitionSplit split)
        {
            placePane(node, bounds);
            return;
        }

        bool side = split.SideBySide;
        int extent = side ? bounds.Width : bounds.Height;
        int gap = Math.Min(Gutter, Math.Max(0, extent - 2));
        int length = Math.Max(0, extent - gap);
        Size firstMin = Minimum(split.First);
        Size secondMin = Minimum(split.Second);
        int firstFloor = side ? firstMin.Width : firstMin.Height;
        int secondFloor = side ? secondMin.Width : secondMin.Height;
        double ratio = double.IsFinite(split.Ratio) ? Math.Clamp(split.Ratio, 0, 1) : 0.5;
        int first = (int)Math.Round(length * ratio);
        if (firstFloor + secondFloor <= length)
            first = Math.Clamp(first, firstFloor, length - secondFloor);
        else if (length >= 2)
            first = Math.Clamp(first, 1, length - 1);

        Rectangle firstBounds = side ? new(bounds.X, bounds.Y, first, bounds.Height)
            : new(bounds.X, bounds.Y, bounds.Width, first);
        Rectangle secondBounds = side ? new(bounds.X + first + gap, bounds.Y, length - first, bounds.Height)
            : new(bounds.X, bounds.Y + first + gap, bounds.Width, length - first);
        Rectangle divider = side ? new(firstBounds.Right, bounds.Top, gap, bounds.Height)
            : new(bounds.Left, firstBounds.Bottom, bounds.Width, gap);
        placeDivider(new PartitionDivider(node.Id, divider, bounds, side, length, firstFloor, secondFloor));
        Arrange(split.First, firstBounds, placePane, placeDivider);
        Arrange(split.Second, secondBounds, placePane, placeDivider);
    }

    public Size MinimumLeaf => new(Scale(280), Scale(174));

    private Size Minimum(DesktopPartition node)
    {
        if (node.Split is not PartitionSplit split)
            return MinimumLeaf;
        Size first = Minimum(split.First);
        Size second = Minimum(split.Second);
        return split.SideBySide
            ? new(first.Width + Gutter + second.Width, Math.Max(first.Height, second.Height))
            : new(Math.Max(first.Width, second.Width), first.Height + Gutter + second.Height);
    }
}
