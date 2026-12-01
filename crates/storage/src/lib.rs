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
        } else if let Some(snapshot) = self.read_v1()? {
            let committed = hierarchy::commit(
                &self.directory,
                snapshot.revision,
                &snapshot.workspace,
                None,
            )?;
            (snapshot.workspace, committed)
        } else {
            return Ok(None);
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
    file.persist(path)
        .map_err(|error| StorageError::new(path, error.error))?;
    hierarchy::sync_directory(parent)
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
