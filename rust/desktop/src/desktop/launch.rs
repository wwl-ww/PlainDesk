use std::io;
use std::path::Path;

use plaindesk_core::MemoKind;

pub(super) fn open_target(kind: MemoKind, value: &str) -> io::Result<()> {
    let value = value.trim();
    if value.contains(['\r', '\n', '\0']) {
        return Err(io::Error::other("请输入单行网址或路径。"));
    }
    if kind == MemoKind::Link {
        let address = url::Url::parse(value).map_err(io::Error::other)?;
        if matches!(address.scheme(), "http" | "https") && address.has_host() {
            return plaindesk_windows::open_target(address.as_str());
        }
        return Err(io::Error::other("请输入 HTTP 或 HTTPS 网址。"));
    }
    let value = value.trim_matches('"');
    let expanded = if kind != MemoKind::File || !Path::new(value).is_absolute() {
        plaindesk_windows::expand_environment(value)?
    } else {
        value.to_owned()
    };
    let path = Path::new(&expanded);
    let allowed = path.is_absolute()
        && match kind {
            MemoKind::File => path.is_dir(),
            MemoKind::Software => {
                path.is_file()
                    && path
                        .extension()
                        .and_then(|ext| ext.to_str())
                        .is_some_and(|ext| {
                            ext.eq_ignore_ascii_case("exe") || ext.eq_ignore_ascii_case("lnk")
                        })
            }
            _ => false,
        };
    if allowed {
        plaindesk_windows::open_target(&expanded)
    } else {
        Err(io::Error::other("找不到可打开的文件夹、应用或快捷方式。"))
    }
}
