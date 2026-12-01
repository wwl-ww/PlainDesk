use crate::{LoadedWorkspace, StorageError, read_json};
use plaindesk_core::{
    Branch, Memo, MemoColor, MemoKind, Partition, PartitionContent, PartitionKind, PartitionSplit,
    Preferences, ReferencePlacement, ScriptShell, Workspace,
};
use serde::Deserialize;
use sha2::{Digest, Sha256};
use std::collections::{BTreeMap, HashMap, HashSet};
use std::fs::{self, File};
use std::io;
use std::path::Path;
use uuid::Uuid;

#[derive(Deserialize, Default)]
#[serde(default, rename_all = "PascalCase")]
struct LegacyPreferences {
    display_id: Option<String>,
    text_size: Option<i32>,
    list_width: Option<i32>,
    wrap: Option<bool>,
    tab_width: Option<i32>,
    reference: i32,
    reference_width: Option<i32>,
    favorites: Option<Vec<String>>,
    reference_display_id: Option<String>,
    open_folders: Option<Vec<String>>,
    open_reference_folders: Option<Vec<String>>,
}

impl From<LegacyPreferences> for Preferences {
    fn from(old: LegacyPreferences) -> Self {
        let defaults = Self::default();
        Self {
            display_id: old.display_id,
            text_size: old.text_size.unwrap_or(defaults.text_size).clamp(90, 180),
            list_width: old
                .list_width
                .unwrap_or(defaults.list_width)
                .clamp(420, 1200),
            wrap: old.wrap.unwrap_or(defaults.wrap),
            tab_width: old.tab_width.unwrap_or(defaults.tab_width).clamp(2, 8),
            reference_width: old
                .reference_width
                .unwrap_or(defaults.reference_width)
                .clamp(220, 520),
            reference: match old.reference {
                1 => ReferencePlacement::Left,
                2 => ReferencePlacement::Right,
                _ => ReferencePlacement::Hidden,
            },
            favorites: ids(old.favorites),
            reference_display_id: old.reference_display_id,
            open_folders: ids(old.open_folders),
            open_reference_folders: ids(old.open_reference_folders),
            appearance: defaults.appearance,
        }
    }
}

fn id(value: &str) -> Option<String> {
    let parsed = Uuid::parse_str(value).ok()?;
    (!parsed.is_nil()).then(|| parsed.to_string())
}

fn ids(values: Option<Vec<String>>) -> Vec<String> {
    values
        .into_iter()
        .flatten()
        .filter_map(|value| id(&value))
        .collect()
}

#[derive(Default, Deserialize)]
#[serde(default, rename_all = "PascalCase")]
struct LegacyLayout {
    enabled: bool,
    layouts: Option<BTreeMap<String, LegacyPartition>>,
    main_pane: Option<String>,
    legacy_group_panes: Option<BTreeMap<String, String>>,
}

#[derive(Deserialize)]
#[serde(rename_all = "PascalCase")]
struct LegacyPartition {
    id: String,
    #[serde(default)]
    kind: i32,
    #[serde(default)]
    source: i32,
    #[serde(default)]
    content: i32,
    key: Option<String>,
    name: Option<String>,
    image_path: Option<String>,
    branches: Option<Vec<Option<LegacyBranch>>>,
    active_branch_id: Option<String>,
    split: Option<LegacySplit>,
}

#[derive(Deserialize)]
#[serde(rename_all = "PascalCase")]
struct LegacyBranch {
    id: String,
    name: String,
}

#[derive(Deserialize)]
#[serde(rename_all = "PascalCase")]
struct LegacySplit {
    side_by_side: bool,
    ratio: f64,
    first: Box<LegacyPartition>,
    second: Box<LegacyPartition>,
}

struct LayoutConversion {
    ids: HashSet<String>,
    legacy_group_panes: BTreeMap<String, String>,
    legacy_main_pane: Option<String>,
    recover_legacy_groups: bool,
}

impl LayoutConversion {
    fn partition(&mut self, value: LegacyPartition) -> Result<Partition, String> {
        let partition_id = id(&value.id).ok_or_else(|| format!("无效的分区 ID {}。", value.id))?;
        if !self.ids.insert(partition_id.clone()) {
            return Err(format!("重复的分区 ID {partition_id}。"));
        }
        let split = value
            .split
            .map(|split| {
                Ok::<_, String>(PartitionSplit {
                    side_by_side: split.side_by_side,
                    ratio: split.ratio.clamp(0.0, 1.0),
                    first: Box::new(self.partition(*split.first)?),
                    second: Box::new(self.partition(*split.second)?),
                })
            })
            .transpose()?;
        let kind = match value.kind {
            0 => PartitionKind::Notes,
            1 => PartitionKind::View,
            2 => PartitionKind::Blank,
            3 => PartitionKind::Image,
            invalid => return Err(format!("无效的分区类型 {invalid}。")),
        };
        let source = match value.source {
            0 => PartitionContent::Own,
            1 => PartitionContent::Memo,
            2 => PartitionContent::Script,
            3 => PartitionContent::Link,
            4 => PartitionContent::Software,
            5 => PartitionContent::File,
            6 => PartitionContent::Todo,
            7 => PartitionContent::Tip,
            8 => PartitionContent::Favorites,
            invalid => return Err(format!("无效的视图来源 {invalid}。")),
        };
        let mut branch_ids = HashSet::new();
        let branches: Vec<Branch> = value
            .branches
            .into_iter()
            .flatten()
            .flatten()
            .filter_map(|branch| {
                let uuid = id(&branch.id)?;
                branch_ids.insert(uuid.clone()).then_some(Branch {
                    id: uuid,
                    name: branch.name,
                })
            })
            .collect();
        let active_branch_id = value
            .active_branch_id
            .as_deref()
            .and_then(id)
            .filter(|candidate| branch_ids.contains(candidate));
        let mut name = value.name;
        if self.recover_legacy_groups
            && split.is_none()
            && kind == PartitionKind::Notes
            && value.content == 1
        {
            if let Some(key) = value.key.filter(|key| !key.trim().is_empty()) {
                self.legacy_group_panes
                    .entry(key.to_lowercase())
                    .or_insert_with(|| partition_id.clone());
                if name
                    .as_deref()
                    .is_none_or(|current| current.trim().is_empty())
                {
                    name = Some(key);
                }
            } else if self.legacy_main_pane.is_none() {
                self.legacy_main_pane = Some(partition_id.clone());
            }
        }
        Ok(Partition {
            id: partition_id,
            name,
            kind,
            source,
            image_path: value.image_path,
            image_presentation: Default::default(),
            branches,
            active_branch_id,
            split,
            grid_rows: Vec::new(),
        })
    }
}

#[derive(Deserialize)]
#[serde(rename_all = "PascalCase")]
struct LegacyMemo {
    id: String,
    title: Option<String>,
    #[serde(default)]
    kind: i32,
    #[serde(default)]
    completed: bool,
    #[serde(default)]
    shell: i32,
    #[serde(default)]
    color: i32,
    #[serde(default)]
    emphasized: bool,
    partition_id: Option<String>,
    branch_id: Option<String>,
    group: Option<String>,
}

impl LegacyMemo {
    fn convert(self, text: String, script_needs_review: bool) -> Result<Memo, String> {
        let memo_id = id(&self.id).ok_or_else(|| format!("无效的备忘 ID {}。", self.id))?;
        let kind = match self.kind {
            0 => MemoKind::Memo,
            1 => MemoKind::Script,
            2 => MemoKind::Link,
            3 => MemoKind::Software,
            4 => MemoKind::Todo,
            5 => MemoKind::Tip,
            6 => MemoKind::File,
            7 => MemoKind::Folder,
            invalid => return Err(format!("无效的备忘类型 {invalid}。")),
        };
        let shell = match self.shell {
            0 => ScriptShell::PowerShell,
            1 => ScriptShell::Cmd,
            invalid => return Err(format!("无效的脚本种类 {invalid}。")),
        };
        let color = match self.color {
            0 => MemoColor::Default,
            1 => MemoColor::Blue,
            2 => MemoColor::Purple,
            3 => MemoColor::Green,
            4 => MemoColor::Gold,
            5 => MemoColor::Red,
            invalid => return Err(format!("无效的备忘颜色 {invalid}。")),
        };
        Ok(Memo {
            id: memo_id,
            text,
            title: self.title,
            completed: self.completed && kind == MemoKind::Todo,
            kind,
            shell,
            color,
            emphasized: self.emphasized,
            script_needs_review: script_needs_review && kind == MemoKind::Script,
            partition_id: self.partition_id.as_deref().and_then(id),
            branch_id: self.branch_id.as_deref().and_then(id),
            group: self.group,
            grid_icon: None,
            grid_row: None,
        })
    }
}

#[derive(Deserialize)]
#[serde(rename_all = "PascalCase")]
struct IndexedMemo {
    #[serde(flatten)]
    memo: LegacyMemo,
    name: String,
    hash: String,
    reviewed_script_hash: Option<String>,
}

#[derive(Deserialize)]
#[serde(untagged)]
enum ArchivedMemo {
    Text(String),
    Memo {
        #[serde(flatten)]
        memo: LegacyMemo,
        #[serde(rename = "Text")]
        text: String,
        #[serde(rename = "ScriptNeedsReview", default)]
        script_needs_review: bool,
    },
}

pub(super) struct Import {
    pub workspace: LoadedWorkspace,
    pub drafts: BTreeMap<String, Vec<u8>>,
}

pub(super) fn import(directory: &Path) -> Result<Option<Import>, StorageError> {
    let exists = directory
        .try_exists()
        .map_err(|error| StorageError::new(directory, error))?;
    if !exists {
        return Ok(None);
    }
    let _legacy_session = open_legacy_lock(directory)?;
    let pending = directory.join("notes.pending");
    if pending
        .try_exists()
        .map_err(|error| StorageError::new(&pending, error))?
    {
        return Err(StorageError::new(
            pending,
            "旧版有未完成的保存，请先用旧版 PlainDesk 恢复数据。",
        ));
    }

    let mut warnings = Vec::new();
    let notes = read_memos(directory, &mut warnings)?;
    let path = directory.join("workspaces.json");
    let layout = read_json::<LegacyLayout>(&path)?;
    let preferences = read_json::<LegacyPreferences>(&directory.join("preferences.json"))?;
    let drafts = read_drafts(directory)?;
    if notes.is_none() && layout.is_none() && preferences.is_none() && drafts.is_empty() {
        return Ok(None);
    }
    let preferences = preferences.unwrap_or_default().into();
    let workspace = convert_workspace(
        layout.unwrap_or_default(),
        preferences,
        notes.unwrap_or_default(),
    )
    .map_err(|error| StorageError::new(path, error))?;
    if !drafts.is_empty() {
        warnings.push("旧版草稿已复制到新数据目录的 legacy-drafts 文件夹。".to_owned());
    }
    Ok(Some(Import {
        workspace: LoadedWorkspace {
            workspace,
            revision: 0,
            imported: true,
            warnings,
        },
        drafts,
    }))
}

fn read_drafts(directory: &Path) -> Result<BTreeMap<String, Vec<u8>>, StorageError> {
    let entries = fs::read_dir(directory).map_err(|error| StorageError::new(directory, error))?;
    let mut drafts = BTreeMap::new();
    for entry in entries {
        let entry = entry.map_err(|error| StorageError::new(directory, error))?;
        let Some(name) = entry.file_name().to_str().map(str::to_ascii_lowercase) else {
            continue;
        };
        if !is_draft_name(&name) {
            continue;
        }
        let path = entry.path();
        let metadata =
            fs::symlink_metadata(&path).map_err(|error| StorageError::new(&path, error))?;
        if !metadata.is_file() || is_reparse_point(&metadata) {
            return Err(StorageError::new(&path, "旧版草稿必须是普通文件。"));
        }
        let draft = fs::read(&path).map_err(|error| StorageError::new(&path, error))?;
        if drafts.insert(name, draft).is_some() {
            return Err(StorageError::new(path, "旧版草稿存在大小写冲突。"));
        }
    }
    Ok(drafts)
}

fn is_draft_name(name: &str) -> bool {
    if name == "draft.json" {
        return true;
    }
    let Some(scope) = name
        .strip_prefix("draft-")
        .and_then(|name| name.strip_suffix(".json"))
    else {
        return false;
    };
    let valid_component = |part: &str| part.len() == 32 && id(part).is_some();
    match scope.split_once('-') {
        Some((pane, branch)) => valid_component(pane) && valid_component(branch),
        None => valid_component(scope),
    }
}

fn open_legacy_lock(directory: &Path) -> Result<Option<File>, StorageError> {
    let name = directory.join("notes.lock");
    // The WinForms session holds this file with FileShare.None while it can modify source files.
    let file = {
        let mut options = fs::OpenOptions::new();
        options.read(true);
        #[cfg(windows)]
        {
            use std::os::windows::fs::OpenOptionsExt;
            options.share_mode(0);
        }
        options.open(&name)
    };
    match file {
        Ok(file) => Ok(Some(file)),
        Err(error) if error.kind() == io::ErrorKind::NotFound => Ok(None),
        Err(error) => Err(StorageError::new(
            &name,
            format!("读取前请关闭旧版 PlainDesk。{error}"),
        )),
    }
}

fn convert_workspace(
    layout: LegacyLayout,
    preferences: Preferences,
    memos: Vec<Memo>,
) -> Result<Workspace, String> {
    let mut conversion = LayoutConversion {
        ids: HashSet::new(),
        legacy_group_panes: BTreeMap::new(),
        legacy_main_pane: None,
        recover_legacy_groups: layout.legacy_group_panes.is_none(),
    };
    let mut layouts = BTreeMap::new();
    for (display, root) in layout.layouts.unwrap_or_default() {
        if display.trim().is_empty() {
            return Err("旧版显示器 ID 为空。".to_owned());
        }
        layouts.insert(display, conversion.partition(root)?);
    }
    let options: Vec<&Partition> = layouts
        .values()
        .flat_map(Partition::leaves)
        .filter(|pane| pane.kind == PartitionKind::Notes)
        .collect();
    let legacy_main = layout
        .main_pane
        .as_deref()
        .and_then(id)
        .or(conversion.legacy_main_pane);
    let main = legacy_main
        .filter(|main| options.iter().any(|pane| pane.id == *main))
        .or_else(|| {
            let preferred = preferences.display_id.as_deref()?;
            layouts
                .iter()
                .find(|(display, _)| display.eq_ignore_ascii_case(preferred))?
                .1
                .leaves()
                .find(|pane| pane.kind == PartitionKind::Notes)
                .map(|pane| pane.id.clone())
        })
        .or_else(|| options.first().map(|pane| pane.id.clone()));
    let main_partition_id = main.unwrap_or_else(|| {
        let pane = Partition::new(PartitionKind::Notes);
        let id = pane.id.clone();
        layouts.insert(String::new(), pane);
        id
    });
    let legacy_group_panes = layout
        .legacy_group_panes
        .map(|groups| {
            groups
                .into_iter()
                .filter_map(|(group, value)| Some((group.to_lowercase(), id(&value)?)))
                .collect()
        })
        .unwrap_or(conversion.legacy_group_panes);
    Ok(Workspace {
        layouts,
        main_partition_id,
        partitions_enabled: layout.enabled,
        legacy_group_panes,
        preferences,
        memos,
    })
}

fn read_memos(
    directory: &Path,
    warnings: &mut Vec<String>,
) -> Result<Option<Vec<Memo>>, StorageError> {
    let index_path = directory.join("notes.index.json");
    match read_json::<Vec<IndexedMemo>>(&index_path) {
        Ok(Some(index)) => {
            validate_index(&index).map_err(|error| StorageError::new(&index_path, error))?;
            let files = read_bodies(&directory.join("notes"))?;
            return merge_bodies(index, files, &index_path, warnings).map(Some);
        }
        Err(error) => return Err(error),
        Ok(None) => {}
    }
    for filename in ["notes.text.backup.json", "notes.json", "notes.backup.json"] {
        let path = directory.join(filename);
        if let Some(archive) = read_json::<Vec<ArchivedMemo>>(&path)? {
            if filename != "notes.json" {
                warnings.push(format!("从旧版备份 {filename} 导入备忘。"));
            }
            let mut found = HashSet::new();
            let mut memos = Vec::new();
            let mut files = read_bodies(&directory.join("notes"))?;
            for entry in archive {
                let memo = match entry {
                    ArchivedMemo::Text(text) => Memo::new(text),
                    ArchivedMemo::Memo {
                        memo,
                        mut text,
                        mut script_needs_review,
                    } => {
                        if let Some(id) = id(&memo.id) {
                            let name = format!("{}.txt", id.replace('-', ""));
                            if let Some(body) = files.remove(&name) {
                                script_needs_review |= body.text != text;
                                text = body.text;
                            }
                        }
                        memo.convert(text, script_needs_review)
                            .map_err(|error| StorageError::new(&path, error))?
                    }
                };
                if !found.insert(memo.id.clone()) {
                    return Err(StorageError::new(
                        &path,
                        format!("重复的备忘 ID {}。", memo.id),
                    ));
                }
                memos.push(memo);
            }
            memos.extend(files.into_values().map(|body| Memo::new(body.text)));
            return Ok(Some(memos));
        }
    }
    let files = read_bodies(&directory.join("notes"))?;
    Ok((!files.is_empty()).then(|| {
        files
            .into_values()
            .map(|body| Memo::new(body.text))
            .collect()
    }))
}

fn validate_index(index: &[IndexedMemo]) -> Result<(), String> {
    let mut names = HashSet::new();
    let mut ids = HashSet::new();
    for entry in index {
        let uuid =
            id(&entry.memo.id).ok_or_else(|| format!("无效的备忘 ID {}。", entry.memo.id))?;
        if !is_note_name(&entry.name) {
            return Err(format!("无效的备忘文件名 {}。", entry.name));
        }
        if entry.hash.trim().is_empty()
            || !ids.insert(uuid)
            || !names.insert(entry.name.to_lowercase())
        {
            return Err(format!("备忘索引记录无效或重复 {}。", entry.name));
        }
    }
    Ok(())
}

fn is_note_name(name: &str) -> bool {
    !name.contains(['/', '\\', ':'])
        && Path::new(name)
            .extension()
            .is_some_and(|ext| ext.eq_ignore_ascii_case("txt"))
}

struct Body {
    text: String,
    hash: String,
}

fn read_bodies(directory: &Path) -> Result<BTreeMap<String, Body>, StorageError> {
    let entries = match fs::read_dir(directory) {
        Ok(entries) => entries,
        Err(error) if error.kind() == io::ErrorKind::NotFound => return Ok(BTreeMap::new()),
        Err(error) => return Err(StorageError::new(directory, error)),
    };
    let mut files = BTreeMap::new();
    for entry in entries {
        let entry = entry.map_err(|error| StorageError::new(directory, error))?;
        let name = entry.file_name();
        let Some(name) = name.to_str().filter(|name| is_note_name(name)) else {
            continue;
        };
        let path = entry.path();
        let metadata =
            fs::symlink_metadata(&path).map_err(|error| StorageError::new(&path, error))?;
        if !metadata.is_file() || is_reparse_point(&metadata) {
            continue;
        }
        let bytes = fs::read(&path).map_err(|error| StorageError::new(&path, error))?;
        let text = decode_text(&bytes).map_err(|error| StorageError::new(&path, error))?;
        let hash = format!("{:X}", Sha256::digest(text.as_bytes()));
        if files
            .insert(name.to_lowercase(), Body { text, hash })
            .is_some()
        {
            return Err(StorageError::new(&path, "备忘正文存在大小写冲突。"));
        }
    }
    Ok(files)
}

pub(super) fn is_reparse_point(metadata: &fs::Metadata) -> bool {
    #[cfg(windows)]
    {
        use std::os::windows::fs::MetadataExt;
        const FILE_ATTRIBUTE_REPARSE_POINT: u32 = 0x400;
        metadata.file_attributes() & FILE_ATTRIBUTE_REPARSE_POINT != 0
    }
    #[cfg(not(windows))]
    {
        metadata.file_type().is_symlink()
    }
}

fn merge_bodies(
    index: Vec<IndexedMemo>,
    mut files: BTreeMap<String, Body>,
    index_path: &Path,
    warnings: &mut Vec<String>,
) -> Result<Vec<Memo>, StorageError> {
    let tracked: HashSet<String> = index
        .iter()
        .map(|entry| entry.name.to_lowercase())
        .collect();
    let mut missing_hashes = HashMap::new();
    for entry in index
        .iter()
        .filter(|entry| !files.contains_key(&entry.name.to_lowercase()))
    {
        *missing_hashes
            .entry(entry.hash.to_ascii_uppercase())
            .or_insert(0u32) += 1;
    }
    let mut untracked_hashes = HashMap::<String, Vec<String>>::new();
    for (key, body) in files.iter().filter(|(key, _)| !tracked.contains(*key)) {
        untracked_hashes
            .entry(body.hash.clone())
            .or_default()
            .push(key.clone());
    }
    let mut memos = Vec::with_capacity(files.len());
    for entry in index {
        let body = files.remove(&entry.name.to_lowercase()).or_else(|| {
            let hash = entry.hash.to_ascii_uppercase();
            if missing_hashes.get(&hash) != Some(&1) {
                return None;
            }
            let [name] = untracked_hashes.get(&hash)?.as_slice() else {
                return None;
            };
            files.remove(name)
        });
        match body {
            Some(body) => {
                let reviewed = entry.reviewed_script_hash.as_deref().unwrap_or(&entry.hash);
                let needs_review = !body.hash.eq_ignore_ascii_case(reviewed);
                memos.push(
                    entry
                        .memo
                        .convert(body.text, needs_review)
                        .map_err(|error| StorageError::new(index_path, error))?,
                );
            }
            None => warnings.push(format!("旧版索引中的正文文件 {} 缺失。", entry.name)),
        }
    }
    memos.extend(files.into_values().map(|body| Memo::new(body.text)));
    Ok(memos)
}

fn decode_text(bytes: &[u8]) -> Result<String, &'static str> {
    const INVALID: &str = "备忘正文编码无效。";
    if let Some(text) = bytes
        .strip_prefix(&[0xFF, 0xFE, 0, 0])
        .or_else(|| bytes.strip_prefix(&[0, 0, 0xFE, 0xFF]))
    {
        let little_endian = bytes[0] == 0xFF;
        let (chars, remainder) = text.as_chunks::<4>();
        if !remainder.is_empty() {
            return Err(INVALID);
        }
        return chars
            .iter()
            .map(|bytes| {
                let code = if little_endian {
                    u32::from_le_bytes(*bytes)
                } else {
                    u32::from_be_bytes(*bytes)
                };
                char::from_u32(code).ok_or(INVALID)
            })
            .collect();
    }
    if let Some(text) = bytes
        .strip_prefix(&[0xFF, 0xFE])
        .or_else(|| bytes.strip_prefix(&[0xFE, 0xFF]))
    {
        let little_endian = bytes[0] == 0xFF;
        let (chars, remainder) = text.as_chunks::<2>();
        if !remainder.is_empty() {
            return Err(INVALID);
        }
        let chars = chars.iter().map(|bytes| {
            if little_endian {
                u16::from_le_bytes(*bytes)
            } else {
                u16::from_be_bytes(*bytes)
            }
        });
        return char::decode_utf16(chars)
            .map(|char| char.map_err(|_| INVALID))
            .collect();
    }
    let text = bytes.strip_prefix(&[0xEF, 0xBB, 0xBF]).unwrap_or(bytes);
    String::from_utf8(text.to_vec()).map_err(|_| INVALID)
}
