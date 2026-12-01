use std::cell::Cell;
use std::io;
use std::ptr::{null, null_mut};
use std::sync::mpsc::{self, SyncSender};
use std::thread::{self, JoinHandle};
use windows_sys::Win32::Foundation::{LPARAM, LRESULT, WPARAM};
use windows_sys::Win32::System::LibraryLoader::GetModuleHandleW;
use windows_sys::Win32::System::Threading::GetCurrentThreadId;
use windows_sys::Win32::UI::Input::KeyboardAndMouse::{
    GetAsyncKeyState, INPUT, INPUT_0, INPUT_KEYBOARD, KEYBDINPUT, KEYEVENTF_KEYUP, SendInput,
    VK_CONTROL, VK_LWIN, VK_MENU, VK_RWIN, VK_SHIFT,
};
use windows_sys::Win32::UI::WindowsAndMessaging::{
    CallNextHookEx, GetMessageW, HC_ACTION, KBDLLHOOKSTRUCT, LLKHF_UP, MSG, PM_NOREMOVE,
    PeekMessageW, PostMessageW, PostThreadMessageW, SetWindowsHookExW, UnhookWindowsHookEx,
    WH_KEYBOARD_LL, WM_APP, WM_QUIT, WM_USER,
};

use crate::{NativeWindow, hwnd};

pub(crate) const DESKTOP_HOTKEY_MESSAGE: u32 = WM_APP + 2;
const DESKTOP_KEY: u16 = b'V' as u16;
const MENU_MASK_KEY: u16 = 0xe8;

#[derive(Clone, Copy, PartialEq, Eq)]
enum Press {
    Released,
    Forwarded,
    Captured,
}

impl Press {
    fn handle(&mut self, released: bool, capture: impl FnOnce() -> bool) -> bool {
        if released {
            return std::mem::replace(self, Self::Released) == Self::Captured;
        }
        if *self == Self::Released {
            *self = if capture() {
                Self::Captured
            } else {
                Self::Forwarded
            };
        }
        *self == Self::Captured
    }
}

#[derive(Clone, Copy)]
struct Shortcut {
    window: NativeWindow,
    press: Press,
}

thread_local! {
    static SHORTCUT: Cell<Option<Shortcut>> = const { Cell::new(None) };
}

/// Keeps the reserved Win+V binding on a thread independent of tray work.
pub(crate) struct WinVHook {
    thread_id: u32,
    worker: Option<JoinHandle<()>>,
}

impl WinVHook {
    pub(crate) fn install(window: NativeWindow) -> io::Result<Self> {
        let (ready, startup) = mpsc::sync_channel(1);
        let worker = thread::Builder::new()
            .name("plaindesk-win-v".into())
            .spawn(move || run_hook(window, ready))?;
        match startup
            .recv()
            .unwrap_or_else(|_| Err(io::Error::other("Win+V hook thread stopped during startup")))
        {
            Ok(thread_id) => Ok(Self {
                thread_id,
                worker: Some(worker),
            }),
            Err(error) => {
                let _ = worker.join();
                Err(error)
            }
        }
    }
}

impl Drop for WinVHook {
    fn drop(&mut self) {
        // SAFETY: the worker created its message queue before reporting readiness.
        unsafe { PostThreadMessageW(self.thread_id, WM_QUIT, 0, 0) };
        // Drop takes place on the tray thread. The hook only posts messages to it.
        if let Some(worker) = self.worker.take() {
            let _ = worker.join();
        }
    }
}

fn run_hook(window: NativeWindow, ready: SyncSender<io::Result<u32>>) {
    // SAFETY: this thread creates the queue, installs the low-level callback,
    // and owns the entire hook lifetime. The callback runs in this process.
    unsafe {
        let mut message = MSG::default();
        PeekMessageW(&mut message, null_mut(), WM_USER, WM_USER, PM_NOREMOVE);
        let hook = SetWindowsHookExW(
            WH_KEYBOARD_LL,
            Some(keyboard_hook),
            GetModuleHandleW(null()),
            0,
        );
        if hook.is_null() {
            let _ = ready.send(Err(io::Error::last_os_error()));
            return;
        }
        SHORTCUT.set(Some(Shortcut {
            window,
            press: if key_down(DESKTOP_KEY) {
                Press::Forwarded
            } else {
                Press::Released
            },
        }));
        if ready.send(Ok(GetCurrentThreadId())).is_ok() {
            while GetMessageW(&mut message, null_mut(), 0, 0) > 0 {}
        }
        SHORTCUT.set(None);
        UnhookWindowsHookEx(hook);
    }
}

unsafe extern "system" fn keyboard_hook(code: i32, wparam: WPARAM, lparam: LPARAM) -> LRESULT {
    if code == HC_ACTION as i32 {
        // SAFETY: Windows provides this structure for the duration of HC_ACTION.
        let event = unsafe { &*(lparam as *const KBDLLHOOKSTRUCT) };
        if event.vkCode == u32::from(DESKTOP_KEY) && handle_v(event.flags & LLKHF_UP != 0) {
            return 1;
        }
    }
    // SAFETY: all other keyboard events continue along the system hook chain.
    unsafe { CallNextHookEx(null_mut(), code, wparam, lparam) }
}

fn handle_v(released: bool) -> bool {
    let Some(mut shortcut) = SHORTCUT.get() else {
        return false;
    };
    let initial_press = shortcut.press == Press::Released;
    let window = shortcut.window;
    let captured = shortcut.press.handle(released, || {
        let chord = (key_down(VK_LWIN) || key_down(VK_RWIN))
            && !key_down(VK_CONTROL)
            && !key_down(VK_MENU)
            && !key_down(VK_SHIFT);
        // SAFETY: posting asynchronously queues the action on the tray thread.
        chord && unsafe { PostMessageW(hwnd(window), DESKTOP_HOTKEY_MESSAGE, 0, 0) != 0 }
    });
    SHORTCUT.set(Some(shortcut));
    if initial_press && captured {
        mask_start_menu();
    }
    captured
}

fn key_down(key: u16) -> bool {
    // SAFETY: this queries a modifier or the initial V state. Modifier events precede the V event.
    unsafe { GetAsyncKeyState(i32::from(key)) < 0 }
}

fn mask_start_menu() {
    // A swallowed V must not turn the Win key release into a tap that opens Start.
    let events = [0, KEYEVENTF_KEYUP].map(|flags| INPUT {
        r#type: INPUT_KEYBOARD,
        Anonymous: INPUT_0 {
            ki: KEYBDINPUT {
                wVk: MENU_MASK_KEY,
                dwFlags: flags,
                ..Default::default()
            },
        },
    });
    // SAFETY: both events are initialized. This unassigned key is not handled by the hook.
    unsafe {
        SendInput(
            events.len() as u32,
            events.as_ptr(),
            size_of::<INPUT>() as i32,
        )
    };
}

#[cfg(test)]
mod tests {
    use super::Press;

    #[test]
    fn captured_press_consumes_repeats_and_release_without_posting_again() {
        let mut press = Press::Released;
        assert!(press.handle(false, || true));
        assert!(press.handle(false, || panic!("auto-repeat must not toggle again")));
        assert!(press.handle(true, || panic!("release must not toggle")));
        assert!(press.handle(false, || true));
    }

    #[test]
    fn forwarded_press_stays_forwarded_until_release() {
        let mut press = Press::Released;
        assert!(!press.handle(false, || false));
        assert!(!press.handle(false, || panic!("must not capture a forwarded press")));
        assert!(!press.handle(true, || panic!("release must not toggle")));
        assert!(press.handle(false, || true));
    }
}
