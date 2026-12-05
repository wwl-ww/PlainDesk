use std::io;
use std::sync::{Arc, Condvar, Mutex};
use std::thread::{self, JoinHandle};
use std::time::Duration;

use plaindesk_core::Workspace;
use plaindesk_storage::{EditingDraft, WorkspaceStore};

pub struct SaveFinished {
    pub revision: u64,
    pub result: Result<(), String>,
}

pub enum Persisted {
    Workspace(SaveFinished),
    Drafts(Result<(), String>),
}

enum Work {
    Workspace(u64, Workspace),
    Drafts(Vec<EditingDraft>),
}

#[derive(Default)]
struct Queue {
    pending: Option<(u64, Workspace)>,
    drafts: Option<Vec<EditingDraft>>,
    writing: bool,
    stopping: bool,
}

impl Queue {
    fn has_pending(&self) -> bool {
        self.pending.is_some() || self.drafts.is_some()
    }
}

pub struct SaveFlush(Arc<(Mutex<Queue>, Condvar)>);

impl SaveFlush {
    pub fn wait(&self, timeout: Duration) {
        let (lock, ready) = &*self.0;
        let _ = ready.wait_timeout_while(lock.lock().unwrap(), timeout, |state| {
            state.writing || state.has_pending()
        });
    }
}

pub struct SaveWorker {
    queue: Arc<(Mutex<Queue>, Condvar)>,
    worker: Option<JoinHandle<()>>,
}

impl SaveWorker {
    pub fn start(
        store: WorkspaceStore,
        complete: impl Fn(Persisted) + Send + 'static,
    ) -> io::Result<Self> {
        let queue = Arc::new((Mutex::new(Queue::default()), Condvar::new()));
        let input = queue.clone();
        let worker = thread::Builder::new()
            .name("plaindesk-save".into())
            .spawn(move || {
                let (lock, ready) = &*input;
                loop {
                    let request = {
                        let mut state = ready
                            .wait_while(lock.lock().unwrap(), |state| {
                                !state.has_pending() && !state.stopping
                            })
                            .unwrap();
                        let request = state
                            .pending
                            .take()
                            .map(|(revision, workspace)| Work::Workspace(revision, workspace))
                            .or_else(|| state.drafts.take().map(Work::Drafts));
                        state.writing = request.is_some();
                        request
                    };
                    let Some(request) = request else {
                        break;
                    };
                    let event = match request {
                        Work::Workspace(revision, workspace) => {
                            Persisted::Workspace(SaveFinished {
                                revision,
                                result: store
                                    .save(revision, &workspace)
                                    .map_err(|error| error.to_string()),
                            })
                        }
                        Work::Drafts(drafts) => Persisted::Drafts(
                            store
                                .checkpoint_drafts(&drafts)
                                .map_err(|error| error.to_string()),
                        ),
                    };
                    lock.lock().unwrap().writing = false;
                    ready.notify_all();
                    complete(event);
                }
            })?;
        Ok(Self {
            queue,
            worker: Some(worker),
        })
    }

    pub fn request(&self, revision: u64, workspace: &Workspace) {
        let (lock, ready) = &*self.queue;
        lock.lock().unwrap().pending = Some((revision, workspace.clone()));
        ready.notify_all();
    }

    pub fn checkpoint(&self, drafts: Vec<EditingDraft>) {
        let (lock, ready) = &*self.queue;
        lock.lock().unwrap().drafts = Some(drafts);
        ready.notify_all();
    }

    pub fn flush_handle(&self) -> SaveFlush {
        SaveFlush(self.queue.clone())
    }
}

impl Drop for SaveWorker {
    fn drop(&mut self) {
        let (lock, ready) = &*self.queue;
        lock.lock().unwrap().stopping = true;
        ready.notify_all();
        if let Some(worker) = self.worker.take() {
            let _ = worker.join();
        }
    }
}
