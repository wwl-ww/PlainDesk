# PlainDesk 开发指南

## 环境与运行

在 Windows 上安装 Rust 1.95 或更新版本、MSVC C++ Build Tools 和 Windows SDK。在仓库根目录运行以下命令，用独立窗口和临时数据开发。

```powershell
cargo run --locked -p plaindesk -- --windowed --no-import --data-dir "$env:TEMP\PlainDesk-preview"
```

去掉 `--windowed` 可用同一测试目录运行 Explorer 桌面模式。省略 `--data-dir` 会使用 `%LOCALAPPDATA%\PlainDesk-Rust`。要测试旧数据导入，使用新的临时数据目录，并将 `--no-import` 换成 `--legacy-dir <源目录>`。

## 检查与构建

```powershell
cargo fmt --all -- --check
cargo clippy --locked --workspace --all-targets -- -D warnings
cargo test --locked --workspace
cargo build --locked --release -p plaindesk
```

在运行 Explorer 的 Windows 会话中，可以执行桌面集成测试。测试使用临时数据，检查桌面挂载、分支编辑和关闭后的数据恢复。

```powershell
$env:PLAINDESK_TEST_EXPLORER = '1'
try {
    cargo test --locked -p plaindesk slint_branch_edit_persists_through_clean_exit
} finally {
    Remove-Item Env:PLAINDESK_TEST_EXPLORER
}
```

## 代码结构

| 路径 | 职责 |
| --- | --- |
| [`crates/desktop`](../crates/desktop) | 应用入口、事件转换、窗口调度和后台保存 |
| [`crates/core`](../crates/core) | 工作区、条目、分区、分支的状态和命令 |
| [`crates/ui`](../crates/ui) | Slint 组件与视图数据 |
| [`crates/windows`](../crates/windows) | Explorer 挂载、显示器、托盘、快捷键和剪贴板 |
| [`crates/storage`](../crates/storage) | 工作区索引、正文目录、迁移和保存恢复 |
| [`crates/plugins`](../crates/plugins) | 读取和校验本地文字扩展 |
| [`installer`](../installer) | Inno Setup 安装脚本 |

Slint 回调由 `desktop` 转为 `core` 命令，命令执行后再投影为视图数据。Windows 事件线程把系统消息投递给 Slint 事件队列。保存线程接收带修订号的工作区快照，正在写入期间只保留最新一份待写快照。

本地文字扩展的清单和安装方法见 [文字扩展格式](extensions.md)。

## 工作区存储

`workspace-v2.json` 保存布局、条目属性、文件夹成员和顺序。正文使用独立的 UTF-8 文件，以条目 ID 命名。

```text
PlainDesk-Rust/
├─ workspace-v2.json
└─ partitions/
   └─ <分区 ID>/
      └─ main/ 或 <分支 ID>/
         ├─ <条目 ID>.txt
         └─ <文件夹 ID>/
            └─ <条目 ID>.txt
```

`WorkspaceStore` 持有工作区锁。保存时先暂存变更的正文和文件操作，再标记待恢复状态，最后发布索引。进程中断时，下次打开会在读取工作区前恢复已开始的保存。栅格的行和空白格只写入索引。

[![Made with Slint](https://raw.githubusercontent.com/slint-ui/slint/master/logo/MadeWithSlint-logo-whitebg.png)](https://slint.dev/)
