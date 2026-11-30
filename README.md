# PlainDesk

PlainDesk 是一个 Windows 文字桌面。切回桌面，点一下备忘就能复制完整正文，也可以打开常用路径和网址，或切换待办状态。分区和分支可以把不同工作上下文中的条目留在各自的位置。

Rust 版沿用旧版的 One Half Dark 配色、金色 Powerline 标题、等宽字体和贴左的定宽列表。

## 运行 Rust 版

在 Windows 上安装 Rust 1.95 或更新版本，以及带 Windows SDK 的 MSVC C++ Build Tools。然后在仓库根目录运行。

```powershell
cargo run --locked -p plaindesk
```

默认将界面挂载到 Explorer 桌面，并在系统托盘提供打开、转到桌面和退出。按 `Ctrl+Alt+K` 可以打开并聚焦搜索。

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
- 在「设置」中调整列表字号和换行。显示器连接变化时，应用会按已保存的显示器布局更新桌面。

## 迁移和备份

首次启动从 `%LOCALAPPDATA%\PlainDesk` 导入条目、分区、分支及设置，并将工作区写入 `%LOCALAPPDATA%\PlainDesk-Rust\workspace-v1.json`。原目录原样保留。旧版未提交的草稿单独复制到新目录的 `legacy-drafts/`，可按原文件名查找。

用 `--legacy-dir` 和 `--data-dir` 可以指定来源和目标目录。导入完成后，Rust 版保存到独立快照。之后用外部程序修改旧 `notes/` 中的 TXT，改动仍保存在原目录。备份 Rust 版时，先从托盘退出，再复制整个 Rust 数据目录。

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
| `crates/storage` | 旧数据导入、快照校验与原子写入 |
| `crates/plugins` | 声明式文字扩展 |
| `installer` | Inno Setup 安装脚本 |

模块接口和 Explorer 集成测试见 [重构.md](重构.md)。

[![Made with Slint](https://raw.githubusercontent.com/slint-ui/slint/master/logo/MadeWithSlint-logo-whitebg.png)](https://slint.dev/)
