use serde::{Deserialize, Serialize};
use std::collections::{BTreeMap, HashMap, HashSet};
use uuid::Uuid;

#[derive(Debug, Clone, Copy, Default, PartialEq, Eq, Serialize, Deserialize)]
#[serde(rename_all = "snake_case")]
pub enum MemoKind {
    #[default]
    Memo,
    Script,
    Link,
    Software,
    Todo,
    Tip,
    File,
    Folder,
}

impl MemoKind {
    pub fn label(self) -> &'static str {
        match self {
            Self::Memo => "备忘",
            Self::Script => "脚本",
            Self::Link => "链接",
            Self::Software => "软件",
            Self::Todo => "待办",
            Self::Tip => "贴士",
            Self::File => "文件",
            Self::Folder => "文件夹",
        }
    }
}

#[derive(Debug, Clone, Copy, Default, PartialEq, Eq, Serialize, Deserialize)]
#[serde(rename_all = "snake_case")]
pub enum ScriptShell {
    #[default]
    PowerShell,
    Cmd,
}

#[derive(Debug, Clone, Copy, Default, PartialEq, Eq, Serialize, Deserialize)]
#[serde(rename_all = "snake_case")]
pub enum MemoColor {
    #[default]
    Default,
    Blue,
    Purple,
    Green,
    Gold,
    Red,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq, Serialize, Deserialize)]
#[serde(rename_all = "snake_case")]
pub enum GridIcon {
    Note,
    Star,
    Folder,
    Link,
    Window,
    Task,
    Bulb,
    Terminal,
    Image,
    Calendar,
    Clock,
    Music,
    Home,
    Bookmark,
    Pin,
    Heart,
    Mail,
    Briefcase,
    Book,
    Chat,
    Chart,
    Flag,
    Camera,
    Play,
    Microphone,
    Headphones,
    Sun,
    Moon,
    Cloud,
    Coffee,
    Location,
    Gift,
    Code,
    Download,
    Lock,
    Globe,
    Blank,
}

#[derive(Debug, Clone, PartialEq, Eq, Serialize, Deserialize)]
pub struct Memo {
    pub id: String,
    pub text: String,
    pub kind: MemoKind,
    pub title: Option<String>,
    pub completed: bool,
    pub shell: ScriptShell,
    pub color: MemoColor,
    pub emphasized: bool,
    pub script_needs_review: bool,
    pub group: Option<String>,
    pub partition_id: Option<String>,
    pub branch_id: Option<String>,
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub grid_icon: Option<GridIcon>,
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub grid_row: Option<String>,
}

impl Memo {
    pub fn new(text: String) -> Self {
        Self {
            id: Uuid::new_v4().to_string(),
            text,
            kind: MemoKind::Memo,
            title: None,
            completed: false,
            shell: ScriptShell::PowerShell,
            color: MemoColor::Default,
            emphasized: false,
            script_needs_review: false,
            group: None,
            partition_id: None,
            branch_id: None,
            grid_icon: None,
            grid_row: None,
        }
    }

    pub fn preview(&self) -> &str {
        if self.is_grid_spacer() {
            return "空白图标";
        }
        let source = self
            .title
            .as_deref()
            .filter(|s| !s.trim().is_empty())
            .unwrap_or(if self.kind == MemoKind::Folder {
                self.kind.label()
            } else {
                &self.text
            });
        source
            .split(['\r', '\n'])
            .find(|line| !line.trim().is_empty())
            .map(str::trim)
            .unwrap_or("（无内容）")
    }

    pub fn folder_member_ids(&self) -> impl Iterator<Item = String> + '_ {
        self.text
            .lines()
            .filter_map(|line| Uuid::parse_str(line.trim()).ok())
            .filter(|id| !id.is_nil())
            .map(|id| id.to_string())
    }

    pub(crate) fn matches(&self, query: &str) -> bool {
        query.is_empty()
            || (!self.is_grid_spacer()
                && (self
                    .title
                    .as_ref()
                    .is_some_and(|title| contains_lowercase(title, query))
                    || (self.kind != MemoKind::Folder && contains_lowercase(&self.text, query))
                    || self.kind.label().contains(query)
                    || (self.kind == MemoKind::Script
                        && match self.shell {
                            ScriptShell::Cmd => "cmd",
                            ScriptShell::PowerShell => "powershell",
                        }
                        .contains(query))))
    }

    pub fn is_grid_spacer(&self) -> bool {
        self.grid_icon == Some(GridIcon::Blank)
    }
}

pub(crate) fn contains_lowercase(text: &str, query: &str) -> bool {
    text.contains(query) || text.to_lowercase().contains(query)
}

#[derive(Debug, Clone, Copy, Default, PartialEq, Eq, Serialize, Deserialize)]
#[serde(rename_all = "snake_case")]
pub enum PartitionKind {
    #[default]
    Notes,
    View,
    Blank,
    Image,
    Grid,
}

impl PartitionKind {
    pub fn owns_entries(self) -> bool {
        matches!(self, Self::Notes | Self::Grid)
    }
}

#[derive(Debug, Clone, Copy, Default, PartialEq, Eq, Serialize, Deserialize)]
#[serde(rename_all = "snake_case")]
pub enum PartitionContent {
    #[default]
    Own,
    Memo,
    Script,
    Link,
    Software,
    File,
    Todo,
    Tip,
    Favorites,
}

impl PartitionContent {
    fn memo_kind(self) -> Option<MemoKind> {
        match self {
            Self::Own | Self::Memo => Some(MemoKind::Memo),
            Self::Script => Some(MemoKind::Script),
            Self::Link => Some(MemoKind::Link),
            Self::Software => Some(MemoKind::Software),
            Self::File => Some(MemoKind::File),
            Self::Todo => Some(MemoKind::Todo),
            Self::Tip => Some(MemoKind::Tip),
            Self::Favorites => None,
        }
    }
}

#[derive(Debug, Clone, PartialEq, Eq, Serialize, Deserialize)]
pub struct Branch {
    pub id: String,
    pub name: String,
}

#[derive(Debug, Clone, Copy, Default, PartialEq, Eq, Serialize, Deserialize)]
#[serde(rename_all = "snake_case")]
pub enum ImageFit {
    #[default]
    Contain,
    Cover,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq, Serialize, Deserialize)]
pub struct ImagePresentation {
    pub fit: ImageFit,
    pub zoom_percent: u16,
    pub crop_x: i16,
    pub crop_y: i16,
}

impl Default for ImagePresentation {
    fn default() -> Self {
        Self {
            fit: ImageFit::Contain,
            zoom_percent: 100,
            crop_x: 0,
            crop_y: 0,
        }
    }
}

impl ImagePresentation {
    fn is_default(&self) -> bool {
        *self == Self::default()
    }

    pub fn is_valid(self) -> bool {
        (25..=400).contains(&self.zoom_percent)
            && (-100..=100).contains(&self.crop_x)
            && (-100..=100).contains(&self.crop_y)
    }
}

#[derive(Debug, Clone, PartialEq, Serialize, Deserialize)]
pub struct Partition {
    pub id: String,
    pub name: Option<String>,
    pub kind: PartitionKind,
    pub source: PartitionContent,
    pub image_path: Option<String>,
    #[serde(default, skip_serializing_if = "ImagePresentation::is_default")]
    pub image_presentation: ImagePresentation,
    pub branches: Vec<Branch>,
    pub active_branch_id: Option<String>,
    pub split: Option<PartitionSplit>,
    #[serde(default, skip_serializing_if = "Vec::is_empty")]
    pub grid_rows: Vec<GridLayoutRow>,
}

#[derive(Debug, Clone, PartialEq, Eq, Serialize, Deserialize)]
pub struct GridLayoutRow {
    pub id: String,
    pub branch_id: Option<String>,
}

#[derive(Debug, Clone, PartialEq, Serialize, Deserialize)]
pub struct PartitionSplit {
    pub side_by_side: bool,
    pub ratio: f64,
    pub first: Box<Partition>,
    pub second: Box<Partition>,
}

impl Partition {
    pub fn new(kind: PartitionKind) -> Self {
        Self {
            id: Uuid::new_v4().to_string(),
            name: None,
            kind,
            source: match kind {
                PartitionKind::View => PartitionContent::Memo,
                _ => PartitionContent::Own,
            },
            image_path: None,
            image_presentation: ImagePresentation::default(),
            branches: Vec::new(),
            active_branch_id: None,
            split: None,
            grid_rows: Vec::new(),
        }
    }

    pub fn caption(&self) -> &str {
        self.name
            .as_deref()
            .map(str::trim)
            .filter(|s| !s.is_empty())
            .unwrap_or_else(|| match self.kind {
                PartitionKind::Notes => MemoKind::Memo.label(),
                PartitionKind::View => self
                    .source
                    .memo_kind()
                    .map(MemoKind::label)
                    .unwrap_or("收藏"),
                PartitionKind::Blank => "空白分区",
                PartitionKind::Image => "图片分区",
                PartitionKind::Grid => "栅格分区",
            })
    }

    pub fn active_branch(&self) -> Option<&Branch> {
        let active = self.active_branch_id.as_deref()?;
        self.branches.iter().find(|branch| branch.id == active)
    }

    pub fn leaves(&self) -> impl Iterator<Item = &Self> {
        let mut pending = vec![self];
        std::iter::from_fn(move || {
            while let Some(partition) = pending.pop() {
                if let Some(split) = &partition.split {
                    pending.push(&split.second);
                    pending.push(&split.first);
                } else {
                    return Some(partition);
                }
            }
            None
        })
    }

    fn find_leaf_mut(&mut self, id: &str) -> Option<&mut Self> {
        match self.split {
            Some(ref mut split) => split
                .first
                .find_leaf_mut(id)
                .or_else(|| split.second.find_leaf_mut(id)),
            None if self.id == id => Some(self),
            None => None,
        }
    }
}

#[derive(Debug, Clone, Copy, Default, PartialEq, Eq, Serialize, Deserialize)]
#[serde(rename_all = "snake_case")]
pub enum ReferencePlacement {
    #[default]
    Hidden,
    Left,
    Right,
}

#[derive(Debug, Clone, Copy, Default, PartialEq, Eq, Serialize, Deserialize)]
#[serde(rename_all = "snake_case")]
pub enum PartitionMode {
    #[default]
    Automatic,
    Enabled,
    Disabled,
}

#[derive(Debug, Clone, PartialEq, Eq, Serialize, Deserialize)]
pub struct Preferences {
    pub display_id: Option<String>,
    pub text_size: i32,
    pub list_width: i32,
    pub wrap: bool,
    pub tab_width: i32,
    pub reference: ReferencePlacement,
    pub reference_width: i32,
    pub favorites: Vec<String>,
    pub reference_display_id: Option<String>,
    pub open_folders: Vec<String>,
    pub open_reference_folders: Vec<String>,
    #[serde(default)]
    pub partition_mode: PartitionMode,
    #[serde(default)]
    pub appearance: crate::Appearance,
}

impl Default for Preferences {
    fn default() -> Self {
        Self {
            display_id: None,
            text_size: 115,
            list_width: 740,
            wrap: true,
            tab_width: 4,
            reference: ReferencePlacement::Hidden,
            reference_width: 320,
            favorites: Vec::new(),
            reference_display_id: None,
            open_folders: Vec::new(),
            open_reference_folders: Vec::new(),
            partition_mode: PartitionMode::Automatic,
            appearance: crate::Appearance::default(),
        }
    }
}

impl Preferences {
    pub fn normalize(&mut self) {
        self.text_size = self.text_size.clamp(90, 180);
        self.list_width = self.list_width.clamp(420, 1200);
        self.tab_width = self.tab_width.clamp(2, 8);
        self.reference_width = self.reference_width.clamp(220, 520);
        self.appearance.normalize();
    }
}

#[derive(Debug, Clone, PartialEq, Serialize, Deserialize)]
pub struct Workspace {
    pub layouts: BTreeMap<String, Partition>,
    pub main_partition_id: String,
    /// The single-display layout preference from existing workspaces and the starter layout.
    pub partitions_enabled: bool,
    pub legacy_group_panes: BTreeMap<String, String>,
    pub preferences: Preferences,
    pub memos: Vec<Memo>,
}

impl Default for Workspace {
    fn default() -> Self {
        let partition = Partition::new(PartitionKind::Notes);
        let main_partition_id = partition.id.clone();
        Self {
            layouts: BTreeMap::from([(String::new(), partition)]),
            main_partition_id,
            partitions_enabled: false,
            legacy_group_panes: BTreeMap::new(),
            preferences: Preferences::default(),
            memos: Vec::new(),
        }
    }
}

impl Workspace {
    /// Layout and sample entries for the first launch of a new workspace.
    pub fn starter() -> Self {
        let mut workspace = Self::default();
        let notes = workspace.layouts.remove("").unwrap();
        let notes_id = notes.id.clone();
        let mut grid = Partition::new(PartitionKind::Grid);
        grid.name = Some("快捷栅格".into());
        let row_id = Uuid::new_v4().to_string();
        grid.grid_rows = vec![
            GridLayoutRow {
                id: row_id.clone(),
                branch_id: None,
            },
            GridLayoutRow {
                id: Uuid::new_v4().to_string(),
                branch_id: None,
            },
        ];
        let grid_id = grid.id.clone();
        let mut layout = Partition::new(PartitionKind::Notes);
        layout.split = Some(PartitionSplit {
            side_by_side: true,
            ratio: 0.5,
            first: Box::new(notes),
            second: Box::new(grid),
        });
        workspace.layouts.insert(String::new(), layout);
        workspace.partitions_enabled = true;
        workspace.memos = vec![
            Memo {
                title: Some("欢迎使用 PlainDesk".into()),
                kind: MemoKind::Tip,
                partition_id: Some(notes_id.clone()),
                ..Memo::new("这里可以随手记文字和待办。点上方的新增按钮开始，或从右上角的设置调整桌面布局。\n\n按 Win+V 可以在桌面层和前台之间切换。".into())
            },
            Memo {
                title: Some("随手记".into()),
                partition_id: Some(notes_id.clone()),
                ..Memo::new("点击备忘即可复制正文。打开条目菜单可以编辑或删除这条示例。".into())
            },
            Memo {
                title: Some("百度".into()),
                kind: MemoKind::Link,
                partition_id: Some(notes_id.clone()),
                ..Memo::new("https://www.baidu.com/".into())
            },
            Memo {
                title: Some("Hello World".into()),
                kind: MemoKind::Script,
                script_needs_review: true,
                partition_id: Some(notes_id),
                ..Memo::new("Write-Output 'Hello, world!'\nRead-Host 'Press Enter to close' | Out-Null".into())
            },
            Memo {
                title: Some("栅格用法".into()),
                kind: MemoKind::Tip,
                partition_id: Some(grid_id.clone()),
                grid_row: Some(row_id.clone()),
                ..Memo::new("点「新增一行」准备一个空行。鼠标移到已有的行，点行尾的加号可添加长栅格、短栅格或空白图标。".into())
            },
            Memo {
                title: Some("试试待办".into()),
                kind: MemoKind::Todo,
                partition_id: Some(grid_id),
                grid_row: Some(row_id),
                grid_icon: Some(GridIcon::Task),
                ..Memo::new("点击图标切换完成状态。".into())
            },
        ];
        workspace
    }

    pub fn partitions(&self) -> impl Iterator<Item = &Partition> {
        self.layouts.values().flat_map(Partition::leaves)
    }

    pub fn partition(&self, id: &str) -> Option<&Partition> {
        self.partitions().find(|p| p.id == id)
    }

    pub(crate) fn partition_mut(&mut self, id: &str) -> Option<&mut Partition> {
        self.layouts
            .values_mut()
            .find_map(|root| root.find_leaf_mut(id))
    }

    pub fn memo(&self, id: &str) -> Option<&Memo> {
        self.memos.iter().find(|memo| memo.id == id)
    }

    pub fn entries_without_partitions(&self, query: &str) -> Vec<&Memo> {
        let query = query.trim().to_lowercase();
        self.memos
            .iter()
            .filter(|memo| !memo.is_grid_spacer() && memo.matches(&query))
            .collect()
    }

    pub fn owner_of(&self, memo: &Memo) -> &str {
        if let Some(owner) = self
            .recorded_owner(memo)
            .and_then(|recorded| self.partition(recorded))
            && owner.kind.owns_entries()
        {
            return &owner.id;
        }
        &self.main_partition_id
    }

    pub(crate) fn recorded_owner<'a>(&'a self, memo: &'a Memo) -> Option<&'a str> {
        memo.partition_id.as_deref().or_else(|| {
            let group = memo.group.as_deref()?.to_lowercase();
            self.legacy_group_panes.get(&group).map(String::as_str)
        })
    }

    pub fn branch_of<'a>(&self, memo: &'a Memo, partition: &Partition) -> Option<&'a str> {
        let branch = memo.branch_id.as_deref()?;
        (memo.partition_id.as_deref() == Some(&partition.id)
            && partition
                .branches
                .iter()
                .any(|candidate| candidate.id == branch))
        .then_some(branch)
    }

    pub(crate) fn entries_in_branch<'a>(
        &'a self,
        partition: &'a Partition,
        branch: Option<&'a str>,
    ) -> impl Iterator<Item = &'a Memo> {
        let owned: HashSet<&str> = self
            .partitions()
            .filter(|pane| pane.kind.owns_entries())
            .map(|pane| pane.id.as_str())
            .collect();
        self.memos.iter().filter(move |memo| {
            let owner = self
                .recorded_owner(memo)
                .filter(|id| owned.contains(id))
                .unwrap_or(&self.main_partition_id);
            owner == partition.id
                && self.branch_of(memo, partition) == branch
                && (!memo.is_grid_spacer() || memo.partition_id.as_deref() == Some(&partition.id))
        })
    }

    pub(crate) fn ordered_grid_entries<'a>(
        &'a self,
        partition: &'a Partition,
        branch: Option<&'a str>,
    ) -> Vec<&'a Memo> {
        let mut entries: Vec<_> = self.entries_in_branch(partition, branch).collect();
        if !partition.grid_rows.is_empty() {
            let ranks: HashMap<_, _> = partition
                .grid_rows
                .iter()
                .filter(|row| row.branch_id.as_deref() == branch)
                .enumerate()
                .map(|(index, row)| (row.id.as_str(), index + 1))
                .collect();
            entries.sort_by_key(|memo| {
                memo.grid_row
                    .as_deref()
                    .and_then(|id| ranks.get(id))
                    .copied()
                    .unwrap_or(0)
            });
        }
        entries
    }

    /// Selects entries matching the pane and current branch or its collection source.
    pub fn entries_for<'a>(&'a self, partition: &'a Partition, query: &str) -> Vec<&'a Memo> {
        let query = query.trim().to_lowercase();
        let active = partition.active_branch().map(|branch| branch.id.as_str());
        let basics = self
            .memos
            .iter()
            .filter(|memo| !memo.is_grid_spacer() && memo.matches(&query));
        match partition.kind {
            PartitionKind::Grid => self
                .ordered_grid_entries(partition, active)
                .into_iter()
                .filter(|memo| memo.matches(&query))
                .collect(),
            PartitionKind::Notes => self
                .entries_in_branch(partition, active)
                .filter(|memo| !memo.is_grid_spacer() && memo.matches(&query))
                .collect(),
            PartitionKind::View if partition.source == PartitionContent::Favorites => {
                let ids: HashSet<&str> = self
                    .preferences
                    .favorites
                    .iter()
                    .map(String::as_str)
                    .collect();
                let members: HashSet<String> = self
                    .memos
                    .iter()
                    .filter(|memo| memo.kind == MemoKind::Folder && ids.contains(memo.id.as_str()))
                    .flat_map(Memo::folder_member_ids)
                    .collect();
                basics
                    .filter(|memo| {
                        ids.contains(memo.id.as_str())
                            || (memo.kind != MemoKind::Folder && members.contains(&memo.id))
                    })
                    .collect()
            }
            PartitionKind::View => basics
                .filter(|memo| Some(memo.kind) == partition.source.memo_kind())
                .collect(),
            PartitionKind::Blank | PartitionKind::Image => Vec::new(),
        }
    }
}
