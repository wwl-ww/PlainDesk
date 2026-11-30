use std::collections::{HashMap, HashSet};
use std::path::Path;
use std::rc::Rc;

use plaindesk_core::{
    FolderRow, Memo, MemoColor, MemoKind, Partition, PartitionKind, ScriptShell, Workspace,
};
use plaindesk_ui::{BranchView, EntryView, ExtensionView, LayoutPaneView, PartitionView};
use slint::{Color, Image, ModelRc, SharedString, VecModel};

pub fn model<T: Clone + 'static>(rows: Vec<T>) -> ModelRc<T> {
    Rc::new(VecModel::from(rows)).into()
}

#[derive(Clone)]
pub enum Source {
    Empty,
    AllEntries,
    Layout(String),
}

#[derive(Clone, Copy)]
struct Area {
    left: f32,
    top: f32,
    width: f32,
    height: f32,
}

impl Area {
    const FULL: Self = Self {
        left: 0.0,
        top: 0.0,
        width: 1.0,
        height: 1.0,
    };
}

pub struct Projection {
    images: HashMap<String, Image>,
    pub extensions: ModelRc<ExtensionView>,
}

impl Projection {
    pub fn new(extensions: Vec<plaindesk_plugins::TextRegion>) -> Self {
        Self {
            images: HashMap::new(),
            extensions: model(
                extensions
                    .into_iter()
                    .map(|region| ExtensionView {
                        id: region.id.into(),
                        title: region.title.into(),
                        body: region.text.into(),
                    })
                    .collect(),
            ),
        }
    }

    pub fn render(
        &mut self,
        workspace: &Workspace,
        source: &Source,
        query: &str,
    ) -> Vec<PartitionView> {
        let mut rows = Vec::new();
        match source {
            Source::Empty => {}
            Source::AllEntries => rows.push(PartitionView {
                id: workspace.main_partition_id.as_str().into(),
                title: "备忘".into(),
                kind: "notes".into(),
                entries: entry_rows(
                    workspace,
                    workspace.entries_without_partitions(""),
                    false,
                    query,
                ),
                ..geometry(Area::FULL)
            }),
            Source::Layout(key) => {
                if let Some(root) = workspace.layouts.get(key) {
                    layout_areas(root, Area::FULL, &mut |partition, area| {
                        rows.push(self.partition_view(workspace, partition, query, area));
                    });
                }
            }
        }
        rows
    }

    fn partition_view(
        &mut self,
        workspace: &Workspace,
        partition: &Partition,
        query: &str,
        area: Area,
    ) -> PartitionView {
        let (branches, active_branch) = if partition.kind == PartitionKind::Notes {
            let mut branches = vec![BranchView {
                id: SharedString::default(),
                name: "main".into(),
            }];
            branches.extend(partition.branches.iter().map(|branch| BranchView {
                id: branch.id.as_str().into(),
                name: branch.name.as_str().into(),
            }));
            let active = partition
                .active_branch_id
                .as_ref()
                .and_then(|id| {
                    partition
                        .branches
                        .iter()
                        .position(|branch| branch.id == *id)
                })
                .map_or(0, |index| index as i32 + 1);
            (model(branches), active)
        } else {
            (ModelRc::default(), 0)
        };
        let image = partition
            .image_path
            .as_ref()
            .map(|path| {
                self.images
                    .entry(path.clone())
                    .or_insert_with(|| Image::load_from_path(Path::new(path)).unwrap_or_default())
                    .clone()
            })
            .unwrap_or_default();
        PartitionView {
            id: partition.id.as_str().into(),
            title: partition.caption().into(),
            kind: crate::settings::kind_name(partition.kind).into(),
            image,
            branches,
            active_branch,
            entries: entry_rows(
                workspace,
                workspace.entries_for(partition, ""),
                false,
                query,
            ),
            ..geometry(area)
        }
    }
}

pub fn layout_panes(root: Option<&Partition>) -> ModelRc<LayoutPaneView> {
    let mut rows = Vec::new();
    if let Some(root) = root {
        layout_areas(root, Area::FULL, &mut |pane, area| {
            rows.push(LayoutPaneView {
                id: pane.id.as_str().into(),
                title: pane.caption().into(),
                kind: crate::settings::kind_name(pane.kind).into(),
                source: crate::settings::source_name(pane.source).into(),
                image_path: pane.image_path.as_deref().unwrap_or_default().into(),
                left: area.left,
                top: area.top,
                width: area.width,
                height: area.height,
            });
        });
    }
    model(rows)
}

fn layout_areas(partition: &Partition, area: Area, place: &mut impl FnMut(&Partition, Area)) {
    let Some(split) = &partition.split else {
        place(partition, area);
        return;
    };
    let ratio = split.ratio.clamp(0.05, 0.95) as f32;
    let (first, second) = if split.side_by_side {
        let cut = area.width * ratio;
        (
            Area { width: cut, ..area },
            Area {
                left: area.left + cut,
                width: area.width - cut,
                ..area
            },
        )
    } else {
        let cut = area.height * ratio;
        (
            Area {
                height: cut,
                ..area
            },
            Area {
                top: area.top + cut,
                height: area.height - cut,
                ..area
            },
        )
    };
    layout_areas(&split.first, first, place);
    layout_areas(&split.second, second, place);
}

fn geometry(area: Area) -> PartitionView {
    PartitionView {
        left: area.left,
        top: area.top,
        width: area.width,
        height: area.height,
        ..Default::default()
    }
}

pub fn kind_name(kind: MemoKind) -> &'static str {
    match kind {
        MemoKind::Memo => "memo",
        MemoKind::Script => "script",
        MemoKind::Link => "link",
        MemoKind::Software => "software",
        MemoKind::Todo => "todo",
        MemoKind::Tip => "tip",
        MemoKind::File => "file",
        MemoKind::Folder => "folder",
    }
}

pub fn parse_kind(kind: &str) -> Option<MemoKind> {
    [
        MemoKind::Memo,
        MemoKind::Script,
        MemoKind::Link,
        MemoKind::Software,
        MemoKind::Todo,
        MemoKind::Tip,
        MemoKind::File,
        MemoKind::Folder,
    ]
    .into_iter()
    .find(|candidate| kind_name(*candidate) == kind)
}

pub fn script_shell_name(shell: ScriptShell) -> &'static str {
    match shell {
        ScriptShell::PowerShell => "powershell",
        ScriptShell::Cmd => "cmd",
    }
}

pub fn entry_rows(
    workspace: &Workspace,
    entries: Vec<&Memo>,
    reference: bool,
    query: &str,
) -> ModelRc<EntryView> {
    let preview_query = query.trim().to_lowercase();
    let favorites: HashSet<_> = workspace
        .preferences
        .favorites
        .iter()
        .map(String::as_str)
        .collect();
    model(
        workspace
            .folder_rows(entries, reference, query)
            .into_iter()
            .map(|row| {
                entry(
                    &row,
                    favorites.contains(row.memo.id.as_str()),
                    &preview_query,
                )
            })
            .collect(),
    )
}

fn entry(row: &FolderRow<'_>, favorite: bool, query: &str) -> EntryView {
    let memo = row.memo;
    let label = match (memo.kind, memo.shell) {
        (MemoKind::Script, ScriptShell::Cmd) => "CMD",
        (MemoKind::Script, ScriptShell::PowerShell) => "PowerShell",
        _ => memo.kind.label(),
    };
    let color = match memo.color {
        MemoColor::Default => Color::default(),
        MemoColor::Blue => Color::from_rgb_u8(0x91, 0xc7, 0xf3),
        MemoColor::Purple => Color::from_rgb_u8(0xbd, 0xa6, 0xe8),
        MemoColor::Green => Color::from_rgb_u8(0x59, 0xc9, 0xa5),
        MemoColor::Gold => Color::from_rgb_u8(0xe5, 0xc0, 0x7b),
        MemoColor::Red => Color::from_rgb_u8(0xf3, 0x98, 0xa0),
    };
    EntryView {
        id: memo.id.as_str().into(),
        title: memo.title.as_deref().unwrap_or_default().into(),
        preview: row
            .caption
            .map(SharedString::from)
            .unwrap_or_else(|| memo_preview(memo, query)),
        body: memo.text.as_str().into(),
        kind: kind_name(memo.kind).into(),
        label: label.into(),
        completed: memo.completed,
        emphasized: memo.emphasized,
        color,
        favorite,
        script_shell: script_shell_name(memo.shell).into(),
        folder_expanded: row.expanded,
        folder_member: row.is_member,
    }
}

fn memo_preview(memo: &Memo, query: &str) -> SharedString {
    if memo.kind == MemoKind::Folder {
        return memo.preview().into();
    }
    let source = memo
        .title
        .as_deref()
        .filter(|title| !title.trim().is_empty())
        .unwrap_or(&memo.text);
    let mut remaining = source;
    let (heading, continued) = loop {
        let Some(end) = remaining.find(['\r', '\n']) else {
            break (remaining, false);
        };
        let (line, tail) = remaining.split_at(end);
        remaining = tail.strip_prefix("\r\n").unwrap_or(&tail[1..]);
        if !line.trim().is_empty() {
            break (line, !remaining.is_empty());
        }
    };
    if !query.is_empty()
        && let Some(excerpt) = memo
            .text
            .lines()
            .map(str::trim)
            .find(|line| *line != heading.trim() && line.to_lowercase().contains(query))
    {
        return if heading.trim().is_empty() {
            excerpt.into()
        } else {
            format!("{excerpt}  ·  {}", heading.trim()).into()
        };
    }
    let heading = heading.replace('\t', "    ");
    if continued {
        format!("{heading}…").into()
    } else {
        heading.into()
    }
}
