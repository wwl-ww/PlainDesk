use std::collections::{BTreeMap, BTreeSet};
use std::fs;
use std::io::{self, Write};
use std::path::{Path, PathBuf};

use plaindesk_core::{EntryLocation, MemoKind, Revision, Workspace};
use serde::{Deserialize, Serialize};
use sha2::{Digest, Sha256};
use tempfile::Builder;
use uuid::Uuid;

use crate::{
    StorageError, atomic_write, legacy::is_reparse_point, publish_path, read_json, write_json,
};

pub(super) const INDEX_FILE: &str = "workspace-v2.json";
const PENDING: &str = ".workspace-pending";
const JOURNAL_FILE: &str = "journal.json";
const PARTITIONS: &str = "partitions";
const MAIN: &str = "main";
type Hash = [u8; 32];

#[derive(Serialize, Deserialize, PartialEq)]
struct Index {
    format_version: u32,
    revision: Revision,
    workspace: Workspace,
}

pub(super) struct Committed {
    pub revision: Revision,
    directories: BTreeSet<Scope>,
    files: BTreeMap<String, SavedBody>,
}

struct SavedBody {
    scope: Scope,
    hash: Hash,
}

#[derive(Clone, Serialize, Deserialize, PartialEq, Eq, PartialOrd, Ord)]
struct Scope {
    partition: String,
    branch: Option<String>,
    folder: Option<String>,
}

impl Scope {
    fn new(partition: &str, branch: Option<&str>, folder: Option<&str>) -> Self {
        Self {
            partition: partition.to_owned(),
            branch: branch.map(str::to_owned),
            folder: folder.map(str::to_owned),
        }
    }

    fn directory(&self) -> PathBuf {
        let mut path = PathBuf::from(PARTITIONS).join(&self.partition);
        path.extend(self.branch.iter().chain(&self.folder));
        path
    }

    fn body(&self, id: &str) -> PathBuf {
        self.directory().join(format!("{id}.txt"))
    }

    fn valid(&self) -> bool {
        valid_id(&self.partition)
            && self
                .branch
                .as_deref()
                .is_none_or(|id| id == MAIN || valid_id(id))
            && self
                .folder
                .as_deref()
                .is_none_or(|id| self.branch.is_some() && valid_id(id))
    }
}

impl From<EntryLocation<'_>> for Scope {
    fn from(location: EntryLocation<'_>) -> Self {
        Self::new(
            location.partition_id,
            Some(location.branch_id.unwrap_or(MAIN)),
            location.folder_id,
        )
    }
}

struct Layout {
    directories: BTreeSet<Scope>,
    bodies: BTreeMap<String, Scope>,
}

impl Layout {
    fn of(workspace: &Workspace) -> Self {
        let mut directories = BTreeSet::new();
        for partition in workspace
            .partitions()
            .filter(|pane| pane.kind.owns_entries())
        {
            directories.insert(Scope::new(&partition.id, None, None));
            directories.insert(Scope::new(&partition.id, Some(MAIN), None));
            for branch in &partition.branches {
                directories.insert(Scope::new(&partition.id, Some(&branch.id), None));
            }
        }
        let mut bodies = BTreeMap::new();
        for (memo, location) in workspace.memos.iter().zip(workspace.entry_locations()) {
            if memo.kind == MemoKind::Folder {
                directories.insert(location.into());
            } else if !memo.is_grid_spacer() {
                bodies.insert(memo.id.clone(), location.into());
            }
        }
        Self {
            directories,
            bodies,
        }
    }
}

#[derive(Serialize, Deserialize)]
struct Journal {
    base: Option<Revision>,
    index: Index,
    writes: BTreeMap<String, BodyWrite>,
    removals: BTreeMap<String, BodyRemoval>,
    obsolete_directories: Vec<Scope>,
}

#[derive(Serialize, Deserialize)]
struct BodyWrite {
    previous: Option<Hash>,
    staged: Hash,
}

#[derive(Serialize, Deserialize)]
struct BodyRemoval {
    scope: Scope,
    previous: Hash,
}

struct ApplyPlan {
    replacements: Vec<(PathBuf, String)>,
    removals: Vec<PathBuf>,
}

pub(super) fn read(directory: &Path) -> Result<Option<(Workspace, Committed)>, StorageError> {
    let path = directory.join(INDEX_FILE);
    let Some(mut index) = read_regular_json::<Index>(&path)? else {
        return Ok(None);
    };
    let layout = index.layout(&path)?;
    let mut files = BTreeMap::new();
    for memo in &mut index.workspace.memos {
        let Some(scope) = layout.bodies.get(&memo.id) else {
            continue;
        };
        let relative = scope.body(&memo.id);
        let text = read_body(directory, &relative)?
            .ok_or_else(|| StorageError::new(directory.join(&relative), "找不到条目正文。"))?;
        files.insert(
            memo.id.clone(),
            SavedBody {
                scope: scope.clone(),
                hash: hash(&text),
            },
        );
        memo.text = text;
    }
    Ok(Some((
        index.workspace,
        Committed {
            revision: index.revision,
            directories: layout.directories,
            files,
        },
    )))
}

impl Index {
    fn layout(&self, path: &Path) -> Result<Layout, StorageError> {
        if self.format_version != 2 {
            return Err(StorageError::new(
                path,
                format!("工作区格式版本 {} 尚不受支持。", self.format_version),
            ));
        }
        self.workspace
            .validate()
            .map_err(|error| StorageError::new(path, error))?;
        if self
            .workspace
            .memos
            .iter()
            .any(|memo| memo.kind != MemoKind::Folder && !memo.text.is_empty())
        {
            return Err(StorageError::new(path, "工作区索引包含意外的条目正文。"));
        }
        Ok(Layout::of(&self.workspace))
    }
}

pub(super) fn commit(
    directory: &Path,
    revision: Revision,
    workspace: &Workspace,
    previous: Option<&Committed>,
) -> Result<Committed, StorageError> {
    let staged = Builder::new()
        .prefix(".workspace-stage-")
        .tempdir_in(directory)
        .map_err(|error| StorageError::new(directory, error))?;
    let layout = Layout::of(workspace);
    let (journal, files) = prepare(staged.path(), revision, workspace, &layout, previous)?;
    let plan = preflight(directory, staged.path(), &journal, &layout)?;
    write_json(&staged.path().join(JOURNAL_FILE), &journal)?;
    let pending = directory.join(PENDING);
    publish_path(staged.path(), &pending).map_err(|error| StorageError::new(&pending, error))?;
    let _ = staged.keep();
    sync_directory(directory)?;
    apply(directory, &pending, journal, &layout.directories, plan)?;
    Ok(Committed {
        revision,
        directories: layout.directories,
        files,
    })
}

fn prepare(
    staging: &Path,
    revision: Revision,
    workspace: &Workspace,
    layout: &Layout,
    previous: Option<&Committed>,
) -> Result<(Journal, BTreeMap<String, SavedBody>), StorageError> {
    let mut metadata = workspace.clone();
    let mut files = BTreeMap::new();
    let mut writes = BTreeMap::new();
    for memo in &mut metadata.memos {
        let Some(scope) = layout.bodies.get(&memo.id) else {
            continue;
        };
        let text = std::mem::take(&mut memo.text);
        let digest = hash(&text);
        let old = previous
            .and_then(|state| state.files.get(&memo.id))
            .filter(|old| old.scope == *scope)
            .map(|old| old.hash);
        if old != Some(digest) {
            let path = staging.join(format!("{}.txt", memo.id));
            atomic_write(&path, |file| {
                file.write_all(text.as_bytes()).map_err(Into::into)
            })?;
            writes.insert(
                memo.id.clone(),
                BodyWrite {
                    previous: old,
                    staged: digest,
                },
            );
        }
        files.insert(
            memo.id.clone(),
            SavedBody {
                scope: scope.clone(),
                hash: digest,
            },
        );
    }
    let mut removals = BTreeMap::new();
    let mut obsolete_directories = Vec::new();
    if let Some(previous) = previous {
        for (id, old) in &previous.files {
            if files
                .get(id)
                .is_none_or(|current| current.scope != old.scope)
            {
                removals.insert(
                    id.clone(),
                    BodyRemoval {
                        scope: old.scope.clone(),
                        previous: old.hash,
                    },
                );
            }
        }
        obsolete_directories.extend(
            previous
                .directories
                .difference(&layout.directories)
                .cloned(),
        );
        obsolete_directories.reverse();
    }
    let journal = Journal {
        base: previous.map(|state| state.revision),
        index: Index {
            format_version: 2,
            revision,
            workspace: metadata,
        },
        writes,
        removals,
        obsolete_directories,
    };
    Ok((journal, files))
}

/// The pending directory is the commit intent. It survives until every replacement and the index are complete.
pub(super) fn recover(directory: &Path) -> Result<bool, StorageError> {
    let pending = directory.join(PENDING);
    if !ordinary_directory(&pending)? {
        return Ok(false);
    }
    let path = pending.join(JOURNAL_FILE);
    let journal: Journal = read_regular_json(&path)?
        .ok_or_else(|| StorageError::new(&path, "缺少待恢复的保存记录。"))?;
    let layout = journal.index.layout(&path)?;
    let plan = preflight(directory, &pending, &journal, &layout)?;
    apply(directory, &pending, journal, &layout.directories, plan)?;
    Ok(true)
}

fn preflight(
    directory: &Path,
    staging: &Path,
    journal: &Journal,
    layout: &Layout,
) -> Result<ApplyPlan, StorageError> {
    let journal_path = staging.join(JOURNAL_FILE);
    let index_path = directory.join(INDEX_FILE);
    let current = read_regular_json::<Index>(&index_path)?;
    if current.as_ref().map(|index| index.revision) != journal.base
        && current.as_ref() != Some(&journal.index)
    {
        return Err(StorageError::new(
            &journal_path,
            "保存记录与当前工作区修订不匹配。",
        ));
    }

    // Validate all destinations and staged bodies before modifying any live file.
    let mut replacements = Vec::new();
    for (id, change) in &journal.writes {
        let scope = layout
            .bodies
            .get(id)
            .ok_or_else(|| StorageError::new(&journal_path, "保存记录指定了不存在的条目。"))?;
        let relative = scope.body(id);
        let actual = read_body(directory, &relative)?.map(|contents| hash(&contents));
        if actual == Some(change.staged) {
            continue;
        }
        if actual.is_some() && actual != change.previous {
            return Err(conflict(directory.join(relative)));
        }
        let staging_path = PathBuf::from(format!("{id}.txt"));
        let text = read_body(staging, &staging_path)?
            .filter(|text| hash(text) == change.staged)
            .ok_or_else(|| {
                StorageError::new(staging.join(staging_path), "待保存正文缺失或内容校验失败。")
            })?;
        replacements.push((relative, text));
    }
    let mut removals = Vec::new();
    for (id, removal) in &journal.removals {
        if !valid_id(id)
            || !removal.scope.valid()
            || removal.scope.branch.is_none()
            || layout.bodies.get(id) == Some(&removal.scope)
        {
            return Err(StorageError::new(
                &journal_path,
                "保存记录指定了无效的旧正文路径。",
            ));
        }
        let relative = removal.scope.body(id);
        if let Some(contents) = read_body(directory, &relative)? {
            if hash(&contents) != removal.previous {
                return Err(conflict(directory.join(relative)));
            }
            removals.push(directory.join(relative));
        }
    }
    for scope in &journal.obsolete_directories {
        if !scope.valid() || layout.directories.contains(scope) {
            return Err(StorageError::new(
                &journal_path,
                "保存记录指定了无效的旧目录。",
            ));
        }
        directories_exist(directory, &scope.directory())?;
    }
    ordinary_directory(&directory.join(PARTITIONS))?;
    for scope in &layout.directories {
        ordinary_directory(&directory.join(scope.directory()))?;
    }
    Ok(ApplyPlan {
        replacements,
        removals,
    })
}

fn apply(
    directory: &Path,
    pending: &Path,
    journal: Journal,
    directories: &BTreeSet<Scope>,
    plan: ApplyPlan,
) -> Result<(), StorageError> {
    ensure_directory(&directory.join(PARTITIONS))?;
    // Scope order visits each parent before its branches and folders.
    for scope in directories {
        ensure_directory(&directory.join(scope.directory()))?;
    }
    for (relative, text) in plan.replacements {
        atomic_write(&directory.join(relative), |file| {
            file.write_all(text.as_bytes()).map_err(Into::into)
        })?;
    }
    for path in plan.removals {
        fs::remove_file(&path).map_err(|error| StorageError::new(&path, error))?;
        sync_directory(path.parent().expect("body path has a parent"))?;
    }
    for scope in &journal.obsolete_directories {
        let path = directory.join(scope.directory());
        match fs::remove_dir(&path) {
            Ok(()) => sync_directory(path.parent().expect("scope path has a parent"))?,
            Err(error)
                if matches!(
                    error.kind(),
                    io::ErrorKind::NotFound | io::ErrorKind::DirectoryNotEmpty
                ) => {}
            Err(error) => return Err(StorageError::new(path, error)),
        }
    }
    write_json(&directory.join(INDEX_FILE), &journal.index)?;

    // Renaming removes the recovery marker atomically, even if temporary cleanup is interrupted.
    let retired = Builder::new()
        .prefix(".workspace-retired-")
        .tempdir_in(directory)
        .map_err(|error| StorageError::new(directory, error))?;
    publish_path(pending, &retired.path().join("completed"))
        .map_err(|error| StorageError::new(pending, error))?;
    sync_directory(retired.path())?;
    sync_directory(directory)?;
    Ok(())
}

fn read_regular_json<T: serde::de::DeserializeOwned>(
    path: &Path,
) -> Result<Option<T>, StorageError> {
    if !ordinary(path, false)? {
        return Ok(None);
    }
    read_json(path)
}

fn read_body(root: &Path, relative: &Path) -> Result<Option<String>, StorageError> {
    let parent = relative.parent().expect("body path has a parent");
    if !directories_exist(root, parent)? {
        return Ok(None);
    }
    let path = root.join(relative);
    if !ordinary(&path, false)? {
        return Ok(None);
    }
    fs::read_to_string(&path)
        .map(Some)
        .map_err(|error| StorageError::new(&path, error))
}

fn directories_exist(root: &Path, relative: &Path) -> Result<bool, StorageError> {
    let mut path = root.to_owned();
    for component in relative.components() {
        path.push(component);
        if !ordinary_directory(&path)? {
            return Ok(false);
        }
    }
    Ok(true)
}

fn ordinary_directory(path: &Path) -> Result<bool, StorageError> {
    ordinary(path, true)
}

pub(super) fn check_unindexed_bodies(directory: &Path) -> Result<(), StorageError> {
    let partitions = directory.join(PARTITIONS);
    if ordinary_directory(&partitions)?
        && fs::read_dir(&partitions)
            .map_err(|error| StorageError::new(&partitions, error))?
            .next()
            .is_some()
    {
        return Err(StorageError::new(
            directory.join(INDEX_FILE),
            "工作区索引缺失，但仍有分区数据。请保留数据目录以便恢复。",
        ));
    }
    Ok(())
}

pub(super) fn ensure_directory(path: &Path) -> Result<(), StorageError> {
    if !ordinary_directory(path)? {
        fs::create_dir(path).map_err(|error| StorageError::new(path, error))?;
        sync_directory(path.parent().expect("scope path has a parent"))?;
    }
    Ok(())
}

pub(super) fn ordinary(path: &Path, directory: bool) -> Result<bool, StorageError> {
    match fs::symlink_metadata(path) {
        Ok(meta)
            if (if directory {
                meta.is_dir()
            } else {
                meta.is_file()
            }) && !is_reparse_point(&meta) =>
        {
            Ok(true)
        }
        Ok(_) => Err(StorageError::new(path, "工作区路径必须是普通文件或目录。")),
        Err(error) if error.kind() == io::ErrorKind::NotFound => Ok(false),
        Err(error) => Err(StorageError::new(path, error)),
    }
}

pub(super) fn sync_directory(path: &Path) -> Result<(), StorageError> {
    #[cfg(unix)]
    fs::File::open(path)
        .and_then(|directory| directory.sync_all())
        .map_err(|error| StorageError::new(path, error))?;
    #[cfg(not(unix))]
    let _ = path;
    Ok(())
}

fn valid_id(id: &str) -> bool {
    Uuid::parse_str(id).is_ok_and(|uuid| !uuid.is_nil() && uuid.hyphenated().to_string() == id)
}

fn hash(text: &str) -> Hash {
    Sha256::digest(text.as_bytes()).into()
}

fn conflict(path: PathBuf) -> StorageError {
    StorageError::new(
        path,
        "磁盘上的正文与已打开的工作区不同，请先保留该文件并解决冲突。",
    )
}

#[cfg(test)]
mod tests {
    use std::process::{Child, Command};
    use std::time::{Duration, Instant};

    use plaindesk_core::Memo;

    use super::*;

    #[test]
    #[ignore = "started as a subprocess by the interrupted save test"]
    fn interrupted_save_writer() {
        let Some(directory) = std::env::var_os("PLAINDESK_INTERRUPTED_SAVE_TEST") else {
            return;
        };
        let directory = PathBuf::from(directory);
        let mut workspace = Workspace::default();
        let member = Memo::new("旧正文".into());
        let mut folder = Memo::new(member.id.clone());
        folder.kind = MemoKind::Folder;
        let other = Memo::new("也要恢复".into());
        workspace.memos = vec![member.clone(), folder, other.clone()];
        let store = crate::WorkspaceStore::new(directory.clone(), None);
        store.save(1, &workspace).unwrap();
        let (_, current) = read(&directory).unwrap().unwrap();
        let previous = current.files[&member.id].scope.body(&member.id);

        workspace.memos.remove(1);
        workspace.memos[0].text = "恢复后的正文".into();
        workspace.memos[1].text = "另一条恢复后的正文".into();
        let pending = directory.join(PENDING);
        fs::create_dir(&pending).unwrap();
        let layout = Layout::of(&workspace);
        let (journal, expected) =
            prepare(&pending, 2, &workspace, &layout, Some(&current)).unwrap();
        write_json(&pending.join(JOURNAL_FILE), &journal).unwrap();

        let destination = directory.join(expected[&member.id].scope.body(&member.id));
        atomic_write(&destination, |file| {
            file.write_all(workspace.memos[0].text.as_bytes())?;
            Ok(())
        })
        .unwrap();
        fs::remove_file(directory.join(&previous)).unwrap();
        // The replay can use the destination when its checksum already matches.
        fs::remove_file(pending.join(format!("{}.txt", member.id))).unwrap();

        write_json(&directory.join("expected.json"), &(workspace, previous)).unwrap();
        loop {
            std::thread::park();
        }
    }

    #[test]
    fn resumes_after_the_writer_is_killed_during_a_save() {
        struct Writer(Child);
        impl Drop for Writer {
            fn drop(&mut self) {
                let _ = self.0.kill();
                let _ = self.0.wait();
            }
        }

        let data = tempfile::tempdir().unwrap();
        let directory = data.path();
        let mut writer = Writer(
            Command::new(std::env::current_exe().unwrap())
                .args([
                    "--ignored",
                    "--exact",
                    "hierarchy::tests::interrupted_save_writer",
                ])
                .env("PLAINDESK_INTERRUPTED_SAVE_TEST", directory)
                .spawn()
                .unwrap(),
        );
        let started = Instant::now();
        while !directory.join("expected.json").exists() {
            assert!(
                writer.0.try_wait().unwrap().is_none(),
                "writer exited early"
            );
            assert!(
                started.elapsed() < Duration::from_secs(10),
                "writer timed out"
            );
            std::thread::sleep(Duration::from_millis(10));
        }
        writer.0.kill().unwrap();
        assert!(!writer.0.wait().unwrap().success());

        let (workspace, previous): (Workspace, PathBuf) =
            read_json(&directory.join("expected.json"))
                .unwrap()
                .unwrap();
        let store = crate::WorkspaceStore::new(directory.to_owned(), None);
        let restored = store.load().unwrap();
        assert!(!recover(directory).unwrap());
        assert!(!directory.join(previous).exists());
        assert_eq!(restored.revision, 2);
        assert_eq!(restored.workspace, workspace);
    }
}
