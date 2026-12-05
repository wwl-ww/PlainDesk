#![cfg(windows)]

mod desktop;
mod events;
mod fonts;
mod hotkey;
mod monitors;
mod pictures;

pub use desktop::{DesktopHost, focus, is_window_alive};
pub use events::{DESKTOP_HOTKEY_LABEL, SystemEvent, SystemEvents, start_events};
pub use fonts::preferred_mono_font;
pub use monitors::{Monitor, Rect, monitors};
pub use pictures::pick_partition_image;

use std::ffi::OsString;
use std::io;
use std::num::NonZeroIsize;
use std::os::windows::ffi::OsStringExt;
use std::path::PathBuf;
use std::ptr::{copy_nonoverlapping, null, null_mut};
use windows_sys::Win32::Foundation::{
    CloseHandle, ERROR_ALREADY_EXISTS, GetLastError, HANDLE, HWND,
};
use windows_sys::Win32::System::DataExchange::{
    CloseClipboard, EmptyClipboard, OpenClipboard, SetClipboardData,
};
use windows_sys::Win32::System::Environment::ExpandEnvironmentStringsW;
use windows_sys::Win32::System::Memory::{GMEM_MOVEABLE, GlobalAlloc, GlobalLock, GlobalUnlock};
use windows_sys::Win32::System::Ole::CF_UNICODETEXT;
use windows_sys::Win32::System::Recovery::{
    RESTART_NO_PATCH, RESTART_NO_REBOOT, RegisterApplicationRestart,
};
use windows_sys::Win32::System::SystemInformation::GetSystemDirectoryW;
use windows_sys::Win32::System::Threading::CreateMutexW;
use windows_sys::Win32::UI::Shell::ShellExecuteW;
use windows_sys::Win32::UI::WindowsAndMessaging::{
    MB_ICONERROR, MB_OK, MessageBoxW, SW_SHOWNORMAL,
};
use windows_sys::core::w;

pub type NativeWindow = NonZeroIsize;

/// Ordinal of the application icon group in the Windows executable.
pub const APP_ICON_RESOURCE_ID: u16 = 1;

pub fn system_directory() -> io::Result<PathBuf> {
    let mut buffer = vec![0; 260];
    loop {
        // SAFETY: the buffer has space for the number of writable UTF-16 units provided.
        let length = unsafe { GetSystemDirectoryW(buffer.as_mut_ptr(), buffer.len() as u32) };
        if length == 0 {
            return Err(io::Error::last_os_error());
        }
        if (length as usize) < buffer.len() {
            return Ok(PathBuf::from(OsString::from_wide(
                &buffer[..length as usize],
            )));
        }
        buffer.resize(length as usize, 0);
    }
}

pub fn expand_environment(value: &str) -> io::Result<String> {
    if value.contains('\0') {
        return Err(io::Error::new(
            io::ErrorKind::InvalidInput,
            "environment string contains NUL",
        ));
    }
    let input: Vec<_> = value.encode_utf16().chain([0]).collect();
    let mut buffer = vec![0; input.len()];
    loop {
        // SAFETY: the input is null-terminated and the output has the requested capacity.
        let length = unsafe {
            ExpandEnvironmentStringsW(input.as_ptr(), buffer.as_mut_ptr(), buffer.len() as u32)
        };
        if length == 0 {
            return Err(io::Error::last_os_error());
        }
        if length as usize <= buffer.len() {
            return String::from_utf16(&buffer[..length as usize - 1])
                .map_err(|error| io::Error::new(io::ErrorKind::InvalidData, error));
        }
        buffer.resize(length as usize, 0);
    }
}

pub fn report_error(message: &str) {
    let message: Vec<_> = message
        .replace('\0', "�")
        .encode_utf16()
        .chain([0])
        .collect();
    // SAFETY: both strings are null-terminated and null specifies an ownerless dialog.
    unsafe {
        MessageBoxW(
            null_mut(),
            message.as_ptr(),
            w!("PlainDesk"),
            MB_OK | MB_ICONERROR,
        )
    };
}

fn hwnd(window: NativeWindow) -> HWND {
    window.get() as HWND
}

pub struct InstanceGuard(HANDLE);

impl Drop for InstanceGuard {
    fn drop(&mut self) {
        // SAFETY: this wrapper owns the handle returned by CreateMutexW.
        unsafe { CloseHandle(self.0) };
    }
}

pub fn single_instance() -> io::Result<Option<InstanceGuard>> {
    // SAFETY: the constant is null terminated and null requests default security.
    unsafe {
        let handle = CreateMutexW(null(), 0, w!("Local\\PlainDesk.DesktopSurface"));
        if handle.is_null() {
            return Err(io::Error::last_os_error());
        }
        let already_exists = GetLastError() == ERROR_ALREADY_EXISTS;
        let guard = InstanceGuard(handle);
        Ok((!already_exists).then_some(guard))
    }
}

pub fn offer_restart_after_failure() {
    // SAFETY: null requests a restart with no arguments. Login startup is configured separately.
    unsafe { RegisterApplicationRestart(null(), RESTART_NO_PATCH | RESTART_NO_REBOOT) };
}

pub fn write_clipboard(window: NativeWindow, text: &str) -> io::Result<()> {
    let text: Vec<_> = text
        .replace("\r\n", "\n")
        .replace('\n', "\r\n")
        .encode_utf16()
        .chain([0])
        .collect();
    if text[..text.len() - 1].contains(&0) {
        return Err(io::Error::new(
            io::ErrorKind::InvalidInput,
            "clipboard text contains NUL",
        ));
    }
    struct Clipboard;
    impl Drop for Clipboard {
        fn drop(&mut self) {
            // SAFETY: the current thread opened this clipboard before creating the guard.
            unsafe { CloseClipboard() };
        }
    }
    struct Memory(HANDLE);
    impl Drop for Memory {
        fn drop(&mut self) {
            if !self.0.is_null() {
                // SAFETY: ownership remains local until SetClipboardData succeeds.
                unsafe { windows_sys::Win32::Foundation::GlobalFree(self.0) };
            }
        }
    }
    // SAFETY: GlobalAlloc/Lock provide a writable UTF-16 buffer of the requested size.
    // Windows takes ownership of it only after successful SetClipboardData.
    unsafe {
        let mut memory = Memory(GlobalAlloc(GMEM_MOVEABLE, size_of_val(text.as_slice())));
        if memory.0.is_null() {
            return Err(io::Error::last_os_error());
        }
        let buffer = GlobalLock(memory.0).cast::<u16>();
        if buffer.is_null() {
            return Err(io::Error::last_os_error());
        }
        copy_nonoverlapping(text.as_ptr(), buffer, text.len());
        GlobalUnlock(memory.0);

        // The owning HWND is required: EmptyClipboard sets its owner to NULL otherwise.
        if OpenClipboard(hwnd(window)) == 0 {
            return Err(io::Error::last_os_error());
        }
        let _clipboard = Clipboard;
        if EmptyClipboard() == 0 || SetClipboardData(u32::from(CF_UNICODETEXT), memory.0).is_null()
        {
            return Err(io::Error::last_os_error());
        }
        memory.0 = null_mut();
        Ok(())
    }
}

pub fn open_target(target: &str) -> io::Result<()> {
    if target.trim().is_empty() || target.contains('\0') {
        return Err(io::Error::new(
            io::ErrorKind::InvalidInput,
            "invalid Windows target",
        ));
    }
    let target: Vec<_> = target.encode_utf16().chain([0]).collect();
    // SAFETY: both strings are terminated and optional handles/pointers are null.
    let result = unsafe {
        ShellExecuteW(
            null_mut(),
            w!("open"),
            target.as_ptr(),
            null(),
            null(),
            SW_SHOWNORMAL,
        )
    } as isize;
    if result > 32 {
        return Ok(());
    }
    Err(io::Error::other(format!(
        "Windows Shell could not open target (code {result})"
    )))
}

pub fn show_desktop() -> io::Result<()> {
    use windows::Win32::System::Com::{CLSCTX_INPROC_SERVER, CoCreateInstance};
    use windows::Win32::UI::Shell::{IShellDispatch, Shell};

    if desktop::desktop_is_foreground() {
        return Ok(());
    }

    let _apartment = Apartment::initialize()?;
    // SAFETY: the shell object is created and used on the initialized apartment thread.
    unsafe {
        let shell: IShellDispatch =
            CoCreateInstance(&Shell, None, CLSCTX_INPROC_SERVER).map_err(io::Error::other)?;
        shell.MinimizeAll().map_err(io::Error::other)
    }
}

struct Apartment(std::marker::PhantomData<std::rc::Rc<()>>);

impl Apartment {
    fn initialize() -> io::Result<Self> {
        use windows::Win32::System::Com::{COINIT_APARTMENTTHREADED, CoInitializeEx};

        // SAFETY: this initializes an STA on the current thread with no reserved argument.
        unsafe { CoInitializeEx(None, COINIT_APARTMENTTHREADED) }
            .ok()
            .map_err(io::Error::other)?;
        Ok(Self(std::marker::PhantomData))
    }
}

impl Drop for Apartment {
    fn drop(&mut self) {
        // SAFETY: this thread performed one successful initialization for this guard.
        unsafe { windows::Win32::System::Com::CoUninitialize() };
    }
}
