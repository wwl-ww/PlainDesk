use std::collections::{HashMap, HashSet};

use crate::{Memo, MemoKind, Workspace, workspace::contains_lowercase};

#[derive(Debug, PartialEq, Eq)]
pub struct FolderRow<'a> {
    pub memo: &'a Memo,
    pub is_member: bool,
    pub expanded: bool,
    pub caption: Option<&'a str>,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct EntryLocation<'a> {
    pub partition_id: &'a str,
    pub branch_id: Option<&'a str>,
    pub folder_id: Option<&'a str>,
}

impl<'a> FolderRow<'a> {
    fn new(memo: &'a Memo, is_member: bool) -> Self {
        Self {
            memo,
            is_member,
            expanded: false,
            caption: None,
        }
    }
}

impl Workspace {
    /// Resolves the owning branch and folder in workspace order, including legacy entries.
    pub fn entry_locations(&self) -> Vec<EntryLocation<'_>> {
        let partitions: HashMap<_, _> = self
            .partitions()
            .filter(|partition| partition.kind.owns_entries())
            .map(|partition| (partition.id.as_str(), partition))
            .collect();
        let main_partition = partitions.get(self.main_partition_id.as_str()).copied();
        let mut folder_scopes = HashMap::<_, Vec<_>>::new();
        let mut locations: Vec<_> = self
            .memos
            .iter()
            .map(|memo| {
                let partition = self
                    .recorded_owner(memo)
                    .and_then(|id| partitions.get(id).copied())
                    .or(main_partition);
                let partition_id =
                    partition.map_or(self.main_partition_id.as_str(), |pane| pane.id.as_str());
                let branch_id = partition.and_then(|pane| self.branch_of(memo, pane));
                let folder_id = (memo.kind == MemoKind::Folder).then_some(memo.id.as_str());
                if folder_id.is_some() {
                    folder_scopes.entry((partition_id, branch_id)).or_default();
                }
                EntryLocation {
                    partition_id,
                    branch_id,
                    folder_id,
                }
            })
            .collect();
        if folder_scopes.is_empty() {
            return locations;
        }
        for (memo, location) in self.memos.iter().zip(&locations) {
            if let Some(entries) =
                folder_scopes.get_mut(&(location.partition_id, location.branch_id))
            {
                entries.push(memo);
            }
        }
        let folders: HashMap<_, _> = folder_scopes
            .values()
            .flat_map(|entries| folder_members(entries))
            .flat_map(|(folder, members)| {
                members
                    .into_iter()
                    .map(move |memo| (memo.id.as_str(), folder))
            })
            .collect();
        for (location, memo) in locations.iter_mut().zip(&self.memos) {
            location.folder_id = location
                .folder_id
                .or_else(|| folders.get(memo.id.as_str()).copied());
        }
        locations
    }

    /// Projects an unfiltered partition or reference list into display order.
    pub fn folder_rows<'a>(
        &'a self,
        entries: Vec<&'a Memo>,
        reference: bool,
        query: &str,
    ) -> Vec<FolderRow<'a>> {
        let query = query.trim().to_lowercase();
        let opened = if reference {
            &self.preferences.open_reference_folders
        } else {
            &self.preferences.open_folders
        };
        rows(entries, opened, &query)
    }
}

pub(crate) fn rows<'a>(
    entries: Vec<&'a Memo>,
    opened: &[String],
    query: &str,
) -> Vec<FolderRow<'a>> {
    if !entries.iter().any(|memo| memo.kind == MemoKind::Folder) {
        return entries
            .into_iter()
            .filter(|memo| memo.matches(query))
            .map(|memo| FolderRow::new(memo, false))
            .collect();
    }
    let folders = folder_members(&entries);
    let assigned: HashSet<_> = folders
        .values()
        .flatten()
        .map(|memo| memo.id.as_str())
        .collect();
    let opened: HashSet<&str> = opened.iter().map(String::as_str).collect();
    let mut result = Vec::with_capacity(entries.len());
    for memo in entries {
        if let Some(members) = folders.get(memo.id.as_str()) {
            let caption = memo
                .title
                .as_deref()
                .filter(|title| !title.trim().is_empty())
                .or_else(|| members.first().map(|child| child.preview()))
                .unwrap_or_else(|| memo.kind.label());
            if !memo.matches(query) && !contains_lowercase(caption, query) {
                continue;
            }
            let expanded = query.is_empty() && opened.contains(memo.id.as_str());
            result.push(FolderRow {
                memo,
                is_member: false,
                expanded,
                caption: Some(caption),
            });
            if expanded {
                result.extend(members.iter().map(|child| FolderRow::new(child, true)));
            }
        } else if (query.is_empty() && !assigned.contains(memo.id.as_str()))
            || (!query.is_empty() && memo.matches(query))
        {
            result.push(FolderRow::new(memo, false));
        }
    }
    result
}

fn folder_members<'a>(entries: &[&'a Memo]) -> HashMap<&'a str, Vec<&'a Memo>> {
    let entry_index: HashMap<_, _> = entries
        .iter()
        .filter(|memo| memo.kind != MemoKind::Folder && !memo.is_grid_spacer())
        .map(|memo| (memo.id.as_str(), *memo))
        .collect();
    let mut assigned = HashSet::new();
    entries
        .iter()
        .filter(|memo| memo.kind == MemoKind::Folder)
        .map(|folder| {
            let members = folder
                .folder_member_ids()
                .filter_map(|id| entry_index.get(id.as_str()).copied())
                .filter(|child| assigned.insert(child.id.as_str()))
                .collect();
            (folder.id.as_str(), members)
        })
        .collect()
}
