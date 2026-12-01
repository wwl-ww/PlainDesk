use plaindesk_core::{GridIcon, GridTile};
use plaindesk_ui::{EntryView, GridCell, GridIconView, GridRow};
use slint::{Model, ModelRc};

use super::model;

const ICONS: [(GridIcon, &str, &str); 12] = [
    (GridIcon::Note, "note", "便签"),
    (GridIcon::Star, "star", "星标"),
    (GridIcon::Folder, "folder", "文件夹"),
    (GridIcon::Link, "link", "链接"),
    (GridIcon::Window, "window", "应用"),
    (GridIcon::Task, "checkbox-checked", "待办"),
    (GridIcon::Bulb, "bulb", "灵感"),
    (GridIcon::Terminal, "terminal", "终端"),
    (GridIcon::Image, "image", "图片"),
    (GridIcon::Calendar, "calendar", "日历"),
    (GridIcon::Clock, "clock", "时钟"),
    (GridIcon::Music, "music", "音乐"),
];

pub fn grid_icons() -> ModelRc<GridIconView> {
    model(
        ICONS
            .iter()
            .map(|&(_, key, label)| GridIconView {
                key: key.into(),
                label: label.into(),
            })
            .collect(),
    )
}

pub(super) fn icon_key(icon: GridIcon) -> &'static str {
    ICONS
        .iter()
        .find(|(candidate, _, _)| *candidate == icon)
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
            .find(|(_, id, _)| *id == key)
            .map(|(icon, _, _)| Some(GridTile::Short(*icon)))
            .ok_or("请选择栅格图标。"),
    }
}

pub fn pack_grid(entries: ModelRc<EntryView>, columns: i32) -> ModelRc<GridRow> {
    let columns = columns.max(1);
    let mut rows = Vec::new();
    let mut cells = Vec::new();
    let mut column = 0;
    for (index, entry) in entries.iter().enumerate() {
        let span = if entry.grid_icon.is_empty() {
            columns.min(3)
        } else {
            1
        };
        if column + span > columns {
            rows.push(GridRow {
                cells: model(std::mem::take(&mut cells)),
            });
            column = 0;
        }
        cells.push(GridCell {
            entry,
            index: index as i32,
            column,
            span,
        });
        column += span;
    }
    if !cells.is_empty() {
        rows.push(GridRow {
            cells: model(cells),
        });
    }
    model(rows)
}

#[cfg(test)]
mod tests {
    use super::*;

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
            pack_grid(entries.clone(), columns)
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
