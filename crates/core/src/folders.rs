use std::collections::{HashMap, HashSet};

use crate::{Memo, MemoKind, Workspace, workspace::contains_lowercase};

#[derive(Debug, PartialEq, Eq)]
pub struct FolderRow<'a> {
    pub memo: &'a Memo,
    pub is_member: bool,
    pub expanded: bool,
    pub caption: Option<&'a str>,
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
    let entry_index: HashMap<&str, &Memo> = entries
        .iter()
        .filter(|memo| memo.kind != MemoKind::Folder)
        .map(|memo| (memo.id.as_str(), *memo))
        .collect();
    let mut assigned = HashSet::new();
    let folders: HashMap<&str, Vec<&Memo>> = entries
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
