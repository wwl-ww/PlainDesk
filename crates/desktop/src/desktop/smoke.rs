use std::panic::{AssertUnwindSafe, catch_unwind, resume_unwind};

use plaindesk_ui::PicturePlacement;
use slint::winit_030::{SlintEvent, winit};
use slint::{ComponentHandle, Model};
use winit::platform::windows::EventLoopBuilderExtWindows;

use super::surfaces::native_of;
use super::*;

#[test]
fn slint_branch_edit_persists_through_clean_exit() {
    let desktop_mode = std::env::var_os("PLAINDESK_TEST_EXPLORER").is_some();
    let mut builder = winit::event_loop::EventLoop::<SlintEvent>::with_user_event();
    builder.with_any_thread(true);
    slint::BackendSelector::new()
        .backend_name("winit".into())
        .renderer_name("software".into())
        .with_winit_event_loop_builder(builder)
        .select()
        .unwrap();

    let data = tempfile::tempdir().unwrap();
    let data_path = data.path().to_owned();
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
        windowed: !desktop_mode,
        status: SharedString::default(),
        status_error: false,
        feedback_serial: 0,
    }));
    SESSION.with(|slot| *slot.borrow_mut() = Rc::downgrade(&session));
    session.borrow_mut().reconcile().unwrap();

    let result = Rc::new(RefCell::new(None));
    let callback_result = result.clone();
    let window = session
        .borrow()
        .surfaces
        .values()
        .find(|surface| surface.spec.primary)
        .expect("a primary display or standalone view")
        .window
        .as_weak();
    Timer::single_shot(Duration::from_millis(250), move || {
        let result = catch_unwind(AssertUnwindSafe(|| {
            let window = window.upgrade().unwrap();
            assert!(
                native_of(&window).is_some(),
                "Slint should have a real Windows HWND"
            );
            if desktop_mode {
                let attached = with_session(|session| {
                    session.surfaces.values().any(|surface| {
                        surface.spec.primary
                            && surface.host.as_ref().is_some_and(DesktopHost::is_attached)
                    })
                })
                .unwrap();
                assert!(
                    attached && window.get_surface_ready(),
                    "display was presented as an Explorer child"
                );
            }
            assert!(window.invoke_layout_enabled_changed(true));
            assert!(window.invoke_layout_split(
                partition.as_str().into(),
                "right".into(),
                "image".into()
            ));
            let image = window.get_layout_panes().row_data(1).unwrap();
            let picture = PicturePlacement {
                cover: true,
                zoom: 125,
                crop_x: 25,
                crop_y: 0,
            };
            assert!(
                !window.invoke_layout_updated(
                    image.id.clone(),
                    "不可保存".into(),
                    "image".into(),
                    "memo".into(),
                    data_path
                        .join("missing.png")
                        .to_string_lossy()
                        .as_ref()
                        .into(),
                    picture.clone(),
                )
            );
            assert_eq!(window.get_layout_panes().row_data(1).unwrap().name, "");
            assert!(window.invoke_layout_updated(
                image.id.clone(),
                "预览图".into(),
                "image".into(),
                "memo".into(),
                SharedString::default(),
                picture,
            ));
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
            let panes_before_search = window.get_partitions();
            window.invoke_search_edited("Second".into());
            assert!(panes_before_search == window.get_partitions());
            assert_eq!(
                window.invoke_entry_body(entry.id.clone()),
                "第一行\nSecond line"
            );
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
            (partition, branch.id, entry.id, image.id)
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
    let (partition, branch, memo, image) = result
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
    let picture_pane = reopened.workspace.partition(&image).unwrap();
    assert_eq!(picture_pane.name.as_deref(), Some("预览图"));
    assert_eq!(picture_pane.image_presentation.zoom_percent, 125);
    let entry = reopened.workspace.memo(&memo).unwrap();
    assert_eq!(entry.text, "第一行\nSecond line");
    assert!(entry.completed);
}
