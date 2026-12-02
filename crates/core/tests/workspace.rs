use plaindesk_core::{
    Application, Command, DomainError, Effect, LayoutEdit, Memo, MemoKind, MemoPosition,
    PartitionKind, PartitionMode, Preferences, ScriptShell, SplitDirection, Workspace,
};

#[test]
fn branches_isolate_entries_and_keep_default_memos_visible_when_reselected() {
    let mut workspace = Workspace {
        partitions_enabled: true,
        ..Workspace::default()
    };
    let pane = workspace.main_partition_id.clone();
    workspace
        .memos
        .push(Memo::new("常用路径\r\nC:\\Projects".into()));
    let mut app = Application::new(workspace);

    app.dispatch(Command::CreateBranch {
        partition_id: pane.clone(),
        name: " 发布  ".into(),
    })
    .unwrap();
    let branch = app
        .workspace()
        .partition(&pane)
        .unwrap()
        .active_branch_id
        .clone();
    assert!(
        app.workspace()
            .entries_for(app.workspace().partition(&pane).unwrap(), "")
            .is_empty()
    );

    app.dispatch(Command::SaveMemo {
        partition_id: pane.clone(),
        branch_id: branch.clone(),
        memo_id: None,
        title: "v1.2".into(),
        text: "cargo build\r\n复核产物".into(),
        kind: MemoKind::Memo,
        shell: ScriptShell::PowerShell,
        grid_tile: None,
        grid_placement: None,
    })
    .unwrap();
    let active = app.workspace().partition(&pane).unwrap();
    let results = app.workspace().entries_for(active, "产物");
    assert_eq!(results.len(), 1);
    let id = results[0].id.clone();
    let result = app.dispatch(Command::InteractMemo { memo_id: id }).unwrap();
    assert_eq!(
        result.effect,
        Some(Effect::CopyText("cargo build\r\n复核产物".into()))
    );
    assert!(!result.changed);
    assert_eq!(result.revision, 2);

    let change = app
        .dispatch(Command::SwitchBranch {
            partition_id: pane.clone(),
            branch_id: None,
        })
        .unwrap();
    assert_eq!(change.revision, 3);
    let active = app.workspace().partition(&pane).unwrap();
    assert_eq!(
        app.workspace().entries_for(active, "c:\\projects")[0].preview(),
        "常用路径"
    );
    assert_eq!(
        app.dispatch(Command::CreateBranch {
            partition_id: pane,
            name: "MAIN".into()
        }),
        Err(DomainError::DuplicateBranchName),
    );
    assert_eq!(app.revision(), 3);
}

#[test]
fn split_keeps_ownership_and_removal_leaves_entries_in_the_main_partition() {
    let mut app = Application::new(Workspace::default());
    let main = app.workspace().main_partition_id.clone();
    app.dispatch(Command::EditLayout(LayoutEdit::EnsureDisplay {
        display_id: "DisplayA".into(),
    }))
    .unwrap();
    assert_eq!(app.workspace().layouts["DisplayA"].id, main);
    app.dispatch(Command::EditLayout(LayoutEdit::Split {
        partition_id: main.clone(),
        direction: SplitDirection::Below,
        kind: PartitionKind::Notes,
    }))
    .unwrap();
    let tree = &app.workspace().layouts["DisplayA"];
    let new_id = tree.split.as_ref().unwrap().second.id.clone();
    assert!(!tree.split.as_ref().unwrap().side_by_side);
    app.dispatch(Command::EditLayout(LayoutEdit::SetMode(
        PartitionMode::Enabled,
    )))
    .unwrap();
    app.dispatch(Command::SaveMemo {
        partition_id: new_id.clone(),
        branch_id: None,
        memo_id: None,
        title: String::new(),
        text: "保留我".into(),
        kind: MemoKind::Memo,
        shell: ScriptShell::PowerShell,
        grid_tile: None,
        grid_placement: None,
    })
    .unwrap();
    app.dispatch(Command::EditLayout(LayoutEdit::Remove {
        partition_id: new_id,
    }))
    .unwrap();
    let pane = app.workspace().partition(&main).unwrap();
    assert_eq!(app.workspace().entries_for(pane, "")[0].text, "保留我");
    assert_eq!(
        app.dispatch(Command::EditLayout(LayoutEdit::Remove {
            partition_id: main
        })),
        Err(DomainError::LastNotesPartition),
    );
}

#[test]
fn script_confirmation_requires_identical_body() {
    let mut workspace = Workspace::default();
    let mut script = Memo::new("echo test".into());
    script.kind = MemoKind::Script;
    script.shell = ScriptShell::Cmd;
    script.script_needs_review = true;
    let id = script.id.clone();
    workspace.memos.push(script);
    let mut app = Application::new(workspace);
    let action = app
        .dispatch(Command::InteractMemo {
            memo_id: id.clone(),
        })
        .unwrap();
    assert_eq!(
        action.effect,
        Some(Effect::ReviewScript {
            memo_id: id.clone()
        })
    );
    assert_eq!(
        app.dispatch(Command::RunConfirmedScript {
            memo_id: id.clone(),
            expected_text: "stale".into(),
            expected_shell: ScriptShell::Cmd,
        }),
        Err(DomainError::ScriptChanged),
    );
    let action = app
        .dispatch(Command::RunConfirmedScript {
            memo_id: id.clone(),
            expected_text: "echo test".into(),
            expected_shell: ScriptShell::Cmd,
        })
        .unwrap();
    assert_eq!(
        action.effect,
        Some(Effect::RunScript {
            text: "echo test".into(),
            shell: ScriptShell::Cmd
        })
    );
    assert_eq!(action.revision, 1);
    assert!(!app.workspace().memo(&id).unwrap().script_needs_review);
}

#[test]
fn folder_views_keep_order_and_filter_hidden_members() {
    let first = Memo::new("收件箱\nFirst line".into());
    let second = Memo::new("第二条".into());
    let mut folder = Memo::new(format!("{}\r\n{}\r\n{}", second.id, first.id, first.id));
    folder.kind = MemoKind::Folder;
    let folder_id = folder.id.clone();
    let first_id = first.id.clone();
    let workspace = Workspace {
        memos: vec![first, folder, second],
        ..Workspace::default()
    };
    let mut app = Application::new(workspace);

    let workspace = app.workspace();
    let rows = workspace.folder_rows(workspace.entries_without_partitions(""), false, "");
    assert_eq!(rows.len(), 1);
    assert_eq!(rows[0].memo.id, folder_id);
    assert_eq!(rows[0].caption, Some("第二条"));
    let results = workspace.folder_rows(
        workspace.entries_without_partitions(""),
        false,
        "first line",
    );
    assert_eq!(results[0].memo.id, first_id);
    assert!(!results[0].is_member);

    app.dispatch(Command::ToggleFolder {
        memo_id: folder_id.clone(),
        reference: false,
    })
    .unwrap();
    app.dispatch(Command::SetFavorite {
        memo_id: folder_id.clone(),
        favorite: true,
    })
    .unwrap();
    app.dispatch(Command::UpdatePreferences(Preferences {
        text_size: 210,
        ..Preferences::default()
    }))
    .unwrap();
    let workspace = app.workspace();
    assert_eq!(workspace.preferences.text_size, 180);
    assert_eq!(workspace.preferences.favorites[0], folder_id);
    let rows = workspace.folder_rows(workspace.entries_without_partitions(""), false, "");
    assert!(rows[0].expanded);
    assert_eq!(rows.len(), 3);
    assert_eq!(rows[2].memo.id, first_id);
    assert!(rows[2].is_member);
    assert_eq!(
        workspace
            .folder_rows(workspace.entries_without_partitions(""), true, "")
            .len(),
        1
    );
}

#[test]
fn reordering_only_uses_visible_top_level_entries() {
    let first = Memo::new("first".into());
    let second = Memo::new("second".into());
    let member = Memo::new("folder member".into());
    let mut folder = Memo::new(member.id.clone());
    folder.kind = MemoKind::Folder;
    let folder_id = folder.id.clone();
    let member_id = member.id.clone();
    let workspace = Workspace {
        memos: vec![first, second, folder, member],
        ..Workspace::default()
    };
    let mut app = Application::new(workspace);
    let result = app
        .dispatch(Command::MoveMemo {
            memo_id: member_id,
            position: MemoPosition::First,
        })
        .unwrap();
    assert!(!result.changed);
    app.dispatch(Command::MoveMemo {
        memo_id: folder_id.clone(),
        position: MemoPosition::First,
    })
    .unwrap();
    let workspace = app.workspace();
    let rows = workspace.folder_rows(workspace.entries_without_partitions(""), false, "");
    assert_eq!(rows[0].memo.id, folder_id);
    assert_eq!(rows[1].memo.text, "first");
    assert_eq!(rows[2].memo.text, "second");
}
