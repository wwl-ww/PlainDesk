use std::ffi::OsString;
use std::io;
use std::os::windows::ffi::OsStringExt;
use std::path::PathBuf;
use std::ptr::{null, null_mut};

use windows::Win32::System::Com::{CLSCTX_INPROC_SERVER, CoCreateInstance, CoTaskMemFree};
use windows::Win32::UI::Shell::{
    Common::COMDLG_FILTERSPEC, FOS_FORCEFILESYSTEM, FOS_NOCHANGEDIR, FileOpenDialog,
    IFileOpenDialog, SIGDN_FILESYSPATH,
};
use windows::core::{HRESULT, w};
use windows_sys::Win32::Foundation::{ERROR_CANCELLED, HWND, RECT};
use windows_sys::Win32::UI::WindowsAndMessaging::{
    CreateWindowExW, DestroyWindow, GA_ROOT, GetAncestor, GetWindowRect, WS_EX_TOOLWINDOW, WS_POPUP,
};

use crate::{Apartment, NativeWindow, hwnd, is_window_alive};

pub fn pick_partition_image(window: NativeWindow) -> io::Result<Option<PathBuf>> {
    if !is_window_alive(window) {
        return Err(io::Error::other("窗口尚未就绪"));
    }
    let window = hwnd(window);
    // SAFETY: the caller is the UI thread that owns this HWND.
    let attached = unsafe { GetAncestor(window, GA_ROOT) != window };
    // A modal owned by an Explorer child could disable Explorer's top-level window.
    let owner = attached.then(|| DialogOwner::near(window)).transpose()?;
    let owner_hwnd = owner.as_ref().map_or(window, |owner| owner.0);
    let _apartment = Apartment::initialize()?;

    let filters = [COMDLG_FILTERSPEC {
        pszName: w!("图片文件"),
        pszSpec: w!("*.png;*.jpg;*.jpeg;*.svg"),
    }];
    // SAFETY: the dialog and its result stay in the initialized STA. The filter uses
    // static UTF-16 strings, and the app-owned HWND remains valid while Show runs.
    unsafe {
        let dialog: IFileOpenDialog = CoCreateInstance(&FileOpenDialog, None, CLSCTX_INPROC_SERVER)
            .map_err(io::Error::other)?;
        let options = dialog.GetOptions().map_err(io::Error::other)?;
        dialog
            .SetOptions(options | FOS_FORCEFILESYSTEM | FOS_NOCHANGEDIR)
            .map_err(io::Error::other)?;
        dialog.SetFileTypes(&filters).map_err(io::Error::other)?;
        dialog
            .SetTitle(w!("选择分区图片"))
            .map_err(io::Error::other)?;
        if let Err(error) = dialog.Show(Some(windows::Win32::Foundation::HWND(owner_hwnd))) {
            if error.code() == HRESULT::from_win32(ERROR_CANCELLED) {
                return Ok(None);
            }
            return Err(io::Error::other(error));
        }

        let result = dialog.GetResult().map_err(io::Error::other)?;
        let path = result
            .GetDisplayName(SIGDN_FILESYSPATH)
            .map_err(io::Error::other)?;
        let value = PathBuf::from(OsString::from_wide(path.as_wide()));
        CoTaskMemFree(Some(path.0.cast()));
        Ok(Some(value))
    }
}

struct DialogOwner(HWND);

impl DialogOwner {
    fn near(window: HWND) -> io::Result<Self> {
        let mut bounds = RECT::default();
        // SAFETY: the input HWND belongs to the current thread, and RECT is writable.
        if unsafe { GetWindowRect(window, &mut bounds) } == 0 {
            return Err(io::Error::last_os_error());
        }
        // SAFETY: STATIC is a system window class. This creates an app-owned, hidden
        // top-level window with no parent, on the same display as the desktop panel.
        let owner = unsafe {
            CreateWindowExW(
                WS_EX_TOOLWINDOW,
                w!("STATIC").as_ptr(),
                null(),
                WS_POPUP,
                bounds.left + (bounds.right - bounds.left) / 2,
                bounds.top + (bounds.bottom - bounds.top) / 2,
                1,
                1,
                null_mut(),
                null_mut(),
                null_mut(),
                null(),
            )
        };
        if owner.is_null() {
            return Err(io::Error::last_os_error());
        }
        Ok(Self(owner))
    }
}

impl Drop for DialogOwner {
    fn drop(&mut self) {
        // SAFETY: the window was created on this thread and the modal has returned.
        unsafe { DestroyWindow(self.0) };
    }
}
