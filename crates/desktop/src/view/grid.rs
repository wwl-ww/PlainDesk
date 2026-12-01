use plaindesk_core::{GridIcon, GridTile};
use plaindesk_ui::{EntryView, GridCell, GridIconView, GridRow};
use slint::{Model, ModelRc, SharedString};
use std::collections::HashMap;

use super::model;

const ICONS: &[(GridIcon, &str, &str, &str)] = &[
    (GridIcon::Note, "note", "便签", "常用"),
    (GridIcon::Star, "star", "星标", "常用"),
    (GridIcon::Folder, "folder", "文件夹", "常用"),
    (GridIcon::Link, "link", "链接", "常用"),
    (GridIcon::Window, "window", "应用", "工具"),
    (GridIcon::Task, "checkbox-checked", "待办", "工作"),
    (GridIcon::Bulb, "bulb", "灵感", "工作"),
    (GridIcon::Terminal, "terminal", "终端", "工具"),
    (GridIcon::Image, "image", "图片", "媒体"),
    (GridIcon::Calendar, "calendar", "日历", "工作"),
    (GridIcon::Clock, "clock", "时钟", "常用"),
    (GridIcon::Music, "music", "音乐", "媒体"),
    (GridIcon::Home, "home", "主页", "常用"),
    (GridIcon::Bookmark, "bookmark", "书签", "常用"),
    (GridIcon::Pin, "pin", "图钉", "常用"),
    (GridIcon::Heart, "heart", "喜欢", "常用"),
    (GridIcon::Mail, "mail", "邮件", "工作"),
    (GridIcon::Briefcase, "briefcase", "工作", "工作"),
    (GridIcon::Book, "book", "阅读", "工作"),
    (GridIcon::Chat, "chat", "对话", "工作"),
    (GridIcon::Chart, "chart", "图表", "工作"),
    (GridIcon::Flag, "flag", "旗标", "工作"),
    (GridIcon::Camera, "camera", "相机", "媒体"),
    (GridIcon::Play, "play", "播放", "媒体"),
    (GridIcon::Microphone, "microphone", "录音", "媒体"),
    (GridIcon::Headphones, "headphones", "耳机", "媒体"),
    (GridIcon::Sun, "sun", "太阳", "生活"),
    (GridIcon::Moon, "moon", "月亮", "生活"),
    (GridIcon::Cloud, "cloud", "天气", "生活"),
    (GridIcon::Coffee, "coffee", "咖啡", "生活"),
    (GridIcon::Location, "location", "位置", "生活"),
    (GridIcon::Gift, "gift", "礼物", "生活"),
    (GridIcon::Code, "code", "代码", "工具"),
    (GridIcon::Download, "download", "下载", "工具"),
    (GridIcon::Lock, "lock", "锁定", "工具"),
    (GridIcon::Globe, "globe", "网络", "工具"),
];

pub fn grid_icons(query: &str, group: &str) -> ModelRc<GridIconView> {
    let query = query.trim().to_ascii_lowercase();
    model(
        ICONS
            .iter()
            .filter(|(_, key, label, category)| {
                (group.is_empty() || *category == group)
                    && (key.contains(&query) || label.contains(&query) || category.contains(&query))
            })
            .map(|&(_, key, label, _)| GridIconView {
                key: key.into(),
                label: label.into(),
            })
            .collect(),
    )
}

pub fn grid_icon_label(key: &str) -> &'static str {
    ICONS
        .iter()
        .find(|(_, id, _, _)| *id == key)
        .map_or("", |entry| entry.2)
}

pub(super) fn icon_key(icon: GridIcon) -> &'static str {
    if icon == GridIcon::Blank {
        return "blank";
    }
    ICONS
        .iter()
        .find(|(candidate, _, _, _)| *candidate == icon)
        .expect("every stored grid icon has a preset")
        .1
}

pub(super) fn label(text: &str) -> &str {
    let end = text
        .char_indices()
        .nth(4)
        .map_or(text.len(), |(index, _)| index);
    &text[..end]
}

pub fn parse_grid_tile(key: &str) -> Result<Option<GridTile>, &'static str> {
    match key {
        "" => Ok(None),
        "long" => Ok(Some(GridTile::Long)),
        key => ICONS
            .iter()
            .find(|(_, id, _, _)| *id == key)
            .map(|(icon, _, _, _)| Some(GridTile::Short(*icon)))
            .ok_or("请选择栅格图标。"),
    }
}

pub fn pack_grid(
    entries: ModelRc<EntryView>,
    manual_rows: ModelRc<SharedString>,
    columns: i32,
) -> ModelRc<GridRow> {
    let columns = columns.max(1);
    let mut packed = Vec::new();
    let entries = entries
        .iter()
        .enumerate()
        .map(|(index, entry)| (index as i32, entry));
    if manual_rows.row_count() == 0 {
        if entries.len() != 0 {
            pack_row(&mut packed, entries, &SharedString::default(), columns);
        }
        return model(packed);
    }

    let ids: Vec<_> = manual_rows.iter().collect();
    let positions: HashMap<_, _> = ids
        .iter()
        .enumerate()
        .map(|(index, id)| (id, index + 1))
        .collect();
    let mut groups = vec![Vec::new(); ids.len() + 1];
    let mut group = 0;
    for (index, entry) in entries {
        if !entry.folder_member {
            group = positions.get(&entry.grid_row_id).copied().unwrap_or(0);
        }
        groups[group].push((index, entry));
    }

    for (entries, id) in groups
        .into_iter()
        .zip(std::iter::once(SharedString::default()).chain(ids))
    {
        if !entries.is_empty() || !id.is_empty() {
            pack_row(&mut packed, entries, &id, columns);
        }
    }
    model(packed)
}

fn pack_row(
    rows: &mut Vec<GridRow>,
    entries: impl IntoIterator<Item = (i32, EntryView)>,
    id: &SharedString,
    columns: i32,
) {
    let mut cells = Vec::new();
    let mut column = 0;
    let mut anchor = SharedString::default();
    for (index, entry) in entries {
        let span = if entry.grid_icon.is_empty() {
            columns.min(3)
        } else {
            1
        };
        if column + span > columns {
            rows.push(row(id, &anchor, std::mem::take(&mut cells)));
            column = 0;
        }
        if !entry.folder_member {
            anchor = entry.id.clone();
        }
        cells.push(GridCell {
            entry,
            index,
            column,
            span,
        });
        column += span;
    }
    rows.push(row(id, &anchor, cells));
}

fn row(id: &SharedString, anchor: &SharedString, cells: Vec<GridCell>) -> GridRow {
    GridRow {
        id: id.clone(),
        last_entry: anchor.clone(),
        cells: model(cells),
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn manual_rows_keep_empty_lines_and_wrap_with_action_anchors() {
        let entries = model(
            [
                ("old", "", "note"),
                ("icon", "manual", "star"),
                ("gap", "manual", "blank"),
            ]
            .into_iter()
            .map(|(id, grid_row_id, grid_icon)| EntryView {
                id: id.into(),
                grid_row_id: grid_row_id.into(),
                grid_icon: grid_icon.into(),
                ..Default::default()
            })
            .collect(),
        );
        let manual = model(vec!["empty".into(), "manual".into()]);
        let wide: Vec<_> = pack_grid(entries.clone(), manual.clone(), 4)
            .iter()
            .collect();
        assert_eq!(wide.len(), 3);
        assert_eq!(wide[0].last_entry, "old");
        assert_eq!(wide[1].id, "empty");
        assert_eq!(wide[1].cells.row_count(), 0);
        assert_eq!(wide[2].last_entry, "gap");
        assert_eq!(wide[2].cells.row_data(1).unwrap().span, 1);
        let thin: Vec<_> = pack_grid(entries, manual, 1).iter().collect();
        assert_eq!(thin.len(), 4);
        assert_eq!(thin[2].id, "manual");
        assert_eq!(thin[2].last_entry, "icon");
        assert_eq!(thin[3].id, "manual");
        assert_eq!(thin[3].last_entry, "gap");
    }

    #[test]
    fn mixed_grid_wraps_in_entry_order_and_fits_narrow_partitions() {
        let entries = model(
            ["note", "", "star", "", "clock"]
                .into_iter()
                .map(|icon| EntryView {
                    grid_icon: icon.into(),
                    ..Default::default()
                })
                .collect(),
        );
        let packed = |columns| {
            pack_grid(entries.clone(), ModelRc::default(), columns)
                .iter()
                .map(|row| {
                    row.cells
                        .iter()
                        .map(|cell| (cell.index, cell.column, cell.span))
                        .collect::<Vec<_>>()
                })
                .collect::<Vec<_>>()
        };
        assert_eq!(
            packed(5),
            [
                vec![(0, 0, 1), (1, 1, 3), (2, 4, 1)],
                vec![(3, 0, 3), (4, 3, 1)]
            ]
        );
        assert_eq!(
            packed(2),
            [
                vec![(0, 0, 1)],
                vec![(1, 0, 2)],
                vec![(2, 0, 1)],
                vec![(3, 0, 2)],
                vec![(4, 0, 1)]
            ]
        );
        assert_eq!(
            packed(1),
            (0..5).map(|index| vec![(index, 0, 1)]).collect::<Vec<_>>()
        );
    }
}
