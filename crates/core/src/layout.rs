use crate::{
    DomainError, ImagePresentation, Partition, PartitionContent, PartitionKind, PartitionMode,
    PartitionSplit, Workspace,
};

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum SplitDirection {
    Left,
    Right,
    Above,
    Below,
}

#[derive(Debug, PartialEq)]
pub enum LayoutEdit {
    SetMode(PartitionMode),
    EnsureDisplay {
        display_id: String,
    },
    Split {
        partition_id: String,
        direction: SplitDirection,
        kind: PartitionKind,
    },
    SetPartition {
        partition_id: String,
        name: Option<String>,
        kind: PartitionKind,
        source: PartitionContent,
        image_path: Option<String>,
        image_presentation: ImagePresentation,
    },
    SetRatio {
        split_id: String,
        ratio: f64,
    },
    Remove {
        partition_id: String,
    },
}

impl Workspace {
    pub(crate) fn edit_layout(&mut self, edit: LayoutEdit) -> Result<bool, DomainError> {
        match edit {
            LayoutEdit::SetMode(mode) => {
                let changed = self.preferences.partition_mode != mode;
                self.preferences.partition_mode = mode;
                Ok(changed)
            }
            LayoutEdit::EnsureDisplay { display_id } => self.ensure_display(display_id),
            LayoutEdit::Split {
                partition_id,
                direction,
                kind,
            } => self.split_partition(&partition_id, direction, kind),
            LayoutEdit::SetPartition {
                partition_id,
                name,
                kind,
                source,
                image_path,
                image_presentation,
            } => self.set_partition(
                &partition_id,
                name,
                kind,
                source,
                image_path,
                image_presentation,
            ),
            LayoutEdit::SetRatio { split_id, ratio } => self.set_split_ratio(&split_id, ratio),
            LayoutEdit::Remove { partition_id } => self.remove_partition(&partition_id),
        }
    }

    fn ensure_display(&mut self, display_id: String) -> Result<bool, DomainError> {
        if display_id.trim().is_empty() {
            return Err(DomainError::InvalidDisplay);
        }
        if self
            .layouts
            .keys()
            .any(|id| id.eq_ignore_ascii_case(&display_id))
        {
            return Ok(false);
        }
        let partition = self
            .layouts
            .remove("")
            .unwrap_or_else(|| Partition::new(PartitionKind::Notes));
        self.layouts.insert(display_id, partition);
        Ok(true)
    }

    fn split_partition(
        &mut self,
        partition_id: &str,
        direction: SplitDirection,
        kind: PartitionKind,
    ) -> Result<bool, DomainError> {
        let target = self
            .partition_mut(partition_id)
            .ok_or(DomainError::UnknownPartition)?;
        let old = std::mem::replace(target, Partition::new(PartitionKind::Notes));
        let new = Partition::new(kind);
        let (first, second) = if matches!(direction, SplitDirection::Left | SplitDirection::Above) {
            (new, old)
        } else {
            (old, new)
        };
        target.split = Some(PartitionSplit {
            side_by_side: matches!(direction, SplitDirection::Left | SplitDirection::Right),
            ratio: 0.5,
            first: Box::new(first),
            second: Box::new(second),
        });
        Ok(true)
    }

    fn set_partition(
        &mut self,
        id: &str,
        name: Option<String>,
        kind: PartitionKind,
        source: PartitionContent,
        image_path: Option<String>,
        image_presentation: ImagePresentation,
    ) -> Result<bool, DomainError> {
        if !image_presentation.is_valid() {
            return Err(DomainError::InvalidImagePresentation);
        }
        let name = optional_trimmed(name);
        if name
            .as_deref()
            .is_some_and(|name| name.contains(['\r', '\n']))
        {
            return Err(DomainError::InvalidPartitionName);
        }
        let current = self.partition(id).ok_or(DomainError::UnknownPartition)?;
        let next_main = if current.kind.owns_entries()
            && !kind.owns_entries()
            && self.main_partition_id == id
        {
            Some(
                self.partitions()
                    .find(|pane| pane.id != id && pane.kind.owns_entries())
                    .ok_or(DomainError::LastNotesPartition)?
                    .id
                    .clone(),
            )
        } else {
            None
        };
        let image_path = optional_trimmed(image_path);
        let target = self
            .partition_mut(id)
            .ok_or(DomainError::UnknownPartition)?;
        let changed = target.name != name
            || target.kind != kind
            || target.source != source
            || target.image_path != image_path
            || target.image_presentation != image_presentation;
        target.name = name;
        target.kind = kind;
        target.source = source;
        target.image_path = image_path;
        target.image_presentation = image_presentation;
        if let Some(main) = next_main {
            self.main_partition_id = main;
        }
        Ok(changed)
    }

    fn set_split_ratio(&mut self, id: &str, ratio: f64) -> Result<bool, DomainError> {
        if !ratio.is_finite() || !(0.0..=1.0).contains(&ratio) {
            return Err(DomainError::InvalidSplit);
        }
        let split = self
            .layouts
            .values_mut()
            .find_map(|node| find_split_mut(node, id))
            .ok_or(DomainError::InvalidSplit)?;
        let changed = split.ratio != ratio;
        split.ratio = ratio;
        Ok(changed)
    }

    fn remove_partition(&mut self, id: &str) -> Result<bool, DomainError> {
        self.partition(id).ok_or(DomainError::UnknownPartition)?;
        let next_main = if self.main_partition_id == id {
            Some(
                self.partitions()
                    .find(|pane| pane.id != id && pane.kind.owns_entries())
                    .ok_or(DomainError::LastNotesPartition)?
                    .id
                    .clone(),
            )
        } else {
            None
        };
        self.layouts.retain(|_, node| node.id != id);
        for node in self.layouts.values_mut() {
            if remove_leaf(node, id) {
                break;
            }
        }
        self.memos
            .retain(|memo| !memo.is_grid_spacer() || memo.partition_id.as_deref() != Some(id));
        if let Some(main) = next_main {
            self.main_partition_id = main;
        }
        Ok(true)
    }
}

fn optional_trimmed(value: Option<String>) -> Option<String> {
    let value = value.as_deref()?.trim();
    (!value.is_empty()).then(|| value.to_owned())
}

fn find_split_mut<'a>(node: &'a mut Partition, id: &str) -> Option<&'a mut PartitionSplit> {
    let split = node.split.as_mut()?;
    if node.id == id {
        return Some(split);
    }
    find_split_mut(&mut split.first, id).or_else(|| find_split_mut(&mut split.second, id))
}

fn remove_leaf(node: &mut Partition, id: &str) -> bool {
    let Some(split) = &node.split else {
        return false;
    };
    if split.first.id == id || split.second.id == id {
        let split = node.split.take().expect("checked for a split");
        *node = if split.first.id == id {
            *split.second
        } else {
            *split.first
        };
        return true;
    }
    let split = node.split.as_mut().expect("checked for a split");
    remove_leaf(&mut split.first, id) || remove_leaf(&mut split.second, id)
}
