use crate::{MemoKind, Partition, Workspace};
use std::collections::HashSet;
use uuid::Uuid;

impl Workspace {
    pub fn validate(&self) -> Result<(), String> {
        let mut layout_ids = HashSet::new();
        let mut display_ids = HashSet::new();
        let mut note_panes = HashSet::new();
        for (display, root) in &self.layouts {
            if !display_ids.insert(display.to_lowercase()) {
                return Err(format!("重复的显示器 ID {display}。"));
            }
            validate_tree(root, &mut layout_ids, &mut note_panes)?;
        }
        if !note_panes.contains(self.main_partition_id.as_str()) {
            return Err(format!(
                "主分区 {} 不存在或类型无效。",
                self.main_partition_id
            ));
        }

        let mut memo_ids = HashSet::new();
        for memo in &self.memos {
            if !valid_id(&memo.id) || !memo_ids.insert(&memo.id) {
                return Err(format!("备忘 ID 无效或重复 {}。", memo.id));
            }
            for id in [
                memo.partition_id.as_deref(),
                memo.branch_id.as_deref(),
                memo.grid_row.as_deref(),
            ]
            .into_iter()
            .flatten()
            {
                if !valid_id(id) {
                    return Err(format!("备忘 {} 的归属 ID 无效。", memo.id));
                }
            }
            if memo.completed && memo.kind != MemoKind::Todo {
                return Err(format!("备忘 {} 的完成状态无效。", memo.id));
            }
            if memo.is_grid_spacer() && (memo.kind != MemoKind::Memo || !memo.text.is_empty()) {
                return Err(format!("空白图标 {} 包含条目内容。", memo.id));
            }
        }
        let prefs = &self.preferences;
        if !(90..=180).contains(&prefs.text_size)
            || !(420..=1200).contains(&prefs.list_width)
            || !(2..=8).contains(&prefs.tab_width)
            || !(220..=520).contains(&prefs.reference_width)
        {
            return Err("界面设置超出允许的范围。".to_owned());
        }
        if self
            .legacy_group_panes
            .values()
            .chain(&prefs.favorites)
            .chain(&prefs.open_folders)
            .chain(&prefs.open_reference_folders)
            .any(|id| !valid_id(id))
        {
            return Err("配置包含无效的条目或分区 ID。".to_owned());
        }
        Ok(())
    }
}

fn validate_tree<'a>(
    root: &'a Partition,
    all_ids: &mut HashSet<&'a str>,
    note_panes: &mut HashSet<&'a str>,
) -> Result<(), String> {
    let mut pending = vec![root];
    while let Some(partition) = pending.pop() {
        if !valid_id(&partition.id) || !all_ids.insert(partition.id.as_str()) {
            return Err(format!("分区 ID 无效或重复 {}。", partition.id));
        }
        if !partition.image_presentation.is_valid() {
            return Err(format!("分区 {} 的图片显示设置无效。", partition.id));
        }
        if let Some(split) = &partition.split {
            if !(0.0..=1.0).contains(&split.ratio) {
                return Err(format!("分区 {} 的分割比例无效。", partition.id));
            }
            pending.extend([split.first.as_ref(), split.second.as_ref()]);
        } else if partition.kind.owns_entries() {
            note_panes.insert(partition.id.as_str());
        }
        let mut branches = HashSet::new();
        for branch in &partition.branches {
            if !valid_id(&branch.id) || !branches.insert(branch.id.as_str()) {
                return Err(format!(
                    "分区 {} 的分支 ID 无效或重复 {}。",
                    partition.id, branch.id
                ));
            }
        }
        if partition
            .active_branch_id
            .as_deref()
            .is_some_and(|id| !branches.contains(id))
        {
            return Err(format!("分区 {} 的当前分支不存在。", partition.id));
        }
        let mut rows = HashSet::new();
        for row in &partition.grid_rows {
            if !valid_id(&row.id)
                || !rows.insert(&row.id)
                || row
                    .branch_id
                    .as_deref()
                    .is_some_and(|id| !branches.contains(id))
            {
                return Err(format!("分区 {} 的栅格行 {} 无效。", partition.id, row.id));
            }
        }
    }
    Ok(())
}

fn valid_id(id: &str) -> bool {
    id.len() == 36
        && !id.bytes().any(|byte| byte.is_ascii_uppercase())
        && Uuid::parse_str(id).is_ok_and(|uuid| !uuid.is_nil())
}
