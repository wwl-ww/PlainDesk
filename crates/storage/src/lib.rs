mod hierarchy;
mod legacy;

use plaindesk_core::{Revision, Workspace};
use serde::{Deserialize, Serialize};
use std::collections::BTreeMap;
use std::fmt;
use std::fs::{self, File, OpenOptions};
use std::io::{self, BufReader, BufWriter, Write};
use std::path::{Path, PathBuf};
use std::sync::{Mutex, MutexGuard};

const V1_SNAPSHOT: &str = "workspace-v1.json";
const EDITING_DRAFTS: &str = ".workspace-drafts.json";

#[derive(Clone, Debug, Eq, PartialEq, Serialize, Deserialize)]
pub struct EditingDraft {
    pub display: String,
    pub partition: String,
    pub entry: String,
    pub title: String,
    pub body: String,
    pub kind: String,
    pub script_shell: String,
    pub grid_tile: String,
    pub grid_row: String,
    pub grid_after: String,
}

#[derive(Debug)]
pub struct LoadedWorkspace {
    pub workspace: Workspace,
    pub revision: Revision,
    pub imported: bool,
    pub warnings: Vec<String>,
}

#[derive(Debug)]
pub struct StorageError {
    path: PathBuf,
    cause: Box<dyn std::error::Error + Send + Sync>,
}

impl StorageError {
    fn new(
        path: impl Into<PathBuf>,
        cause: impl Into<Box<dyn std::error::Error + Send + Sync>>,
    ) -> Self {
        Self {
            path: path.into(),
            cause: cause.into(),
        }
    }
}

impl fmt::Display for StorageError {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        write!(f, "{}：{}", self.path.display(), self.cause)
    }
}

impl std::error::Error for StorageError {
    fn source(&self) -> Option<&(dyn std::error::Error + 'static)> {
        Some(self.cause.as_ref())
    }
}

pub struct WorkspaceStore {
    directory: PathBuf,
    legacy_directory: Option<PathBuf>,
    session: Mutex<Option<Session>>,
}

struct Session {
    _lock: File,
    committed: Option<hierarchy::Committed>,
}

#[derive(Deserialize)]
struct Snapshot {
    format_version: u32,
    revision: Revision,
    workspace: Workspace,
}

impl WorkspaceStore {
    pub fn new(directory: PathBuf, legacy_directory: Option<PathBuf>) -> Self {
        Self {
            directory,
            legacy_directory,
            session: Mutex::new(None),
        }
    }

    /// Opens a workspace, importing legacy data or saving the starter layout on first launch.
    pub fn load(&self) -> Result<LoadedWorkspace, StorageError> {
        let mut guard = self.session()?;
        let session = guard.as_mut().expect("session was initialized");
        hierarchy::recover(&self.directory)?;
        let mut loaded = self.load_workspace(session)?;
        if let Some(path) = self.archive_editing_drafts()? {
            loaded.warnings.push(format!(
                "找到了上次中断时的编辑草稿，已保存在 {}。",
                path.display()
            ));
        }
        Ok(loaded)
    }

    fn load_workspace(&self, session: &mut Session) -> Result<LoadedWorkspace, StorageError> {
        if let Some(loaded) = self.load_committed(session)? {
            return Ok(loaded);
        }
        if let Some(directory) = &self.legacy_directory
            && let Some(imported) = legacy::import(directory)?
        {
            let loaded = imported.workspace;
            let path = self.directory.join(hierarchy::INDEX_FILE);
            loaded
                .workspace
                .validate()
                .map_err(|error| StorageError::new(path, error))?;
            self.archive_drafts(imported.drafts)?;
            session.committed = Some(hierarchy::commit(
                &self.directory,
                0,
                &loaded.workspace,
                None,
            )?);
            return Ok(loaded);
        }
        let workspace = Workspace::starter();
        session.committed = Some(hierarchy::commit(&self.directory, 0, &workspace, None)?);
        Ok(LoadedWorkspace {
            workspace,
            revision: 0,
            imported: false,
            warnings: Vec::new(),
        })
    }

    /// Stores edits separately from the committed workspace. Recovery never applies them automatically.
    pub fn checkpoint_drafts(&self, drafts: &[EditingDraft]) -> Result<(), StorageError> {
        let _guard = self.session()?;
        let path = self.directory.join(EDITING_DRAFTS);
        if !hierarchy::ordinary(&path, false)? && drafts.is_empty() {
            return Ok(());
        }
        write_json(&path, &drafts)
    }

    fn archive_editing_drafts(&self) -> Result<Option<PathBuf>, StorageError> {
        let active = self.directory.join(EDITING_DRAFTS);
        if !hierarchy::ordinary(&active, false)? {
            return Ok(None);
        }
        if matches!(read_json::<Vec<EditingDraft>>(&active), Ok(Some(drafts)) if drafts.is_empty())
        {
            return Ok(None);
        }
        // Preserve malformed checkpoints too, so any readable text remains available.
        let directory = self.directory.join("recovered-drafts");
        hierarchy::ensure_directory(&directory)?;
        let path = directory.join(format!("draft-{}.json", uuid::Uuid::new_v4()));
        publish_path(&active, &path).map_err(|error| StorageError::new(&path, error))?;
        hierarchy::sync_directory(&directory)?;
        hierarchy::sync_directory(&self.directory)?;
        Ok(Some(path))
    }

    /// Commits one coherent workspace revision. Older requests cannot overwrite a newer one.
    pub fn save(&self, revision: Revision, workspace: &Workspace) -> Result<(), StorageError> {
        let mut guard = self.session()?;
        let session = guard.as_mut().expect("session was initialized");
        if hierarchy::recover(&self.directory)? || session.committed.is_none() {
            self.load_committed(session)?;
        }
        if session
            .committed
            .as_ref()
            .is_some_and(|saved| saved.revision >= revision)
        {
            return Ok(());
        }
        workspace.validate().map_err(|error| {
            StorageError::new(self.directory.join(hierarchy::INDEX_FILE), error)
        })?;
        session.committed = Some(hierarchy::commit(
            &self.directory,
            revision,
            workspace,
            session.committed.as_ref(),
        )?);
        Ok(())
    }

    fn load_committed(
        &self,
        session: &mut Session,
    ) -> Result<Option<LoadedWorkspace>, StorageError> {
        let (workspace, committed) = if let Some(state) = hierarchy::read(&self.directory)? {
            state
        } else {
            hierarchy::check_unindexed_bodies(&self.directory)?;
            let Some(snapshot) = self.read_v1()? else {
                return Ok(None);
            };
            let committed = hierarchy::commit(
                &self.directory,
                snapshot.revision,
                &snapshot.workspace,
                None,
            )?;
            (snapshot.workspace, committed)
        };
        let revision = committed.revision;
        session.committed = Some(committed);
        Ok(Some(LoadedWorkspace {
            workspace,
            revision,
            imported: false,
            warnings: Vec::new(),
        }))
    }

    fn session(&self) -> Result<MutexGuard<'_, Option<Session>>, StorageError> {
        let mut guard = self
            .session
            .lock()
            .map_err(|_| StorageError::new(&self.directory, "存储线程状态异常。"))?;
        if guard.is_none() {
            fs::create_dir_all(&self.directory)
                .map_err(|error| StorageError::new(&self.directory, error))?;
            if let Some(legacy) = &self.legacy_directory
                && let (Ok(current), Ok(previous)) =
                    (self.directory.canonicalize(), legacy.canonicalize())
                && current == previous
            {
                return Err(StorageError::new(
                    &self.directory,
                    "Rust 工作区路径必须与旧版数据目录分开。",
                ));
            }
            let path = self.directory.join("workspace.lock");
            let lock = OpenOptions::new()
                .read(true)
                .write(true)
                .create(true)
                .truncate(false)
                .open(&path)
                .map_err(|error| StorageError::new(&path, error))?;
            lock.try_lock()
                .map_err(|error| StorageError::new(&path, error))?;
            *guard = Some(Session {
                _lock: lock,
                committed: None,
            });
        }
        Ok(guard)
    }

    fn read_v1(&self) -> Result<Option<Snapshot>, StorageError> {
        let path = self.directory.join(V1_SNAPSHOT);
        let Some(result) = read_json::<Snapshot>(&path)? else {
            return Ok(None);
        };
        if result.format_version != 1 {
            return Err(StorageError::new(
                path,
                format!("工作区格式版本 {} 尚不受支持。", result.format_version),
            ));
        }
        result
            .workspace
            .validate()
            .map_err(|error| StorageError::new(path, error))?;
        Ok(Some(result))
    }

    fn archive_drafts(&self, drafts: BTreeMap<String, Vec<u8>>) -> Result<(), StorageError> {
        if drafts.is_empty() {
            return Ok(());
        }
        let directory = self.directory.join("legacy-drafts");
        fs::create_dir_all(&directory).map_err(|error| StorageError::new(&directory, error))?;
        let metadata = fs::symlink_metadata(&directory)
            .map_err(|error| StorageError::new(&directory, error))?;
        if !metadata.is_dir() || legacy::is_reparse_point(&metadata) {
            return Err(StorageError::new(
                &directory,
                "草稿归档目录必须是 Rust 数据目录下的普通文件夹。",
            ));
        }
        for (name, bytes) in drafts {
            let path = directory.join(name);
            let mut file = tempfile::NamedTempFile::new_in(&directory)
                .map_err(|error| StorageError::new(&path, error))?;
            file.write_all(&bytes)
                .and_then(|()| file.as_file().sync_all())
                .map_err(|error| StorageError::new(&path, error))?;
            if let Err(error) = file.persist_noclobber(&path) {
                if error.error.kind() != io::ErrorKind::AlreadyExists {
                    return Err(StorageError::new(&path, error.error));
                }
                let metadata =
                    fs::symlink_metadata(&path).map_err(|error| StorageError::new(&path, error))?;
                if !metadata.is_file() || legacy::is_reparse_point(&metadata) {
                    return Err(StorageError::new(&path, "同名草稿必须是普通文件。"));
                }
                let preserved = fs::read(&path).map_err(|error| StorageError::new(&path, error))?;
                if preserved != bytes {
                    return Err(StorageError::new(
                        &path,
                        "目标目录中已存在同名草稿，请保留后重新导入。",
                    ));
                }
            }
        }
        hierarchy::sync_directory(&directory)?;
        Ok(())
    }
}

type WriteError = Box<dyn std::error::Error + Send + Sync>;

fn atomic_write(
    path: &Path,
    write: impl FnOnce(&mut File) -> Result<(), WriteError>,
) -> Result<(), StorageError> {
    let parent = path.parent().expect("workspace file has a parent");
    let mut file =
        tempfile::NamedTempFile::new_in(parent).map_err(|error| StorageError::new(path, error))?;
    write(file.as_file_mut()).map_err(|error| StorageError::new(path, error))?;
    file.as_file()
        .sync_all()
        .map_err(|error| StorageError::new(path, error))?;
    let temp = file.into_temp_path();
    replace_file(&temp, path).map_err(|error| StorageError::new(path, error))?;
    hierarchy::sync_directory(parent)
}

#[cfg(not(windows))]
fn replace_file(from: &Path, to: &Path) -> io::Result<()> {
    fs::rename(from, to)
}

#[cfg(windows)]
fn replace_file(from: &Path, to: &Path) -> io::Result<()> {
    use windows_sys::Win32::Storage::FileSystem::MOVEFILE_REPLACE_EXISTING;
    move_write_through(from, to, MOVEFILE_REPLACE_EXISTING)
}

fn publish_path(from: &Path, to: &Path) -> io::Result<()> {
    #[cfg(windows)]
    return move_write_through(from, to, 0);
    #[cfg(not(windows))]
    fs::rename(from, to)
}

#[cfg(windows)]
fn move_write_through(from: &Path, to: &Path, flags: u32) -> io::Result<()> {
    use std::os::windows::ffi::OsStrExt;
    use windows_sys::Win32::Storage::FileSystem::{MOVEFILE_WRITE_THROUGH, MoveFileExW};

    fn wide(path: &Path) -> io::Result<Vec<u16>> {
        let absolute = path
            .parent()
            .expect("workspace path has a parent")
            .canonicalize()?
            .join(path.file_name().expect("workspace path has a name"));
        Ok(absolute.as_os_str().encode_wide().chain([0]).collect())
    }

    let from = wide(from)?;
    let to = wide(to)?;
    // SAFETY: both arguments are terminated UTF-16 paths and live through the call.
    if unsafe { MoveFileExW(from.as_ptr(), to.as_ptr(), flags | MOVEFILE_WRITE_THROUGH) } == 0 {
        return Err(io::Error::last_os_error());
    }
    Ok(())
}

fn write_json(path: &Path, data: &impl Serialize) -> Result<(), StorageError> {
    atomic_write(path, |file| {
        let mut writer = BufWriter::new(file);
        serde_json::to_writer(&mut writer, data)?;
        writer.flush()?;
        Ok(())
    })
}

fn read_json<T: serde::de::DeserializeOwned>(path: &Path) -> Result<Option<T>, StorageError> {
    let file = match File::open(path) {
        Ok(file) => file,
        Err(error) if error.kind() == io::ErrorKind::NotFound => return Ok(None),
        Err(error) => return Err(StorageError::new(path, error)),
    };
    serde_json::from_reader(BufReader::new(file))
        .map(Some)
        .map_err(|error| StorageError::new(path, error))
}

#[cfg(test)]
mod recovery_tests {
    use super::*;
    use plaindesk_core::Memo;

    #[test]
    fn reopening_preserves_interrupted_editor_text_separately() {
        let data = tempfile::tempdir().unwrap();
        let path = data.path();
        let store = WorkspaceStore::new(path.to_owned(), None);
        let mut workspace = Workspace::default();
        workspace.memos.push(Memo::new("已保存的正文".into()));
        store.save(1, &workspace).unwrap();
        let draft = EditingDraft {
            display: "display".into(),
            partition: workspace.main_partition_id.clone(),
            entry: workspace.memos[0].id.clone(),
            title: String::new(),
            body: "还没保存的编辑\n第二行".into(),
            kind: "memo".into(),
            script_shell: "powershell".into(),
            grid_tile: String::new(),
            grid_row: String::new(),
            grid_after: String::new(),
        };
        store
            .checkpoint_drafts(std::slice::from_ref(&draft))
            .unwrap();
        drop(store);

        let store = WorkspaceStore::new(path.to_owned(), None);
        let loaded = store.load().unwrap();
        assert_eq!(loaded.workspace, workspace);
        assert_eq!(loaded.warnings.len(), 1);
        let archive = fs::read_dir(path.join("recovered-drafts"))
            .unwrap()
            .next()
            .unwrap()
            .unwrap()
            .path();
        assert_eq!(
            read_json::<Vec<EditingDraft>>(&archive).unwrap(),
            Some(vec![draft])
        );
        assert!(store.load().unwrap().warnings.is_empty());
    }

    #[test]
    fn missing_index_never_replaces_surviving_partitions_with_a_starter() {
        let data = tempfile::tempdir().unwrap();
        let path = data.path();
        let body_dir = path.join("partitions").join("existing");
        fs::create_dir_all(&body_dir).unwrap();
        let body = body_dir.join("old.txt");
        fs::write(&body, "保留").unwrap();
        let store = WorkspaceStore::new(path.to_owned(), None);
        assert!(store.load().is_err());
        assert!(!path.join(hierarchy::INDEX_FILE).exists());
        assert_eq!(fs::read_to_string(body).unwrap(), "保留");
    }
}
