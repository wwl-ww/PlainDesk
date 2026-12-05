use plaindesk_core::{
    Application, Command, GridPlacement, ImageFit, ImagePresentation, LayoutEdit, MemoColor,
    MemoPosition, PartitionKind, PartitionMode, ScriptShell, SplitDirection,
};
use plaindesk_ui::{DesktopWindow, EntryDraft};
use slint::{CloseRequestResponse, ComponentHandle};

use super::surfaces::Surface;
use super::{Session, with_session};
use crate::{settings, view};

pub(super) fn connect(window: &DesktopWindow, id: &str) {
    window.on_grid_icon_label(|key| view::grid_icon_label(&key).into());
    window.on_color_hex(|swatch| settings::appearance::hex(swatch).into());
    window.on_parse_color(|hex| settings::appearance::parse_hex(&hex));
    window.on_color_contrast(settings::appearance::contrast);
    let surface = id.to_owned();
    window.on_theme_selected(move |key| {
        with_session(|session| {
            let Some(preset) = settings::appearance::parse_preset(&key) else {
                return false;
            };
            let mut appearance = session.app.workspace().preferences.appearance.clone();
            appearance.active = preset;
            session.dispatch(&surface, Command::UpdateAppearance(appearance))
        })
        .unwrap_or(false)
    });
    let surface = id.to_owned();
    window.on_theme_color_changed(move |key, swatch| {
        with_session(|session| {
            let Some(role) = settings::appearance::parse_role(&key) else {
                return false;
            };
            let mut appearance = session.app.workspace().preferences.appearance.clone();
            appearance.set_color(role, settings::appearance::rgb(swatch));
            session.dispatch(&surface, Command::UpdateAppearance(appearance))
        })
        .unwrap_or(false)
    });
    let surface = id.to_owned();
    window.on_theme_reset(move || {
        with_session(|session| {
            let mut appearance = session.app.workspace().preferences.appearance.clone();
            appearance.reset();
            session.dispatch(&surface, Command::UpdateAppearance(appearance))
        })
        .unwrap_or(false)
    });
    let surface = id.to_owned();
    window.on_reference_width_changed(move |width| {
        with_session(|session| {
            let mut preferences = session.app.workspace().preferences.clone();
            preferences.reference_width = width;
            session.dispatch(&surface, Command::UpdatePreferences(preferences))
        })
        .unwrap_or(false)
    });
    let surface = id.to_owned();
    window.on_choose_grid_icon(move |selected| {
        with_session(|session| session.open_grid_picker(&surface, selected)).unwrap_or(false)
    });
    window.on_pack_grid(view::pack_grid);
    let surface = id.to_owned();
    window.on_grid_layout_edited(move |partition, action, row, after| {
        with_session(|session| {
            let partition_id = partition.to_string();
            let branch_id = session
                .app
                .workspace()
                .partition(&partition)
                .and_then(|pane| pane.active_branch_id.clone());
            let command = match action.as_str() {
                "add-row" => Command::AddGridRow {
                    partition_id,
                    branch_id,
                },
                "remove-row" => Command::RemoveEmptyGridRow {
                    partition_id,
                    branch_id,
                    row_id: row.to_string(),
                },
                "add-spacer" => Command::InsertGridSpacer {
                    partition_id,
                    branch_id,
                    placement: GridPlacement {
                        row_id: string_id(&row),
                        after_entry: string_id(&after),
                    },
                },
                _ => return false,
            };
            session.dispatch(&surface, command)
        })
        .unwrap_or(false)
    });
    let surface = id.to_owned();
    window.on_settings_resize_split(move |id, ratio, phase| {
        with_session(|session| session.resize_split(&surface, &id, ratio, phase));
    });
    window.on_entry_body(|id| {
        with_session(|session| {
            session
                .app
                .workspace()
                .memo(&id)
                .map(|memo| slint::SharedString::from(memo.text.as_str()))
        })
        .flatten()
        .unwrap_or_default()
    });
    let surface = id.to_owned();
    window.on_search_edited(move |query| {
        with_session(|session| session.search(&surface, query));
    });
    let surface = id.to_owned();
    window.on_branch_selected(move |partition, branch| {
        with_session(|session| {
            session.dispatch(
                &surface,
                Command::SwitchBranch {
                    partition_id: partition.to_string(),
                    branch_id: string_id(&branch),
                },
            )
        });
    });
    let surface = id.to_owned();
    window.on_create_branch(move |partition, name| {
        with_session(|session| {
            session.dispatch(
                &surface,
                Command::CreateBranch {
                    partition_id: partition.to_string(),
                    name: name.to_string(),
                },
            )
        })
        .unwrap_or(false)
    });
    let surface = id.to_owned();
    window.on_entry_activated(move |partition, entry| {
        with_session(|session| session.activate_entry(&surface, &partition, &entry));
    });
    let surface = id.to_owned();
    window.on_copy_entry(move |entry| {
        with_session(|session| {
            session.dispatch(
                &surface,
                Command::CopyMemo {
                    memo_id: entry.to_string(),
                },
            )
        });
    });
    let surface = id.to_owned();
    window.on_entry_saved(move |partition, entry, draft| {
        with_session(|session| {
            let Ok(command) = save_command(&session.app, &partition, &entry, draft)
                .map_err(|message| session.say(message, true))
            else {
                return false;
            };
            session.checkpoint_editing();
            session.dispatch(&surface, command)
        })
        .unwrap_or(false)
    });
    let surface = id.to_owned();
    window.on_entry_deleted(move |entry| {
        with_session(|session| {
            session.dispatch(
                &surface,
                Command::DeleteMemo {
                    memo_id: entry.to_string(),
                },
            )
        })
        .unwrap_or(false)
    });
    let surface = id.to_owned();
    window.on_script_confirmed(move |id, text| {
        with_session(|session| session.confirm_script(&surface, &id, &text));
    });
    let surface = id.to_owned();
    window.on_favorite_toggled(move |id| {
        with_session(|session| {
            let memo_id = id.to_string();
            let favorite = !session
                .app
                .workspace()
                .preferences
                .favorites
                .contains(&memo_id);
            session.dispatch(&surface, Command::SetFavorite { memo_id, favorite })
        })
        .unwrap_or(false)
    });
    let surface = id.to_owned();
    window.on_entry_color_changed(move |id, color| {
        let color = match color.as_str() {
            "default" => MemoColor::Default,
            "blue" => MemoColor::Blue,
            "purple" => MemoColor::Purple,
            "green" => MemoColor::Green,
            "gold" => MemoColor::Gold,
            "red" => MemoColor::Red,
            _ => return false,
        };
        with_session(|session| {
            let Some(memo) = session.app.workspace().memo(&id) else {
                return false;
            };
            session.dispatch(
                &surface,
                Command::SetMemoAppearance {
                    memo_id: id.to_string(),
                    color,
                    emphasized: memo.emphasized,
                },
            )
        })
        .unwrap_or(false)
    });
    let surface = id.to_owned();
    window.on_entry_emphasis_toggled(move |id| {
        with_session(|session| {
            let Some(memo) = session.app.workspace().memo(&id) else {
                return false;
            };
            session.dispatch(
                &surface,
                Command::SetMemoAppearance {
                    memo_id: id.to_string(),
                    color: memo.color,
                    emphasized: !memo.emphasized,
                },
            )
        })
        .unwrap_or(false)
    });
    let surface = id.to_owned();
    window.on_entry_moved(move |id, direction| {
        let position = match direction.as_str() {
            "first" => MemoPosition::First,
            "up" => MemoPosition::Up,
            "down" => MemoPosition::Down,
            "last" => MemoPosition::Last,
            _ => return false,
        };
        with_session(|session| {
            session.dispatch(
                &surface,
                Command::MoveMemo {
                    memo_id: id.to_string(),
                    position,
                },
            )
        })
        .unwrap_or(false)
    });
    let surface = id.to_owned();
    window.on_text_preferences_changed(move |size, wrap| {
        with_session(|session| {
            let mut preferences = session.app.workspace().preferences.clone();
            preferences.text_size = size;
            preferences.wrap = wrap;
            session.dispatch(&surface, Command::UpdatePreferences(preferences))
        })
        .unwrap_or(false)
    });
    let surface = id.to_owned();
    window.on_reference_placement_changed(move |placement| {
        let Some(placement) = settings::parse_reference(&placement) else {
            return false;
        };
        with_session(|session| {
            let mut preferences = session.app.workspace().preferences.clone();
            preferences.reference = placement;
            session.dispatch(&surface, Command::UpdatePreferences(preferences))
        })
        .unwrap_or(false)
    });
    let surface = id.to_owned();
    window.on_list_width_changed(move |width| {
        with_session(|session| {
            let mut preferences = session.app.workspace().preferences.clone();
            preferences.list_width = width;
            session.dispatch(&surface, Command::UpdatePreferences(preferences))
        })
        .unwrap_or(false)
    });
    let surface = id.to_owned();
    window.on_layout_mode_changed(move |index| {
        let mode = match index {
            0 => PartitionMode::Automatic,
            1 => PartitionMode::Enabled,
            2 => PartitionMode::Disabled,
            _ => return false,
        };
        with_session(|session| {
            session.dispatch(&surface, Command::EditLayout(LayoutEdit::SetMode(mode)))
        })
        .unwrap_or(false)
    });
    let surface = id.to_owned();
    window.on_layout_updated(move |id, name, kind, source, image, picture| {
        with_session(|session| {
            let Some(kind) = settings::parse_kind(&kind) else {
                return false;
            };
            let (Ok(zoom_percent), Ok(crop_x), Ok(crop_y)) = (
                u16::try_from(picture.zoom),
                i16::try_from(picture.crop_x),
                i16::try_from(picture.crop_y),
            ) else {
                session.say("图片的缩放或裁切位置超出了允许范围。", true);
                return false;
            };
            let image_path = string_id(image.trim());
            let Some(original) = session.app.workspace().partition(&id) else {
                session.say("找不到该分区。", true);
                return false;
            };
            let image_changed = original.kind != kind || original.image_path != image_path;
            if let Some(path) = image_path.as_ref().filter(|_| kind == PartitionKind::Image)
                && image_changed
                && let Err(error) = session.projection.preview_image(path)
            {
                session.say(format!("无法读取图片：{error}"), true);
                return false;
            }
            session.dispatch(
                &surface,
                Command::EditLayout(LayoutEdit::SetPartition {
                    partition_id: id.to_string(),
                    name: string_id(name.trim()),
                    kind,
                    source: settings::parse_source(&source).unwrap_or_default(),
                    image_path,
                    image_presentation: ImagePresentation {
                        fit: if picture.cover {
                            ImageFit::Cover
                        } else {
                            ImageFit::Contain
                        },
                        zoom_percent,
                        crop_x,
                        crop_y,
                    },
                }),
            )
        })
        .unwrap_or(false)
    });
    window.on_stored_partition_image(|path| {
        with_session(|session| session.projection.stored_image(&path)).unwrap_or_default()
    });
    window.on_preview_partition_image(|path| {
        with_session(
            |session| match session.projection.preview_image(path.trim()) {
                Ok(image) => image,
                Err(error) => {
                    session.say(format!("无法读取图片：{error}"), true);
                    Default::default()
                }
            },
        )
        .unwrap_or_default()
    });
    let surface = id.to_owned();
    window.on_fit_partition_image(move |id, width, height| {
        with_session(|session| {
            session.fit_partition_to_image(&surface, &id, view::ImageViewport { width, height })
        })
        .unwrap_or(false)
    });
    let surface = id.to_owned();
    window.on_select_partition_image(move || {
        let owner = with_session(|session| {
            session
                .surfaces
                .get(&surface)
                .and_then(Surface::ready_native)
        })
        .flatten();
        let result = owner
            .ok_or_else(|| std::io::Error::other("窗口尚未就绪"))
            .and_then(plaindesk_windows::pick_partition_image)
            .and_then(|path| {
                path.map(|path| {
                    path.into_os_string()
                        .into_string()
                        .map_err(|_| std::io::Error::other("图片路径无法用 Unicode 表示"))
                })
                .transpose()
            });
        match result {
            Ok(Some(path)) => path.into(),
            Ok(None) => Default::default(),
            Err(error) => {
                with_session(|session| session.say(format!("无法打开图片：{error}"), true));
                Default::default()
            }
        }
    });
    let surface = id.to_owned();
    window.on_layout_split(move |id, direction, kind| {
        with_session(|session| {
            let direction = match direction.as_str() {
                "left" => SplitDirection::Left,
                "right" => SplitDirection::Right,
                "above" => SplitDirection::Above,
                "below" => SplitDirection::Below,
                _ => return false,
            };
            let Some(kind) = settings::parse_kind(&kind) else {
                return false;
            };
            session.dispatch(
                &surface,
                Command::EditLayout(LayoutEdit::Split {
                    partition_id: id.to_string(),
                    direction,
                    kind,
                }),
            )
        })
        .unwrap_or(false)
    });
    let surface = id.to_owned();
    window.on_layout_removed(move |id| {
        with_session(|session| {
            session.dispatch(
                &surface,
                Command::EditLayout(LayoutEdit::Remove {
                    partition_id: id.to_string(),
                }),
            )
        })
        .unwrap_or(false)
    });
    window.window().on_close_requested(|| {
        with_session(Session::exit);
        CloseRequestResponse::KeepWindowShown
    });
}

fn string_id(value: &str) -> Option<String> {
    (!value.is_empty()).then(|| value.to_owned())
}

fn save_command(
    app: &Application,
    partition: &str,
    entry: &str,
    draft: EntryDraft,
) -> Result<Command, &'static str> {
    let workspace = app.workspace();
    let kind = view::parse_kind(&draft.kind).ok_or("请选择条目类型。")?;
    let memo_id = string_id(entry);
    let placement = memo_id
        .as_deref()
        .and_then(|id| workspace.memo(id))
        .map(|memo| {
            let owner = workspace.owner_of(memo);
            let branch = workspace
                .partition(owner)
                .and_then(|pane| workspace.branch_of(memo, pane))
                .map(str::to_owned);
            (owner, branch)
        });
    let (partition_id, branch_id) = placement.unwrap_or_else(|| {
        let branch = workspace
            .partition(partition)
            .filter(|_| app.partitions_active())
            .and_then(|partition| partition.active_branch_id.clone());
        (partition, branch)
    });
    Ok(Command::SaveMemo {
        partition_id: partition_id.to_owned(),
        branch_id,
        memo_id,
        title: draft.title.to_string(),
        text: draft.body.to_string(),
        kind,
        shell: if draft.script_shell == "cmd" {
            ScriptShell::Cmd
        } else {
            ScriptShell::PowerShell
        },
        grid_tile: view::parse_grid_tile(&draft.grid_tile)?,
        grid_placement: (!draft.grid_row_id.is_empty() || !draft.grid_after_entry.is_empty()).then(
            || GridPlacement {
                row_id: string_id(&draft.grid_row_id),
                after_entry: string_id(&draft.grid_after_entry),
            },
        ),
    })
}
