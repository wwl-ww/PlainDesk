use std::io;
use std::sync::{Arc, Condvar, Mutex};
use std::thread::{self, JoinHandle};

use plaindesk_core::Workspace;
use plaindesk_storage::WorkspaceStore;

pub struct SaveFinished {
    pub revision: u64,
    pub result: Result<(), String>,
}

#[derive(Default)]
struct Queue {
    pending: Option<(u64, Workspace)>,
    stopping: bool,
}

pub struct SaveWorker {
    queue: Arc<(Mutex<Queue>, Condvar)>,
    worker: Option<JoinHandle<()>>,
}

impl SaveWorker {
    pub fn start(
        store: WorkspaceStore,
        complete: impl Fn(SaveFinished) + Send + 'static,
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
                                state.pending.is_none() && !state.stopping
                            })
                            .unwrap();
                        state.pending.take()
                    };
                    let Some((revision, workspace)) = request else {
                        break;
                    };
                    let result = store
                        .save(revision, &workspace)
                        .map_err(|error| error.to_string());
                    complete(SaveFinished { revision, result });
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
        ready.notify_one();
    }
}

impl Drop for SaveWorker {
    fn drop(&mut self) {
        let (lock, ready) = &*self.queue;
        lock.lock().unwrap().stopping = true;
        ready.notify_one();
        if let Some(worker) = self.worker.take() {
            let _ = worker.join();
        }
    }
}
