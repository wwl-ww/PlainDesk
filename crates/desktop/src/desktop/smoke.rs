use std::panic::{AssertUnwindSafe, catch_unwind, resume_unwind};

use plaindesk_core::{ThemeColor, ThemePreset};
use plaindesk_ui::{DeskTheme, EntryDraft, PaneHeaderLayout, PicturePlacement, ResizePhase};
use slint::platform::{Key, PointerEventButton, WindowEvent};
use slint::winit_030::{SlintEvent, winit};
use slint::{ComponentHandle, Model};
use winit::platform::windows::EventLoopBuilderExtWindows;

use super::surfaces::{native_of, native_of_window};
use super::*;

#[link(name = "user32")]
unsafe extern "system" {
    fn DestroyWindow(window: *mut std::ffi::c_void) -> i32;
}

fn recreate_destroyed_surface(session: &mut Session) -> plaindesk_windows::NativeWindow {
    let surface = session.surfaces.values_mut().next().unwrap();
    let native = surface.native.unwrap();
    // Mark the scratch window as mounted so the restart handler suspends it.
    // The session remains windowed and recreates it without touching Explorer.
    surface.spec.bounds = Some(plaindesk_windows::Rect {
        x: 0,
        y: 0,
        width: 960,
        height: 700,
    });
    // SAFETY: this is the scratch window owned by the current UI thread.
    assert_ne!(unsafe { DestroyWindow(native.get() as _) }, 0);
    surface.suspend_desktop();
    session.event(SystemEvent::ExplorerRestarted);
    native
}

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
    store
        .save(0, &plaindesk_core::Workspace::default())
        .unwrap();
    let loaded = store.load().unwrap();
    let partition = loaded.workspace.main_partition_id.clone();
    let save = SaveWorker::start(store, |event| {
        enqueue(move |session| session.persisted(event))
    })
    .unwrap();
    let session = Rc::new(RefCell::new(Session {
        app: Application::with_revision(loaded.workspace, loaded.revision),
        projection: Projection::new(Vec::new()),
        surfaces: BTreeMap::new(),
        topology_retry: Timer::default(),
        editing_drafts: Vec::new(),
        draft_checkpoint_failed: false,
        detached_drafts: Vec::new(),
        save,
        saved_revision: loaded.revision,
        pending_revision: None,
        exiting: false,
        windowed: !desktop_mode,
        desktop_raised: false,
        status: SharedString::default(),
        status_error: false,
        feedback_serial: 0,
    }));
    SESSION.with(|slot| *slot.borrow_mut() = Rc::downgrade(&session));
    session.borrow_mut().reconcile().unwrap();

    let delivered = Rc::new(std::cell::Cell::new(false));
    {
        let _busy = session.borrow_mut();
        let delivered = delivered.clone();
        deliver(move |_| delivered.set(true));
    }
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
    let mut recovery = None;
    let mut finished = false;
    let checks = Timer::default();
    checks.start(TimerMode::Repeated, Duration::from_millis(25), move || {
        if finished || !delivered.get() {
            return;
        }
        let ready = with_session(|session| {
            session
                .surfaces
                .values()
                .any(|surface| surface.spec.primary && surface.ready_native().is_some())
        })
        .unwrap_or(false);
        if !ready {
            return;
        }
        if !desktop_mode && recovery.is_none() {
            match catch_unwind(AssertUnwindSafe(|| {
                with_session(recreate_destroyed_surface).unwrap()
            })) {
                Ok(old) => recovery = Some(old),
                Err(error) => {
                    finished = true;
                    *callback_result.borrow_mut() = Some(Err(error));
                    let _ = slint::quit_event_loop();
                }
            }
            return;
        }
        finished = true;
        let result = catch_unwind(AssertUnwindSafe(|| {
            let window = if desktop_mode {
                window.upgrade().unwrap()
            } else {
                let old = recovery.unwrap();
                assert!(
                    window.upgrade().is_none(),
                    "destroyed component was retained"
                );
                with_session(|session| {
                    let surface = session.surfaces.values().next().unwrap();
                    let replacement = surface.native.expect("recreated native window");
                    assert_ne!(replacement, old);
                    assert!(plaindesk_windows::is_window_alive(replacement));
                    surface.window.clone_strong()
                })
                .unwrap()
            };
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
                let native = native_of(&window).unwrap();
                with_session(|session| {
                    session.toggle_desktop_layer().unwrap();
                    assert!(session.desktop_raised);
                    assert!(session.surfaces.values().all(|surface| {
                        surface.host.as_ref().is_some_and(DesktopHost::is_on_top)
                    }));
                    session.toggle_desktop_layer().unwrap();
                    assert!(!session.desktop_raised);
                    assert!(session.surfaces.values().all(|surface| {
                        surface.host.as_ref().is_some_and(DesktopHost::is_attached)
                    }));
                })
                .unwrap();
                assert_eq!(native_of(&window), Some(native));
            }
            assert!(window.invoke_layout_mode_changed(1));
            assert!(window.get_layout_enabled());
            let set_kind = |kind: &str| {
                window.invoke_layout_updated(
                    partition.as_str().into(),
                    SharedString::default(),
                    kind.into(),
                    "own".into(),
                    SharedString::default(),
                    PicturePlacement {
                        zoom: 100,
                        ..Default::default()
                    },
                )
            };
            assert!(set_kind("grid"));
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
            assert_eq!(pane.kind, "grid");
            let branch = pane.branches.row_data(pane.active_branch as usize).unwrap();
            assert_eq!(branch.name, "发布");
            assert!(window.invoke_entry_saved(
                partition.as_str().into(),
                SharedString::default(),
                EntryDraft {
                    title: "发布准备工作".into(),
                    body: "第一行\nSecond line".into(),
                    kind: "todo".into(),
                    script_shell: "powershell".into(),
                    grid_tile: "long".into(),
                    ..Default::default()
                },
            ));
            let entry = window
                .get_partitions()
                .row_data(0)
                .unwrap()
                .entries
                .row_data(0)
                .unwrap();
            assert_eq!(entry.grid_label, "发布准备");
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
            assert!(window.invoke_entry_saved(
                partition.as_str().into(),
                SharedString::default(),
                EntryDraft {
                    title: "栅格内的另一条".into(),
                    body: "横向排列".into(),
                    kind: "todo".into(),
                    script_shell: "powershell".into(),
                    grid_tile: "camera".into(),
                    ..Default::default()
                },
            ));
            let second = window
                .get_partitions()
                .row_data(0)
                .unwrap()
                .entries
                .row_data(1)
                .unwrap();
            if !desktop_mode {
                let size = window
                    .window()
                    .size()
                    .to_logical(window.window().scale_factor());
                let margin = (size.width / 24.0).floor().clamp(20.0, 44.0);
                let grid_width = size.width * 0.5 - margin - 12.5;
                let columns = ((grid_width - 48.0) / 58.0).floor();
                assert!(columns >= 4.0);
                let pane = window.get_partitions().row_data(0).unwrap();
                let heading = window.global::<PaneHeaderLayout>();
                let compact = heading.invoke_resolve(430.0, pane.clone(), false, false);
                assert_eq!(compact.height, 48.0);
                assert!(!compact.row_label);
                assert!(
                    heading
                        .invoke_resolve(550.0, pane.clone(), false, false)
                        .row_label
                );
                let header_height = heading
                    .invoke_resolve(grid_width, pane, false, false)
                    .height;
                let position = slint::LogicalPosition::new(
                    margin + 3.5 * (grid_width - 48.0) / columns,
                    margin + header_height + 30.0,
                );
                window.window().dispatch_event(WindowEvent::PointerPressed {
                    position,
                    button: PointerEventButton::Left,
                });
                window
                    .window()
                    .dispatch_event(WindowEvent::PointerReleased {
                        position,
                        button: PointerEventButton::Left,
                    });
                assert!(
                    window
                        .get_partitions()
                        .row_data(0)
                        .unwrap()
                        .entries
                        .row_data(1)
                        .unwrap()
                        .completed
                );
            }
            assert!(window.invoke_entry_moved(second.id.clone(), "first".into()));
            assert_eq!(
                window
                    .get_partitions()
                    .row_data(0)
                    .unwrap()
                    .entries
                    .row_data(0)
                    .unwrap()
                    .id,
                second.id
            );
            let split = window.get_split_handles().row_data(0).unwrap();
            assert!(split.vertical);
            let entries = window.get_partitions().row_data(0).unwrap().entries;
            let size = window
                .window()
                .size()
                .to_logical(window.window().scale_factor());
            let begin_drag = |start, end| {
                window.window().dispatch_event(WindowEvent::PointerPressed {
                    position: start,
                    button: PointerEventButton::Left,
                });
                window
                    .window()
                    .dispatch_event(WindowEvent::PointerMoved { position: end });
            };
            let release = |position| {
                window
                    .window()
                    .dispatch_event(WindowEvent::PointerReleased {
                        position,
                        button: PointerEventButton::Left,
                    });
            };
            let settings_end = if desktop_mode {
                window.invoke_open_settings();
                window.invoke_settings_resize_split(split.id.clone(), 0.42, ResizePhase::Preview);
                None
            } else {
                let desktop_start =
                    slint::LogicalPosition::new(size.width * 0.5, size.height * 0.5);
                let desktop_end = slint::LogicalPosition::new(size.width * 0.42, desktop_start.y);
                begin_drag(desktop_start, desktop_end);
                release(desktop_end);
                assert_eq!(window.get_layout_panes().row_data(0).unwrap().width, 0.5);

                window.invoke_open_settings();
                let dialog_width = (size.width - 32.0).min(1110.0);
                let work_width = dialog_width - 48.0;
                let canvas_width = work_width - (work_width * 0.38).clamp(308.0, 380.0) - 16.0;
                let start = slint::LogicalPosition::new(
                    (size.width - dialog_width) / 2.0 + 24.0 + canvas_width / 2.0,
                    size.height * 0.54,
                );
                let end = slint::LogicalPosition::new(start.x - 38.0, start.y);
                begin_drag(start, end);
                Some(end)
            };
            let share = window.get_layout_panes().row_data(0).unwrap().width;
            assert!(
                (0.38..0.46).contains(&share),
                "settings preview width was {share}"
            );
            assert_eq!(window.get_partitions().row_data(0).unwrap().width, 0.5);
            assert_eq!(
                with_session(|session| session
                    .app
                    .workspace()
                    .layouts
                    .values()
                    .find(|layout| layout.id == split.id.as_str())
                    .unwrap()
                    .split
                    .as_ref()
                    .unwrap()
                    .ratio),
                Some(0.5),
            );
            if let Some(end) = settings_end {
                release(end);
            } else {
                window.invoke_settings_resize_split(split.id.clone(), share, ResizePhase::Commit);
            }
            let pane = window.get_partitions().row_data(0).unwrap();
            assert!((pane.width - share).abs() < 0.002);
            assert!(pane.entries == entries, "resizing keeps the entry model");
            window.window().dispatch_event(WindowEvent::KeyPressed {
                text: Key::Escape.into(),
            });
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
            for kind in ["notes", "grid"] {
                assert!(set_kind(kind));
                let converted = window.get_partitions().row_data(0).unwrap();
                assert_eq!(converted.kind, kind);
                assert_eq!(
                    converted
                        .branches
                        .row_data(converted.active_branch as usize)
                        .unwrap()
                        .id,
                    branch.id
                );
                assert_eq!(converted.entries.row_data(0).unwrap().id, entry.id);
            }
            let main = with_session(|session| {
                session
                    .surfaces
                    .values()
                    .find(|surface| surface.spec.primary)
                    .unwrap()
                    .spec
                    .id
                    .clone()
            })
            .unwrap();
            assert!(window.invoke_choose_grid_icon("camera".into()));
            with_session(|session| {
                let picker = session.surfaces[&main].icon_picker.as_ref().unwrap();
                assert_ne!(native_of_window(picker.window()), native_of(&window));
                assert!(picker.invoke_filter_icons("".into(), "".into()).row_count() >= 30);
                assert_eq!(
                    picker
                        .invoke_filter_icons("相机".into(), "媒体".into())
                        .row_count(),
                    1
                );
                session.finish_grid_picker(&main, "");
            })
            .unwrap();
            let color = slint::Color::from_rgb_u8(0x23, 0x3c, 0x57);
            assert_eq!(window.get_theme_presets().row_count(), 3);
            assert_eq!(
                window
                    .get_theme_groups()
                    .iter()
                    .map(|group| group.roles.row_count())
                    .sum::<usize>(),
                24
            );
            assert_eq!(window.invoke_color_hex(color), "#233C57");
            assert_eq!(window.invoke_parse_color(" 233c57 ".into()).swatch, color);
            assert!(!window.invoke_parse_color("#2233".into()).valid);
            let partitions = window.get_partitions();
            assert!(window.invoke_theme_selected("midnight".into()));
            assert!(window.invoke_theme_color_changed("grid-tile".into(), color));
            assert_eq!(window.global::<DeskTheme>().get_palette().grid_tile, color);
            assert!(partitions == window.get_partitions());
            assert!(window.invoke_theme_selected("forest".into()));
            assert_ne!(window.global::<DeskTheme>().get_palette().grid_tile, color);
            assert!(window.invoke_theme_color_changed("grid-tile".into(), color));
            assert!(window.invoke_theme_reset());
            assert_ne!(window.global::<DeskTheme>().get_palette().grid_tile, color);
            assert!(window.invoke_theme_selected("midnight".into()));
            assert_eq!(window.global::<DeskTheme>().get_palette().grid_tile, color);
            with_session(Session::exit);
            (
                partition.clone(),
                branch.id,
                entry.id,
                image.id,
                second.id,
                split.id,
                share,
            )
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
    assert!(!*timeout.borrow(), "window recovery or exit save timed out");
    let (partition, branch, memo, image, short_memo, split_id, share) = result
        .borrow_mut()
        .take()
        .unwrap()
        .unwrap_or_else(|err| resume_unwind(err));
    drop(session);

    let reopened = WorkspaceStore::new(data.path().into(), None)
        .load()
        .unwrap();
    let resized = reopened
        .workspace
        .layouts
        .values()
        .find(|layout| layout.id == split_id.as_str())
        .unwrap()
        .split
        .as_ref()
        .unwrap();
    assert!((resized.ratio - f64::from(share)).abs() < 0.002);
    let pane = reopened.workspace.partition(&partition).unwrap();
    assert_eq!(pane.kind, plaindesk_core::PartitionKind::Grid);
    assert_eq!(pane.active_branch_id.as_deref(), Some(branch.as_str()));
    let picture_pane = reopened.workspace.partition(&image).unwrap();
    assert_eq!(picture_pane.name.as_deref(), Some("预览图"));
    assert_eq!(picture_pane.image_presentation.zoom_percent, 125);
    let entry = reopened.workspace.memo(&memo).unwrap();
    assert_eq!(entry.title.as_deref(), Some("发布准备工作"));
    assert_eq!(entry.grid_icon, None);
    assert_eq!(
        reopened.workspace.memo(&short_memo).unwrap().grid_icon,
        Some(plaindesk_core::GridIcon::Camera)
    );
    let appearance = &reopened.workspace.preferences.appearance;
    assert_eq!(appearance.active, ThemePreset::Midnight);
    assert_eq!(
        appearance.color(ThemePreset::Midnight, ThemeColor::GridTile),
        0x233c57
    );
    assert!(!appearance.is_customized(ThemePreset::Forest));
    assert_eq!(entry.text, "第一行\nSecond line");
    assert!(entry.completed);
    assert_eq!(
        std::fs::read_to_string(
            data.path()
                .join("partitions")
                .join(partition)
                .join(branch.as_str())
                .join(format!("{memo}.txt"))
        )
        .unwrap(),
        entry.text
    );
}
