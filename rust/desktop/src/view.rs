use std::collections::{HashMap, HashSet};
use std::path::Path;
use std::rc::Rc;

use plaindesk_core::{
    FolderRow, Memo, MemoColor, MemoKind, Partition, PartitionKind, ScriptShell, Workspace,
};
use plaindesk_ui::{BranchView, EntryView, ExtensionView, PartitionView};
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
        let area = Area {
            left: 0.0,
            top: 0.0,
            width: 1.0,
            height: 1.0,
        };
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
                ..geometry(area)
            }),
            Source::Layout(key) => {
                if let Some(root) = workspace.layouts.get(key) {
                    self.arrange(workspace, root, query, area, &mut rows);
                }
            }
        }
        rows
    }

    fn arrange(
        &mut self,
        workspace: &Workspace,
        partition: &Partition,
        query: &str,
        area: Area,
        rows: &mut Vec<PartitionView>,
    ) {
        if let Some(split) = &partition.split {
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
            self.arrange(workspace, &split.first, query, first, rows);
            self.arrange(workspace, &split.second, query, second, rows);
            return;
        }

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
        rows.push(PartitionView {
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
        });
    }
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
            .map(|row| entry(&row, favorites.contains(row.memo.id.as_str())))
            .collect(),
    )
}

fn entry(row: &FolderRow<'_>, favorite: bool) -> EntryView {
    let memo = row.memo;
    let label = match (memo.kind, memo.shell) {
        (MemoKind::Script, ScriptShell::Cmd) => "CMD",
        (MemoKind::Script, ScriptShell::PowerShell) => "PowerShell",
        _ => memo.kind.label(),
    };
    let color = match memo.color {
        MemoColor::Default => Color::default(),
        MemoColor::Blue => Color::from_rgb_u8(113, 179, 245),
        MemoColor::Purple => Color::from_rgb_u8(201, 146, 234),
        MemoColor::Green => Color::from_rgb_u8(151, 204, 122),
        MemoColor::Gold => Color::from_rgb_u8(232, 194, 118),
        MemoColor::Red => Color::from_rgb_u8(242, 139, 143),
    };
    EntryView {
        id: memo.id.as_str().into(),
        title: memo.title.as_deref().unwrap_or_default().into(),
        preview: row.caption.unwrap_or_else(|| memo.preview()).into(),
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
