use plaindesk_core::{
    Application, Command, ImageFit, ImagePresentation, LayoutEdit, Memo, MemoColor, MemoKind,
    PartitionContent, PartitionKind, PartitionMode, ScriptShell, SplitDirection, Workspace,
};
use plaindesk_storage::WorkspaceStore;
use serde_json::json;
use sha2::{Digest, Sha256};
use std::fs;
use std::path::Path;

const ROOT: &str = "10000000-0000-0000-0000-000000000001";
const PANE: &str = "10000000-0000-0000-0000-000000000002";
const VIEW: &str = "10000000-0000-0000-0000-000000000003";
const BRANCH: &str = "10000000-0000-0000-0000-000000000004";
const NOTE: &str = "10000000-0000-0000-0000-000000000005";
const SCRIPT: &str = "10000000-0000-0000-0000-000000000006";

#[test]
fn new_workspace_saves_the_starter_layout_once() {
    let data = tempfile::tempdir().unwrap();
    let store = WorkspaceStore::new(data.path().into(), None);
    let initial = store.load().unwrap();
    assert!(initial.workspace.partitions_enabled);
    assert_eq!(
        initial.workspace.layouts[""].split.as_ref().unwrap().ratio,
        0.5
    );
    let panes: Vec<_> = initial.workspace.partitions().collect();
    assert_eq!(panes.len(), 2);
    assert_eq!(panes[0].kind, PartitionKind::Notes);
    assert_eq!(panes[0].id, initial.workspace.main_partition_id);
    let notes = initial.workspace.entries_for(panes[0], "");
    assert!(
        notes
            .iter()
            .any(|memo| memo.kind == MemoKind::Link && memo.text == "https://www.baidu.com/")
    );
    assert!(notes.iter().any(|memo| memo.kind == MemoKind::Script
        && memo.shell == ScriptShell::PowerShell
        && memo.script_needs_review
        && memo.text.contains("Write-Output 'Hello, world!'")));
    assert_eq!(panes[1].kind, PartitionKind::Grid);
    assert_eq!(panes[1].grid_rows.len(), 2);
    assert_eq!(initial.workspace.entries_for(panes[1], "").len(), 2);
    drop(store);

    let store = WorkspaceStore::new(data.path().into(), None);
    let mut loaded = store.load().unwrap();
    assert_eq!(loaded.workspace, initial.workspace);
    loaded.workspace.memos.clear();
    store.save(loaded.revision + 1, &loaded.workspace).unwrap();
    drop(store);

    let store = WorkspaceStore::new(data.path().into(), None);
    assert_eq!(store.load().unwrap().workspace, loaded.workspace);
}

#[test]
fn prior_snapshots_get_default_appearance_image_and_partition_options() {
    let data = tempfile::tempdir().unwrap();
    let snapshot = data.path().join("workspace-v1.json");
    let mut prior =
        json!({ "format_version": 1, "revision": 0, "workspace": Workspace::default() });
    prior["workspace"]["layouts"][""]
        .as_object_mut()
        .unwrap()
        .remove("image_presentation");
    let preferences = prior["workspace"]["preferences"].as_object_mut().unwrap();
    preferences.remove("appearance");
    preferences.remove("partition_mode");
    json_file(&snapshot, prior);

    let image_id;
    let presentation = ImagePresentation {
        fit: ImageFit::Cover,
        zoom_percent: 175,
        crop_x: -38,
        crop_y: 24,
    };
    {
        let store = WorkspaceStore::new(data.path().into(), None);
        let loaded = store.load().unwrap();
        assert_eq!(
            loaded.workspace.preferences.appearance,
            plaindesk_core::Appearance::default()
        );
        assert_eq!(
            loaded.workspace.preferences.partition_mode,
            PartitionMode::Automatic
        );
        let main = loaded.workspace.main_partition_id.clone();
        assert_eq!(
            loaded
                .workspace
                .partition(&main)
                .unwrap()
                .image_presentation,
            ImagePresentation::default(),
        );
        let mut app = Application::with_revision(loaded.workspace, loaded.revision);
        app.set_display_count(1);
        assert!(!app.partitions_active());
        app.set_display_count(2);
        assert!(app.partitions_active());
        app.set_display_count(1);
        assert!(!app.partitions_active());
        assert_eq!(app.revision(), 0);
        app.dispatch(Command::EditLayout(LayoutEdit::SetMode(
            PartitionMode::Disabled,
        )))
        .unwrap();
        app.set_display_count(2);
        assert!(!app.partitions_active());
        app.dispatch(Command::EditLayout(LayoutEdit::Split {
            partition_id: main,
            direction: SplitDirection::Right,
            kind: PartitionKind::Image,
        }))
        .unwrap();
        image_id = app
            .workspace()
            .partitions()
            .find(|pane| pane.kind == PartitionKind::Image)
            .unwrap()
            .id
            .clone();
        app.dispatch(Command::EditLayout(LayoutEdit::SetPartition {
            partition_id: image_id.clone(),
            name: None,
            kind: PartitionKind::Image,
            source: PartitionContent::Own,
            image_path: Some("picture.png".into()),
            image_presentation: presentation,
        }))
        .unwrap();
        store.save(app.revision(), app.workspace()).unwrap();
    }
    let reopened = WorkspaceStore::new(data.path().into(), None)
        .load()
        .unwrap();
    assert_eq!(
        reopened.workspace.preferences.partition_mode,
        PartitionMode::Disabled
    );
    assert_eq!(
        reopened
            .workspace
            .partition(&image_id)
            .unwrap()
            .image_presentation,
        presentation
    );
}

fn json_file(path: &Path, value: serde_json::Value) {
    fs::write(path, serde_json::to_vec(&value).unwrap()).unwrap();
}

#[test]
fn imports_real_index_layouts_and_preferences_and_reopens_newest_revision() {
    let root = tempfile::tempdir().unwrap();
    let legacy = root.path().join("legacy");
    let destination = root.path().join("rust");
    fs::create_dir_all(legacy.join("notes")).unwrap();
    let text = "line 1\r\n中文";
    let hash = format!("{:X}", Sha256::digest(text.as_bytes()));
    let renamed = legacy.join("notes/renamed.txt");
    let mut utf16 = vec![0xff, 0xfe];
    utf16.extend(text.encode_utf16().flat_map(u16::to_le_bytes));
    fs::write(&renamed, &utf16).unwrap();
    fs::write(legacy.join("notes/script.txt"), "echo changed").unwrap();
    fs::write(legacy.join("notes/manual.txt"), "手工文本").unwrap();
    let layout_file = legacy.join("workspaces.json");
    json_file(
        &layout_file,
        json!({
            "Enabled": true,
            "MainPane": PANE,
            "Layouts": {
                "DisplayA": {
                    "Id": ROOT, "Split": { "SideBySide": true, "Ratio": 0.6,
                        "First": { "Id": PANE, "Name": "工作", "Branches": [{ "Id": BRANCH, "Name": "dev" }], "ActiveBranchId": BRANCH },
                        "Second": { "Id": VIEW, "Kind": 1, "Source": 8 }
                    }
                }
            },
            "LegacyGroupPanes": { "Old": PANE }
        }),
    );
    let index_file = legacy.join("notes.index.json");
    json_file(
        &index_file,
        json!([
            { "Id": NOTE, "Name": "original.txt", "Hash": hash, "Title": "路径", "Color": 2, "Emphasized": true, "BranchId": BRANCH, "PartitionId": PANE },
            { "Id": SCRIPT, "Name": "script.txt", "Hash": "previous", "Kind": 1, "Shell": 1, "Group": "old" }
        ]),
    );
    json_file(
        &legacy.join("preferences.json"),
        json!({"DisplayId": "DisplayA", "Favorites": [NOTE], "Wrap": false}),
    );
    let original_index = fs::read(&index_file).unwrap();
    let original_layout = fs::read(&layout_file).unwrap();

    {
        let store = WorkspaceStore::new(destination.clone(), Some(legacy.clone()));
        let loaded = store.load().unwrap();
        assert!(loaded.imported);
        assert!(loaded.warnings.is_empty());
        assert_eq!(loaded.workspace.main_partition_id, PANE);
        assert_eq!(
            loaded.workspace.preferences.display_id.as_deref(),
            Some("DisplayA")
        );
        assert!(!loaded.workspace.preferences.wrap);
        assert_eq!(loaded.workspace.memos.len(), 3);
        let note = loaded.workspace.memo(NOTE).unwrap();
        assert_eq!(note.text, text);
        assert_eq!(note.color, MemoColor::Purple);
        assert!(note.emphasized);
        let script = loaded.workspace.memo(SCRIPT).unwrap();
        assert_eq!(script.kind, MemoKind::Script);
        assert_eq!(script.shell, ScriptShell::Cmd);
        assert!(script.script_needs_review);
        assert_eq!(loaded.workspace.owner_of(script), PANE);
        let pane = loaded.workspace.partition(PANE).unwrap();
        assert_eq!(loaded.workspace.entries_for(pane, "")[0].id, NOTE);
        let view = loaded.workspace.partition(VIEW).unwrap();
        assert_eq!(loaded.workspace.entries_for(view, "")[0].id, NOTE);

        let old_workspace = loaded.workspace.clone();
        let mut app = Application::with_revision(loaded.workspace, loaded.revision);
        let switched = app
            .dispatch(Command::SwitchBranch {
                partition_id: PANE.into(),
                branch_id: None,
            })
            .unwrap();
        store.save(switched.revision, app.workspace()).unwrap();
        store.save(0, &old_workspace).unwrap();
    }
    let store = WorkspaceStore::new(destination, Some(legacy));
    let reopened = store.load().unwrap();
    assert!(!reopened.imported);
    assert_eq!(reopened.revision, 1);
    assert_eq!(
        reopened.workspace.partition(PANE).unwrap().active_branch_id,
        None
    );
    assert_eq!(fs::read(index_file).unwrap(), original_index);
    assert_eq!(fs::read(layout_file).unwrap(), original_layout);
    assert_eq!(fs::read(renamed).unwrap(), utf16);
}

#[test]
fn rejects_unsafe_or_interrupted_import_without_writing_new_snapshot() {
    let root = tempfile::tempdir().unwrap();
    let legacy = root.path().join("legacy");
    let destination = root.path().join("rust");
    fs::create_dir(&legacy).unwrap();
    let index = legacy.join("notes.index.json");
    json_file(
        &index,
        json!([{ "Id": NOTE, "Name": "..\\private.txt", "Hash": "hash" }]),
    );
    let store = WorkspaceStore::new(destination.clone(), Some(legacy.clone()));
    assert!(store.load().unwrap_err().to_string().contains("文件名"));
    assert!(!destination.join("workspace-v2.json").exists());
    fs::create_dir(legacy.join("notes.pending")).unwrap();
    assert!(store.load().unwrap_err().to_string().contains("未完成"));
    assert!(!destination.join("workspace-v2.json").exists());
}

#[test]
fn a_second_store_cannot_write_while_the_first_session_is_open() {
    let root = tempfile::tempdir().unwrap();
    let first = WorkspaceStore::new(root.path().into(), None);
    let mut loaded = first.load().unwrap();
    loaded.workspace.memos.push(Memo::new("写入成功".into()));
    first.save(1, &loaded.workspace).unwrap();
    let second = WorkspaceStore::new(root.path().into(), None);
    assert!(second.load().is_err());
    drop(first);
    assert_eq!(second.load().unwrap().workspace, loaded.workspace);
}

#[test]
fn saves_draft_bytes_by_scope_and_preserves_conflicting_archive() {
    let root = tempfile::tempdir().unwrap();
    let legacy = root.path().join("legacy");
    let destination = root.path().join("rust");
    let archived = destination.join("legacy-drafts");
    fs::create_dir(&legacy).unwrap();
    fs::create_dir_all(&archived).unwrap();
    let scoped_name = format!(
        "draft-{}-{}.json",
        PANE.replace('-', ""),
        BRANCH.replace('-', "")
    );
    let global = " { \"Text\": \"未保存的备忘\" }\r\n";
    let scoped = br#"{"Text": "branch draft","Title":"release"}"#;
    fs::write(legacy.join("draft.json"), global).unwrap();
    fs::write(legacy.join(&scoped_name), scoped).unwrap();
    fs::write(archived.join(&scoped_name), b"different archive").unwrap();

    let store = WorkspaceStore::new(destination.clone(), Some(legacy.clone()));
    assert!(store.load().unwrap_err().to_string().contains("同名草稿"));
    assert!(!destination.join("workspace-v2.json").exists());
    assert_eq!(
        fs::read(archived.join(&scoped_name)).unwrap(),
        b"different archive"
    );
    fs::remove_file(archived.join(&scoped_name)).unwrap();
    let loaded = store.load().unwrap();
    assert!(loaded.imported);
    assert!(loaded.workspace.memos.is_empty());
    assert!(
        loaded
            .warnings
            .iter()
            .any(|message| message.contains("legacy-drafts"))
    );
    assert_eq!(fs::read(archived.join(&scoped_name)).unwrap(), scoped);
    assert_eq!(
        fs::read(archived.join("draft.json")).unwrap(),
        global.as_bytes()
    );
    assert_eq!(fs::read(legacy.join(&scoped_name)).unwrap(), scoped);
}

#[test]
fn invalid_model_snapshot_cannot_silently_replace_saved_data() {
    let root = tempfile::tempdir().unwrap();
    let first = WorkspaceStore::new(root.path().into(), None);
    let mut loaded = first.load().unwrap();
    first.save(1, &loaded.workspace).unwrap();
    let snapshot = root.path().join("workspace-v2.json");
    let bytes = fs::read(&snapshot).unwrap();
    loaded.workspace.main_partition_id = PANE.into();
    assert!(
        first
            .save(2, &loaded.workspace)
            .unwrap_err()
            .to_string()
            .contains("主分区")
    );
    assert_eq!(fs::read(&snapshot).unwrap(), bytes);

    drop(first);
    let mut invalid: serde_json::Value = serde_json::from_slice(&bytes).unwrap();
    invalid["workspace"]["main_partition_id"] = json!(PANE);
    json_file(&snapshot, invalid);
    let replacement = WorkspaceStore::new(root.path().into(), None);
    let problem = replacement.load().unwrap_err().to_string();
    assert!(problem.contains("workspace-v2.json") && problem.contains("主分区"));
}
