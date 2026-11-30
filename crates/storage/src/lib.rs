mod legacy;

use plaindesk_core::{Revision, Workspace};
use serde::{Deserialize, Serialize};
use std::collections::BTreeMap;
use std::fmt;
use std::fs::{self, File, OpenOptions};
use std::io::{self, BufReader, BufWriter, Write};
use std::path::{Path, PathBuf};
use std::sync::{Mutex, MutexGuard};

const FORMAT_VERSION: u32 = 1;
const SNAPSHOT_FILE: &str = "workspace-v1.json";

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
    saved_revision: Option<Revision>,
}

#[derive(Deserialize)]
struct Snapshot {
    format_version: u32,
    revision: Revision,
    workspace: Workspace,
}

#[derive(Serialize)]
struct SnapshotRef<'a> {
    format_version: u32,
    revision: Revision,
    workspace: &'a Workspace,
}

impl WorkspaceStore {
    pub fn new(directory: PathBuf, legacy_directory: Option<PathBuf>) -> Self {
        Self {
            directory,
            legacy_directory,
            session: Mutex::new(None),
        }
    }

    /// Opens the Rust snapshot, or imports the WinForms data once from a separate directory.
    pub fn load(&self) -> Result<LoadedWorkspace, StorageError> {
        let mut guard = self.session()?;
        let session = guard.as_mut().expect("session was initialized");
        if let Some(snapshot) = self.read_snapshot()? {
            session.saved_revision = Some(snapshot.revision);
            return Ok(LoadedWorkspace {
                workspace: snapshot.workspace,
                revision: snapshot.revision,
                imported: false,
                warnings: Vec::new(),
            });
        }

        if let Some(directory) = &self.legacy_directory
            && let Some(imported) = legacy::import(directory)?
        {
            let loaded = imported.workspace;
            let path = self.directory.join(SNAPSHOT_FILE);
            loaded
                .workspace
                .validate()
                .map_err(|error| StorageError::new(path, error))?;
            self.archive_drafts(imported.drafts)?;
            self.write_snapshot(0, &loaded.workspace)?;
            session.saved_revision = Some(0);
            return Ok(loaded);
        }
        Ok(LoadedWorkspace {
            workspace: Workspace::default(),
            revision: 0,
            imported: false,
            warnings: Vec::new(),
        })
    }

    /// Commits one coherent workspace revision. Older requests cannot overwrite a newer one.
    pub fn save(&self, revision: Revision, workspace: &Workspace) -> Result<(), StorageError> {
        let mut guard = self.session()?;
        let session = guard.as_mut().expect("session was initialized");
        if session.saved_revision.is_none() {
            session.saved_revision = self.read_snapshot()?.map(|snapshot| snapshot.revision);
        }
        if session
            .saved_revision
            .is_some_and(|saved| saved >= revision)
        {
            return Ok(());
        }
        workspace
            .validate()
            .map_err(|error| StorageError::new(self.directory.join(SNAPSHOT_FILE), error))?;
        self.write_snapshot(revision, workspace)?;
        session.saved_revision = Some(revision);
        Ok(())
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
                saved_revision: None,
            });
        }
        Ok(guard)
    }

    fn read_snapshot(&self) -> Result<Option<Snapshot>, StorageError> {
        let path = self.directory.join(SNAPSHOT_FILE);
        let Some(result) = read_json::<Snapshot>(&path)? else {
            return Ok(None);
        };
        if result.format_version != FORMAT_VERSION {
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
        #[cfg(unix)]
        File::open(&directory)
            .and_then(|directory| directory.sync_all())
            .map_err(|error| StorageError::new(&directory, error))?;
        Ok(())
    }

    fn write_snapshot(
        &self,
        revision: Revision,
        workspace: &Workspace,
    ) -> Result<(), StorageError> {
        let path = self.directory.join(SNAPSHOT_FILE);
        let mut file = tempfile::NamedTempFile::new_in(&self.directory)
            .map_err(|error| StorageError::new(&path, error))?;
        {
            let mut writer = BufWriter::new(file.as_file_mut());
            let data = SnapshotRef {
                format_version: FORMAT_VERSION,
                revision,
                workspace,
            };
            serde_json::to_writer(&mut writer, &data)
                .map_err(|error| StorageError::new(&path, error))?;
            writer
                .flush()
                .map_err(|error| StorageError::new(&path, error))?;
        }
        file.as_file()
            .sync_all()
            .map_err(|error| StorageError::new(&path, error))?;
        file.persist(&path)
            .map_err(|error| StorageError::new(&path, error.error))?;
        #[cfg(unix)]
        File::open(&self.directory)
            .and_then(|directory| directory.sync_all())
            .map_err(|error| StorageError::new(&self.directory, error))?;
        Ok(())
    }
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
