use plaindesk_core::{PartitionContent, PartitionKind};

pub fn kind_name(kind: PartitionKind) -> &'static str {
    match kind {
        PartitionKind::Notes => "notes",
        PartitionKind::View => "view",
        PartitionKind::Blank => "blank",
        PartitionKind::Image => "image",
    }
}

pub fn parse_kind(kind: &str) -> Option<PartitionKind> {
    [
        PartitionKind::Notes,
        PartitionKind::View,
        PartitionKind::Blank,
        PartitionKind::Image,
    ]
    .into_iter()
    .find(|candidate| kind_name(*candidate) == kind)
}

pub fn source_name(source: PartitionContent) -> &'static str {
    match source {
        PartitionContent::Own => "own",
        PartitionContent::Memo => "memo",
        PartitionContent::Script => "script",
        PartitionContent::Link => "link",
        PartitionContent::Software => "software",
        PartitionContent::File => "file",
        PartitionContent::Todo => "todo",
        PartitionContent::Tip => "tip",
        PartitionContent::Favorites => "favorites",
    }
}

pub fn parse_source(source: &str) -> Option<PartitionContent> {
    [
        PartitionContent::Own,
        PartitionContent::Memo,
        PartitionContent::Script,
        PartitionContent::Link,
        PartitionContent::Software,
        PartitionContent::File,
        PartitionContent::Todo,
        PartitionContent::Tip,
        PartitionContent::Favorites,
    ]
    .into_iter()
    .find(|candidate| source_name(*candidate) == source)
}
