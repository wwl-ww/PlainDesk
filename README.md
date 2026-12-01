# PlainDesk

PlainDesk 是一个 Windows 文字桌面。切回桌面，点一下备忘就能复制完整正文，也可以打开常用路径和网址，或切换待办状态。分区和分支可以把不同工作上下文中的条目留在各自的位置。

Rust 版沿用旧版的 One Half Dark 配色、金色 Powerline 标题、等宽字体和贴左的定宽列表。

## 运行 Rust 版

在 Windows 上安装 Rust 1.95 或更新版本，以及带 Windows SDK 的 MSVC C++ Build Tools。然后在仓库根目录运行。

```powershell
cargo run --locked -p plaindesk
```

默认将界面挂载到 Explorer 桌面，并在系统托盘提供打开、转到桌面和退出。PlainDesk 运行时，按 `Win+V` 将桌面提到前面，其他应用仍可盖到它上面。PlainDesk 已在前面时，再按一次将它放回桌面层。退出 PlainDesk 后，`Win+V` 恢复为 Windows 剪贴板历史。按 `Ctrl+Alt+K` 可以打开并聚焦搜索。

想在独立窗口里用临时数据试用时，可以运行以下命令。

```powershell
cargo run --locked -p plaindesk -- --windowed --no-import --data-dir "$env:TEMP\PlainDesk-preview"
```

Windows x64 和 ARM64 的安装包与便携包可在发布页下载。 [PlainDesk Releases](https://github.com/wwl-ww/PlainDesk/releases)

## 使用桌面

- 点击条目执行默认动作。备忘复制完整正文，链接打开浏览器，软件或路径条目交给 Windows 打开，待办切换完成状态，脚本先展示正文供确认。
- 点击编辑按钮修改条目、调整顺序或加入收藏。收藏和已启用的本地文字扩展可在参考区查看。 [文字扩展格式](docs/extensions.md)
- 用搜索框或 `Ctrl+F` 按标题、正文和类型查找条目。
- 在「设置」中打开分屏桌面。普通分区存放独立条目并支持分支，视图分区收集指定类型或收藏。空白分区和图片分区都没有分界线。图片可从本地选取，支持透明 PNG、缩放裁切和按图片比例调整分区。
- 在「设置 → 分屏布局」中选择分区，将「类型」设为「栅格分区」并保存。长栅格和短栅格可以混排，行列随分区大小自动调整。长栅格最多显示四个字，短栅格可从内置图标库选一个图标。右键或按 Shift+F10 可以打开短栅格的操作菜单。普通分区与栅格分区互相切换时保留原有条目和分支。
- 在「设置 → 分屏布局」的预览图中拖动分区交界处，可以调整相邻分区的宽度或高度。也可以按 Tab 聚焦拖柄后用方向键微调，调整后的比例会自动保存并应用到桌面。
- 在「设置」中调整列表字号和换行。显示器连接变化时，应用会按已保存的显示器布局更新桌面。

## 迁移和备份

默认数据目录是 `%LOCALAPPDATA%\PlainDesk-Rust`。`workspace-v2.json` 记录布局、显示名、条目属性、文件夹成员和排序。条目正文以独立 UTF-8 文件保存，路径使用稳定 ID。

```text
PlainDesk-Rust/
├─ workspace-v2.json
└─ partitions/
   └─ <分区 ID>/
      └─ main/ 或 <自定义分支 ID>/
         ├─ <条目 ID>.txt
         └─ <文件夹 ID>/
            └─ <条目 ID>.txt
```

打开 1.2.0 的工作区时，会从 `workspace-v1.json` 自动迁移并保留原文件作为备份。全新安装仍可从 `%LOCALAPPDATA%\PlainDesk` 导入 WinForms 数据，旧版未提交的草稿按原名归档到 `legacy-drafts/`。用 `--legacy-dir` 和 `--data-dir` 可以指定来源和目标目录。

备份时先从托盘退出，再复制整个数据目录。退出后可用外部编辑器修改已有的 UTF-8 正文，下次启动会读到修改。条目的名称、排序和归属由工作区索引管理，移动或归档条目应通过 PlainDesk 操作。

## 开发

```powershell
cargo fmt --all -- --check
cargo clippy --locked --workspace --all-targets -- -D warnings
cargo test --locked --workspace
cargo build --locked --release -p plaindesk
```

| 路径 | 职责 |
| --- | --- |
| `crates/desktop` | 应用入口、事件适配、窗口调度与后台保存 |
| `crates/core` | 工作区、条目、分区和分支的状态与规则 |
| `crates/ui` | Slint 组件、界面状态和视图数据 |
| `crates/windows` | Explorer 挂载、显示器、托盘、快捷键与剪贴板 |
| `crates/storage` | 旧数据迁移、三级目录、正文与索引的恢复写入 |
| `crates/plugins` | 声明式文字扩展 |
| `installer` | Inno Setup 安装脚本 |

模块接口和 Explorer 集成测试见 [重构.md](重构.md)。

[![Made with Slint](https://raw.githubusercontent.com/slint-ui/slint/master/logo/MadeWithSlint-logo-whitebg.png)](https://slint.dev/)
