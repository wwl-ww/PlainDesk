use crate::{
    Appearance, Branch, GridIcon, GridLayoutRow, LayoutEdit, Memo, MemoColor, MemoKind, Partition,
    PartitionKind, Preferences, ScriptShell, Workspace, folders,
};
use uuid::Uuid;

pub type Revision = u64;

#[derive(Debug, PartialEq)]
pub enum Command {
    SwitchBranch {
        partition_id: String,
        branch_id: Option<String>,
    },
    CreateBranch {
        partition_id: String,
        name: String,
    },
    SaveMemo {
        partition_id: String,
        branch_id: Option<String>,
        memo_id: Option<String>,
        title: String,
        text: String,
        kind: MemoKind,
        shell: ScriptShell,
        grid_tile: Option<GridTile>,
        grid_placement: Option<GridPlacement>,
    },
    AddGridRow {
        partition_id: String,
        branch_id: Option<String>,
    },
    RemoveEmptyGridRow {
        partition_id: String,
        branch_id: Option<String>,
        row_id: String,
    },
    InsertGridSpacer {
        partition_id: String,
        branch_id: Option<String>,
        placement: GridPlacement,
    },
    DeleteMemo {
        memo_id: String,
    },
    InteractMemo {
        memo_id: String,
    },
    CopyMemo {
        memo_id: String,
    },
    SetFavorite {
        memo_id: String,
        favorite: bool,
    },
    SetMemoAppearance {
        memo_id: String,
        color: MemoColor,
        emphasized: bool,
    },
    EditLayout(LayoutEdit),
    UpdatePreferences(Preferences),
    UpdateAppearance(Appearance),
    ToggleFolder {
        memo_id: String,
        reference: bool,
    },
    MoveMemo {
        memo_id: String,
        position: MemoPosition,
    },
    RunConfirmedScript {
        memo_id: String,
        expected_text: String,
        expected_shell: ScriptShell,
    },
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum MemoPosition {
    First,
    Up,
    Down,
    Last,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum GridTile {
    Long,
    Short(GridIcon),
}

#[derive(Debug, Default, PartialEq, Eq)]
pub struct GridPlacement {
    pub row_id: Option<String>,
    pub after_entry: Option<String>,
}

struct MemoEdit {
    partition_id: String,
    branch_id: Option<String>,
    memo_id: Option<String>,
    title: String,
    text: String,
    kind: MemoKind,
    shell: ScriptShell,
    grid_tile: Option<GridTile>,
    grid_placement: Option<GridPlacement>,
}

#[derive(Debug, PartialEq, Eq)]
pub enum Effect {
    CopyText(String),
    Open { kind: MemoKind, target: String },
    ShowMemo { memo_id: String },
    ReviewScript { memo_id: String },
    RunScript { text: String, shell: ScriptShell },
}

#[derive(Debug, PartialEq, Eq)]
pub struct Change {
    pub revision: Revision,
    pub changed: bool,
    pub effect: Option<Effect>,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum DomainError {
    UnknownPartition,
    ReadOnlyPartition,
    InvalidBranch,
    InvalidBranchName,
    DuplicateBranchName,
    UnknownMemo,
    MemoOutsidePartition,
    EmptyMemo,
    InvalidTitle,
    InvalidGridRow,
    GridRowNotEmpty,
    CannotCopyMemo,
    NotAFolder,
    ScriptChanged,
    InvalidDisplay,
    InvalidPartitionName,
    InvalidSplit,
    InvalidImagePresentation,
    LastNotesPartition,
    RevisionExhausted,
}

impl std::fmt::Display for DomainError {
    fn fmt(&self, f: &mut std::fmt::Formatter<'_>) -> std::fmt::Result {
        f.write_str(match self {
            Self::UnknownPartition => "分区不存在。",
            Self::ReadOnlyPartition => "此分区无法添加条目或切换分支。",
            Self::InvalidBranch => "此分区没有该分支。",
            Self::InvalidBranchName => "请输入 1 至 40 个字符的分支名称。",
            Self::DuplicateBranchName => "此分支名称已存在。",
            Self::UnknownMemo => "条目已移除。",
            Self::MemoOutsidePartition => "此分区或分支中找不到该条目。",
            Self::EmptyMemo => "请输入正文。",
            Self::InvalidTitle => "标题请填写一行。",
            Self::InvalidGridRow => "找不到这个栅格行。",
            Self::GridRowNotEmpty => "请先移除这一行的图标。",
            Self::CannotCopyMemo => "此条目无法复制。",
            Self::NotAFolder => "条目已移除或已经不是文件夹。",
            Self::ScriptChanged => "脚本已变更，请重新核对。",
            Self::InvalidDisplay => "显示器 ID 为空。",
            Self::InvalidPartitionName => "分区名称请填写一行。",
            Self::InvalidSplit => "布局中没有该分割线或比例无效。",
            Self::InvalidImagePresentation => "图片的缩放或裁切位置超出了允许范围。",
            Self::LastNotesPartition => "请至少保留一个普通分区或栅格分区。",
            Self::RevisionExhausted => "工作区修订号已达上限。",
        })
    }
}

impl std::error::Error for DomainError {}

pub struct Application {
    workspace: Workspace,
    revision: Revision,
    display_count: usize,
}

impl Application {
    pub fn new(workspace: Workspace) -> Self {
        Self::with_revision(workspace, 0)
    }

    pub fn with_revision(workspace: Workspace, revision: Revision) -> Self {
        Self {
            workspace,
            revision,
            display_count: 0,
        }
    }

    pub fn workspace(&self) -> &Workspace {
        &self.workspace
    }

    pub fn set_display_count(&mut self, count: usize) {
        self.display_count = count;
    }

    pub fn display_count(&self) -> usize {
        self.display_count
    }

    pub fn partitions_active(&self) -> bool {
        use crate::PartitionMode;

        match self.workspace.preferences.partition_mode {
            PartitionMode::Automatic => self.workspace.partitions_enabled || self.display_count > 1,
            PartitionMode::Enabled => true,
            PartitionMode::Disabled => false,
        }
    }

    pub fn revision(&self) -> Revision {
        self.revision
    }

    pub fn dispatch(&mut self, command: Command) -> Result<Change, DomainError> {
        let next = self
            .revision
            .checked_add(1)
            .ok_or(DomainError::RevisionExhausted)?;
        let (changed, effect) = match command {
            Command::SwitchBranch {
                partition_id,
                branch_id,
            } => {
                let partition = self.entry_partition_mut(&partition_id)?;
                validate_branch(partition, branch_id.as_deref())?;
                let changed = partition.active_branch_id != branch_id;
                partition.active_branch_id = branch_id;
                (changed, None)
            }
            Command::CreateBranch { partition_id, name } => {
                let partition = self.entry_partition_mut(&partition_id)?;
                let name = name.trim();
                if name.is_empty()
                    || name.encode_utf16().count() > 40
                    || name.contains(['\r', '\n'])
                {
                    return Err(DomainError::InvalidBranchName);
                }
                let lowercase = name.to_lowercase();
                if lowercase == "main"
                    || partition
                        .branches
                        .iter()
                        .any(|branch| branch.name.to_lowercase() == lowercase)
                {
                    return Err(DomainError::DuplicateBranchName);
                }
                let id = Uuid::new_v4().to_string();
                partition.active_branch_id = Some(id.clone());
                partition.branches.push(Branch {
                    id,
                    name: name.to_owned(),
                });
                (true, None)
            }
            Command::SaveMemo {
                partition_id,
                branch_id,
                memo_id,
                title,
                text,
                kind,
                shell,
                grid_tile,
                grid_placement,
            } => (
                self.save_memo(MemoEdit {
                    partition_id,
                    branch_id,
                    memo_id,
                    title,
                    text,
                    kind,
                    shell,
                    grid_tile,
                    grid_placement,
                })?,
                None,
            ),
            Command::AddGridRow {
                partition_id,
                branch_id,
            } => {
                self.grid_partition(&partition_id, branch_id.as_deref())?;
                let row = GridLayoutRow {
                    id: Uuid::new_v4().to_string(),
                    branch_id,
                };
                self.workspace
                    .partition_mut(&partition_id)
                    .unwrap()
                    .grid_rows
                    .push(row);
                (true, None)
            }
            Command::RemoveEmptyGridRow {
                partition_id,
                branch_id,
                row_id,
            } => {
                let partition = self.grid_partition(&partition_id, branch_id.as_deref())?;
                self.validate_grid_row(partition, branch_id.as_deref(), &row_id)?;
                if self
                    .workspace
                    .entries_in_branch(partition, branch_id.as_deref())
                    .any(|memo| memo.grid_row.as_deref() == Some(&row_id))
                {
                    return Err(DomainError::GridRowNotEmpty);
                }
                self.workspace
                    .partition_mut(&partition_id)
                    .unwrap()
                    .grid_rows
                    .retain(|row| row.id != row_id);
                (true, None)
            }
            Command::InsertGridSpacer {
                partition_id,
                branch_id,
                placement,
            } => {
                let partition = self.grid_partition(&partition_id, branch_id.as_deref())?;
                let index = self.grid_insert_index(partition, branch_id.as_deref(), &placement)?;
                let mut spacer = Memo::new(String::new());
                spacer.partition_id = Some(partition_id);
                spacer.branch_id = branch_id;
                spacer.grid_row = placement.row_id;
                spacer.grid_icon = Some(GridIcon::Blank);
                self.workspace.memos.insert(index, spacer);
                (true, None)
            }
            Command::DeleteMemo { memo_id } => {
                let index = self.find_memo(&memo_id)?;
                self.workspace.memos.remove(index);
                self.workspace
                    .preferences
                    .favorites
                    .retain(|id| id != &memo_id);
                self.workspace
                    .preferences
                    .open_folders
                    .retain(|id| id != &memo_id);
                self.workspace
                    .preferences
                    .open_reference_folders
                    .retain(|id| id != &memo_id);
                (true, None)
            }
            Command::InteractMemo { memo_id } => self.interact(&memo_id)?,
            Command::CopyMemo { memo_id } => {
                let memo = &self.workspace.memos[self.find_memo(&memo_id)?];
                if memo.is_grid_spacer() || matches!(memo.kind, MemoKind::Folder | MemoKind::Tip) {
                    return Err(DomainError::CannotCopyMemo);
                }
                (false, Some(Effect::CopyText(memo.text.clone())))
            }
            Command::SetFavorite { memo_id, favorite } => {
                if self.workspace.memos[self.find_memo(&memo_id)?].is_grid_spacer() {
                    return Err(DomainError::ReadOnlyPartition);
                }
                let favorites = &mut self.workspace.preferences.favorites;
                let changed = favorites.contains(&memo_id) != favorite;
                if changed {
                    if favorite {
                        favorites.push(memo_id);
                    } else {
                        favorites.retain(|id| id != &memo_id);
                    }
                }
                (changed, None)
            }
            Command::SetMemoAppearance {
                memo_id,
                color,
                emphasized,
            } => {
                let index = self.find_memo(&memo_id)?;
                let memo = &mut self.workspace.memos[index];
                if memo.is_grid_spacer() {
                    return Err(DomainError::ReadOnlyPartition);
                }
                let changed = memo.color != color || memo.emphasized != emphasized;
                memo.color = color;
                memo.emphasized = emphasized;
                (changed, None)
            }
            Command::EditLayout(edit) => (self.workspace.edit_layout(edit)?, None),
            Command::UpdatePreferences(preferences) => (self.update_preferences(preferences), None),
            Command::UpdateAppearance(mut appearance) => {
                appearance.normalize();
                let current = &mut self.workspace.preferences.appearance;
                let changed = appearance != *current;
                *current = appearance;
                (changed, None)
            }
            Command::ToggleFolder { memo_id, reference } => {
                (self.toggle_folder(memo_id, reference)?, None)
            }
            Command::MoveMemo { memo_id, position } => (self.move_memo(&memo_id, position)?, None),
            Command::RunConfirmedScript {
                memo_id,
                expected_text,
                expected_shell,
            } => {
                let index = self.find_memo(&memo_id)?;
                let memo = &mut self.workspace.memos[index];
                if memo.kind != MemoKind::Script
                    || memo.text != expected_text
                    || memo.shell != expected_shell
                {
                    return Err(DomainError::ScriptChanged);
                }
                let changed = std::mem::replace(&mut memo.script_needs_review, false);
                (
                    changed,
                    Some(Effect::RunScript {
                        text: expected_text,
                        shell: memo.shell,
                    }),
                )
            }
        };
        if changed {
            self.revision = next;
        }
        Ok(Change {
            revision: self.revision,
            changed,
            effect,
        })
    }

    fn entry_partition_mut(&mut self, id: &str) -> Result<&mut Partition, DomainError> {
        let partition = self
            .workspace
            .partition_mut(id)
            .ok_or(DomainError::UnknownPartition)?;
        if !partition.kind.owns_entries() {
            return Err(DomainError::ReadOnlyPartition);
        }
        Ok(partition)
    }

    fn find_memo(&self, id: &str) -> Result<usize, DomainError> {
        self.workspace
            .memos
            .iter()
            .position(|memo| memo.id == id)
            .ok_or(DomainError::UnknownMemo)
    }

    fn grid_partition(&self, id: &str, branch: Option<&str>) -> Result<&Partition, DomainError> {
        let partition = self
            .workspace
            .partition(id)
            .ok_or(DomainError::UnknownPartition)?;
        if partition.kind != PartitionKind::Grid {
            return Err(DomainError::ReadOnlyPartition);
        }
        validate_branch(partition, branch)?;
        Ok(partition)
    }

    fn validate_grid_row(
        &self,
        partition: &Partition,
        branch: Option<&str>,
        id: &str,
    ) -> Result<(), DomainError> {
        if partition
            .grid_rows
            .iter()
            .any(|row| row.id == id && row.branch_id.as_deref() == branch)
        {
            return Ok(());
        }
        Err(DomainError::InvalidGridRow)
    }

    fn grid_insert_index(
        &self,
        partition: &Partition,
        branch: Option<&str>,
        placement: &GridPlacement,
    ) -> Result<usize, DomainError> {
        if let Some(row_id) = placement.row_id.as_deref() {
            self.validate_grid_row(partition, branch, row_id)?;
        }
        let Some(anchor) = placement.after_entry.as_deref() else {
            return Ok(self.workspace.memos.len());
        };
        let index = self.find_memo(anchor)?;
        let memo = &self.workspace.memos[index];
        if self.workspace.owner_of(memo) != partition.id
            || self.workspace.branch_of(memo, partition) != branch
        {
            return Err(DomainError::MemoOutsidePartition);
        }
        Ok(index + 1)
    }

    fn save_memo(&mut self, edit: MemoEdit) -> Result<bool, DomainError> {
        let MemoEdit {
            partition_id,
            branch_id,
            memo_id,
            title,
            text,
            kind,
            shell,
            grid_tile,
            grid_placement,
        } = edit;
        let title = title.trim();
        if title.contains(['\r', '\n']) {
            return Err(DomainError::InvalidTitle);
        }
        if kind != MemoKind::Folder && text.trim().is_empty() {
            return Err(DomainError::EmptyMemo);
        }
        let partition = self
            .workspace
            .partition(&partition_id)
            .ok_or(DomainError::UnknownPartition)?;
        let index = memo_id
            .as_deref()
            .map(|id| self.find_memo(id))
            .transpose()?;
        let original = index.map(|index| &self.workspace.memos[index]);
        if original.is_some_and(Memo::is_grid_spacer)
            || grid_tile == Some(GridTile::Short(GridIcon::Blank))
        {
            return Err(DomainError::ReadOnlyPartition);
        }
        if partition.kind.owns_entries() {
            validate_branch(partition, branch_id.as_deref())?;
            if (self.partitions_active() || branch_id.is_some())
                && let Some(memo) = original
                && (self.workspace.owner_of(memo) != partition_id
                    || self.workspace.branch_of(memo, partition) != branch_id.as_deref())
            {
                return Err(DomainError::MemoOutsidePartition);
            }
        } else if partition.kind != PartitionKind::View || original.is_none() {
            return Err(DomainError::ReadOnlyPartition);
        } else if !self
            .workspace
            .entries_for(partition, "")
            .iter()
            .any(|memo| Some(memo.id.as_str()) == memo_id.as_deref())
        {
            return Err(DomainError::MemoOutsidePartition);
        }

        let insertion = match (&grid_placement, original) {
            (Some(placement), None) if partition.kind == PartitionKind::Grid => {
                self.grid_insert_index(partition, branch_id.as_deref(), placement)?
            }
            (Some(_), _) => return Err(DomainError::InvalidGridRow),
            (None, _) => self.workspace.memos.len(),
        };
        let mut updated = original
            .cloned()
            .unwrap_or_else(|| Memo::new(String::new()));
        if original.is_none() {
            updated.partition_id = Some(partition_id);
            updated.branch_id = branch_id;
            updated.grid_row = grid_placement.and_then(|placement| placement.row_id);
        }
        updated.kind = kind;
        updated.shell = if kind == MemoKind::Script {
            shell
        } else {
            ScriptShell::PowerShell
        };
        updated.title = (!title.is_empty()).then(|| title.to_owned());
        if let Some(tile) = grid_tile {
            updated.grid_icon = match tile {
                GridTile::Long => None,
                GridTile::Short(icon) => Some(icon),
            };
        }
        updated.completed &= kind == MemoKind::Todo;
        if original.is_none_or(|memo| !same_editor_text(&text, &memo.text)) {
            updated.text = text;
        }
        updated.script_needs_review = kind == MemoKind::Script
            && original.is_none_or(|old| {
                old.kind != MemoKind::Script
                    || old.script_needs_review
                    || old.text != updated.text
                    || old.shell != updated.shell
            });
        if original == Some(&updated) {
            return Ok(false);
        }
        if let Some(index) = index {
            self.workspace.memos[index] = updated;
        } else {
            self.workspace.memos.insert(insertion, updated);
        }
        Ok(true)
    }

    fn update_preferences(&mut self, mut preferences: Preferences) -> bool {
        preferences.normalize();
        let current = &self.workspace.preferences;
        preferences.favorites.clone_from(&current.favorites);
        preferences.open_folders.clone_from(&current.open_folders);
        preferences
            .open_reference_folders
            .clone_from(&current.open_reference_folders);
        let changed = preferences != *current;
        self.workspace.preferences = preferences;
        changed
    }

    fn toggle_folder(&mut self, memo_id: String, reference: bool) -> Result<bool, DomainError> {
        let index = self.find_memo(&memo_id)?;
        if self.workspace.memos[index].kind != MemoKind::Folder {
            return Err(DomainError::NotAFolder);
        }
        let collection = if reference {
            &mut self.workspace.preferences.open_reference_folders
        } else {
            &mut self.workspace.preferences.open_folders
        };
        if collection.contains(&memo_id) {
            collection.retain(|id| id != &memo_id);
        } else {
            collection.push(memo_id);
        }
        Ok(true)
    }

    fn move_memo(&mut self, id: &str, position: MemoPosition) -> Result<bool, DomainError> {
        let source = self.find_memo(id)?;
        let memo = &self.workspace.memos[source];
        let (entries, grid) = if self.partitions_active() {
            let owner = self.workspace.owner_of(memo);
            let pane = self
                .workspace
                .partition(owner)
                .ok_or(DomainError::UnknownPartition)?;
            let branch = self.workspace.branch_of(memo, pane);
            if pane.kind == PartitionKind::Grid {
                (self.workspace.ordered_grid_entries(pane, branch), true)
            } else {
                (
                    self.workspace
                        .entries_in_branch(pane, branch)
                        .filter(|memo| !memo.is_grid_spacer())
                        .collect(),
                    false,
                )
            }
        } else {
            (self.workspace.entries_without_partitions(""), false)
        };
        let rows = folders::rows(entries, &[], "");
        let Some(index) = rows.iter().position(|row| row.memo.id == id) else {
            return Ok(false);
        };
        let destination = match position {
            MemoPosition::First => 0,
            MemoPosition::Up => index.saturating_sub(1),
            MemoPosition::Down => (index + 1).min(rows.len() - 1),
            MemoPosition::Last => rows.len() - 1,
        };
        if index == destination {
            return Ok(false);
        }
        let neighbor = rows[destination].memo;
        let target = self.find_memo(&neighbor.id)?;
        let target_row = neighbor.grid_row.clone();
        let mut memo = self.workspace.memos.remove(source);
        if grid {
            memo.grid_row = target_row;
        }
        let insertion = target - usize::from(source < target) + usize::from(index < destination);
        self.workspace.memos.insert(insertion, memo);
        Ok(true)
    }

    fn interact(&mut self, id: &str) -> Result<(bool, Option<Effect>), DomainError> {
        let index = self.find_memo(id)?;
        let memo = &mut self.workspace.memos[index];
        if memo.is_grid_spacer() {
            return Ok((false, None));
        }
        let effect = match memo.kind {
            MemoKind::Memo => Effect::CopyText(memo.text.clone()),
            MemoKind::Link | MemoKind::Software | MemoKind::File => Effect::Open {
                kind: memo.kind,
                target: memo.text.clone(),
            },
            MemoKind::Todo => {
                memo.completed = !memo.completed;
                return Ok((true, None));
            }
            MemoKind::Tip | MemoKind::Folder => Effect::ShowMemo {
                memo_id: memo.id.clone(),
            },
            MemoKind::Script => Effect::ReviewScript {
                memo_id: memo.id.clone(),
            },
        };
        Ok((false, Some(effect)))
    }
}

fn validate_branch(partition: &Partition, branch_id: Option<&str>) -> Result<(), DomainError> {
    if let Some(id) = branch_id
        && !partition.branches.iter().any(|branch| branch.id == id)
    {
        return Err(DomainError::InvalidBranch);
    }
    Ok(())
}

fn same_editor_text(a: &str, b: &str) -> bool {
    a == b
        || a.replace("\r\n", "\n").replace('\r', "\n")
            == b.replace("\r\n", "\n").replace('\r', "\n")
}
