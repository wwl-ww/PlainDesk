use std::fs;
use std::path::Path;

use plaindesk_plugins::read_compatible;

fn install(directory: &Path, file_id: &str, manifest_id: &str, enabled: bool) {
    let directory = directory.join("extensions");
    fs::create_dir_all(&directory).unwrap();
    let manifest = serde_json::json!({
        "enabled": enabled,
        "manifest": {
            "apiVersion": 1,
            "id": manifest_id,
            "title": "资料",
            "type": "text-region",
            "text": "第一条\nSecond line"
        }
    });
    fs::write(
        directory.join(format!("extension-{file_id}.json")),
        manifest.to_string(),
    )
    .unwrap();
}

#[test]
fn disabled_override_and_invalid_manifest_leave_other_legacy_cards_available() {
    let legacy = tempfile::tempdir().unwrap();
    let current = tempfile::tempdir().unwrap();
    install(legacy.path(), "legacy", "legacy", true);
    install(legacy.path(), "hidden", "hidden", true);
    install(current.path(), "hidden", "hidden", false);
    install(current.path(), "bad-name", "different-id", true);

    let inventory = read_compatible(current.path(), Some(legacy.path()));
    assert_eq!(inventory.active.len(), 1);
    assert_eq!(inventory.active[0].id, "legacy");
    assert_eq!(inventory.active[0].text, "第一条\nSecond line");
    assert_eq!(inventory.errors.len(), 1);
    assert!(inventory.errors[0].contains("extension-bad-name.json"));
}
