use std::collections::HashSet;
use std::fs::{self, File};
use std::io::{self, Read};
use std::path::Path;

use serde::Deserialize;

const PACKAGE_LIMIT: u64 = 256 * 1024;

pub struct TextRegion {
    pub id: String,
    pub title: String,
    pub text: String,
}

#[derive(Default)]
pub struct Inventory {
    pub active: Vec<TextRegion>,
    pub errors: Vec<String>,
    installed: HashSet<String>,
}

#[derive(Deserialize)]
struct Installed {
    manifest: Manifest,
    enabled: bool,
}

#[derive(Deserialize)]
#[serde(rename_all = "camelCase")]
struct Manifest {
    api_version: u32,
    id: String,
    title: String,
    r#type: String,
    text: String,
}

pub fn read_compatible(data_directory: &Path, legacy_directory: Option<&Path>) -> Inventory {
    let mut current = read_installed(data_directory);
    if let Some(legacy) = legacy_directory.filter(|directory| *directory != data_directory) {
        let previous = read_installed(legacy);
        current.active.extend(
            previous
                .active
                .into_iter()
                .filter(|extension| !current.installed.contains(&extension.id)),
        );
        current.errors.extend(previous.errors);
    }
    current.active.sort_unstable_by(|a, b| a.id.cmp(&b.id));
    current.errors.sort_unstable();
    current
}

fn read_installed(data_directory: &Path) -> Inventory {
    let mut inventory = Inventory::default();
    let folder = data_directory.join("extensions");
    let entries = match folder.read_dir() {
        Ok(entries) => entries,
        Err(error) if error.kind() == io::ErrorKind::NotFound => return inventory,
        Err(error) => {
            inventory.errors.push(format!("无法读取扩展目录：{error}"));
            return inventory;
        }
    };

    for entry in entries {
        let entry = match entry {
            Ok(entry) => entry,
            Err(error) => {
                inventory.errors.push(error.to_string());
                continue;
            }
        };
        let name = entry.file_name().to_string_lossy().to_ascii_lowercase();
        if !name.starts_with("extension-") || !name.ends_with(".json") {
            continue;
        }
        match read_extension(&entry.path(), &name) {
            Ok((plugin, enabled)) => {
                inventory.installed.insert(plugin.id.clone());
                if enabled {
                    inventory.active.push(plugin);
                }
            }
            Err(error) => inventory.errors.push(format!("{name}：{error}")),
        }
    }
    inventory
}

fn read_extension(path: &Path, name: &str) -> io::Result<(TextRegion, bool)> {
    let metadata = fs::symlink_metadata(path)?;
    if !metadata.is_file() {
        return Err(io::Error::other("扩展必须为普通 JSON 文件"));
    }
    let mut bytes = Vec::new();
    File::open(path)?
        .take(PACKAGE_LIMIT + 1)
        .read_to_end(&mut bytes)?;
    if bytes.len() as u64 > PACKAGE_LIMIT {
        return Err(io::Error::other("扩展文件超过 256 KB"));
    }
    let bytes = bytes.strip_prefix(&[0xef, 0xbb, 0xbf]).unwrap_or(&bytes);
    let Installed { manifest, enabled } =
        serde_json::from_slice(bytes).map_err(io::Error::other)?;
    let Manifest {
        api_version,
        id,
        title,
        r#type,
        text,
    } = manifest;
    if api_version != 1 || r#type != "text-region" {
        return Err(io::Error::other("扩展必须为 apiVersion 1 的 text-region"));
    }
    if id.is_empty()
        || id.len() > 48
        || !id
            .bytes()
            .all(|byte| byte.is_ascii_lowercase() || byte.is_ascii_digit() || byte == b'-')
        || name != format!("extension-{id}.json")
    {
        return Err(io::Error::other("扩展 ID 无效或与文件名不一致"));
    }
    if title.trim().is_empty()
        || title.encode_utf16().count() > 80
        || text.trim().is_empty()
        || text.encode_utf16().count() > 20_000
    {
        return Err(io::Error::other("扩展名称或正文无效"));
    }
    Ok((TextRegion { id, title, text }, enabled))
}
