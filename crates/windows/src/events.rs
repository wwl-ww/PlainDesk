use std::io;
use std::panic::{AssertUnwindSafe, catch_unwind};
use std::ptr::{null, null_mut};
use std::sync::mpsc::{self, SyncSender};
use std::thread::{self, JoinHandle};
use windows_sys::Win32::Foundation::{
    ERROR_CLASS_ALREADY_EXISTS, GetLastError, HWND, LPARAM, LRESULT, POINT, WPARAM,
};
use windows_sys::Win32::System::LibraryLoader::GetModuleHandleW;
use windows_sys::Win32::UI::Input::KeyboardAndMouse::{
    MOD_ALT, MOD_CONTROL, MOD_NOREPEAT, RegisterHotKey, UnregisterHotKey,
};
use windows_sys::Win32::UI::Shell::{
    NIF_ICON, NIF_MESSAGE, NIF_SHOWTIP, NIF_TIP, NIM_ADD, NIM_DELETE, NIM_MODIFY, NIM_SETVERSION,
    NOTIFYICON_VERSION_4, NOTIFYICONDATAW, Shell_NotifyIconW,
};
use windows_sys::Win32::UI::WindowsAndMessaging::{
    AppendMenuW, CREATESTRUCTW, CreatePopupMenu, CreateWindowExW, DefWindowProcW, DestroyMenu,
    DestroyWindow, DispatchMessageW, EndMenu, GWLP_USERDATA, GetCursorPos, GetMessageW,
    GetSystemMetrics, GetWindowLongPtrW, IDI_APPLICATION, IMAGE_ICON, KillTimer, LR_SHARED,
    LoadIconW, LoadImageW, MF_SEPARATOR, MF_STRING, MSG, PostMessageW, PostQuitMessage,
    RegisterClassW, RegisterWindowMessageW, SM_CXSMICON, SM_CYSMICON, SPI_SETWORKAREA,
    SetForegroundWindow, SetTimer, SetWindowLongPtrW, TPM_NONOTIFY, TPM_RETURNCMD, TPM_RIGHTBUTTON,
    TrackPopupMenu, TranslateMessage, WM_APP, WM_CLOSE, WM_CONTEXTMENU, WM_DESTROY,
    WM_DISPLAYCHANGE, WM_HOTKEY, WM_LBUTTONDBLCLK, WM_NCCREATE, WM_NCDESTROY, WM_NULL,
    WM_RBUTTONUP, WM_SETTINGCHANGE, WM_TIMER, WM_USER, WNDCLASSW, WS_EX_TOOLWINDOW, WS_POPUP,
};
use windows_sys::Win32::UI::WindowsAndMessaging::{
    PBT_APMRESUMEAUTOMATIC, PBT_APMSUSPEND, WM_ENDSESSION, WM_POWERBROADCAST, WM_QUERYENDSESSION,
};
use windows_sys::core::w;

use crate::hotkey::{DESKTOP_HOTKEY_MESSAGE, WinVHook};
use crate::{APP_ICON_RESOURCE_ID, NativeWindow, hwnd};

const TRAY_MESSAGE: u32 = WM_APP + 1;
const NIN_KEYSELECT: u32 = WM_USER + 1;
const HOTKEY_ID: i32 = 1;
pub const DESKTOP_HOTKEY_LABEL: &str = "Win+V";
const TRAY_ID: u32 = 1;
const TRAY_RETRY_TIMER: usize = 1;
const OPEN: usize = 1;
const DESKTOP: usize = 2;
const SETTINGS: usize = 3;
const EXIT: usize = 4;
const CLASS_NAME: *const u16 = w!("PlainDesk.Rust.SystemEvents");

#[derive(Clone, Copy, Debug, Eq, PartialEq)]
pub enum SystemEvent {
    QuickMemo,
    ToggleDesktopLayer,
    DisplayChanged,
    ExplorerRestarted,
    Suspending,
    SessionEnding,
    OpenWindow,
    ShowDesktop,
    SettingsRequested,
    ExitRequested,
}

/// Keeps the native event loop, tray icon, and hotkey alive.
pub struct SystemEvents {
    window: NativeWindow,
    worker: Option<JoinHandle<()>>,
    hotkey_registered: bool,
    desktop_hotkey_registered: bool,
    tray_registered: bool,
}

impl SystemEvents {
    pub fn hotkey_registered(&self) -> bool {
        self.hotkey_registered
    }

    pub fn tray_registered(&self) -> bool {
        self.tray_registered
    }

    pub fn desktop_hotkey_registered(&self) -> bool {
        self.desktop_hotkey_registered
    }
}

impl Drop for SystemEvents {
    fn drop(&mut self) {
        // SAFETY: PostMessage queues asynchronous shutdown on the HWND owner's thread.
        unsafe { PostMessageW(hwnd(self.window), WM_CLOSE, 0, 0) };
        if let Some(worker) = self.worker.take()
            && worker.thread().id() != thread::current().id()
        {
            let _ = worker.join();
        }
    }
}

/// Callbacks run on the Win32 message thread. Queue work to the application's event loop.
pub fn start_events(callback: impl Fn(SystemEvent) + Send + 'static) -> io::Result<SystemEvents> {
    start_events_inner(callback, true)
}

fn start_events_inner(
    callback: impl Fn(SystemEvent) + Send + 'static,
    register_interaction: bool,
) -> io::Result<SystemEvents> {
    let (ready, startup) = mpsc::sync_channel(1);
    let worker = thread::Builder::new()
        .name("plaindesk-win32".into())
        .spawn(move || run(ready, Box::new(callback), register_interaction))?;
    let startup = startup.recv().unwrap_or_else(|_| {
        Err(io::Error::other(
            "Windows event thread stopped during startup",
        ))
    });
    match startup {
        Ok((window, registered)) => Ok(SystemEvents {
            window,
            worker: Some(worker),
            hotkey_registered: registered.quick_memo,
            desktop_hotkey_registered: registered.desktop,
            tray_registered: registered.tray,
        }),
        Err(error) => {
            let _ = worker.join();
            Err(error)
        }
    }
}

struct Registration {
    quick_memo: bool,
    desktop: bool,
    tray: bool,
}

struct State {
    callback: Box<dyn Fn(SystemEvent) + Send>,
    taskbar_created: u32,
    register_interaction: bool,
}

impl State {
    fn emit(&self, event: SystemEvent) {
        // A user callback must never unwind through the Windows window procedure.
        let _ = catch_unwind(AssertUnwindSafe(|| (self.callback)(event)));
    }
}

fn run(
    ready: SyncSender<io::Result<(NativeWindow, Registration)>>,
    callback: Box<dyn Fn(SystemEvent) + Send>,
    register_interaction: bool,
) {
    let state = State {
        callback,
        taskbar_created: unsafe { RegisterWindowMessageW(w!("TaskbarCreated")) },
        register_interaction,
    };
    let window = match create_window(&state) {
        Ok(window) => window,
        Err(error) => {
            let _ = ready.send(Err(error));
            return;
        }
    };
    // SAFETY: the HWND and its message queue belong to this thread. No callback
    // outlives this stack frame because the window is destroyed first.
    unsafe {
        let quick_memo = register_interaction
            && RegisterHotKey(
                hwnd(window),
                HOTKEY_ID,
                MOD_ALT | MOD_CONTROL | MOD_NOREPEAT,
                u32::from(b'K'),
            ) != 0;
        let desktop_hook = if register_interaction {
            WinVHook::install(window).ok()
        } else {
            None
        };
        let desktop = desktop_hook.is_some();
        let tray = register_interaction && restore_tray(hwnd(window));
        if ready
            .send(Ok((
                window,
                Registration {
                    quick_memo,
                    desktop,
                    tray,
                },
            )))
            .is_ok()
        {
            let mut message = MSG::default();
            while GetMessageW(&mut message, null_mut(), 0, 0) > 0 {
                TranslateMessage(&message);
                DispatchMessageW(&message);
            }
        }
        drop(desktop_hook);
        // DestroyWindow is a no-op if WM_CLOSE already closed our invisible listener.
        if GetWindowLongPtrW(hwnd(window), GWLP_USERDATA) == (&raw const state) as isize {
            DestroyWindow(hwnd(window));
        }
    }
}

fn create_window(state: &State) -> io::Result<NativeWindow> {
    // SAFETY: the class and title strings are terminated, and state lives while the
    // window can receive messages. The hidden top-level HWND receives broadcast messages.
    unsafe {
        let instance = GetModuleHandleW(null());
        if instance.is_null() {
            return Err(io::Error::last_os_error());
        }
        let class = WNDCLASSW {
            lpfnWndProc: Some(window_proc),
            hInstance: instance,
            lpszClassName: CLASS_NAME,
            ..Default::default()
        };
        if RegisterClassW(&class) == 0 && GetLastError() != ERROR_CLASS_ALREADY_EXISTS {
            return Err(io::Error::last_os_error());
        }
        let window = CreateWindowExW(
            WS_EX_TOOLWINDOW,
            CLASS_NAME,
            w!("PlainDesk system events"),
            WS_POPUP,
            0,
            0,
            0,
            0,
            null_mut(),
            null_mut(),
            instance,
            (&raw const *state).cast(),
        );
        NativeWindow::new(window as isize).ok_or_else(io::Error::last_os_error)
    }
}

unsafe extern "system" fn window_proc(
    window: HWND,
    message: u32,
    wparam: WPARAM,
    lparam: LPARAM,
) -> LRESULT {
    // SAFETY: WM_NCCREATE provides a synchronously valid CREATESTRUCTW. The state
    // behind lpCreateParams lives on the event thread until this window is destroyed.
    unsafe {
        if message == WM_NCCREATE {
            let creation = &*(lparam as *const CREATESTRUCTW);
            SetWindowLongPtrW(window, GWLP_USERDATA, creation.lpCreateParams as _);
        }
        let state = GetWindowLongPtrW(window, GWLP_USERDATA) as *const State;
        if let Some(state) = state.as_ref() {
            match message {
                WM_HOTKEY if wparam == HOTKEY_ID as usize => {
                    state.emit(SystemEvent::QuickMemo);
                    return 0;
                }
                DESKTOP_HOTKEY_MESSAGE => {
                    state.emit(SystemEvent::ToggleDesktopLayer);
                    return 0;
                }
                WM_DISPLAYCHANGE => state.emit(SystemEvent::DisplayChanged),
                WM_POWERBROADCAST if wparam == PBT_APMSUSPEND as usize => {
                    state.emit(SystemEvent::Suspending);
                    return 1;
                }
                WM_POWERBROADCAST if wparam == PBT_APMRESUMEAUTOMATIC as usize => {
                    if state.register_interaction {
                        restore_tray(window);
                    }
                    state.emit(SystemEvent::DisplayChanged);
                    return 1;
                }
                WM_QUERYENDSESSION => return 1,
                WM_ENDSESSION => {
                    if wparam != 0 {
                        state.emit(SystemEvent::SessionEnding);
                    }
                    return 0;
                }
                WM_SETTINGCHANGE if wparam == SPI_SETWORKAREA as usize => {
                    state.emit(SystemEvent::DisplayChanged);
                }
                WM_TIMER if wparam == TRAY_RETRY_TIMER && state.register_interaction => {
                    restore_tray(window);
                    return 0;
                }
                WM_CLOSE => {
                    EndMenu();
                    DestroyWindow(window);
                    return 0;
                }
                WM_DESTROY => {
                    if state.register_interaction {
                        UnregisterHotKey(window, HOTKEY_ID);
                        Shell_NotifyIconW(NIM_DELETE, &tray_data(window));
                    }
                    PostQuitMessage(0);
                    return 0;
                }
                WM_NCDESTROY => {
                    SetWindowLongPtrW(window, GWLP_USERDATA, 0);
                }
                TRAY_MESSAGE => {
                    // With NOTIFYICON_VERSION_4 the high word holds the icon ID.
                    // The low word also preserves the legacy mouse notification codes.
                    match u32::from(lparam as u16) {
                        WM_LBUTTONDBLCLK | NIN_KEYSELECT => state.emit(SystemEvent::OpenWindow),
                        WM_CONTEXTMENU => {
                            let anchor = POINT {
                                x: i32::from(wparam as i16),
                                y: i32::from((wparam >> 16) as i16),
                            };
                            let anchor = (anchor.x != -1 || anchor.y != -1).then_some(anchor);
                            if let Some(event) = tray_menu(window, anchor) {
                                state.emit(event);
                            }
                        }
                        WM_RBUTTONUP => {
                            if let Some(event) = tray_menu(window, None) {
                                state.emit(event);
                            }
                        }
                        _ => {}
                    }
                    return 0;
                }
                _ if message == state.taskbar_created && message != 0 => {
                    if state.register_interaction {
                        restore_tray(window);
                    }
                    state.emit(SystemEvent::ExplorerRestarted);
                }
                _ => {}
            }
        }
        DefWindowProcW(window, message, wparam, lparam)
    }
}

fn tray_data(window: HWND) -> NOTIFYICONDATAW {
    NOTIFYICONDATAW {
        cbSize: size_of::<NOTIFYICONDATAW>() as u32,
        hWnd: window,
        uID: TRAY_ID,
        ..Default::default()
    }
}

fn restore_tray(window: HWND) -> bool {
    let registered = register_tray(window);
    // SAFETY: the event thread owns this window and handles its WM_TIMER messages.
    unsafe {
        if registered {
            KillTimer(window, TRAY_RETRY_TIMER);
        } else {
            SetTimer(window, TRAY_RETRY_TIMER, 1_000, None);
        }
    }
    registered
}

fn register_tray(window: HWND) -> bool {
    let mut icon = tray_data(window);
    icon.uFlags = NIF_ICON | NIF_MESSAGE | NIF_TIP | NIF_SHOWTIP;
    icon.uCallbackMessage = TRAY_MESSAGE;
    let mut tooltip = [0; 128];
    for (output, input) in tooltip.iter_mut().zip("PlainDesk".encode_utf16()) {
        *output = input;
    }
    icon.szTip = tooltip;
    // SAFETY: the shared icon requires no destruction, and the Shell copies the data.
    unsafe {
        icon.hIcon = LoadImageW(
            GetModuleHandleW(null()),
            APP_ICON_RESOURCE_ID as usize as *const u16,
            IMAGE_ICON,
            GetSystemMetrics(SM_CXSMICON),
            GetSystemMetrics(SM_CYSMICON),
            LR_SHARED,
        );
        if icon.hIcon.is_null() {
            icon.hIcon = LoadIconW(null_mut(), IDI_APPLICATION);
        }
        let registered =
            Shell_NotifyIconW(NIM_ADD, &icon) != 0 || Shell_NotifyIconW(NIM_MODIFY, &icon) != 0;
        if registered {
            icon.Anonymous.uVersion = NOTIFYICON_VERSION_4;
            Shell_NotifyIconW(NIM_SETVERSION, &icon);
        }
        registered
    }
}

fn tray_menu(window: HWND, anchor: Option<POINT>) -> Option<SystemEvent> {
    // SAFETY: the hidden window and popup menu belong to the current thread. The
    // return-command flag keeps menu selection local rather than posting a command.
    unsafe {
        let menu = CreatePopupMenu();
        if menu.is_null() {
            return None;
        }
        let mut cursor = anchor.unwrap_or_default();
        let ready = AppendMenuW(menu, MF_STRING, OPEN, w!("打开窗口")) != 0
            && AppendMenuW(menu, MF_STRING, DESKTOP, w!("转到桌面")) != 0
            && AppendMenuW(menu, MF_STRING, SETTINGS, w!("桌面设置")) != 0
            && AppendMenuW(menu, MF_SEPARATOR, 0, null()) != 0
            && AppendMenuW(menu, MF_STRING, EXIT, w!("退出 PlainDesk")) != 0
            && (anchor.is_some() || GetCursorPos(&mut cursor) != 0);
        let selection = if ready {
            SetForegroundWindow(window);
            TrackPopupMenu(
                menu,
                TPM_RIGHTBUTTON | TPM_RETURNCMD | TPM_NONOTIFY,
                cursor.x,
                cursor.y,
                0,
                window,
                null(),
            ) as usize
        } else {
            0
        };
        PostMessageW(window, WM_NULL, 0, 0);
        DestroyMenu(menu);
        match selection {
            OPEN => Some(SystemEvent::OpenWindow),
            DESKTOP => Some(SystemEvent::ShowDesktop),
            SETTINGS => Some(SystemEvent::SettingsRequested),
            EXIT => Some(SystemEvent::ExitRequested),
            _ => None,
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::time::Duration;

    #[test]
    #[ignore = "requires an interactive Windows desktop"]
    fn win_v_hook_thread_starts_and_joins() {
        let listener = start_events_inner(|_| {}, false).expect("start private listener");
        let hook = WinVHook::install(listener.window).expect("install Win+V hook");
        drop(hook);
    }

    #[test]
    fn message_loop_delivers_events_and_joins_on_drop() {
        let (sender, receiver) = mpsc::channel();
        let listener = start_events_inner(
            move |event| {
                let _ = sender.send(event);
            },
            false,
        )
        .expect("start event listener");
        let window = hwnd(listener.window);
        // SAFETY: only post fake events to the private hidden test window.
        unsafe {
            assert_ne!(PostMessageW(window, WM_DISPLAYCHANGE, 0, 0), 0);
            let taskbar_created = RegisterWindowMessageW(w!("TaskbarCreated"));
            assert_ne!(taskbar_created, 0);
            assert_ne!(PostMessageW(window, taskbar_created, 0, 0), 0);
            assert_ne!(
                PostMessageW(window, WM_POWERBROADCAST, PBT_APMSUSPEND as usize, 0),
                0
            );
            assert_ne!(
                PostMessageW(
                    window,
                    WM_POWERBROADCAST,
                    PBT_APMRESUMEAUTOMATIC as usize,
                    0
                ),
                0
            );
            assert_ne!(PostMessageW(window, WM_ENDSESSION, 0, 0), 0);
            assert_ne!(PostMessageW(window, WM_ENDSESSION, 1, 0), 0);
            assert_ne!(PostMessageW(window, WM_HOTKEY, HOTKEY_ID as usize, 0), 0);
            assert_ne!(PostMessageW(window, DESKTOP_HOTKEY_MESSAGE, 0, 0), 0);
        }
        assert_eq!(
            receiver.recv_timeout(Duration::from_secs(2)).unwrap(),
            SystemEvent::DisplayChanged
        );
        assert_eq!(
            receiver.recv_timeout(Duration::from_secs(2)).unwrap(),
            SystemEvent::ExplorerRestarted
        );
        assert_eq!(
            receiver.recv_timeout(Duration::from_secs(2)).unwrap(),
            SystemEvent::Suspending
        );
        assert_eq!(
            receiver.recv_timeout(Duration::from_secs(2)).unwrap(),
            SystemEvent::DisplayChanged
        );
        assert_eq!(
            receiver.recv_timeout(Duration::from_secs(2)).unwrap(),
            SystemEvent::SessionEnding
        );
        assert_eq!(
            receiver.recv_timeout(Duration::from_secs(2)).unwrap(),
            SystemEvent::QuickMemo
        );
        assert_eq!(
            receiver.recv_timeout(Duration::from_secs(2)).unwrap(),
            SystemEvent::ToggleDesktopLayer
        );
        drop(listener);
        assert!(matches!(
            receiver.try_recv(),
            Err(mpsc::TryRecvError::Disconnected)
        ));
    }
}
