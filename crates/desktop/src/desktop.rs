mod icon_picker;
mod input;
mod launch;
mod options;
mod surfaces;

#[cfg(test)]
mod smoke;

use std::cell::RefCell;
use std::collections::BTreeMap;
use std::error::Error;
use std::io;
use std::rc::{Rc, Weak};
use std::time::Duration;

use plaindesk_core::{
    Application, Command, Effect, LayoutEdit, MemoKind, PartitionMode, ReferencePlacement,
};
use plaindesk_storage::{EditingDraft, WorkspaceStore};
use plaindesk_windows::{APP_ICON_RESOURCE_ID, DesktopHost, Monitor, SystemEvent};
use slint::winit_030::winit::platform::windows::{IconExtWindows, WindowAttributesExtWindows};
use slint::winit_030::winit::window::Icon;
use slint::{ComponentHandle, Model, SharedString, Timer, TimerMode};

use crate::persistence::{Persisted, SaveFinished, SaveWorker};
use crate::view::{self, Projection, Source};
use crate::{scripts, settings};
use launch::open_target;
use options::Options;
use surfaces::{Surface, desktop_specs, matches_display, primary_display, windowed_spec};

thread_local! {
    static SESSION: RefCell<Weak<RefCell<Session>>> = RefCell::default();
}

fn with_session<T>(apply: impl FnOnce(&mut Session) -> T) -> Option<T> {
    let session = SESSION.with(|slot| slot.borrow().upgrade())?;
    let mut session = session.try_borrow_mut().ok()?;
    Some(apply(&mut session))
}

fn enqueue(apply: impl FnOnce(&mut Session) + Send + 'static) {
    let _ = slint::invoke_from_event_loop(move || deliver(apply));
}

fn deliver(apply: impl FnOnce(&mut Session) + 'static) {
    let Some(session) = SESSION.with(|slot| slot.borrow().upgrade()) else {
        return;
    };
    match session.try_borrow_mut() {
        Ok(mut session) => apply(&mut session),
        // A native modal loop can dispatch queued work during another UI callback.
        Err(_) => Timer::single_shot(Duration::from_millis(25), move || deliver(apply)),
    }
}

pub fn run() -> Result<(), Box<dyn Error>> {
    let options = Options::read()?;
    let _instance = if options.windowed {
        None
    } else {
        Some(
            plaindesk_windows::single_instance()?
                .ok_or("当前 Windows 会话已有 PlainDesk 桌面实例，请从系统托盘打开。")?,
        )
    };
    if std::env::args_os().nth(1).is_none()
        && [
            "PLAINDESK_RUST_DATA_DIR",
            "PLAINDESK_LEGACY_DATA_DIR",
            "PLAINDESK_DATA_DIR",
        ]
        .into_iter()
        .all(|name| std::env::var_os(name).is_none())
    {
        plaindesk_windows::offer_restart_after_failure();
    }
    let backend = slint::BackendSelector::new()
        .backend_name("winit".into())
        .renderer_name("software".into());
    if options.windowed {
        let icon = Icon::from_resource(APP_ICON_RESOURCE_ID, None).ok();
        backend
            .with_winit_window_attributes_hook(move |attributes| {
                attributes
                    .with_window_icon(icon.clone())
                    .with_taskbar_icon(icon.clone())
            })
            .select()?;
    } else {
        backend
            .with_winit_window_attributes_hook(|attributes| {
                attributes.with_skip_taskbar(true).with_active(false)
            })
            .select()?;
    }

    let store = WorkspaceStore::new(options.data.clone(), options.legacy.clone());
    let loaded = store.load()?;
    let extensions = plaindesk_plugins::read_compatible(&options.data, options.legacy.as_deref());
    let save = SaveWorker::start(store, |event| {
        enqueue(move |session| session.persisted(event))
    })?;
    let flush = save.flush_handle();
    let mut warnings = loaded.warnings;
    warnings.extend(extensions.errors);
    let session = Rc::new(RefCell::new(Session {
        app: Application::with_revision(loaded.workspace, loaded.revision),
        projection: Projection::new(extensions.active),
        surfaces: BTreeMap::new(),
        topology_retry: Timer::default(),
        editing_drafts: Vec::new(),
        draft_checkpoint_failed: false,
        detached_drafts: Vec::new(),
        save,
        saved_revision: loaded.revision,
        pending_revision: None,
        exiting: false,
        windowed: options.windowed,
        desktop_raised: false,
        status: warnings.join(" · ").into(),
        status_error: !warnings.is_empty(),
        feedback_serial: 0,
    }));
    SESSION.with(|slot| *slot.borrow_mut() = Rc::downgrade(&session));

    let events = if options.windowed {
        None
    } else {
        Some(plaindesk_windows::start_events(move |event| {
            if matches!(event, SystemEvent::SessionEnding | SystemEvent::Suspending) {
                let (queued, checkpointed) = std::sync::mpsc::sync_channel(1);
                enqueue(move |session| {
                    session.event(event);
                    let _ = queued.send(());
                });
                let _ = checkpointed.recv_timeout(Duration::from_millis(250));
                flush.wait(Duration::from_millis(1_250));
            } else {
                enqueue(move |session| session.event(event));
            }
        })?)
    };
    {
        let mut session = session.borrow_mut();
        if events
            .as_ref()
            .is_some_and(|events| !events.desktop_hotkey_registered())
        {
            warnings.push(format!(
                "无法注册桌面快捷键 {}。",
                plaindesk_windows::DESKTOP_HOTKEY_LABEL
            ));
            session.say(warnings.join(" · "), true);
        }
        session.reconcile()?;
    }
    let checkpoint = Timer::default();
    checkpoint.start(TimerMode::Repeated, Duration::from_secs(1), || {
        with_session(Session::checkpoint_editing);
    });
    slint::run_event_loop_until_quit()?;
    drop(events);
    Ok(())
}

struct Session {
    app: Application,
    projection: Projection,
    surfaces: BTreeMap<String, Surface>,
    topology_retry: Timer,
    editing_drafts: Vec<EditingDraft>,
    draft_checkpoint_failed: bool,
    detached_drafts: Vec<EditingDraft>,
    save: SaveWorker,
    saved_revision: u64,
    pending_revision: Option<u64>,
    exiting: bool,
    windowed: bool,
    desktop_raised: bool,
    status: SharedString,
    status_error: bool,
    feedback_serial: u64,
}

impl Session {
    fn reconcile(&mut self) -> Result<(), Box<dyn Error>> {
        let specs = if self.windowed {
            vec![windowed_spec(
                self.app.workspace(),
                self.app.partitions_active(),
            )]
        } else {
            let mut monitors = match plaindesk_windows::monitors() {
                Ok(monitors)
                    if !monitors.is_empty()
                        && monitors.iter().all(|monitor| {
                            monitor.work_area.width > 0 && monitor.work_area.height > 0
                        }) =>
                {
                    monitors
                }
                // Display enumeration can race with hot-plug or shell startup.
                // Keep the last layout until Windows returns a usable snapshot.
                _ => {
                    self.topology_retry.start(
                        TimerMode::SingleShot,
                        Duration::from_secs(1),
                        || deliver(Session::refresh_desktop),
                    );
                    return Ok(());
                }
            };
            self.topology_retry.stop();
            if let Some(primary) = primary_display(self.app.workspace(), &monitors) {
                monitors.swap(0, primary);
            }
            self.app.set_display_count(monitors.len());
            self.ensure_layouts(&monitors)?;
            desktop_specs(
                self.app.workspace(),
                &monitors,
                self.app.partitions_active(),
            )
        };
        self.projection
            .retain_partition_images(self.app.workspace());
        self.surfaces.retain(|id, surface| {
            let keep = specs.iter().any(|spec| spec.id == *id) && surface.native_is_alive();
            if !keep {
                self.detached_drafts.extend(surface.editing_draft());
            }
            keep
        });
        for spec in specs {
            let id = spec.id.clone();
            if let Some(surface) = self.surfaces.get_mut(&id) {
                surface.spec = spec;
            } else {
                self.surfaces.insert(id.clone(), Surface::create(spec)?);
            }
            self.render(&id);
            self.place(&id, 5);
        }
        Ok(())
    }

    fn refresh_desktop(&mut self) {
        if let Err(error) = self.reconcile() {
            self.say(format!("更新桌面失败：{error}"), true);
        }
        self.checkpoint_editing();
    }

    fn recover_missing_surfaces(&mut self) {
        if !self.windowed
            && (self.surfaces.is_empty()
                || self
                    .surfaces
                    .values()
                    .any(|surface| surface.ready_native().is_none()))
        {
            self.refresh_desktop();
        }
    }

    fn ensure_layouts(&mut self, monitors: &[Monitor]) -> Result<(), Box<dyn Error>> {
        if !self.app.partitions_active() {
            return Ok(());
        }
        let mut changed = false;
        for monitor in monitors {
            if !self
                .app
                .workspace()
                .layouts
                .keys()
                .any(|key| matches_display(monitor, key))
            {
                changed |= self
                    .app
                    .dispatch(Command::EditLayout(LayoutEdit::EnsureDisplay {
                        display_id: monitor.id.clone(),
                    }))?
                    .changed;
            }
        }
        if changed {
            self.request_save();
        }
        Ok(())
    }

    fn render(&mut self, id: &str) {
        let Some(surface) = self.surfaces.get_mut(id) else {
            return;
        };
        let workspace = self.app.workspace();
        let entries = view::EntryProjection::new(workspace, &surface.query);
        let partitions = self.projection.render(&entries, &surface.spec.source);
        surface
            .window
            .set_partition_dividers(view::model(view::dividers(&partitions)));
        surface.window.set_first_searchable_pane(
            partitions
                .iter()
                .position(view::displays_entries)
                .map_or(-1, |index| index as i32),
        );
        surface.partitions.set_vec(partitions);
        surface.sync_appearance(&workspace.preferences.appearance);
        let candidate = surface.layout_root(workspace);
        surface
            .split_handles
            .set_vec(view::split_handles(candidate, None));
        surface
            .window
            .set_has_settings(surface.spec.primary || candidate.is_some());
        surface
            .window
            .set_layout_enabled(self.app.partitions_active());
        surface
            .window
            .set_layout_display_count(self.app.display_count() as i32);
        surface
            .window
            .set_layout_mode(match workspace.preferences.partition_mode {
                PartitionMode::Automatic => 0,
                PartitionMode::Enabled => 1,
                PartitionMode::Disabled => 2,
            });
        surface
            .window
            .set_mono_font(plaindesk_windows::preferred_mono_font().into());
        surface
            .window
            .set_list_width(workspace.preferences.list_width);
        surface
            .window
            .set_entry_text_size(workspace.preferences.text_size);
        surface.window.set_entry_wrap(workspace.preferences.wrap);
        surface
            .window
            .set_reference_on_left(workspace.preferences.reference == ReferencePlacement::Left);
        surface.window.set_reference_placement(
            settings::reference_name(workspace.preferences.reference).into(),
        );
        surface
            .window
            .set_reference_width(workspace.preferences.reference_width);
        surface
            .window
            .set_layout_panes(Projection::layout_panes(candidate, None));
        if let Some(bounds) = surface.spec.bounds {
            surface.window.set_layout_preview_width(bounds.width);
            surface.window.set_layout_preview_height(bounds.height);
            surface.window.set_layout_preview_label(
                (if surface.spec.primary {
                    "主屏"
                } else {
                    "副屏"
                })
                .into(),
            );
        }
        let reference_visible = surface.spec.extensions
            && !matches!(&surface.spec.source, Source::Layout(_))
            && (workspace.preferences.reference != ReferencePlacement::Hidden
                || workspace.preferences.reference_display_id.is_some()
                || self.projection.extensions.row_count() != 0);
        surface.window.set_reference_visible(reference_visible);
        surface.window.set_extensions(if reference_visible {
            self.projection.extensions.clone()
        } else {
            Default::default()
        });
        Self::render_reference_entries(&entries, surface);
        surface.window.set_status(self.status.clone());
        surface.window.set_status_error(self.status_error);
    }

    fn render_reference_entries(entries: &view::EntryProjection<'_>, surface: &Surface) {
        surface
            .window
            .set_reference_entries(if surface.window.get_reference_visible() {
                entries.reference_rows()
            } else {
                Default::default()
            });
    }

    fn place(&mut self, id: &str, retries: u8) {
        let Some(surface) = self.surfaces.get(id) else {
            return;
        };
        if !surface.native_is_alive() {
            match Surface::create(surface.spec.clone()) {
                Ok(replacement) => {
                    self.detached_drafts.extend(surface.editing_draft());
                    self.surfaces.insert(id.to_owned(), replacement);
                    self.render(id);
                }
                Err(error) => {
                    self.say(format!("无法重建桌面窗口：{error}"), true);
                    return;
                }
            }
        }
        let surface = self.surfaces.get_mut(id).unwrap();
        surface.placement_retry.stop();
        let retry_delay = match surface.update_host(self.desktop_raised) {
            Ok(true) => return,
            Ok(false) if retries > 0 => 35,
            Ok(false) => 1_000,
            Err(error) => {
                surface.suspend_desktop();
                let waiting_for_explorer =
                    surface.spec.bounds.is_some() && error.kind() == io::ErrorKind::NotFound;
                if retries == 0 && !waiting_for_explorer {
                    self.say(format!("无法挂载到 Windows 桌面：{error}"), true);
                    return;
                }
                if retries > 0 { 350 } else { 1_000 }
            }
        };
        let id = id.to_owned();
        let origin = surface.window.as_weak();
        surface.placement_retry.start(
            TimerMode::SingleShot,
            Duration::from_millis(retry_delay),
            move || {
                let id = id.clone();
                let origin = origin.clone();
                deliver(move |session| {
                    if let (Some(origin), Some(surface)) =
                        (origin.upgrade(), session.surfaces.get(&id))
                        && std::ptr::eq(origin.window(), surface.window.window())
                    {
                        session.place(&id, retries.saturating_sub(1));
                    }
                });
            },
        );
    }

    fn say(&mut self, message: impl Into<SharedString>, error: bool) {
        self.status = message.into();
        self.status_error = error;
        for surface in self.surfaces.values() {
            surface.window.set_status(self.status.clone());
            surface.window.set_status_error(error);
        }
    }

    fn search(&mut self, surface: &str, query: SharedString) {
        let Some(surface) = self.surfaces.get_mut(surface) else {
            return;
        };
        if surface.query == query {
            return;
        }
        surface.query = query;
        let workspace = self.app.workspace();
        let projection = view::EntryProjection::new(workspace, &surface.query);
        for (index, mut pane) in surface.partitions.iter().enumerate() {
            if !view::displays_entries(&pane) {
                continue;
            }
            let entries = match surface.spec.source {
                Source::AllEntries => workspace.entries_without_partitions(""),
                Source::Layout(_) => workspace
                    .partition(&pane.id)
                    .map(|partition| workspace.entries_for(partition, ""))
                    .unwrap_or_default(),
                Source::Empty => continue,
            };
            pane.entries = projection.rows(entries, false);
            surface.partitions.set_row_data(index, pane);
        }
        Self::render_reference_entries(&projection, surface);
    }

    fn render_split_geometry(&self, id: &str, resize: Option<(&str, f32)>) {
        let Some(surface) = self.surfaces.get(id) else {
            return;
        };
        let Some(root) = surface.layout_root(self.app.workspace()) else {
            return;
        };
        if resize.is_none() && matches!(surface.spec.source, Source::Layout(_)) {
            let panes = view::resize_partitions(root, &surface.partitions);
            surface
                .window
                .set_partition_dividers(view::model(view::dividers(&panes)));
        }
        for (index, handle) in view::split_handles(Some(root), resize)
            .into_iter()
            .enumerate()
        {
            if surface
                .split_handles
                .row_data(index)
                .is_some_and(|old| old != handle)
            {
                surface.split_handles.set_row_data(index, handle);
            }
        }
        surface
            .window
            .set_layout_panes(Projection::layout_panes(Some(root), resize));
    }

    fn resize_split(
        &mut self,
        surface: &str,
        split_id: &str,
        ratio: f32,
        phase: plaindesk_ui::ResizePhase,
    ) {
        use plaindesk_ui::ResizePhase;

        if !ratio.is_finite()
            || !self.surfaces.get(surface).is_some_and(|surface| {
                surface
                    .split_handles
                    .iter()
                    .any(|handle| handle.id == split_id)
            })
        {
            return;
        }
        match phase {
            ResizePhase::Preview => self.render_split_geometry(surface, Some((split_id, ratio))),
            ResizePhase::Cancel => self.render_split_geometry(surface, None),
            ResizePhase::Commit => {
                self.dispatch(
                    surface,
                    Command::EditLayout(LayoutEdit::SetRatio {
                        split_id: split_id.to_owned(),
                        ratio: f64::from(ratio.clamp(0.05, 0.95)),
                    }),
                );
            }
        }
    }

    fn dispatch(&mut self, surface: &str, command: Command) -> bool {
        if self.exiting {
            self.say("正在保存并退出。", false);
            return false;
        }
        let layout = matches!(&command, Command::EditLayout(_));
        let resize = matches!(&command, Command::EditLayout(LayoutEdit::SetRatio { .. }));
        let appearance = matches!(&command, Command::UpdateAppearance(_));
        let previous_main = layout.then(|| self.app.workspace().main_partition_id.clone());
        let rehost = match &command {
            Command::EditLayout(LayoutEdit::SetMode(_) | LayoutEdit::EnsureDisplay { .. }) => true,
            Command::EditLayout(LayoutEdit::Remove { partition_id }) => self
                .app
                .workspace()
                .layouts
                .values()
                .any(|root| root.id == *partition_id),
            Command::UpdatePreferences(next) => {
                let current = &self.app.workspace().preferences;
                next.display_id != current.display_id
                    || next.reference_display_id != current.reference_display_id
            }
            _ => false,
        };
        let feedback_entry = match &command {
            Command::CopyMemo { memo_id } | Command::InteractMemo { memo_id } => {
                Some(memo_id.clone())
            }
            _ => None,
        };
        let change = match self.app.dispatch(command) {
            Ok(change) => change,
            Err(error) => {
                self.say(error.to_string(), true);
                return false;
            }
        };
        if change.changed {
            let main_changed =
                previous_main.is_some_and(|id| id != self.app.workspace().main_partition_id);
            if appearance {
                let appearance = &self.app.workspace().preferences.appearance;
                for surface in self.surfaces.values_mut() {
                    surface.sync_appearance(appearance);
                }
            } else if rehost || main_changed {
                if let Err(error) = self.reconcile() {
                    self.say(format!("更新桌面失败：{error}"), true);
                }
            } else if !resize {
                if layout {
                    self.projection
                        .retain_partition_images(self.app.workspace());
                }
                for id in self.surfaces.keys().cloned().collect::<Vec<_>>() {
                    self.render(&id);
                }
            }
            self.request_save();
        }
        if resize {
            self.render_split_geometry(surface, None);
        }
        match change.effect {
            Some(Effect::CopyText(text)) => {
                let result = self
                    .surfaces
                    .get(surface)
                    .and_then(Surface::ready_native)
                    .ok_or_else(|| io::Error::other("窗口尚未就绪。"))
                    .and_then(|hwnd| plaindesk_windows::write_clipboard(hwnd, &text));
                match result {
                    Ok(()) => self.feedback(surface, feedback_entry.as_deref(), "copied"),
                    Err(error) => self.say(format!("复制失败：{error}"), true),
                }
            }
            Some(Effect::Open { kind, target }) => match open_target(kind, &target) {
                Ok(()) => self.feedback(surface, feedback_entry.as_deref(), "success"),
                Err(error) => self.say(format!("打开失败：{error}"), true),
            },
            Some(Effect::ShowMemo { memo_id }) => self.show_entry(surface, &memo_id),
            Some(Effect::ReviewScript { memo_id }) => {
                if let (Some(surface), Some(memo)) = (
                    self.surfaces.get_mut(surface),
                    self.app.workspace().memo(&memo_id),
                ) {
                    surface.script_under_review = Some((memo.id.clone(), memo.shell));
                    surface.window.invoke_review_script(
                        memo.id.as_str().into(),
                        memo.preview().into(),
                        memo.text.as_str().into(),
                    );
                }
            }
            Some(Effect::RunScript { text, shell }) => match scripts::run(text, shell, |result| {
                enqueue(move |session| match result {
                    Ok(status) if status.success() => session.say("脚本执行成功", false),
                    Ok(status) => session.say(format!("脚本执行失败（{status}）"), true),
                    Err(error) => session.say(format!("无法启动脚本：{error}"), true),
                });
            }) {
                Ok(()) => self.say("脚本运行中…", false),
                Err(error) => self.say(format!("无法启动脚本：{error}"), true),
            },
            None if change.changed => self.feedback(surface, feedback_entry.as_deref(), "success"),
            None => {}
        }
        true
    }

    fn feedback(&mut self, surface_id: &str, entry: Option<&str>, kind: &'static str) {
        let (Some(surface), Some(entry)) = (self.surfaces.get_mut(surface_id), entry) else {
            return;
        };
        self.feedback_serial = self.feedback_serial.wrapping_add(1);
        let generation = self.feedback_serial;
        surface.feedback_generation = generation;
        surface.window.set_feedback_entry(entry.into());
        surface.window.set_feedback_kind(kind.into());
        let surface_id = surface_id.to_owned();
        Timer::single_shot(Duration::from_millis(1_500), move || {
            with_session(|session| {
                if let Some(surface) = session.surfaces.get_mut(&surface_id)
                    && surface.feedback_generation == generation
                {
                    surface.window.set_feedback_entry(SharedString::default());
                    surface.window.set_feedback_kind(SharedString::default());
                }
            });
        });
    }

    fn fit_partition_to_image(
        &mut self,
        surface: &str,
        id: &str,
        viewport: view::ImageViewport,
    ) -> bool {
        let Some(pane) = self.app.workspace().partition(id) else {
            self.say("找不到该分区。", true);
            return false;
        };
        let size = self.projection.partition_image(pane).size();
        if size.width == 0 || size.height == 0 {
            self.say("请先选择可读取的图片。", true);
            return false;
        }
        let aspect = size.width as f32 / size.height as f32;
        let adjustment = self
            .app
            .workspace()
            .layouts
            .values()
            .find_map(|root| view::fit_image_partition(root, id, &viewport, aspect));
        let Some(adjustment) = adjustment else {
            self.say("请先拆分出相邻分区，再按图片比例调整。", true);
            return false;
        };
        let limited = adjustment.limited;
        if !self.dispatch(
            surface,
            Command::EditLayout(LayoutEdit::SetRatio {
                split_id: adjustment.split_id.to_owned(),
                ratio: adjustment.ratio,
            }),
        ) {
            return false;
        }
        if limited {
            self.say("已按可用空间调整，并为相邻分区保留了空间。", false);
        }
        true
    }

    fn show_entry(&self, surface: &str, id: &str) {
        let workspace = self.app.workspace();
        let (Some(surface), Some(memo)) = (self.surfaces.get(surface), workspace.memo(id)) else {
            return;
        };
        let body = if memo.kind == MemoKind::Folder {
            memo.folder_member_ids()
                .filter_map(|member| workspace.memo(&member))
                .map(|memo| memo.preview())
                .collect::<Vec<_>>()
                .join("\n")
        } else {
            memo.text.clone()
        };
        surface.window.invoke_show_entry(
            memo.id.as_str().into(),
            memo.preview().into(),
            body.into(),
        );
    }

    fn activate_entry(&mut self, surface: &str, partition: &str, id: &str) {
        let memo_id = id.to_owned();
        let command = if self
            .app
            .workspace()
            .memo(id)
            .is_some_and(|memo| memo.kind == MemoKind::Folder)
        {
            Command::ToggleFolder {
                memo_id,
                reference: partition.is_empty(),
            }
        } else {
            Command::InteractMemo { memo_id }
        };
        self.dispatch(surface, command);
    }

    fn confirm_script(&mut self, surface: &str, id: &str, text: &str) {
        let review = self
            .surfaces
            .get_mut(surface)
            .and_then(|surface| surface.script_under_review.take());
        if let Some((memo_id, expected_shell)) = review.filter(|(memo_id, _)| memo_id == id) {
            self.dispatch(
                surface,
                Command::RunConfirmedScript {
                    memo_id,
                    expected_text: text.to_owned(),
                    expected_shell,
                },
            );
        }
    }

    fn request_save(&mut self) {
        let revision = self.app.revision();
        if self.pending_revision != Some(revision) {
            self.pending_revision = Some(revision);
            self.save.request(revision, self.app.workspace());
            self.say("正在保存…", false);
        }
    }

    fn checkpoint_editing(&mut self) {
        let mut drafts: Vec<_> = self
            .detached_drafts
            .iter()
            .cloned()
            .chain(self.surfaces.values().filter_map(Surface::editing_draft))
            .collect();
        // Keep checkpoints for editors that closed while their saves are still pending.
        if self.saved_revision != self.app.revision() {
            for draft in &self.editing_drafts {
                if !drafts.iter().any(|current| {
                    current.display == draft.display
                        && current.partition == draft.partition
                        && current.entry == draft.entry
                }) {
                    drafts.push(draft.clone());
                }
            }
        }
        if self.draft_checkpoint_failed || self.editing_drafts != drafts {
            self.save.checkpoint(drafts.clone());
            self.editing_drafts = drafts;
            self.draft_checkpoint_failed = false;
        }
    }

    fn persisted(&mut self, event: Persisted) {
        match event {
            Persisted::Workspace(event) => self.saved(event),
            Persisted::Drafts(Err(error)) => {
                self.draft_checkpoint_failed = true;
                self.say(format!("草稿备份失败，将自动重试：{error}"), true);
            }
            Persisted::Drafts(Ok(())) => {}
        }
    }

    fn saved(&mut self, event: SaveFinished) {
        let is_latest = self.pending_revision == Some(event.revision);
        if is_latest {
            self.pending_revision = None;
        }
        match event.result {
            Ok(()) => {
                self.saved_revision = event.revision;
                if self.exiting && self.app.revision() == event.revision {
                    self.checkpoint_editing();
                    let _ = slint::quit_event_loop();
                } else if is_latest {
                    self.say("已保存", false);
                }
            }
            Err(error) if is_latest => {
                self.exiting = false;
                self.say(format!("保存失败，可再次关闭窗口重试：{error}"), true);
            }
            Err(_) => {}
        }
    }

    fn exit(&mut self) {
        if self
            .surfaces
            .values()
            .any(|surface| surface.window.get_has_unsaved_entry())
        {
            self.say("请先保存条目，或取消编辑后退出。", true);
            return;
        }
        self.checkpoint_editing();
        if self.saved_revision == self.app.revision() {
            let _ = slint::quit_event_loop();
        } else {
            self.exiting = true;
            self.request_save();
        }
    }

    fn open(&mut self, search: bool) {
        self.recover_missing_surfaces();
        let Some(surface) = self
            .surfaces
            .values()
            .find(|s| s.spec.primary)
            .or_else(|| self.surfaces.values().next())
        else {
            return;
        };
        let result = if surface.host.as_ref().is_some_and(DesktopHost::is_attached) {
            plaindesk_windows::show_desktop()
        } else {
            Ok(())
        }
        .and_then(|()| {
            surface
                .ready_native()
                .map(plaindesk_windows::focus)
                .unwrap_or(Ok(()))
        });
        if search {
            surface.window.invoke_focus_search();
        }
        if let Err(error) = result {
            self.say(format!("无法聚焦窗口：{error}"), true);
        }
    }

    fn toggle_desktop_layer(&mut self) -> io::Result<()> {
        if self.exiting || self.windowed {
            return Ok(());
        }
        self.recover_missing_surfaces();
        let raised = !self.desktop_raised
            || !self
                .surfaces
                .values()
                .filter(|surface| surface.spec.bounds.is_some())
                .all(|surface| surface.host.as_ref().is_some_and(DesktopHost::is_on_top));
        let mut surfaces = self
            .surfaces
            .values_mut()
            .filter(|surface| surface.spec.bounds.is_some())
            .peekable();
        if surfaces.peek().is_none() {
            return Err(io::Error::other("桌面视图尚未就绪。"));
        }
        for surface in surfaces {
            let already_raised = surface.host.as_ref().is_some_and(DesktopHost::is_raised);
            let result = surface.update_host(raised).and_then(|ready| {
                if !ready {
                    return Err(io::Error::other("桌面视图尚未就绪。"));
                }
                if raised
                    && already_raised
                    && let Some(host) = &surface.host
                {
                    host.bring_forward()?;
                }
                Ok(())
            });
            if let Err(error) = result {
                // Reconcile against the previous layer if only some displays were moved.
                let _ = self.reconcile();
                return Err(error);
            }
        }
        self.desktop_raised = raised;
        if raised
            && let Some(native) = self
                .surfaces
                .values()
                .find(|surface| surface.spec.primary)
                .and_then(Surface::ready_native)
        {
            // If Windows declines activation, a click will activate the raised host.
            let _ = plaindesk_windows::focus(native);
        }
        Ok(())
    }

    fn event(&mut self, event: SystemEvent) {
        match event {
            SystemEvent::QuickMemo => self.open(true),
            SystemEvent::ToggleDesktopLayer => {
                if let Err(error) = self.toggle_desktop_layer() {
                    self.say(format!("切换桌面层失败：{error}"), true);
                }
            }
            SystemEvent::OpenWindow => self.open(false),
            SystemEvent::SettingsRequested => {
                self.open(false);
                if let Some(primary) = self.surfaces.values().find(|surface| surface.spec.primary) {
                    let window = primary.window.as_weak();
                    Timer::single_shot(Duration::ZERO, move || {
                        if let Some(window) = window.upgrade() {
                            window.invoke_open_settings();
                        }
                    });
                }
            }
            SystemEvent::ShowDesktop => {
                if let Err(error) = plaindesk_windows::show_desktop() {
                    self.say(error.to_string(), true);
                }
            }
            SystemEvent::ExitRequested => self.exit(),
            SystemEvent::SessionEnding | SystemEvent::Suspending => {
                self.checkpoint_editing();
                if self.saved_revision != self.app.revision() {
                    self.request_save();
                }
                if event == SystemEvent::SessionEnding {
                    let _ = slint::quit_event_loop();
                }
            }
            SystemEvent::DisplayChanged | SystemEvent::ExplorerRestarted => {
                self.refresh_desktop();
                if self.saved_revision != self.app.revision() {
                    self.request_save();
                }
            }
        }
    }
}
