use std::cell::Cell;
use std::io;
use std::ptr::{null, null_mut};
use windows_sys::Win32::Foundation::{HWND, LPARAM, LRESULT, WPARAM};
use windows_sys::Win32::System::LibraryLoader::GetModuleHandleW;
use windows_sys::Win32::UI::Input::KeyboardAndMouse::{
    GetAsyncKeyState, INPUT, INPUT_0, INPUT_KEYBOARD, KEYBDINPUT, KEYEVENTF_KEYUP, MOD_WIN,
    SendInput, VK_CONTROL, VK_LWIN, VK_MENU, VK_RWIN, VK_SHIFT,
};
use windows_sys::Win32::UI::WindowsAndMessaging::{
    CallNextHookEx, HC_ACTION, HHOOK, KBDLLHOOKSTRUCT, LLKHF_UP, PostMessageW, SetWindowsHookExW,
    UnhookWindowsHookEx, WH_KEYBOARD_LL, WM_HOTKEY,
};

pub(crate) const DESKTOP_KEY: u16 = b'V' as u16;
const MENU_MASK_KEY: u16 = 0xe8;

#[derive(Clone, Copy, PartialEq, Eq)]
enum Press {
    Released,
    Forwarded,
    Captured,
}

#[derive(Clone, Copy)]
struct Shortcut {
    window: HWND,
    id: i32,
    press: Press,
}

thread_local! {
    static SHORTCUT: Cell<Option<Shortcut>> = const { Cell::new(None) };
}

/// Installs the reserved Win+V binding on the existing message-loop thread.
pub(crate) struct WinVHook(HHOOK);

impl WinVHook {
    pub(crate) fn install(window: HWND, id: i32) -> io::Result<Self> {
        // SAFETY: the low-level callback runs on this message-loop thread. The
        // callback is part of the current executable and never enters another process.
        let hook = unsafe {
            SetWindowsHookExW(
                WH_KEYBOARD_LL,
                Some(keyboard_hook),
                GetModuleHandleW(null()),
                0,
            )
        };
        if hook.is_null() {
            return Err(io::Error::last_os_error());
        }
        SHORTCUT.set(Some(Shortcut {
            window,
            id,
            press: if key_down(DESKTOP_KEY) {
                Press::Forwarded
            } else {
                Press::Released
            },
        }));
        Ok(Self(hook))
    }
}

impl Drop for WinVHook {
    fn drop(&mut self) {
        SHORTCUT.set(None);
        // SAFETY: the guard owns this hook and is dropped on its message-loop thread.
        unsafe { UnhookWindowsHookEx(self.0) };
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
    if released {
        let captured = shortcut.press == Press::Captured;
        shortcut.press = Press::Released;
        SHORTCUT.set(Some(shortcut));
        return captured;
    }
    if shortcut.press != Press::Released {
        return shortcut.press == Press::Captured;
    }

    let chord = (key_down(VK_LWIN) || key_down(VK_RWIN))
        && !key_down(VK_CONTROL)
        && !key_down(VK_MENU)
        && !key_down(VK_SHIFT);
    // SAFETY: the hook and its target share a message thread, and posting just queues the action.
    let captured = chord
        && unsafe {
            PostMessageW(
                shortcut.window,
                WM_HOTKEY,
                shortcut.id as usize,
                ((u32::from(DESKTOP_KEY) << 16) | MOD_WIN) as LPARAM,
            ) != 0
        };
    shortcut.press = if captured {
        Press::Captured
    } else {
        Press::Forwarded
    };
    SHORTCUT.set(Some(shortcut));
    if captured {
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
