use std::borrow::Cow;
use std::collections::{HashMap, HashSet};
use std::path::Path;
use std::rc::Rc;

use plaindesk_core::{
    FolderRow, ImageFit, ImagePresentation, Memo, MemoColor, MemoKind, Partition, PartitionKind,
    ScriptShell, Workspace,
};
use plaindesk_ui::{
    BranchView, EntryView, ExtensionView, LayoutPaneView, PartitionDivider, PartitionView,
    PicturePlacement, SplitHandleView,
};
use slint::{Color, Image, ModelRc, SharedString, VecModel};

mod grid;
mod image_layout;
pub use grid::{grid_icon_label, grid_icons, pack_grid, parse_grid_tile};
pub use image_layout::{ImageViewport, fit_image_partition};

pub fn model<T: Clone + 'static>(rows: Vec<T>) -> ModelRc<T> {
    Rc::new(VecModel::from(rows)).into()
}

#[derive(Clone)]
pub enum Source {
    Empty,
    AllEntries,
    Layout(String),
}

#[derive(Clone, Copy, PartialEq)]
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

    fn split(self, side_by_side: bool, ratio: f64) -> (Self, Self) {
        let ratio = Self::split_ratio(ratio);
        if side_by_side {
            let cut = self.width * ratio;
            (
                Self { width: cut, ..self },
                Self {
                    left: self.left + cut,
                    width: self.width - cut,
                    ..self
                },
            )
        } else {
            let cut = self.height * ratio;
            (
                Self {
                    height: cut,
                    ..self
                },
                Self {
                    top: self.top + cut,
                    height: self.height - cut,
                    ..self
                },
            )
        }
    }

    fn split_ratio(ratio: f64) -> f32 {
        ratio.clamp(0.05, 0.95) as f32
    }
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

    pub fn render(&mut self, entries: &EntryProjection<'_>, source: &Source) -> Vec<PartitionView> {
        let workspace = entries.workspace;
        let mut rows = Vec::new();
        match source {
            Source::Empty => {}
            Source::AllEntries => rows.push(PartitionView {
                id: workspace.main_partition_id.as_str().into(),
                title: "备忘".into(),
                kind: "notes".into(),
                entries: entries.rows(workspace.entries_without_partitions(""), false),
                ..geometry(Area::FULL)
            }),
            Source::Layout(key) => {
                if let Some(root) = workspace.layouts.get(key) {
                    layout_areas(root, Area::FULL, None, &mut |partition, area| {
                        rows.push(self.partition_view(entries, partition, area));
                    });
                }
            }
        }
        rows
    }

    fn partition_view(
        &mut self,
        entries: &EntryProjection<'_>,
        partition: &Partition,
        area: Area,
    ) -> PartitionView {
        let (branches, active_branch) = if partition.kind.owns_entries() {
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
        PartitionView {
            id: partition.id.as_str().into(),
            title: partition.caption().into(),
            kind: crate::settings::kind_name(partition.kind).into(),
            image: self.partition_image(partition),
            picture: picture_placement(partition.image_presentation),
            branches,
            active_branch,
            grid_rows: if partition.kind == PartitionKind::Grid {
                model(
                    partition
                        .grid_rows
                        .iter()
                        .filter(|row| row.branch_id == partition.active_branch_id)
                        .map(|row| row.id.as_str().into())
                        .collect(),
                )
            } else {
                Default::default()
            },
            entries: entries.rows(entries.workspace.entries_for(partition, ""), false),
            ..geometry(area)
        }
    }
    pub fn preview_image(&mut self, path: &str) -> Result<Image, String> {
        let image = Image::load_from_path(Path::new(path)).map_err(|error| error.to_string())?;
        if let Some(cached) = self.images.get_mut(path) {
            *cached = image.clone();
        }
        Ok(image)
    }

    pub fn retain_partition_images(&mut self, workspace: &Workspace) {
        let paths: HashSet<_> = workspace
            .layouts
            .values()
            .flat_map(Partition::leaves)
            .filter(|partition| partition.kind == PartitionKind::Image)
            .filter_map(|partition| partition.image_path.as_deref())
            .collect();
        self.images.retain(|path, _| paths.contains(path.as_str()));
    }

    pub fn partition_image(&mut self, partition: &Partition) -> Image {
        if partition.kind == PartitionKind::Image
            && let Some(path) = &partition.image_path
        {
            return self.stored_image(path);
        }
        Image::default()
    }

    pub fn stored_image(&mut self, path: &str) -> Image {
        if let Some(image) = self.images.get(path) {
            return image.clone();
        }
        let image = Image::load_from_path(Path::new(path)).unwrap_or_default();
        self.images.insert(path.to_owned(), image.clone());
        image
    }

    pub fn layout_panes(
        root: Option<&Partition>,
        resize: Option<(&str, f32)>,
    ) -> ModelRc<LayoutPaneView> {
        let mut rows = Vec::new();
        if let Some(root) = root {
            layout_areas(root, Area::FULL, resize, &mut |pane, area| {
                rows.push(LayoutPaneView {
                    id: pane.id.as_str().into(),
                    title: pane.caption().into(),
                    name: pane.name.as_deref().unwrap_or_default().into(),
                    kind: crate::settings::kind_name(pane.kind).into(),
                    source: crate::settings::source_name(pane.source).into(),
                    image_path: pane.image_path.as_deref().unwrap_or_default().into(),
                    picture: picture_placement(pane.image_presentation),
                    left: area.left,
                    top: area.top,
                    width: area.width,
                    height: area.height,
                });
            });
        }
        model(rows)
    }
}

pub fn split_handles(
    root: Option<&Partition>,
    resize: Option<(&str, f32)>,
) -> Vec<SplitHandleView> {
    let mut handles = Vec::new();
    if let Some(root) = root {
        walk_layout(root, Area::FULL, resize, &mut |pane, area, ratio| {
            if let Some((vertical, ratio)) = ratio {
                handles.push(SplitHandleView {
                    id: pane.id.as_str().into(),
                    left: area.left,
                    top: area.top,
                    width: area.width,
                    height: area.height,
                    ratio,
                    vertical,
                });
            }
        });
    }
    handles
}

pub fn resize_partitions(
    root: &Partition,
    partitions: &VecModel<PartitionView>,
) -> Vec<PartitionView> {
    use slint::Model;

    let mut rows = Vec::new();
    let mut index = 0;
    layout_areas(root, Area::FULL, None, &mut |pane, area| {
        let row_index = index;
        index += 1;
        let Some(mut row) = partitions
            .row_data(row_index)
            .filter(|row| row.id == pane.id.as_str())
        else {
            return;
        };
        let old = Area {
            left: row.left,
            top: row.top,
            width: row.width,
            height: row.height,
        };
        if old != area {
            row.left = area.left;
            row.top = area.top;
            row.width = area.width;
            row.height = area.height;
            partitions.set_row_data(row_index, row.clone());
        }
        rows.push(row);
    });
    rows
}

fn picture_placement(options: ImagePresentation) -> PicturePlacement {
    PicturePlacement {
        cover: options.fit == ImageFit::Cover,
        zoom: i32::from(options.zoom_percent),
        crop_x: i32::from(options.crop_x),
        crop_y: i32::from(options.crop_y),
    }
}

pub fn dividers(panes: &[PartitionView]) -> Vec<PartitionDivider> {
    let text_panes: Vec<_> = panes.iter().filter(|pane| displays_entries(pane)).collect();
    let mut dividers = Vec::new();
    for (index, first) in text_panes.iter().enumerate() {
        let first_x = (first.left, first.left + first.width);
        let first_y = (first.top, first.top + first.height);
        for second in &text_panes[index + 1..] {
            let second_x = (second.left, second.left + second.width);
            let second_y = (second.top, second.top + second.height);
            if let Some(left) = shared_edge(first_x, second_x)
                && let Some((top, length)) = intersection(first_y, second_y)
            {
                dividers.push(PartitionDivider {
                    left,
                    top,
                    length,
                    vertical: true,
                });
            }
            if let Some(top) = shared_edge(first_y, second_y)
                && let Some((left, length)) = intersection(first_x, second_x)
            {
                dividers.push(PartitionDivider {
                    left,
                    top,
                    length,
                    vertical: false,
                });
            }
        }
    }
    dividers
}

pub fn displays_entries(pane: &PartitionView) -> bool {
    matches!(pane.kind.as_str(), "notes" | "grid" | "view")
}

// Split coordinates are expressed as fractions, so adjacent edges can differ by roundoff.
const EDGE_TOLERANCE: f32 = 8.0 * f32::EPSILON;

fn shared_edge(first: (f32, f32), second: (f32, f32)) -> Option<f32> {
    if (first.1 - second.0).abs() <= EDGE_TOLERANCE {
        Some(second.0)
    } else if (second.1 - first.0).abs() <= EDGE_TOLERANCE {
        Some(first.0)
    } else {
        None
    }
}

fn intersection(first: (f32, f32), second: (f32, f32)) -> Option<(f32, f32)> {
    let start = first.0.max(second.0);
    let length = first.1.min(second.1) - start;
    (length > EDGE_TOLERANCE).then_some((start, length))
}

fn layout_areas(
    partition: &Partition,
    area: Area,
    resize: Option<(&str, f32)>,
    place: &mut impl FnMut(&Partition, Area),
) {
    walk_layout(partition, area, resize, &mut |pane, area, split| {
        if split.is_none() {
            place(pane, area);
        }
    });
}

fn walk_layout(
    partition: &Partition,
    area: Area,
    resize: Option<(&str, f32)>,
    visit: &mut impl FnMut(&Partition, Area, Option<(bool, f32)>),
) {
    let Some(split) = &partition.split else {
        visit(partition, area, None);
        return;
    };
    let ratio = resize
        .filter(|(id, _)| *id == partition.id)
        .map_or(split.ratio, |(_, ratio)| f64::from(ratio));
    visit(
        partition,
        area,
        Some((split.side_by_side, Area::split_ratio(ratio))),
    );
    let (first, second) = area.split(split.side_by_side, ratio);
    walk_layout(&split.first, first, resize, visit);
    walk_layout(&split.second, second, resize, visit);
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

pub struct EntryProjection<'a> {
    workspace: &'a Workspace,
    favorites: HashSet<&'a str>,
    query: String,
}

impl<'a> EntryProjection<'a> {
    pub fn new(workspace: &'a Workspace, query: &str) -> Self {
        Self {
            workspace,
            favorites: workspace
                .preferences
                .favorites
                .iter()
                .map(String::as_str)
                .collect(),
            query: query.trim().to_lowercase(),
        }
    }

    pub fn rows(&self, entries: Vec<&Memo>, reference: bool) -> ModelRc<EntryView> {
        if entries.is_empty() {
            return ModelRc::default();
        }
        model(
            self.workspace
                .folder_rows(entries, reference, &self.query)
                .into_iter()
                .map(|row| {
                    entry(
                        &row,
                        self.favorites.contains(row.memo.id.as_str()),
                        &self.query,
                    )
                })
                .collect(),
        )
    }

    pub fn reference_rows(&self) -> ModelRc<EntryView> {
        let favorites = &self.workspace.preferences.favorites;
        if favorites.len() <= 1 {
            return self.rows(
                favorites
                    .iter()
                    .filter_map(|id| self.workspace.memo(id))
                    .collect(),
                true,
            );
        }
        let mut by_id = HashMap::with_capacity(self.favorites.len());
        for memo in &self.workspace.memos {
            if self.favorites.contains(memo.id.as_str()) {
                by_id.entry(memo.id.as_str()).or_insert(memo);
                if by_id.len() == self.favorites.len() {
                    break;
                }
            }
        }
        self.rows(
            favorites
                .iter()
                .filter_map(|id| by_id.get(id.as_str()).copied())
                .collect(),
            true,
        )
    }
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
            .map(|caption| bounded_preview(caption).as_ref().into())
            .unwrap_or_else(|| memo_preview(memo, query)),
        kind: kind_name(memo.kind).into(),
        label: label.into(),
        completed: memo.completed,
        emphasized: memo.emphasized,
        color,
        favorite,
        script_shell: script_shell_name(memo.shell).into(),
        folder_expanded: row.expanded,
        folder_member: row.is_member,
        grid_label: grid::label(row.caption.unwrap_or_else(|| memo.preview())).into(),
        grid_icon: memo
            .grid_icon
            .map(grid::icon_key)
            .unwrap_or_default()
            .into(),
        grid_row_id: memo.grid_row.as_deref().unwrap_or_default().into(),
    }
}

fn memo_preview(memo: &Memo, query: &str) -> SharedString {
    if memo.kind == MemoKind::Folder || memo.is_grid_spacer() {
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
    let trimmed_heading = heading.trim();
    if !query.is_empty()
        && let Some(excerpt) = memo.text.lines().map(str::trim).find(|line| {
            *line != trimmed_heading
                && (line.contains(query) || line.to_lowercase().contains(query))
        })
    {
        return if trimmed_heading.is_empty() {
            bounded_preview(excerpt).as_ref().into()
        } else {
            format!(
                "{}  ·  {}",
                bounded_preview(excerpt),
                bounded_preview(trimmed_heading)
            )
            .into()
        };
    }
    let heading = bounded_preview(heading);
    let heading = if heading.contains('\t') {
        heading.replace('\t', "    ").into()
    } else {
        heading
    };
    if continued && !heading.ends_with('…') {
        format!("{heading}…").into()
    } else {
        heading.as_ref().into()
    }
}

fn bounded_preview(value: &str) -> Cow<'_, str> {
    if let Some((end, _)) = value.char_indices().nth(240) {
        return format!("{}…", &value[..end]).into();
    }
    value.into()
}

#[cfg(test)]
mod entry_tests {
    use super::*;
    use slint::Model;

    #[test]
    fn favorite_projection_keeps_preference_order_and_search_excerpts() {
        let mut workspace = Workspace::default();
        let earlier = Memo::new("标题\n运行 RUN".into());
        let later = Memo::new("另一条".into());
        workspace.preferences.favorites =
            vec![later.id.clone(), "missing".into(), earlier.id.clone()];
        workspace.memos = vec![earlier, later];

        let rows = EntryProjection::new(&workspace, "").reference_rows();
        assert_eq!(rows.row_count(), 2);
        assert_eq!(rows.row_data(0).unwrap().preview, "另一条");
        assert!(rows.row_data(1).unwrap().favorite);

        let filtered = EntryProjection::new(&workspace, "  RuN ").reference_rows();
        assert_eq!(filtered.row_count(), 1);
        assert_eq!(filtered.row_data(0).unwrap().preview, "运行 RUN  ·  标题");
    }
}

#[cfg(test)]
mod divider_tests {
    use super::*;

    fn pane(kind: &str, left: f32, top: f32, width: f32, height: f32) -> PartitionView {
        PartitionView {
            kind: kind.into(),
            left,
            top,
            width,
            height,
            ..Default::default()
        }
    }

    #[test]
    fn blank_pane_does_not_leave_a_line_on_either_side() {
        let blank = pane("blank", 0.25, 0.0, 0.5, 1.0);
        let left = pane("notes", 0.0, 0.0, 0.25, 1.0);
        let right = pane("image", 0.75, 0.0, 0.25, 1.0);
        assert!(dividers(&[left, blank, right]).is_empty());
    }

    #[test]
    fn divider_stops_at_the_edge_of_a_blank_or_image_neighbor() {
        let left = pane("notes", 0.0, 0.0, 0.5, 1.0);
        let bottom_right = pane("view", 0.5, 0.5, 0.5, 0.5);
        for kind in ["blank", "image"] {
            let top_right = pane(kind, 0.5, 0.0, 0.5, 0.5);
            let result = dividers(&[left.clone(), top_right, bottom_right.clone()]);
            assert_eq!(result.len(), 1);
            let line = &result[0];
            assert!(line.vertical);
            assert_eq!((line.left, line.top, line.length), (0.5, 0.5, 0.5));
        }
    }

    #[test]
    fn ordinary_horizontal_divider_is_preserved() {
        let top = pane("view", 0.0, 0.0, 1.0, 0.5);
        let bottom = pane("notes", 0.0, 0.5, 1.0, 0.5);
        let result = dividers(&[top, bottom]);
        assert_eq!(result.len(), 1);
        let line = &result[0];
        assert!(!line.vertical);
        assert_eq!((line.left, line.top, line.length), (0.0, 0.5, 1.0));
    }
}
