use plaindesk_ui::{DeskTheme, GridIconPicker};
use slint::winit_030::{WinitWindowAccessor, winit::window::Theme};
use slint::{
    CloseRequestResponse, ComponentHandle, LogicalSize, PhysicalPosition, PhysicalSize,
    SharedString,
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
            if let Some(native) = native_of_window(picker.window()) {
                let _ = plaindesk_windows::focus(native);
            }
            return Ok(());
        }
        let picker = GridIconPicker::new()?;
        picker
            .global::<DeskTheme>()
            .set_palette(surface.window.global::<DeskTheme>().get_palette());
        picker.on_filter_icons(|query, group| view::grid_icons(&query, &group));
        picker.on_icon_label(|key| view::grid_icon_label(&key).into());

        let id = id.to_owned();
        let source = id.clone();
        picker.on_picked(move |key| {
            let source = source.clone();
            let key = key.to_string();
            enqueue(move |session| session.finish_grid_picker(&source, &key));
        });
        let source = id.clone();
        picker.on_cancelled(move || {
            let source = source.clone();
            enqueue(move |session| session.finish_grid_picker(&source, ""));
        });
        picker.window().on_close_requested(move || {
            let id = id.clone();
            enqueue(move |session| session.finish_grid_picker(&id, ""));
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
        picker.show()?;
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
        if let Some(picker) = surface.icon_picker.take() {
            let _ = picker.hide();
            if let Some(native) = surface.native {
                let _ = plaindesk_windows::focus(native);
            }
            surface.window.invoke_finish_icon_choice(key.into());
        }
    }
}
