#![cfg_attr(all(windows, not(debug_assertions)), windows_subsystem = "windows")]

#[cfg(windows)]
mod desktop;
#[cfg(windows)]
mod persistence;
#[cfg(windows)]
mod scripts;
#[cfg(windows)]
mod settings;
#[cfg(windows)]
mod view;

#[cfg(windows)]
fn main() -> std::process::ExitCode {
    if let Err(error) = desktop::run() {
        plaindesk_windows::report_error(&format!("PlainDesk 无法启动。\n\n{error}"));
        return std::process::ExitCode::FAILURE;
    }
    std::process::ExitCode::SUCCESS
}

#[cfg(not(windows))]
fn main() {
    eprintln!("PlainDesk 的桌面应用需要 Windows。");
}
