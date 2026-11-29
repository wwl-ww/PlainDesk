namespace PlainDesk;

internal sealed record Memo(Guid Id, string Text)
{
    public static Memo Create(string text) => new(Guid.NewGuid(), text);
}

internal sealed record MemoDraft(Guid? MemoId, string Text, Guid? NewMemoId = null, string? OriginalText = null);

internal sealed record DesktopPreferences(string? DisplayId = null, int TextSize = 115, int ListWidth = 740,
    bool Wrap = true, int TabWidth = 4);
