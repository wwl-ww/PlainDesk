use std::fs;

use plaindesk_core::{
    Application, Branch, Command, GridIcon, GridPlacement, GridTile, LayoutEdit, Memo, MemoKind,
    PartitionKind, ScriptShell, SplitDirection, Workspace,
};
use plaindesk_storage::WorkspaceStore;
use serde_json::{Value, json};

#[test]
fn saves_grid_rows_and_spacers_without_empty_body_files() {
    let data = tempfile::tempdir().unwrap();
    let mut workspace = Workspace::default();
    let partition_id = workspace.main_partition_id.clone();
    workspace.layouts.get_mut("").unwrap().kind = PartitionKind::Grid;
    let mut app = Application::new(workspace);
    app.dispatch(Command::CreateBranch {
        partition_id: partition_id.clone(),
        name: "板面".into(),
    })
    .unwrap();
    let partition = || partition_id.clone();
    let branch_id = app
        .workspace()
        .partition(&partition_id)
        .unwrap()
        .active_branch_id
        .clone();
    let branch = || branch_id.clone();
    for _ in 0..2 {
        app.dispatch(Command::AddGridRow {
            partition_id: partition(),
            branch_id: branch(),
        })
        .unwrap();
    }
    let row_id = app.workspace().partition(&partition_id).unwrap().grid_rows[0]
        .id
        .clone();
    let save = |title: &str, after_entry| Command::SaveMemo {
        partition_id: partition(),
        branch_id: branch(),
        memo_id: None,
        title: title.into(),
        text: format!("{title}正文"),
        kind: MemoKind::Memo,
        shell: ScriptShell::PowerShell,
        grid_tile: Some(GridTile::Short(GridIcon::Star)),
        grid_placement: Some(GridPlacement {
            row_id: Some(row_id.clone()),
            after_entry,
        }),
    };
    app.dispatch(save("第一个", None)).unwrap();
    let first_id = app.workspace().memos[0].id.clone();
    app.dispatch(save("第二个", Some(first_id.clone())))
        .unwrap();
    app.dispatch(Command::InsertGridSpacer {
        partition_id: partition(),
        branch_id: branch(),
        placement: GridPlacement {
            row_id: Some(row_id.clone()),
            after_entry: Some(first_id),
        },
    })
    .unwrap();

    let store = WorkspaceStore::new(data.path().into(), None);
    store.save(app.revision(), app.workspace()).unwrap();
    let entries = app.workspace().memos.as_slice();
    assert_eq!(entries[0].preview(), "第一个");
    assert!(entries[1].is_grid_spacer());
    assert_eq!(entries[2].preview(), "第二个");
    let branch_dir = data
        .path()
        .join("partitions")
        .join(&partition_id)
        .join(branch_id.unwrap());
    assert!(!branch_dir.join(format!("{}.txt", entries[1].id)).exists());
    assert_eq!(
        fs::read_to_string(branch_dir.join(format!("{}.txt", entries[2].id))).unwrap(),
        "第二个正文"
    );
    drop(store);

    let loaded = WorkspaceStore::new(data.path().into(), None)
        .load()
        .unwrap();
    assert_eq!(loaded.workspace, *app.workspace());
    let pane = loaded.workspace.partition(&partition_id).unwrap();
    assert_eq!(pane.grid_rows.len(), 2);
    assert_eq!(loaded.workspace.entries_for(pane, "").len(), 3);
    assert_eq!(loaded.workspace.entries_for(pane, "正文").len(), 2);
}

#[test]
fn migrates_v1_into_partition_branch_and_folder_directories() {
    let data = tempfile::tempdir().unwrap();
    let mut workspace = Workspace::default();
    let pane = workspace.layouts.get_mut("").unwrap();
    let pane_id = pane.id.clone();
    let branch_id = String::from("10000000-0000-0000-0000-000000000011");
    pane.branches.push(Branch {
        id: branch_id.clone(),
        name: "文档".into(),
    });
    pane.active_branch_id = Some(branch_id.clone());
    let mut app = Application::new(workspace);
    app.dispatch(Command::EditLayout(LayoutEdit::Split {
        partition_id: pane_id.clone(),
        direction: SplitDirection::Right,
        kind: PartitionKind::Notes,
    }))
    .unwrap();
    let mut workspace = app.workspace().clone();
    let second_id = workspace
        .partitions()
        .find(|pane| pane.id != pane_id)
        .unwrap()
        .id
        .clone();

    let main = Memo::new("旧版主分支\r\n  保留空白\r\n".into());
    let mut member = Memo::new("文件夹正文\n日本語 🔖".into());
    member.partition_id = Some(pane_id.clone());
    member.branch_id = Some(branch_id.clone());
    let mut folder = Memo::new(format!("{}\r\n{}\r\n{}\r\n", member.id, main.id, member.id));
    folder.kind = MemoKind::Folder;
    folder.partition_id = Some(pane_id.clone());
    folder.branch_id = Some(branch_id.clone());
    folder.title = Some("项目资料".into());
    let mut empty = Memo::new(String::new());
    empty.kind = MemoKind::Folder;
    empty.partition_id = Some(pane_id.clone());
    empty.branch_id = Some(branch_id.clone());
    let mut other = Memo::new("第二个分区的独立正文".into());
    other.partition_id = Some(second_id.clone());
    other.branch_id = Some(branch_id.clone());
    workspace.memos = vec![
        folder.clone(),
        main.clone(),
        member.clone(),
        empty.clone(),
        other.clone(),
    ];
    workspace.preferences.favorites = vec![member.id.clone()];

    let v1 = data.path().join("workspace-v1.json");
    let source = serde_json::to_vec_pretty(
        &json!({ "format_version": 1, "revision": 17, "workspace": workspace }),
    )
    .unwrap();
    fs::write(&v1, &source).unwrap();

    let store = WorkspaceStore::new(data.path().into(), None);
    let loaded = store.load().unwrap();
    assert_eq!(loaded.revision, 17);
    assert_eq!(loaded.workspace, workspace);
    assert_eq!(fs::read(&v1).unwrap(), source);
    let partition = data.path().join("partitions").join(&pane_id);
    let branch = partition.join(&branch_id);
    assert_eq!(
        fs::read(partition.join("main").join(format!("{}.txt", main.id))).unwrap(),
        main.text.as_bytes()
    );
    assert_eq!(
        fs::read(branch.join(&folder.id).join(format!("{}.txt", member.id))).unwrap(),
        member.text.as_bytes()
    );
    assert!(branch.join(&empty.id).is_dir());
    let second_body = data
        .path()
        .join("partitions")
        .join(second_id)
        .join("main")
        .join(format!("{}.txt", other.id));
    assert_eq!(fs::read_to_string(&second_body).unwrap(), other.text);
    let index: Value =
        serde_json::from_slice(&fs::read(data.path().join("workspace-v2.json")).unwrap()).unwrap();
    assert_eq!(index["workspace"]["memos"][0]["text"], folder.text);
    assert_eq!(index["workspace"]["memos"][1]["text"], "");
    assert_eq!(index["workspace"]["memos"][2]["text"], "");

    drop(store);
    let reopened = WorkspaceStore::new(data.path().into(), None)
        .load()
        .unwrap();
    assert_eq!(reopened.workspace, workspace);
    assert_eq!(reopened.revision, 17);

    fs::remove_file(&second_body).unwrap();
    let error = WorkspaceStore::new(data.path().into(), None)
        .load()
        .unwrap_err();
    assert!(error.to_string().contains("找不到条目正文"));
    assert_eq!(fs::read(&v1).unwrap(), source);
}

#[test]
fn moves_only_affected_bodies_and_keeps_untracked_files() {
    let data = tempfile::tempdir().unwrap();
    let store = WorkspaceStore::new(data.path().into(), None);
    let mut workspace = store.load().unwrap().workspace;
    let mut member = Memo::new("文件夹中的旧正文".into());
    let neighbor = Memo::new("保持原有文件".into());
    let mut folder = Memo::new(member.id.clone());
    folder.kind = MemoKind::Folder;
    workspace.memos = vec![member.clone(), neighbor.clone(), folder.clone()];
    store.save(1, &workspace).unwrap();

    let branch = data
        .path()
        .join("partitions")
        .join(&workspace.main_partition_id)
        .join("main");
    let old = branch.join(&folder.id).join(format!("{}.txt", member.id));
    let updated = branch.join(format!("{}.txt", member.id));
    let unchanged = branch.join(format!("{}.txt", neighbor.id));
    let unchanged_modified = fs::metadata(&unchanged).unwrap().modified().unwrap();
    let untracked = branch.join(&folder.id).join("user-file.txt");
    fs::write(&untracked, b"untracked").unwrap();

    workspace.memos.pop();
    member.text = "移出文件夹并修改正文".into();
    workspace.memos[0] = member;
    store.save(2, &workspace).unwrap();
    assert!(!old.exists());
    assert_eq!(
        fs::read_to_string(updated).unwrap(),
        workspace.memos[0].text
    );
    assert_eq!(
        fs::metadata(unchanged).unwrap().modified().unwrap(),
        unchanged_modified
    );
    assert_eq!(fs::read(untracked).unwrap(), b"untracked");
    assert_eq!(store.load().unwrap().workspace, workspace);
}

#[test]
fn conflicting_external_edit_cannot_overwrite_the_disk_body() {
    let data = tempfile::tempdir().unwrap();
    let store = WorkspaceStore::new(data.path().into(), None);
    let mut workspace = store.load().unwrap().workspace;
    let memo = Memo::new("最初正文".into());
    let memo_id = memo.id.clone();
    let filename = format!("{memo_id}.txt");
    workspace.memos.push(memo);
    store.save(1, &workspace).unwrap();
    let path = data
        .path()
        .join("partitions")
        .join(&workspace.main_partition_id)
        .join("main")
        .join(filename);
    fs::write(&path, "磁盘编辑").unwrap();
    workspace.memos.last_mut().unwrap().text = "应用内编辑".into();
    assert!(
        store
            .save(2, &workspace)
            .unwrap_err()
            .to_string()
            .contains("冲突")
    );
    assert!(!data.path().join(".workspace-pending").exists());
    assert_eq!(fs::read_to_string(path).unwrap(), "磁盘编辑");

    drop(store);
    let reopened = WorkspaceStore::new(data.path().into(), None)
        .load()
        .unwrap();
    assert_eq!(reopened.revision, 1);
    assert_eq!(reopened.workspace.memo(&memo_id).unwrap().text, "磁盘编辑");
}
