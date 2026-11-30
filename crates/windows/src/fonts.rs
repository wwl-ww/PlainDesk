use std::ptr::null_mut;
use std::sync::OnceLock;
use windows_sys::Win32::Foundation::LPARAM;
use windows_sys::Win32::Graphics::Gdi::{
    DEFAULT_CHARSET, EnumFontFamiliesExW, GetDC, HDC, LOGFONTW, ReleaseDC, TEXTMETRICW,
};

const FALLBACK: &str = "Consolas";
const PREFERRED_FAMILIES: &[&str] = &[
    "JetBrainsMono NFM",
    "JetBrainsMono Nerd Font Mono",
    "JetBrainsMono NF",
    "JetBrainsMono Nerd Font",
    "JetBrains Mono",
    "Cascadia Mono",
    FALLBACK,
];

/// Selects the first installed family in the order used by the original PlainDesk UI.
pub fn preferred_mono_font() -> &'static str {
    static SELECTED: OnceLock<&'static str> = OnceLock::new();
    SELECTED.get_or_init(select_mono_font)
}

fn select_mono_font() -> &'static str {
    // SAFETY: a null window requests a display device context. Release it on this thread.
    let dc = unsafe { GetDC(null_mut()) };
    if dc.is_null() {
        return FALLBACK;
    }
    let selected = PREFERRED_FAMILIES
        .iter()
        .copied()
        .find(|family| has_family(dc, family))
        .unwrap_or(FALLBACK);
    // SAFETY: this is the matching release for GetDC on the current thread.
    unsafe { ReleaseDC(null_mut(), dc) };
    selected
}

fn has_family(dc: HDC, family: &str) -> bool {
    let mut filter = LOGFONTW {
        lfCharSet: DEFAULT_CHARSET,
        ..Default::default()
    };
    // All legacy family names fit in lfFaceName, including the terminating zero.
    for (output, unit) in filter.lfFaceName.iter_mut().zip(family.encode_utf16()) {
        *output = unit;
    }
    let mut query = FamilyQuery {
        expected: family,
        matched: false,
    };
    // SAFETY: the synchronous callback receives a unique pointer to the query for
    // this call. The display context and the terminated filter remain live throughout.
    unsafe {
        EnumFontFamiliesExW(
            dc,
            &filter,
            Some(match_family),
            (&raw mut query) as LPARAM,
            0,
        )
    };
    query.matched
}

struct FamilyQuery<'a> {
    expected: &'a str,
    matched: bool,
}

unsafe extern "system" fn match_family(
    available: *const LOGFONTW,
    _: *const TEXTMETRICW,
    _: u32,
    context: LPARAM,
) -> i32 {
    // SAFETY: GDI supplies the LOGFONTW prefix of its enumeration data. The context
    // points to the live query that has_family passed to this callback.
    let (available, query) = unsafe { (&*available, &mut *(context as *mut FamilyQuery<'_>)) };
    query.matched = same_family(&available.lfFaceName, query.expected);
    i32::from(!query.matched)
}

fn same_family(available: &[u16], expected: &str) -> bool {
    let available = available
        .split(|&unit| unit == 0)
        .next()
        .unwrap_or_default();
    available.len() == expected.len()
        && available
            .iter()
            .copied()
            .zip(expected.bytes())
            .all(|(unit, byte)| {
                u8::try_from(unit).is_ok_and(|unit| unit.eq_ignore_ascii_case(&byte))
            })
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn matches_full_family_name_ignoring_ascii_case() {
        let name = "jetbrainsmono nfm\0".encode_utf16().collect::<Vec<_>>();
        assert!(same_family(&name, "JetBrainsMono NFM"));
        assert!(!same_family(&name, "JetBrainsMono NF"));
        assert!(!same_family(&name, "JetBrainsMono Nerd Font Mono"));
    }
}
