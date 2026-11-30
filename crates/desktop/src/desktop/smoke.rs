use std::panic::{AssertUnwindSafe, catch_unwind, resume_unwind};

use plaindesk_windows::Rect;
use slint::winit_030::{SlintEvent, winit};
use slint::{ComponentHandle, Model};
use winit::platform::windows::EventLoopBuilderExtWindows;

use super::surfaces::native_of;
use super::*;

#[test]
fn slint_branch_edit_persists_through_clean_exit() {
    let mut builder = winit::event_loop::EventLoop::<SlintEvent>::with_user_event();
    builder.with_any_thread(true);
    slint::BackendSelector::new()
        .backend_name("winit".into())
        .renderer_name("software".into())
        .with_winit_event_loop_builder(builder)
        .select()
        .unwrap();

    let data = tempfile::tempdir().unwrap();
    let store = WorkspaceStore::new(data.path().into(), None);
    let loaded = store.load().unwrap();
    let partition = loaded.workspace.main_partition_id.clone();
    let save =
        SaveWorker::start(store, |event| enqueue(move |session| session.saved(event))).unwrap();
    let session = Rc::new(RefCell::new(Session {
        app: Application::with_revision(loaded.workspace, loaded.revision),
        projection: Projection::new(Vec::new()),
        surfaces: BTreeMap::new(),
        save,
        saved_revision: loaded.revision,
        pending_revision: None,
        exiting: false,
        windowed: true,
        status: SharedString::default(),
        status_error: false,
        feedback_serial: 0,
    }));
    SESSION.with(|slot| *slot.borrow_mut() = Rc::downgrade(&session));
    session.borrow_mut().reconcile().unwrap();

    let result = Rc::new(RefCell::new(None));
    let callback_result = result.clone();
    let window = session.borrow().surfaces[""].window.as_weak();
    Timer::single_shot(Duration::from_millis(250), move || {
        let result = catch_unwind(AssertUnwindSafe(|| {
            let window = window.upgrade().unwrap();
            let native = native_of(&window).expect("Slint should create a real Windows HWND");
            if std::env::var_os("PLAINDESK_TEST_EXPLORER").is_some() {
                let monitor = plaindesk_windows::monitors().unwrap().remove(0);
                let bounds = Rect {
                    width: monitor.work_area.width.min(560),
                    height: monitor.work_area.height.min(420),
                    ..monitor.work_area
                };
                let host = DesktopHost::attach(native, bounds).expect("attach real Slint HWND");
                assert!(host.is_attached());
                host.detach().unwrap();
            }
            assert!(window.invoke_layout_enabled_changed(true));
            assert!(window.invoke_create_branch(partition.as_str().into(), "发布".into()));
            let pane = window.get_partitions().row_data(0).unwrap();
            let branch = pane.branches.row_data(pane.active_branch as usize).unwrap();
            assert_eq!(branch.name, "发布");
            assert!(window.invoke_entry_saved(
                partition.as_str().into(),
                SharedString::default(),
                "发布准备".into(),
                "第一行\nSecond line".into(),
                "todo".into(),
                "powershell".into(),
            ));
            let entry = window
                .get_partitions()
                .row_data(0)
                .unwrap()
                .entries
                .row_data(0)
                .unwrap();
            window.invoke_entry_activated(partition.as_str().into(), entry.id.clone());
            assert!(
                window
                    .get_partitions()
                    .row_data(0)
                    .unwrap()
                    .entries
                    .row_data(0)
                    .unwrap()
                    .completed
            );
            window.invoke_branch_selected(partition.as_str().into(), SharedString::default());
            assert_eq!(
                window
                    .get_partitions()
                    .row_data(0)
                    .unwrap()
                    .entries
                    .row_count(),
                0
            );
            window.invoke_branch_selected(partition.as_str().into(), branch.id.clone());
            window.invoke_search_edited("Second".into());
            assert_eq!(
                window
                    .get_partitions()
                    .row_data(0)
                    .unwrap()
                    .entries
                    .row_count(),
                1
            );
            with_session(Session::exit);
            (partition, branch.id, entry.id)
        }));
        if result.is_err() {
            let _ = slint::quit_event_loop();
        }
        *callback_result.borrow_mut() = Some(result);
    });

    let timeout = Rc::new(RefCell::new(false));
    let watchdog = timeout.clone();
    Timer::single_shot(Duration::from_secs(8), move || {
        *watchdog.borrow_mut() = true;
        let _ = slint::quit_event_loop();
    });
    slint::run_event_loop_until_quit().unwrap();
    assert!(!*timeout.borrow(), "window never completed its exit save");
    let (partition, branch, memo) = result
        .borrow_mut()
        .take()
        .unwrap()
        .unwrap_or_else(|err| resume_unwind(err));
    drop(session);

    let reopened = WorkspaceStore::new(data.path().into(), None)
        .load()
        .unwrap();
    let pane = reopened.workspace.partition(&partition).unwrap();
    assert_eq!(pane.active_branch_id.as_deref(), Some(branch.as_str()));
    let entry = reopened.workspace.memo(&memo).unwrap();
    assert_eq!(entry.text, "第一行\nSecond line");
    assert!(entry.completed);
}
