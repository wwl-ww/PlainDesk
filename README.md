# PlainDesk

PlainDesk 是一个铺满所选 Windows 显示器的纯文本桌面。首次运行默认使用主屏。切回桌面即可查看和操作自己的条目。

## 下载

从 [GitHub Releases](https://github.com/wwl-ww/PlainDesk/releases/latest) 下载适合 Windows x64 或 ARM64 的 `Setup.exe` 安装包。安装程序会创建开始菜单入口，可选登录 Windows 时启动。也可下载 ZIP 便携包，解压后运行 `PlainDesk.exe`。两种包均已包含 .NET 运行时。

## 使用

1. 在 Windows 上从仓库根目录运行 `dotnet run --project src/PlainDesk`，然后切回桌面。
2. 点击「新增」并从图标按钮中选择脚本、链接、软件、文件、备忘、待办或贴士。每种类型都有可选的标题和对应的内容字段。桌面用一行显示标题，标题留空时显示内容的首行。文件条目保存路径，点一下即可用 Windows 关联应用打开。单击备忘或贴士会复制全文，单击链接或软件会打开网址、程序或 Windows 快捷方式，单击待办可以完成或恢复。
3. 点击放大镜搜索标题、正文或类型。条目右侧的三点菜单提供全文、编辑、复制、上色、强调、常用和删除。上色可选择或恢复默认文字颜色，强调可切换桌面条目的粗体。编辑时可更改类型或复制成新草稿。
4. 点排序图标，用置顶或上下箭头调整顺序。每次移动都会保存。
5. 右击托盘图标，打开「桌面设置」调整显示器、字号、列表宽度、自动折行和 Tab 显示宽度。托盘菜单也可设置登录 Windows 时启动或退出。
6. 在「桌面设置」打开常用条目区域，选择左右位置和宽度。右击条目可将它加入常用。
7. 两屏时可在「桌面设置」指定资料屏，常用区会在该屏单独显示。资料屏断开后，常用区回到当前桌面，重连后恢复分工。
8. 从托盘打开「扩展管理」，安装[资料卡示例扩展](samples/extensions/reference-card.json)。可用扩展会作为只读文字区域显示，可在同一入口启用、停用或卸载。

编辑脚本时选择 CMD 或 PowerShell。单击列表中的脚本会打开对应的命令窗口并执行，输出留在该窗口。右侧菜单的复制操作可复制原始命令。此前保存的脚本默认使用 PowerShell，可在编辑时修改。PowerShell 执行遵循系统配置的脚本策略。

脚本正文被外部编辑器改写后，点击运行会先在 PlainDesk 编辑器中打开当前正文。核对后保存，再点击运行。

条目内容保存在 `%LOCALAPPDATA%\PlainDesk\notes` 下的 UTF-8 TXT 文件中，可以用记事本或 Git 管理。稳定 ID、顺序、类型、标题、命令解释器、待办完成状态和条目外观记在 `notes.index.json`。旧条目和从文件夹识别出的新 TXT 默认使用内容作为桌面文字。编辑期间出现外部修改时，保存会保留两份正文。未保存的编辑保存在 `draft.json`，上一份备份保存在 `notes.text.backup.json`。

无法解码的 TXT 会留在原文件夹。另存为 UTF-8 后，PlainDesk 会重新加载该条目。通过三点菜单删除的条目会归档到 `%LOCALAPPDATA%\PlainDesk\recycle`，包含原 TXT 和记录条目属性的 `memo.json`。需要取回时，可将原 TXT 复制到 `notes` 文件夹。PlainDesk 会把它作为新条目载入。

## 外观

桌面使用 Windows Terminal 的 One Half Dark 配色，页头和状态色参考 Oh My Posh 的 Powerline 分段。命令优先使用 JetBrainsMono Nerd Font，中文备忘使用微软雅黑。颜色和字体定义在 `src/PlainDesk/UI/DesktopTheme.cs`。

## 代码结构

- `src/PlainDesk/Desktop` 管理桌面窗口、条目列表、编辑页、资料区和布局。
- `src/PlainDesk/Entries` 定义条目和草稿，并处理复制、打开和执行等操作。
- `src/PlainDesk/Settings` 管理桌面设置界面与配置模型。
- `src/PlainDesk/Extensions` 管理扩展清单、安装和设置界面。
- `src/PlainDesk/Storage` 负责本地数据、旧格式迁移和备份恢复。
- `src/PlainDesk/Windows` 负责桌面挂接、显示器、托盘和登录启动。
- `src/PlainDesk/UI` 提供共享主题与控件。
- `tests/PlainDesk.Checks` 包含功能验收，`docs` 保存规格和历史提案。

## 项目规划

- [第一轮功能规格](docs/next-release.md)
- [第二轮方向与制作顺序](docs/planning/round-2-roadmap.md)
- [本地文字扩展格式](docs/extensions.md)

## 从源码构建

在 Windows 上安装 .NET 10 SDK，然后执行以下命令验证源码可构建。

```powershell
dotnet build PlainDesk.sln -c Release
```

在独立数据目录和测试注册表项中验证新功能。

```powershell
dotnet run --project tests/PlainDesk.Checks -c Release
```

## 发布签名

分别为 `win-x64` 和 `win-arm64` 发布自带运行时的单文件应用。将应用、快速开始、.NET 许可和资料卡示例放入各自的暂存目录。使用发布证书及其 RFC 3161 时间戳服务签署暂存的 `PlainDesk.exe`，再生成 ZIP 和安装包。

```powershell
signtool sign /sha1 $thumbprint /fd SHA256 /tr $timestampUrl /td SHA256 "$stage\PlainDesk.exe"
$signCommand = 'signtool.exe sign /sha1 {0} /fd SHA256 /tr {1} /td SHA256 $f' -f $thumbprint, $timestampUrl
ISCC "/DReleaseDir=$stage" "/DReleaseArch=$arch" "/DReleaseVersion=$version" /DReleaseSigning "-splaindesk=$signCommand" installer\PlainDesk.iss
signtool verify /pa /v "$stage\PlainDesk.exe"
signtool verify /pa /v $setup
```

签名验收通过后再生成四个发布文件的 SHA-256。分别在 x64 和 ARM64 Windows 上验证全新安装、从上一版覆盖升级、登录启动和卸载。混合缩放需要在真实 Windows 桌面记录各屏缩放比例和挂接结果。
