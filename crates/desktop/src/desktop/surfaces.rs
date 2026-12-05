use std::io;
use std::rc::Rc;

use plaindesk_core::{Appearance, Partition, ScriptShell, Workspace};
use plaindesk_storage::EditingDraft;
use plaindesk_ui::{DeskTheme, DesktopWindow, GridIconPicker, PartitionView, SplitHandleView};
use plaindesk_windows::{DesktopHost, Monitor, NativeWindow, Rect};
use raw_window_handle::{HasWindowHandle, RawWindowHandle};
use slint::{ComponentHandle, LogicalSize, SharedString, Timer, VecModel};

use super::input::connect;
use crate::settings;
use crate::view::Source;

#[derive(Clone)]
pub(super) struct SurfaceSpec {
    pub(super) id: String,
    pub(super) source: Source,
    pub(super) bounds: Option<Rect>,
    pub(super) extensions: bool,
    pub(super) primary: bool,
}

pub(super) struct Surface {
    pub(super) host: Option<DesktopHost>,
    pub(super) native: Option<NativeWindow>,
    pub(super) window: DesktopWindow,
    pub(super) icon_picker: Option<GridIconPicker>,
    pub(super) spec: SurfaceSpec,
    pub(super) query: SharedString,
    pub(super) partitions: Rc<VecModel<PartitionView>>,
    pub(super) split_handles: Rc<VecModel<SplitHandleView>>,
    pub(super) script_under_review: Option<(String, ScriptShell)>,
    pub(super) feedback_generation: u64,
    pub(super) placement_retry: Timer,
    appearance: Option<Appearance>,
    shown: bool,
}

impl Surface {
    pub(super) fn create(spec: SurfaceSpec) -> Result<Self, slint::PlatformError> {
        let window = DesktopWindow::new()?;
        window.set_frameless(spec.bounds.is_some());
        window.set_surface_ready(spec.bounds.is_none());
        window.window().set_size(LogicalSize::new(960.0, 700.0));
        connect(&window, &spec.id);
        let partitions = Rc::new(VecModel::default());
        window.set_partitions(partitions.clone().into());
        let split_handles = Rc::new(VecModel::default());
        window.set_split_handles(split_handles.clone().into());
        Ok(Self {
            host: None,
            native: None,
            window,
            icon_picker: None,
            spec,
            query: SharedString::default(),
            partitions,
            split_handles,
            script_under_review: None,
            feedback_generation: 0,
            placement_retry: Timer::default(),
            appearance: None,
            shown: false,
        })
    }

    pub(super) fn sync_appearance(&mut self, appearance: &Appearance) {
        if self.appearance.as_ref() == Some(appearance) {
            return;
        }
        let palette = settings::appearance::palette(appearance);
        self.window
            .global::<DeskTheme>()
            .set_palette(palette.clone());
        if let Some(picker) = &self.icon_picker {
            picker.global::<DeskTheme>().set_palette(palette);
        }
        self.window
            .set_theme_presets(settings::appearance::presets(appearance));
        self.window
            .set_theme_groups(settings::appearance::groups(appearance));
        self.window
            .set_active_theme(settings::appearance::preset_key(appearance.active).into());
        self.appearance = Some(appearance.clone());
    }

    pub(super) fn layout_root<'a>(&self, workspace: &'a Workspace) -> Option<&'a Partition> {
        match &self.spec.source {
            Source::Layout(key) => workspace.layouts.get(key),
            Source::AllEntries => workspace.layouts.values().find(|root| {
                root.leaves()
                    .any(|pane| pane.id == workspace.main_partition_id)
            }),
            Source::Empty => None,
        }
    }

    pub(super) fn update_host(&mut self, raised: bool) -> io::Result<bool> {
        if !self.native_is_alive() {
            return Err(io::Error::new(
                io::ErrorKind::NotFound,
                "desktop window was destroyed",
            ));
        }
        if !self.shown {
            if let Err(error) = self.window.show() {
                let _ = self.window.hide();
                return Err(io::Error::other(error));
            }
            self.shown = true;
        }
        let Some(native) = native_of(&self.window) else {
            return Ok(false);
        };
        self.native = Some(native);
        if let Some(bounds) = self.spec.bounds {
            if let Some(host) = self.host.as_mut().filter(|host| {
                (host.is_attached() || host.is_raised()) && host.uses_current_desktop()
            }) {
                host.set_raised(raised, bounds)?;
            } else {
                self.host.take();
                self.window.set_frameless(true);
                let mut host = DesktopHost::attach(native, bounds)?;
                if raised {
                    host.set_raised(true, bounds)?;
                }
                self.host = Some(host);
            }
            self.window.window().request_redraw();
        }
        self.window.set_surface_ready(true);
        Ok(true)
    }

    pub(super) fn native_is_alive(&self) -> bool {
        self.host.as_ref().map_or_else(
            || self.native.is_none_or(plaindesk_windows::is_window_alive),
            DesktopHost::is_window_alive,
        )
    }

    pub(super) fn ready_native(&self) -> Option<NativeWindow> {
        self.native
            .filter(|_| self.window.get_surface_ready() && self.native_is_alive())
    }

    pub(super) fn editing_draft(&self) -> Option<EditingDraft> {
        let window = &self.window;
        if !window.get_has_unsaved_entry() {
            return None;
        }
        let draft = window.invoke_snapshot_entry_draft();
        Some(EditingDraft {
            display: self.spec.id.clone(),
            partition: window.get_draft_partition_id().into(),
            entry: window.get_draft_entry_id().into(),
            title: draft.title.into(),
            body: draft.body.into(),
            kind: draft.kind.into(),
            script_shell: draft.script_shell.into(),
            grid_tile: draft.grid_tile.into(),
            grid_row: draft.grid_row_id.into(),
            grid_after: draft.grid_after_entry.into(),
        })
    }

    pub(super) fn close_icon_picker(&mut self) -> bool {
        let Some(picker) = self.icon_picker.take() else {
            return false;
        };
        let _ = picker.hide();
        true
    }

    pub(super) fn suspend_desktop(&mut self) {
        self.window.set_surface_ready(false);
        // Slint retains a shown component even after Windows destroys its HWND.
        if self.shown {
            let _ = self.window.hide();
            self.shown = false;
        }
        // Keep evidence of a destroyed HWND so the next placement replaces its
        // Slint component instead of trying to show the old native window.
        if self.native_is_alive() {
            self.host.take();
            self.native = None;
        }
    }
}

impl Drop for Surface {
    fn drop(&mut self) {
        self.close_icon_picker();
        self.suspend_desktop();
    }
}

pub(super) fn native_of(window: &DesktopWindow) -> Option<NativeWindow> {
    native_of_window(window.window())
}

pub(super) fn native_of_window(window: &slint::Window) -> Option<NativeWindow> {
    let handle = window.window_handle();
    match handle.window_handle().ok()?.as_raw() {
        RawWindowHandle::Win32(handle) => Some(handle.hwnd),
        _ => None,
    }
}

pub(super) fn windowed_spec(workspace: &Workspace, partitions_active: bool) -> SurfaceSpec {
    SurfaceSpec {
        id: String::new(),
        source: source_for(workspace, None, partitions_active),
        bounds: None,
        extensions: true,
        primary: true,
    }
}

fn source_for(workspace: &Workspace, display: Option<&str>, partitions_active: bool) -> Source {
    if partitions_active {
        let key = display
            .and_then(|id| {
                workspace
                    .layouts
                    .keys()
                    .find(|key| key.eq_ignore_ascii_case(id))
            })
            .or_else(|| {
                workspace
                    .layouts
                    .iter()
                    .find(|(_, root)| {
                        root.leaves()
                            .any(|pane| pane.id == workspace.main_partition_id)
                    })
                    .map(|(key, _)| key)
            });
        if let Some(key) = key {
            return Source::Layout(key.clone());
        }
    }
    Source::AllEntries
}

pub(super) fn desktop_specs(
    workspace: &Workspace,
    monitors: &[Monitor],
    partitions_active: bool,
) -> Vec<SurfaceSpec> {
    let Some(primary) = monitors.first() else {
        return Vec::new();
    };
    let reference = workspace
        .preferences
        .reference_display_id
        .as_deref()
        .and_then(|id| {
            monitors
                .iter()
                .find(|monitor| matches_display(monitor, id) && monitor.id != primary.id)
        });
    let mut specs = Vec::new();
    for monitor in monitors {
        let main = monitor.id == primary.id;
        let layout_key = workspace
            .layouts
            .keys()
            .find(|key| matches_display(monitor, key));
        let layout = partitions_active && layout_key.is_some();
        let extensions = reference.map_or(main, |target| monitor.id == target.id);
        if !main && !layout && !extensions {
            continue;
        }
        let source = if main || layout {
            source_for(workspace, layout_key.map(String::as_str), partitions_active)
        } else {
            Source::Empty
        };
        specs.push(SurfaceSpec {
            id: monitor.id.clone(),
            source,
            bounds: Some(monitor.work_area),
            extensions,
            primary: main,
        });
    }
    specs
}

pub(super) fn primary_display(workspace: &Workspace, monitors: &[Monitor]) -> Option<usize> {
    monitors
        .iter()
        .position(|monitor| {
            workspace
                .preferences
                .display_id
                .as_deref()
                .is_some_and(|id| matches_display(monitor, id))
        })
        .or_else(|| monitors.iter().position(|monitor| monitor.primary))
}

pub(super) fn matches_display(monitor: &plaindesk_windows::Monitor, id: &str) -> bool {
    monitor.id.eq_ignore_ascii_case(id) || monitor.device_name.eq_ignore_ascii_case(id)
}
