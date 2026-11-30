use std::ffi::OsString;
use std::io;
use std::path::PathBuf;

pub(super) struct Options {
    pub(super) windowed: bool,
    pub(super) data: PathBuf,
    pub(super) legacy: Option<PathBuf>,
}

impl Options {
    pub(super) fn read() -> io::Result<Self> {
        let mut windowed = false;
        let mut data = std::env::var_os("PLAINDESK_RUST_DATA_DIR").map(PathBuf::from);
        let mut legacy = std::env::var_os("PLAINDESK_LEGACY_DATA_DIR").map(PathBuf::from);
        let mut no_import = false;
        let mut args = std::env::args_os().skip(1);
        while let Some(arg) = args.next() {
            let path = |value: Option<OsString>| {
                value.map(PathBuf::from).ok_or_else(|| {
                    io::Error::new(
                        io::ErrorKind::InvalidInput,
                        format!("{arg:?} 需要指定目录。"),
                    )
                })
            };
            match arg.to_str() {
                Some("--windowed") => windowed = true,
                Some("--data-dir") => data = Some(path(args.next())?),
                Some("--legacy-dir") => legacy = Some(path(args.next())?),
                Some("--no-import") => no_import = true,
                _ => {
                    return Err(io::Error::new(
                        io::ErrorKind::InvalidInput,
                        format!("未知参数 {arg:?}"),
                    ));
                }
            }
        }
        let local = std::env::var_os("LOCALAPPDATA").map(PathBuf::from);
        let data = data
            .or_else(|| local.as_ref().map(|dir| dir.join("PlainDesk-Rust")))
            .ok_or_else(|| io::Error::new(io::ErrorKind::NotFound, "找不到本地应用数据目录。"))?;
        let legacy = if no_import {
            None
        } else {
            legacy
                .or_else(|| std::env::var_os("PLAINDESK_DATA_DIR").map(PathBuf::from))
                .or_else(|| local.map(|dir| dir.join("PlainDesk")))
        };
        Ok(Self {
            windowed,
            data,
            legacy,
        })
    }
}
