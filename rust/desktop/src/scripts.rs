use std::fs;
use std::io;
use std::os::windows::process::CommandExt;
use std::process::{Command, ExitStatus};
use std::thread;

use plaindesk_core::ScriptShell;

const CREATE_NEW_CONSOLE: u32 = 0x10;

pub fn run(
    script: String,
    shell: ScriptShell,
    complete: impl FnOnce(io::Result<ExitStatus>) + Send + 'static,
) -> io::Result<()> {
    thread::Builder::new()
        .name("plaindesk-script".into())
        .spawn(move || complete(execute(&script, shell)))?;
    Ok(())
}

fn execute(script: &str, shell: ScriptShell) -> io::Result<ExitStatus> {
    let system = plaindesk_windows::system_directory()?;
    let temp = tempfile::Builder::new()
        .prefix("PlainDesk-script-")
        .tempdir()?;
    let mut interpreter = match shell {
        ScriptShell::PowerShell => {
            let path = temp.path().join("script.ps1");
            // Windows PowerShell uses a BOM to recognize a UTF-8 script.
            fs::write(&path, format!("\u{feff}{script}"))?;
            let mut command = Command::new(system.join("WindowsPowerShell/v1.0/powershell.exe"));
            command.args(["-NoLogo", "-NoProfile", "-File"]).arg(path);
            command
        }
        ScriptShell::Cmd => {
            let path = temp.path().join("script.cmd");
            let script = script
                .replace("\r\n", "\n")
                .replace('\r', "\n")
                .replace('\n', "\r\n");
            fs::write(&path, format!("@chcp 65001 >nul\r\n{script}"))?;
            let mut command = Command::new(system.join("cmd.exe"));
            // Environment expansion supplies the filename as data inside the quoted /C argument.
            command
                .args(["/D", "/V:OFF", "/S", "/C"])
                .raw_arg("\"\"%PLAINDESK_SCRIPT_FILE%\"\"")
                .env("PLAINDESK_SCRIPT_FILE", path);
            command
        }
    };
    interpreter.creation_flags(CREATE_NEW_CONSOLE).status()
}
