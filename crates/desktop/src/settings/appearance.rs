use plaindesk_core::{Appearance, ThemeColor, ThemePreset};
use plaindesk_ui::{
    ParsedColor, ThemeColorView, ThemeGroupView, ThemePaletteView, ThemePresetView,
};
use slint::{Color, ModelRc};

use crate::view::model;

const PRESETS: &[(ThemePreset, &str, &str, &str)] = &[
    (
        ThemePreset::OneHalfDark,
        "classic",
        "One Half Dark",
        "经典配色",
    ),
    (
        ThemePreset::Midnight,
        "midnight",
        "午夜蓝",
        "深蓝背景与冷色强调",
    ),
    (
        ThemePreset::Forest,
        "forest",
        "林间绿",
        "墨绿背景与薄荷色强调",
    ),
];

const COLORS: &[(ThemeColor, &str, &str, &str)] = &[
    (ThemeColor::Desktop, "background", "桌面背景", "区域"),
    (ThemeColor::Pane, "pane", "分区背景", "区域"),
    (ThemeColor::Panel, "panel", "设置窗口", "区域"),
    (ThemeColor::Surface, "surface", "面板与卡片", "区域"),
    (ThemeColor::GridTile, "grid-tile", "栅格卡片", "区域"),
    (ThemeColor::Reference, "reference", "常用条目区", "区域"),
    (ThemeColor::Control, "control", "控件底色", "区域"),
    (ThemeColor::Field, "accent-ink", "输入框与下拉框", "区域"),
    (ThemeColor::Divider, "divider", "边框与分界线", "区域"),
    (ThemeColor::Text, "text", "主要文字", "文字"),
    (ThemeColor::Subtle, "subtle", "辅助文字", "文字"),
    (ThemeColor::Dimmed, "dimmed", "弱化文字", "文字"),
    (ThemeColor::OnAccent, "on-accent", "强调按钮文字", "文字"),
    (ThemeColor::PromptText, "prompt-text", "标题块文字", "文字"),
    (ThemeColor::Accent, "accent", "强调与焦点", "交互"),
    (
        ThemeColor::AccentHover,
        "accent-hover",
        "强调按钮悬停",
        "交互",
    ),
    (
        ThemeColor::AccentPressed,
        "accent-pressed",
        "强调按钮按下",
        "交互",
    ),
    (ThemeColor::Hover, "hover", "列表悬停", "交互"),
    (ThemeColor::Pressed, "pressed", "列表按下", "交互"),
    (ThemeColor::PromptGold, "prompt-gold", "桌面标题块", "交互"),
    (ThemeColor::Success, "success", "成功与完成", "状态"),
    (ThemeColor::Warning, "warning", "提醒", "状态"),
    (ThemeColor::Lavender, "lavender", "编辑操作", "状态"),
    (ThemeColor::Danger, "danger", "错误与删除", "状态"),
];

pub fn preset_key(preset: ThemePreset) -> &'static str {
    PRESETS
        .iter()
        .find(|(kind, _, _, _)| *kind == preset)
        .expect("every preset is listed")
        .1
}

pub fn parse_preset(key: &str) -> Option<ThemePreset> {
    PRESETS
        .iter()
        .find(|(_, id, _, _)| *id == key)
        .map(|entry| entry.0)
}

pub fn parse_role(key: &str) -> Option<ThemeColor> {
    COLORS
        .iter()
        .find(|(_, id, _, _)| *id == key)
        .map(|entry| entry.0)
}

pub fn rgb(color: Color) -> u32 {
    (u32::from(color.red()) << 16) | (u32::from(color.green()) << 8) | u32::from(color.blue())
}

fn color(rgb: u32) -> Color {
    Color::from_rgb_u8((rgb >> 16) as u8, (rgb >> 8) as u8, rgb as u8)
}

pub fn hex(value: Color) -> String {
    format!("#{:06X}", rgb(value))
}

pub fn contrast(first: Color, second: Color) -> f32 {
    let luminance = |swatch: Color| {
        let linear = |part: u8| {
            let value = f32::from(part) / 255.0;
            if value <= 0.04045 {
                value / 12.92
            } else {
                ((value + 0.055) / 1.055).powf(2.4)
            }
        };
        0.2126 * linear(swatch.red())
            + 0.7152 * linear(swatch.green())
            + 0.0722 * linear(swatch.blue())
            + 0.05
    };
    let first = luminance(first);
    let second = luminance(second);
    first.max(second) / first.min(second)
}

pub fn parse_hex(value: &str) -> ParsedColor {
    let value = value.trim();
    let value = value.strip_prefix('#').unwrap_or(value);
    if value.len() == 6
        && value.bytes().all(|byte| byte.is_ascii_hexdigit())
        && let Ok(rgb) = u32::from_str_radix(value, 16)
    {
        return ParsedColor {
            valid: true,
            swatch: color(rgb),
        };
    }
    ParsedColor::default()
}

pub fn palette(appearance: &Appearance) -> ThemePaletteView {
    let resolve = |role| color(appearance.color(appearance.active, role));
    ThemePaletteView {
        background: resolve(ThemeColor::Desktop),
        pane: resolve(ThemeColor::Pane),
        panel: resolve(ThemeColor::Panel),
        surface: resolve(ThemeColor::Surface),
        grid_tile: resolve(ThemeColor::GridTile),
        reference: resolve(ThemeColor::Reference),
        control: resolve(ThemeColor::Control),
        accent_ink: resolve(ThemeColor::Field),
        divider: resolve(ThemeColor::Divider),
        text: resolve(ThemeColor::Text),
        subtle: resolve(ThemeColor::Subtle),
        dimmed: resolve(ThemeColor::Dimmed),
        on_accent: resolve(ThemeColor::OnAccent),
        prompt_text: resolve(ThemeColor::PromptText),
        accent: resolve(ThemeColor::Accent),
        accent_hover: resolve(ThemeColor::AccentHover),
        accent_pressed: resolve(ThemeColor::AccentPressed),
        hover: resolve(ThemeColor::Hover),
        pressed: resolve(ThemeColor::Pressed),
        prompt_gold: resolve(ThemeColor::PromptGold),
        success: resolve(ThemeColor::Success),
        warning: resolve(ThemeColor::Warning),
        lavender: resolve(ThemeColor::Lavender),
        danger: resolve(ThemeColor::Danger),
    }
}

pub fn presets(appearance: &Appearance) -> ModelRc<ThemePresetView> {
    model(
        PRESETS
            .iter()
            .map(|&(preset, key, label, description)| {
                let resolve = |role| color(appearance.color(preset, role));
                ThemePresetView {
                    key: key.into(),
                    label: label.into(),
                    description: description.into(),
                    background: resolve(ThemeColor::Pane),
                    surface: resolve(ThemeColor::GridTile),
                    accent: resolve(ThemeColor::Accent),
                    gold: resolve(ThemeColor::PromptGold),
                    customized: appearance.is_customized(preset),
                }
            })
            .collect(),
    )
}

pub fn groups(appearance: &Appearance) -> ModelRc<ThemeGroupView> {
    model(
        ["区域", "文字", "交互", "状态"]
            .into_iter()
            .map(|group| ThemeGroupView {
                label: group.into(),
                roles: roles(appearance, group),
            })
            .collect(),
    )
}

fn roles(appearance: &Appearance, group: &str) -> ModelRc<ThemeColorView> {
    model(
        COLORS
            .iter()
            .filter(|(_, _, _, category)| *category == group)
            .map(|&(role, key, label, _)| {
                let (comparison, use_as_text, contrast_target) = color_usage(role);
                ThemeColorView {
                    key: key.into(),
                    label: label.into(),
                    swatch: color(appearance.color(appearance.active, role)),
                    original: color(appearance.active.default_color(role)),
                    comparison: color(appearance.color(appearance.active, comparison)),
                    use_as_text,
                    contrast_target,
                }
            })
            .collect(),
    )
}

fn color_usage(role: ThemeColor) -> (ThemeColor, bool, f32) {
    use ThemeColor::*;
    match role {
        OnAccent => (Accent, true, 4.5),
        PromptText => (PromptGold, true, 4.5),
        Text | Subtle | Success | Warning | Lavender | Danger => (Panel, true, 4.5),
        Dimmed => (Panel, true, 0.0),
        Accent | AccentHover | AccentPressed => (OnAccent, false, 4.5),
        PromptGold => (PromptText, false, 4.5),
        Divider => (Panel, true, 0.0),
        _ => (Text, false, 4.5),
    }
}
