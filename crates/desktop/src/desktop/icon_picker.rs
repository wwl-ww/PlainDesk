use plaindesk_ui::{DeskTheme, GridIconPicker};
use slint::winit_030::{WinitWindowAccessor, winit::window::Theme};
use slint::{
    CloseRequestResponse, ComponentHandle, LogicalSize, PhysicalPosition, PhysicalSize,
    SharedString, Weak,
};

use super::surfaces::native_of_window;
use super::{Session, enqueue};
use crate::view;

impl Session {
    pub(super) fn open_grid_picker(&mut self, id: &str, selected: SharedString) -> bool {
        if self.exiting || !self.surfaces.contains_key(id) {
            return false;
        }
        if let Err(error) = self.show_grid_picker(id, selected) {
            self.say(format!("无法打开图标选择窗口：{error}"), true);
            return false;
        }
        true
    }

    fn show_grid_picker(
        &mut self,
        id: &str,
        selected: SharedString,
    ) -> Result<(), slint::PlatformError> {
        let Some(surface) = self.surfaces.get_mut(id) else {
            return Ok(());
        };
        if let Some(picker) = &surface.icon_picker {
            let Some(native) = native_of_window(picker.window()) else {
                return Ok(());
            };
            if plaindesk_windows::is_window_alive(native) {
                let _ = plaindesk_windows::focus(native);
                return Ok(());
            }
            surface.close_icon_picker();
        }
        let picker = GridIconPicker::new()?;
        picker
            .global::<DeskTheme>()
            .set_palette(surface.window.global::<DeskTheme>().get_palette());
        picker.on_filter_icons(|query, group| view::grid_icons(&query, &group));
        picker.on_icon_label(|key| view::grid_icon_label(&key).into());

        let id = id.to_owned();
        let source = id.clone();
        let origin = picker.as_weak();
        picker.on_picked(move |key| {
            enqueue_picker_result(&source, &origin, key.to_string());
        });
        let source = id.clone();
        let origin = picker.as_weak();
        picker.on_cancelled(move || {
            enqueue_picker_result(&source, &origin, String::new());
        });
        let origin = picker.as_weak();
        picker.window().on_close_requested(move || {
            enqueue_picker_result(&id, &origin, String::new());
            CloseRequestResponse::KeepWindowShown
        });

        let anchor = surface.window.window();
        let scale = anchor.scale_factor();
        let (origin, available) = surface.spec.bounds.map_or_else(
            || (anchor.position(), anchor.size()),
            |area| {
                (
                    PhysicalPosition::new(area.x, area.y),
                    PhysicalSize::new(area.width.max(0) as u32, area.height.max(0) as u32),
                )
            },
        );
        let size = PhysicalSize::new(
            ((568.0 * scale) as u32).min(available.width),
            ((492.0 * scale) as u32).min(available.height),
        );
        picker.window().set_position(PhysicalPosition::new(
            origin.x + (available.width - size.width) as i32 / 2,
            origin.y + (available.height - size.height) as i32 / 2,
        ));
        picker.window().set_size(LogicalSize::new(
            size.width as f32 / scale,
            size.height as f32 / scale,
        ));
        picker.invoke_prepare(selected);
        if let Err(error) = picker.show() {
            let _ = picker.hide();
            return Err(error);
        }
        let actual = picker.window().size();
        picker.window().set_position(PhysicalPosition::new(
            origin.x + available.width.saturating_sub(actual.width) as i32 / 2,
            origin.y + available.height.saturating_sub(actual.height) as i32 / 2,
        ));
        let _ = picker
            .window()
            .with_winit_window(|window| window.set_theme(Some(Theme::Dark)));
        if let Some(native) = native_of_window(picker.window()) {
            let _ = plaindesk_windows::focus(native);
        }
        surface.icon_picker = Some(picker);
        Ok(())
    }

    pub(super) fn finish_grid_picker(&mut self, id: &str, key: &str) {
        let Some(surface) = self.surfaces.get_mut(id) else {
            return;
        };
        if surface.close_icon_picker() {
            if let Some(native) = surface.ready_native() {
                let _ = plaindesk_windows::focus(native);
            }
            surface.window.invoke_finish_icon_choice(key.into());
        }
    }
}

fn enqueue_picker_result(id: &str, origin: &Weak<GridIconPicker>, key: String) {
    let id = id.to_owned();
    let origin = origin.clone();
    enqueue(move |session| {
        let current = session
            .surfaces
            .get(&id)
            .and_then(|surface| surface.icon_picker.as_ref());
        if let (Some(origin), Some(current)) = (origin.upgrade(), current)
            && std::ptr::eq(origin.window(), current.window())
        {
            session.finish_grid_picker(&id, &key);
        }
    });
}
