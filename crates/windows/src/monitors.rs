use std::io;
use std::ptr::{null, null_mut};
use windows_sys::Win32::Foundation::{LPARAM, RECT};
use windows_sys::Win32::Graphics::Gdi::{
    DISPLAY_DEVICE_MIRRORING_DRIVER, DISPLAY_DEVICEW, EnumDisplayDevicesW, EnumDisplayMonitors,
    GetMonitorInfoW, HDC, HMONITOR, MONITORINFOEXW,
};
use windows_sys::Win32::UI::WindowsAndMessaging::{
    EDD_GET_DEVICE_INTERFACE_NAME, GetSystemMetrics, MONITORINFOF_PRIMARY, SM_CMONITORS,
};

#[derive(Clone, Copy, Debug, Eq, PartialEq)]
pub struct Rect {
    pub x: i32,
    pub y: i32,
    pub width: i32,
    pub height: i32,
}

impl From<RECT> for Rect {
    fn from(rect: RECT) -> Self {
        Self {
            x: rect.left,
            y: rect.top,
            width: rect.right - rect.left,
            height: rect.bottom - rect.top,
        }
    }
}

#[derive(Clone, Debug, Eq, PartialEq)]
pub struct Monitor {
    pub id: String,
    pub device_name: String,
    pub label: String,
    pub bounds: Rect,
    pub work_area: Rect,
    pub primary: bool,
}

pub fn monitors() -> io::Result<Vec<Monitor>> {
    let mut collector = Collector {
        monitors: Vec::new(),
        error: None,
    };
    // SAFETY: enumeration is synchronous and exclusively lends its collector to the callback.
    let success = unsafe {
        EnumDisplayMonitors(
            null_mut(),
            null(),
            Some(read_monitor),
            (&mut collector as *mut Collector) as LPARAM,
        )
    };
    if success == 0 {
        return Err(collector.error.unwrap_or_else(io::Error::last_os_error));
    }
    // EnumDisplayMonitors also reports invisible monitors from legacy mirroring drivers.
    let visible = unsafe { GetSystemMetrics(SM_CMONITORS) };
    if visible > 0 && collector.monitors.len() > visible as usize {
        for index in 0.. {
            let mut adapter = DISPLAY_DEVICEW {
                cb: size_of::<DISPLAY_DEVICEW>() as u32,
                ..Default::default()
            };
            if unsafe { EnumDisplayDevicesW(null(), index, &mut adapter, 0) } == 0 {
                break;
            }
            if adapter.StateFlags & DISPLAY_DEVICE_MIRRORING_DRIVER != 0 {
                let name = decode(&adapter.DeviceName);
                collector
                    .monitors
                    .retain(|monitor| !monitor.device_name.eq_ignore_ascii_case(&name));
            }
        }
    }
    Ok(collector.monitors)
}

struct Collector {
    monitors: Vec<Monitor>,
    error: Option<io::Error>,
}

unsafe extern "system" fn read_monitor(
    monitor: HMONITOR,
    _: HDC,
    _: *mut RECT,
    context: LPARAM,
) -> i32 {
    // SAFETY: the enumerator provides this pointer to the caller's collector. The monitor
    // handle is valid inside this callback and both output structures carry their sizes.
    let collector = unsafe { &mut *(context as *mut Collector) };
    let mut display = MONITORINFOEXW::default();
    display.monitorInfo.cbSize = size_of::<MONITORINFOEXW>() as u32;
    if unsafe { GetMonitorInfoW(monitor, &mut display.monitorInfo) } == 0 {
        collector.error = Some(io::Error::last_os_error());
        return 0;
    }
    let mut device = DISPLAY_DEVICEW {
        cb: size_of::<DISPLAY_DEVICEW>() as u32,
        ..Default::default()
    };
    let identified = unsafe {
        EnumDisplayDevicesW(
            display.szDevice.as_ptr(),
            0,
            &mut device,
            EDD_GET_DEVICE_INTERFACE_NAME,
        )
    } != 0;
    let device_name = decode(&display.szDevice);
    let mut id = if identified {
        decode(&device.DeviceID)
    } else {
        String::new()
    };
    if id.trim().is_empty() {
        id = device_name.clone();
    }
    let bounds = Rect::from(display.monitorInfo.rcMonitor);
    let primary = display.monitorInfo.dwFlags & MONITORINFOF_PRIMARY != 0;
    let mut label = if identified {
        decode(&device.DeviceString)
    } else {
        String::new()
    };
    if label.trim().is_empty() {
        label = format!("显示器 {}", collector.monitors.len() + 1);
    }
    label.push_str(&format!(" · {}×{}", bounds.width, bounds.height));
    if primary {
        label.push_str(" · 主屏");
    }
    collector.monitors.push(Monitor {
        id,
        device_name,
        label,
        bounds,
        work_area: display.monitorInfo.rcWork.into(),
        primary,
    });
    1
}

fn decode(text: &[u16]) -> String {
    let end = text
        .iter()
        .position(|&character| character == 0)
        .unwrap_or(text.len());
    String::from_utf16_lossy(&text[..end])
}
