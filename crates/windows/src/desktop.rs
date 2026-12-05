use std::io;
use std::ptr::{null, null_mut};
use windows_sys::Win32::Foundation::{
    GetLastError, HWND, LPARAM, LRESULT, POINT, RECT, SetLastError, WPARAM,
};
use windows_sys::Win32::Graphics::Dwm::{DWMWA_CLOAKED, DwmGetWindowAttribute};
use windows_sys::Win32::Graphics::Gdi::ScreenToClient;
use windows_sys::Win32::System::Threading::{GetCurrentProcessId, GetCurrentThreadId};
use windows_sys::Win32::UI::HiDpi::{AreDpiAwarenessContextsEqual, GetWindowDpiAwarenessContext};
use windows_sys::Win32::UI::Input::KeyboardAndMouse::{GetFocus, SetFocus};
use windows_sys::Win32::UI::Shell::{DefSubclassProc, RemoveWindowSubclass, SetWindowSubclass};
use windows_sys::Win32::UI::WindowsAndMessaging::{
    CreateWindowExW, DestroyWindow, EnumWindows, FindWindowExW, GA_PARENT, GA_ROOT, GW_OWNER,
    GWL_EXSTYLE, GWL_STYLE, GetAncestor, GetDesktopWindow, GetForegroundWindow, GetParent,
    GetPropW, GetShellWindow, GetWindow, GetWindowLongPtrW, GetWindowRect,
    GetWindowThreadProcessId, HWND_NOTOPMOST, HWND_TOP, HWND_TOPMOST, IsChild, IsIconic,
    IsWindowVisible, MA_ACTIVATE, RemovePropW, SW_HIDE, SW_RESTORE, SW_SHOWNOACTIVATE,
    SWP_FRAMECHANGED, SWP_NOACTIVATE, SWP_NOMOVE, SWP_NOSIZE, SWP_NOZORDER, SWP_SHOWWINDOW,
    SendMessageW, SetForegroundWindow, SetParent, SetPropW, SetWindowLongPtrW, SetWindowPos,
    ShowWindow, WA_INACTIVE, WINDOW_STYLE, WM_ACTIVATE, WM_MOUSEACTIVATE, WM_NCACTIVATE,
    WM_NCDESTROY, WS_CAPTION, WS_CHILD, WS_CLIPCHILDREN, WS_EX_TOOLWINDOW, WS_EX_TOPMOST,
    WS_MAXIMIZEBOX, WS_MINIMIZEBOX, WS_POPUP, WS_SYSMENU, WS_THICKFRAME, WS_VISIBLE,
};
use windows_sys::core::w;

use crate::{NativeWindow, Rect, hwnd};

const WINDOW_MARKER: *const u16 = w!("PlainDesk.Rust.DesktopHost");
const FRAME: WINDOW_STYLE =
    WS_POPUP | WS_CAPTION | WS_THICKFRAME | WS_SYSMENU | WS_MINIMIZEBOX | WS_MAXIMIZEBOX | WS_CHILD;

/// Owns the native attachment, while the toolkit continues to own the HWND.
/// Hold this guard on the toolkit thread and drop it before dropping the toolkit window.
pub struct DesktopHost {
    window: HWND,
    parent: HWND,
    original_style: WINDOW_STYLE,
    original_bounds: Rect,
    marker: Box<u8>,
    raised: Option<RaisedDesktopHost>,
}

impl DesktopHost {
    pub fn attach(window: NativeWindow, bounds: Rect) -> io::Result<Self> {
        let parent = find_desktop_host().ok_or_else(|| {
            io::Error::new(
                io::ErrorKind::NotFound,
                "Explorer desktop host is unavailable",
            )
        })?;
        Self::attach_to(window, parent, bounds)
    }

    fn attach_to(window: NativeWindow, parent: HWND, bounds: Rect) -> io::Result<Self> {
        if !is_window_alive(window) {
            return Err(io::Error::new(
                io::ErrorKind::InvalidInput,
                "desktop window must belong to the current UI thread",
            ));
        }
        let window = hwnd(window);
        // SAFETY: the window belongs to this thread, the parent was enumerated from Explorer,
        // and output storage lives until each call finishes.
        let guard = unsafe {
            if !GetParent(window).is_null() || !GetWindow(window, GW_OWNER).is_null() {
                return Err(io::Error::new(
                    io::ErrorKind::InvalidInput,
                    "desktop window must be a standalone top-level window",
                ));
            }
            let same_dpi = AreDpiAwarenessContextsEqual(
                GetWindowDpiAwarenessContext(window),
                GetWindowDpiAwarenessContext(parent),
            );
            if same_dpi == 0 {
                return Err(io::Error::new(
                    io::ErrorKind::Unsupported,
                    "desktop host and UI window use different DPI awareness modes",
                ));
            }
            let mut original_bounds = RECT::default();
            if GetWindowRect(window, &mut original_bounds) == 0 {
                return Err(io::Error::last_os_error());
            }
            let marker = Box::new(0);
            if SetPropW(
                window,
                WINDOW_MARKER,
                (&raw const *marker).cast_mut().cast(),
            ) == 0
            {
                return Err(io::Error::last_os_error());
            }
            Self {
                window,
                parent,
                original_style: GetWindowLongPtrW(window, GWL_STYLE) as WINDOW_STYLE,
                original_bounds: original_bounds.into(),
                marker,
                raised: None,
            }
        };
        let child_style = (guard.original_style & !FRAME) | WS_CHILD;
        set_style(window, child_style)?;
        reparent(window, parent)?;
        guard.place_inner(bounds, true)?;
        Ok(guard)
    }

    pub fn is_attached(&self) -> bool {
        if !self.is_window_alive() {
            return false;
        }
        // SAFETY: ownership and generation were just checked on the window's own thread.
        unsafe { GetParent(self.window) == self.parent }
    }

    pub fn is_window_alive(&self) -> bool {
        // SAFETY: the window manager looks up the property; the pointer is only compared.
        unsafe {
            GetPropW(self.window, WINDOW_MARKER) == (&raw const *self.marker).cast_mut().cast()
        }
    }

    pub fn uses_current_desktop(&self) -> bool {
        find_desktop_host() == Some(self.parent)
    }

    pub fn is_raised(&self) -> bool {
        // SAFETY: the marker verifies the original child HWND before querying its parent.
        self.is_window_alive()
            && self
                .raised
                .as_ref()
                .is_some_and(|host| unsafe { GetParent(self.window) == host.0 })
    }

    pub fn is_on_top(&self) -> bool {
        self.is_raised()
            && self
                .raised
                .as_ref()
                .is_some_and(RaisedDesktopHost::is_on_top)
    }

    pub fn bring_forward(&self) -> io::Result<()> {
        let host = self
            .raised
            .as_ref()
            .filter(|_| self.is_raised())
            .ok_or_else(|| {
                io::Error::new(io::ErrorKind::NotFound, "desktop surface is unavailable")
            })?;
        host.bring_forward()
    }

    pub fn set_raised(&mut self, raised: bool, bounds: Rect) -> io::Result<()> {
        let was_raised = self.is_raised();
        if !was_raised && !self.is_attached() {
            return Err(io::Error::new(
                io::ErrorKind::NotFound,
                "desktop surface is unavailable",
            ));
        }
        if !raised && !was_raised {
            return self.place_inner(bounds, false);
        }

        let mut previous = RECT::default();
        // SAFETY: the marker identifies this thread's original HWND.
        if unsafe { GetWindowRect(self.window, &mut previous) } == 0 {
            return Err(io::Error::last_os_error());
        }
        if let Err(error) = self.move_to_layer(raised, bounds) {
            let _ = self.move_to_layer(was_raised, previous.into());
            return Err(error);
        }
        Ok(())
    }

    fn move_to_layer(&mut self, raised: bool, bounds: Rect) -> io::Result<()> {
        if !raised {
            reparent(self.window, self.parent)?;
            self.place_inner(bounds, true)?;
            self.raised.take();
            return Ok(());
        }
        // Keep the toolkit HWND a child while moving it out of the Explorer desktop.
        let switching = !self.is_raised();
        if self.raised.is_none() {
            self.raised = Some(RaisedDesktopHost::new(self.window)?);
        }
        let host = self.raised.as_ref().unwrap();
        if switching {
            reparent(self.window, host.0)?;
        }
        position_window(
            self.window,
            HWND_TOP,
            Rect {
                x: 0,
                y: 0,
                ..bounds
            },
            SWP_NOZORDER,
        )?;
        position_window(host.0, HWND_TOP, bounds, SWP_NOZORDER)?;
        // An existing raised surface keeps its Z order when only its bounds change.
        if switching
            && unsafe { GetWindowLongPtrW(self.window, GWL_STYLE) as u32 & WS_VISIBLE != 0 }
        {
            host.bring_forward()?;
        }
        Ok(())
    }

    fn place_inner(&self, bounds: Rect, attaching: bool) -> io::Result<()> {
        if !self.is_attached() {
            return Err(io::Error::new(
                io::ErrorKind::NotFound,
                "desktop attachment was lost",
            ));
        }
        let mut position = POINT {
            x: bounds.x,
            y: bounds.y,
        };
        // SAFETY: a synchronous conversion writes to the local point; the guarded
        // child HWND is owned by this thread.
        unsafe {
            if ScreenToClient(self.parent, &mut position) == 0 {
                return Err(io::Error::last_os_error());
            }
        }
        let flags = if attaching {
            SWP_FRAMECHANGED
        } else {
            SWP_NOZORDER
        };
        position_window(
            self.window,
            HWND_TOP,
            Rect {
                x: position.x,
                y: position.y,
                ..bounds
            },
            flags,
        )
    }

    pub fn detach(mut self) -> io::Result<()> {
        self.restore()
    }

    fn restore(&mut self) -> io::Result<()> {
        if !self.is_window_alive() {
            return Ok(());
        }
        // SAFETY: the marker proves this is the original toolkit window. Existing Explorer
        // parent links are detached before the top-level style and bounds are restored.
        let parent = unsafe { GetParent(self.window) };
        if !parent.is_null() {
            reparent(self.window, null_mut())?;
        }
        self.raised.take();
        // Style bits (WS_VISIBLE, WS_MINIMIZE, etc.) may have changed while attached.
        // Restore the frame and window type without undoing the current visibility.
        let style = unsafe { GetWindowLongPtrW(self.window, GWL_STYLE) as WINDOW_STYLE };
        set_style(
            self.window,
            (style & !FRAME) | (self.original_style & FRAME),
        )?;
        let result = position_window(
            self.window,
            HWND_TOP,
            self.original_bounds,
            SWP_NOZORDER | SWP_FRAMECHANGED,
        );
        if result.is_ok() {
            unsafe { RemovePropW(self.window, WINDOW_MARKER) };
        }
        result
    }
}

struct RaisedDesktopHost(HWND);

impl RaisedDesktopHost {
    fn new(child: HWND) -> io::Result<Self> {
        // SAFETY: STATIC is a system class, the strings are terminated, and this thread
        // owns the new popup and the child it will host.
        let window = unsafe {
            CreateWindowExW(
                WS_EX_TOOLWINDOW,
                w!("STATIC"),
                w!("PlainDesk"),
                WS_POPUP | WS_CLIPCHILDREN,
                0,
                0,
                0,
                0,
                null_mut(),
                null_mut(),
                null_mut(),
                null(),
            )
        };
        if window.is_null() {
            return Err(io::Error::last_os_error());
        }
        let host = Self(window);
        // SAFETY: both HWNDs belong to this thread. Only the child handle is stored.
        if unsafe { SetWindowSubclass(window, Some(raised_host_proc), 0, child as usize) } == 0 {
            return Err(io::Error::other("could not set up raised desktop focus"));
        }
        Ok(host)
    }

    fn is_on_top(&self) -> bool {
        let mut bounds = RECT::default();
        // SAFETY: the popup lives until this guard is dropped. The enumeration is
        // synchronous and stops when it reaches the popup or a window covering it.
        unsafe {
            if IsWindowVisible(self.0) == 0
                || IsIconic(self.0) != 0
                || GetWindowRect(self.0, &mut bounds) == 0
            {
                return false;
            }
            let mut scan = FrontWindow {
                popup: self.0,
                bounds,
                process: GetCurrentProcessId(),
                reached_popup: false,
            };
            EnumWindows(Some(find_covering_window), (&raw mut scan) as LPARAM);
            scan.reached_popup
        }
    }

    fn bring_forward(&self) -> io::Result<()> {
        // SAFETY: restore the popup on its owning thread if Windows minimized it.
        unsafe {
            if IsIconic(self.0) != 0 {
                ShowWindow(self.0, SW_SHOWNOACTIVATE);
            }
            let flags = SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE;
            if SetWindowPos(self.0, HWND_TOPMOST, 0, 0, 0, 0, flags | SWP_SHOWWINDOW) == 0 {
                return Err(io::Error::last_os_error());
            }
            // Finish at the front of the ordinary window group without stealing focus.
            if SetWindowPos(self.0, HWND_NOTOPMOST, 0, 0, 0, 0, flags) == 0 {
                let error = io::Error::last_os_error();
                ShowWindow(self.0, SW_HIDE);
                return Err(error);
            }
        }
        Ok(())
    }
}

unsafe extern "system" fn raised_host_proc(
    window: HWND,
    message: u32,
    wparam: WPARAM,
    lparam: LPARAM,
    id: usize,
    child: usize,
) -> LRESULT {
    let child = child as HWND;
    // SAFETY: the subclass runs on the owner thread. Check that the toolkit window is
    // still hosted here before forwarding anything to it.
    unsafe {
        if message == WM_NCDESTROY {
            RemoveWindowSubclass(window, Some(raised_host_proc), id);
        } else if matches!(message, WM_ACTIVATE | WM_MOUSEACTIVATE) && GetParent(child) == window {
            if message == WM_MOUSEACTIVATE {
                return MA_ACTIVATE as LRESULT;
            }
            let active = wparam as u16 != WA_INACTIVE as u16 && (wparam >> 16) as u16 == 0;
            // Winit tracks nonclient activation and keyboard focus separately. Windows
            // sends activation to this popup, so mirror it to the frameless child.
            SendMessageW(child, WM_NCACTIVATE, usize::from(active), -1);
            if active && IsWindowVisible(child) != 0 {
                SetFocus(child);
                if GetFocus() == child {
                    return 0;
                }
            }
        }
        DefSubclassProc(window, message, wparam, lparam)
    }
}

struct FrontWindow {
    popup: HWND,
    bounds: RECT,
    process: u32,
    reached_popup: bool,
}

unsafe extern "system" fn find_covering_window(window: HWND, state: LPARAM) -> i32 {
    // SAFETY: EnumWindows supplies an HWND and passes the live FrontWindow pointer unchanged.
    unsafe {
        let scan = &mut *(state as *mut FrontWindow);
        if window == scan.popup {
            scan.reached_popup = true;
            return 0;
        }
        if IsWindowVisible(window) == 0
            || IsIconic(window) != 0
            || GetWindowLongPtrW(window, GWL_EXSTYLE) as u32 & (WS_EX_TOPMOST | WS_EX_TOOLWINDOW)
                != 0
        {
            return 1;
        }
        let mut process = 0;
        if GetWindowThreadProcessId(window, &mut process) == 0 || process == scan.process {
            return 1;
        }
        let mut bounds = RECT::default();
        if GetWindowRect(window, &mut bounds) == 0
            || bounds.right <= scan.bounds.left
            || bounds.left >= scan.bounds.right
            || bounds.bottom <= scan.bounds.top
            || bounds.top >= scan.bounds.bottom
        {
            return 1;
        }
        let mut cloaked = 0u32;
        DwmGetWindowAttribute(
            window,
            DWMWA_CLOAKED as u32,
            (&raw mut cloaked).cast(),
            size_of::<u32>() as u32,
        );
        i32::from(cloaked != 0)
    }
}

impl Drop for RaisedDesktopHost {
    fn drop(&mut self) {
        // SAFETY: the toolkit child was detached before this thread destroys the popup.
        unsafe { DestroyWindow(self.0) };
    }
}

impl Drop for DesktopHost {
    fn drop(&mut self) {
        let _ = self.restore();
        // On a failed rollback the guard's allocation is about to go away, so remove its
        // bookkeeping property if the HWND is still the original child.
        if self.is_window_alive() {
            // SAFETY: ownership is checked above and Drop runs on the original thread.
            unsafe { RemovePropW(self.window, WINDOW_MARKER) };
        }
    }
}

pub fn is_window_alive(window: NativeWindow) -> bool {
    // SAFETY: process output is writable; the query does not dereference the window handle.
    unsafe {
        let mut process = 0;
        let thread = GetWindowThreadProcessId(hwnd(window), &mut process);
        thread == GetCurrentThreadId() && process == GetCurrentProcessId()
    }
}

pub fn focus(window: NativeWindow) -> io::Result<()> {
    if !is_window_alive(window) {
        return Err(io::Error::new(
            io::ErrorKind::NotFound,
            "window is unavailable",
        ));
    }
    // SAFETY: the target is owned by the current thread.
    unsafe {
        let window = hwnd(window);
        let root = GetAncestor(window, GA_ROOT);
        if root == window {
            ShowWindow(window, SW_RESTORE);
            if SetForegroundWindow(window) != 0 {
                return Ok(());
            }
        } else if !root.is_null()
            && (GetForegroundWindow() == root || SetForegroundWindow(root) != 0)
        {
            SetFocus(window);
            if GetFocus() == window {
                return Ok(());
            }
        }
    }
    Err(io::Error::new(
        io::ErrorKind::PermissionDenied,
        "Windows denied foreground activation",
    ))
}

pub(crate) fn desktop_is_foreground() -> bool {
    // SAFETY: these calls only query the foreground relationship.
    unsafe {
        let foreground = GetForegroundWindow();
        !foreground.is_null()
            && (foreground == GetShellWindow()
                || find_desktop_host().is_some_and(|desktop| {
                    foreground == desktop || IsChild(desktop, foreground) != 0
                }))
    }
}

fn find_desktop_host() -> Option<HWND> {
    // SAFETY: Explorer host handles are inspected, with no messages sent to unrelated apps.
    unsafe {
        let shell = GetShellWindow();
        if shell.is_null() {
            return None;
        }
        if has_desktop_view(shell) {
            return Some(shell);
        }
        let mut shell_process = 0;
        if GetWindowThreadProcessId(shell, &mut shell_process) == 0 {
            return None;
        }
        let mut worker = null_mut();
        loop {
            worker = FindWindowExW(null_mut(), worker, w!("WorkerW"), null());
            if worker.is_null() {
                return None;
            }
            let mut worker_process = 0;
            GetWindowThreadProcessId(worker, &mut worker_process);
            if worker_process == shell_process
                && IsWindowVisible(worker) != 0
                && has_desktop_view(worker)
            {
                return Some(worker);
            }
        }
    }
}

fn has_desktop_view(parent: HWND) -> bool {
    // SAFETY: the string is terminated; no HWND is dereferenced by Rust.
    unsafe { !FindWindowExW(parent, null_mut(), w!("SHELLDLL_DefView"), null()).is_null() }
}

fn reparent(window: HWND, parent: HWND) -> io::Result<()> {
    // SAFETY: callers only reparent their thread's own window. SetParent can return
    // a NULL previous parent on success; reset last error before distinguishing that case.
    unsafe {
        SetLastError(0);
        if SetParent(window, parent).is_null() && GetLastError() != 0 {
            return Err(io::Error::last_os_error());
        }
        let intended_parent = if parent.is_null() {
            GetDesktopWindow()
        } else {
            parent
        };
        if GetAncestor(window, GA_PARENT) != intended_parent {
            return Err(io::Error::other(
                "window manager did not apply the desktop parent",
            ));
        }
    }
    Ok(())
}

fn set_style(window: HWND, style: WINDOW_STYLE) -> io::Result<()> {
    // SAFETY: the HWND is owned by the caller's UI thread. Zero can be the previous style.
    unsafe {
        SetLastError(0);
        if SetWindowLongPtrW(window, GWL_STYLE, style as _) == 0 && GetLastError() != 0 {
            return Err(io::Error::last_os_error());
        }
    }
    Ok(())
}

fn position_window(window: HWND, after: HWND, bounds: Rect, flags: u32) -> io::Result<()> {
    if bounds.width <= 0 || bounds.height <= 0 {
        return Err(io::Error::new(
            io::ErrorKind::InvalidInput,
            "window bounds must have a positive area",
        ));
    }
    // SAFETY: the window is owned by the calling thread. It is placed without activating it.
    let placed = unsafe {
        SetWindowPos(
            window,
            after,
            bounds.x,
            bounds.y,
            bounds.width,
            bounds.height,
            flags | SWP_NOACTIVATE,
        )
    };
    if placed == 0 {
        return Err(io::Error::last_os_error());
    }
    Ok(())
}

#[cfg(test)]
mod tests {
    use super::*;

    const BOUNDS: Rect = Rect {
        x: 18,
        y: 24,
        width: 300,
        height: 200,
    };

    struct HiddenWindow(NativeWindow);

    impl HiddenWindow {
        fn new() -> Self {
            // SAFETY: STATIC is a system class. These unshown test HWNDs belong to this thread.
            let window = unsafe {
                CreateWindowExW(
                    0,
                    w!("STATIC"),
                    w!("PlainDesk test"),
                    WS_POPUP | WS_CAPTION,
                    BOUNDS.x,
                    BOUNDS.y,
                    BOUNDS.width,
                    BOUNDS.height,
                    null_mut(),
                    null_mut(),
                    null_mut(),
                    null(),
                )
            };
            Self(NativeWindow::new(window as isize).expect("create hidden window"))
        }

        fn style(&self) -> u32 {
            unsafe { GetWindowLongPtrW(hwnd(self.0), GWL_STYLE) as u32 }
        }

        fn bounds(&self) -> Rect {
            let mut rect = RECT::default();
            assert_ne!(unsafe { GetWindowRect(hwnd(self.0), &mut rect) }, 0);
            rect.into()
        }
    }

    impl Drop for HiddenWindow {
        fn drop(&mut self) {
            if is_window_alive(self.0) {
                // SAFETY: the test owns its original HWND on the current thread.
                unsafe { DestroyWindow(hwnd(self.0)) };
            }
        }
    }

    #[test]
    fn attachment_restores_standalone_window() {
        let parent = HiddenWindow::new();
        let child = HiddenWindow::new();
        let original_style = child.style();
        let original_bounds = child.bounds();
        let mut host = DesktopHost::attach_to(child.0, hwnd(parent.0), BOUNDS).unwrap();
        assert!(host.is_attached());
        assert_ne!(child.style() & WS_CHILD, 0);
        let moved = Rect {
            x: 42,
            y: 62,
            ..BOUNDS
        };
        host.set_raised(false, moved).unwrap();
        assert_eq!(child.bounds(), moved);
        host.detach().unwrap();
        assert_eq!(child.style(), original_style);
        assert_eq!(child.bounds(), original_bounds);
        assert!(unsafe { GetParent(hwnd(child.0)).is_null() });
    }

    #[test]
    fn raised_surface_returns_to_the_same_parent_and_bounds() {
        let parent = HiddenWindow::new();
        let child = HiddenWindow::new();
        let mut host = DesktopHost::attach_to(child.0, hwnd(parent.0), BOUNDS).unwrap();

        host.set_raised(true, BOUNDS).unwrap();
        assert!(host.is_raised());
        let raised = host.raised.as_ref().unwrap();
        assert_eq!(unsafe { GetParent(hwnd(child.0)) }, raised.0);
        assert_eq!(child.style() & FRAME, WS_CHILD);
        assert_eq!(
            unsafe { GetWindowLongPtrW(raised.0, GWL_EXSTYLE) as u32 } & WS_EX_TOPMOST,
            0
        );
        assert_eq!(child.bounds(), BOUNDS);

        host.set_raised(false, BOUNDS).unwrap();
        assert!(host.is_attached());
        assert!(!host.is_raised());
        assert_eq!(child.style() & FRAME, WS_CHILD);
        assert!(host.raised.is_none());
        assert_eq!(child.bounds(), BOUNDS);
    }

    #[test]
    fn raised_host_forwards_activation_to_the_toolkit_child() {
        use std::cell::Cell;
        use windows_sys::Win32::UI::WindowsAndMessaging::WA_CLICKACTIVE;

        thread_local! {
            static ACTIVATION: Cell<Option<bool>> = const { Cell::new(None) };
        }

        unsafe extern "system" fn record_activation(
            window: HWND,
            message: u32,
            wparam: WPARAM,
            lparam: LPARAM,
            id: usize,
            _: usize,
        ) -> LRESULT {
            if message == WM_NCACTIVATE {
                ACTIVATION.set(Some(wparam != 0));
            } else if message == WM_NCDESTROY {
                unsafe { RemoveWindowSubclass(window, Some(record_activation), id) };
            }
            unsafe { DefSubclassProc(window, message, wparam, lparam) }
        }

        let parent = HiddenWindow::new();
        let child = HiddenWindow::new();
        let mut host = DesktopHost::attach_to(child.0, hwnd(parent.0), BOUNDS).unwrap();
        host.set_raised(true, BOUNDS).unwrap();
        let popup = host.raised.as_ref().unwrap().0;

        // This thread owns both unshown test windows. The simulated activation does
        // not take focus away from any visible window.
        unsafe {
            assert_eq!(IsWindowVisible(popup), 0);
            assert_ne!(
                SetWindowSubclass(hwnd(child.0), Some(record_activation), 0, 0),
                0
            );
            assert_eq!(
                SendMessageW(popup, WM_MOUSEACTIVATE, 0, 0),
                MA_ACTIVATE as LRESULT
            );
            SendMessageW(popup, WM_ACTIVATE, WA_CLICKACTIVE as WPARAM, 0);
            assert_eq!(ACTIVATION.get(), Some(true));
            SendMessageW(popup, WM_ACTIVATE, WA_INACTIVE as WPARAM, 0);
            assert_eq!(ACTIVATION.get(), Some(false));
        }
    }

    #[test]
    fn failed_placement_restores_standalone_window() {
        let parent = HiddenWindow::new();
        let child = HiddenWindow::new();
        let original_style = child.style();
        let result = DesktopHost::attach_to(child.0, hwnd(parent.0), Rect { width: 0, ..BOUNDS });
        assert!(result.is_err());
        assert_eq!(child.style(), original_style);
        assert!(unsafe { GetParent(hwnd(child.0)).is_null() });
    }

    #[test]
    fn attachment_guard_tolerates_toolkit_window_destruction() {
        let parent = HiddenWindow::new();
        let child = HiddenWindow::new();
        let host = DesktopHost::attach_to(child.0, hwnd(parent.0), BOUNDS).unwrap();
        // SAFETY: test destroys its own hidden window to simulate losing an HWND.
        assert_ne!(unsafe { DestroyWindow(hwnd(child.0)) }, 0);
        assert!(!host.is_attached());
        host.detach().unwrap();
    }

    #[test]
    #[ignore = "requires an interactive Explorer desktop"]
    fn attaches_to_real_explorer_desktop() {
        use windows_sys::Win32::UI::HiDpi::{
            DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2, SetThreadDpiAwarenessContext,
        };
        // SAFETY: this test thread deliberately creates a PMv2 hidden window to match Explorer.
        let previous =
            unsafe { SetThreadDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2) };
        assert!(!previous.is_null());
        let child = HiddenWindow::new();
        let host = DesktopHost::attach(child.0, BOUNDS).unwrap();
        assert!(host.is_attached());
        host.detach().unwrap();
        drop(child);
        unsafe { SetThreadDpiAwarenessContext(previous) };
    }
}
