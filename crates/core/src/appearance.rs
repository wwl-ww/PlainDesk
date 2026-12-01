use serde::{Deserialize, Serialize};
use std::collections::BTreeMap;

#[derive(Clone, Copy, Debug, Default, PartialEq, Eq, PartialOrd, Ord, Serialize, Deserialize)]
#[serde(rename_all = "snake_case")]
pub enum ThemePreset {
    #[default]
    OneHalfDark,
    Midnight,
    Forest,
}

#[derive(Clone, Copy, Debug, PartialEq, Eq, PartialOrd, Ord, Serialize, Deserialize)]
#[repr(usize)]
#[serde(rename_all = "snake_case")]
pub enum ThemeColor {
    Desktop,
    Pane,
    Panel,
    Surface,
    GridTile,
    Reference,
    Control,
    Field,
    Divider,
    Text,
    Subtle,
    Dimmed,
    OnAccent,
    PromptText,
    Accent,
    AccentHover,
    AccentPressed,
    Hover,
    Pressed,
    PromptGold,
    Success,
    Warning,
    Lavender,
    Danger,
}

const CLASSIC: [u32; 24] = [
    0x282C34, 0x282C34, 0x282C34, 0x313640, 0x313640, 0x313640, 0x383F4B, 0x20252D, 0x4B5565,
    0xDCDFE4, 0xADB8C8, 0x758092, 0x20252D, 0x20252D, 0x61AFEF, 0x91C7F3, 0x53A5E5, 0x38404E,
    0x28384E, 0xF3AE35, 0x59C9A5, 0xE5C07B, 0xBDA6E8, 0xE1838B,
];
const MIDNIGHT: [u32; 24] = [
    0x111925, 0x151F2E, 0x172231, 0x202D40, 0x24344A, 0x1F2B3C, 0x2B3D54, 0x101B2B, 0x405773,
    0xE9F1FB, 0xB0C1D6, 0x829AB6, 0x101B2B, 0x101B2B, 0x7CBFFC, 0x9DD0FE, 0x62AAEE, 0x293A52,
    0x233A57, 0xF1BE70, 0x6FD3B1, 0xF2C98C, 0xC6B4F3, 0xF299A3,
];
const FOREST: [u32; 24] = [
    0x192320, 0x1C2924, 0x202D28, 0x293B32, 0x31463B, 0x273930, 0x385144, 0x15251E, 0x4C6658,
    0xEAF4ED, 0xB4CBBE, 0x8CA899, 0x12241B, 0x12241B, 0x78D8AD, 0xA0E7C6, 0x60C496, 0x344C40,
    0x29493A, 0xE9BF78, 0x83DDB3, 0xEBCB85, 0xC6B7E8, 0xF29FA2,
];

impl ThemePreset {
    pub fn default_color(self, role: ThemeColor) -> u32 {
        let colors = match self {
            Self::OneHalfDark => &CLASSIC,
            Self::Midnight => &MIDNIGHT,
            Self::Forest => &FOREST,
        };
        colors[role as usize]
    }
}

#[derive(Clone, Debug, Default, PartialEq, Eq, Serialize, Deserialize)]
#[serde(default)]
pub struct Appearance {
    pub active: ThemePreset,
    #[serde(skip_serializing_if = "BTreeMap::is_empty")]
    overrides: BTreeMap<ThemePreset, BTreeMap<ThemeColor, u32>>,
}

impl Appearance {
    pub fn color(&self, preset: ThemePreset, role: ThemeColor) -> u32 {
        self.overrides
            .get(&preset)
            .and_then(|colors| colors.get(&role))
            .copied()
            .unwrap_or_else(|| preset.default_color(role))
    }

    pub fn is_customized(&self, preset: ThemePreset) -> bool {
        self.overrides.contains_key(&preset)
    }

    pub fn set_color(&mut self, role: ThemeColor, rgb: u32) {
        if rgb == self.active.default_color(role) {
            if let std::collections::btree_map::Entry::Occupied(mut preset) =
                self.overrides.entry(self.active)
            {
                preset.get_mut().remove(&role);
                if preset.get().is_empty() {
                    preset.remove();
                }
            }
        } else {
            self.overrides
                .entry(self.active)
                .or_default()
                .insert(role, rgb.min(0xffffff));
        }
    }

    pub fn reset(&mut self) {
        self.overrides.remove(&self.active);
    }

    pub(crate) fn normalize(&mut self) {
        self.overrides.retain(|preset, colors| {
            colors.retain(|role, rgb| *rgb <= 0xffffff && *rgb != preset.default_color(*role));
            !colors.is_empty()
        });
    }
}
