# PlainDesk

PlainDesk 是一个铺满所选 Windows 显示器的纯文本备忘桌面。首次运行默认使用主屏。切回桌面即可查看、编辑和复制备忘。

## 使用

1. 在 Windows 上从仓库根目录运行 `dotnet run --project src/PlainDesk`，然后切回桌面。
2. 用搜索框查找完整正文。点「全文」查看或复制选中文字。单击列表中的正文仍会复制整条，条目旁会显示结果。
3. 在编辑页可调整自动折行和 Tab 显示宽度，也可将当前正文复制成新的备忘草稿。删除条目后，用列表中的「撤销删除」恢复。
4. 点「排序」，用「置顶」或上下箭头调整顺序。每次移动都会保存。
5. 右击托盘图标，打开「桌面设置」选择显示器、字号与列表宽度，也可设置登录 Windows 时启动或退出。
6. 在「桌面设置」打开常用备忘区域，选择左右位置和宽度。右击备忘可将它加入常用。
7. 两屏时可在「桌面设置」指定资料屏，常用区会在该屏单独显示。资料屏断开后，常用区回到当前桌面，重连后恢复分工。
8. 在任意应用中按 `Ctrl+Alt+K`，搜索备忘后按 Enter 复制并返回原窗口。也可以从托盘打开浮动备忘。
9. 在浮窗用「管理启动项」添加应用、文件夹或网址。按 F2 切换到文字启动器，搜索后按 Enter 打开。
10. 从托盘打开「扩展管理」，安装[资料卡示例扩展](samples/extensions/reference-card.json)。可用扩展会作为只读文字区域显示，可在同一入口启用、停用或卸载。

备忘正文保存在 `%LOCALAPPDATA%\PlainDesk\notes` 下的 UTF-8 TXT 文件中，可以用记事本或 Git 管理。稳定 ID 和顺序记在 `notes.index.json`。首次使用会从旧的 `notes.json` 迁移。编辑期间出现外部修改时，保存会保留两份正文。未保存的编辑保存在 `draft.json`，上一份文本备份保存在 `notes.text.backup.json`。

## 外观

桌面使用 Windows Terminal 的 One Half Dark 配色，页头和状态色参考 Oh My Posh 的 Powerline 分段。命令优先使用 JetBrainsMono Nerd Font，中文备忘使用微软雅黑。颜色和字体定义在 `src/PlainDesk/UI/DesktopTheme.cs`。

## 代码结构

- `src/PlainDesk/Core` 定义备忘、草稿和桌面设置的数据结构。
- `src/PlainDesk/Storage` 负责本地读写、旧格式迁移和备份恢复。
- `src/PlainDesk/Windows` 负责桌面挂接、显示器、托盘和登录启动。
- `src/PlainDesk/UI` 包含桌面、设置界面和通用控件。
- `tests/PlainDesk.Checks` 包含功能验收，`docs` 保存规格和历史提案。

## 项目规划

- [第一轮功能规格](docs/next-release.md)
- [第二轮方向与制作顺序](docs/planning/round-2-roadmap.md)
- [本地文字扩展格式](docs/extensions.md)

## 从源码构建

使用支持 .NET 8 的 .NET SDK。在 Windows 上执行以下命令验证源码可构建。

```powershell
dotnet build PlainDesk.sln -c Release
```

在独立数据目录和测试注册表项中验证新功能。

```powershell
dotnet run --project tests/PlainDesk.Checks -c Release
```
