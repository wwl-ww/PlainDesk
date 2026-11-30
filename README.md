# PlainDesk

PlainDesk 是一个铺满所选 Windows 显示器的文字桌面。切回桌面，点一下备忘就能复制整条内容。常用命令、文件路径、链接和待办也可以放在这里。

## 下载和安装

打开最新版本的 **Assets**（下载文件），找到以 `PlainDesk-` 开头的文件，再按下表选后缀。安装包和便携包都自带 .NET 运行时。 [前往下载](https://github.com/wwl-ww/PlainDesk/releases/latest)

| 电脑的系统类型 | 安装包后缀 | 便携包后缀 |
| --- | --- | --- |
| x64（大多数 Intel、AMD 电脑） | `win-x64-Setup.exe` | `win-x64.zip` |
| ARM64（Windows on Arm 电脑） | `win-arm64-Setup.exe` | `win-arm64.zip` |

可以在 Windows 设置的「系统 → 关于」中查看「系统类型」。

- **使用安装包**时，运行下载的 `Setup.exe`，按提示安装。需要登录后自动打开时，勾选「登录 Windows 时启动」。安装后可以从开始菜单搜索 **PlainDesk**。
- **使用便携包**时，把 ZIP 完整解压到一个文件夹，打开其中的 `PlainDesk.exe`。

启动后切回桌面，备忘区默认在主屏左上角。也可以右击任务栏右下角的 PlainDesk 托盘图标，选择「转到桌面」。如果托盘图标被折叠，点任务栏右下角的小箭头展开。

## 第一次使用

1. 点击备忘区右上角的 **`+`**，选择「备忘」。
2. 粘贴你经常要用的内容，例如 `D:\Projects\Notes`。正文可以有多行。标题可留空，此时桌面会显示正文的首行。
3. 点击「保存」。以后在桌面上单击这条备忘，即可复制完整正文，包括换行。条目旁出现 **✓** 代表复制成功。

**找一条旧备忘**时，点右上角的放大镜。搜索会查找标题、正文和类型，正文里没有显示在桌面上的内容也能搜到。

**打开全文、编辑或删除**时，点条目右侧的三点图标。鼠标停在操作图标上会显示名称。这里也可以复制整条、上色、强调或加入常用。想调整顺序，点右上角的排序图标，再使用置顶、上移或下移按钮。

## 条目类型

| 类型 | 在桌面单击后的操作 |
| --- | --- |
| 备忘 | 复制完整正文 |
| 贴士 | 展开阅读生活提醒和鼓励语 |
| 待办 | 标记为完成，或恢复为未完成 |
| 链接、软件 | 打开网址、程序或 Windows 快捷方式 |
| 文件 | 在资源管理器中打开指定路径 |
| 文件夹 | 展开或收起选入的 PlainDesk 条目 |
| 脚本 | 在 CMD 或 PowerShell 中执行，输出保留在命令窗口 |

新建文件夹时，填写可选标题并勾选已有条目。文件夹默认排在普通条目前，可以通过「排序」调整位置。也可以从条目的三点菜单移入或移出文件夹。文件夹内的条目保留自己的点击动作，删除文件夹会把条目放回原列表。

新建脚本时，在编辑页选择 CMD 或 PowerShell。想先看命令或只复制命令，可以从三点菜单选择「只读查看全文」或「复制整条脚本」。从 `1.0.1` 起，通过外部编辑器改写过的脚本会先打开编辑页，核对并保存后才可运行。

## 设置与常用条目

- 要设置**登录时启动**或**退出程序**，右击托盘图标，勾选或取消「登录 Windows 时启动」，或选择「退出 PlainDesk」。
- 要调整**字号、列表宽度、自动换行、Tab 宽度或显示器**，右击托盘图标，打开「桌面设置」。
- 要开启**常用区**，先从条目的三点菜单加入常用，再打开「桌面设置」。常用区可以与备忘列表同屏，双屏时也可以放在指定的资料屏。
- 要管理**扩展**，从托盘打开「扩展管理」，即可安装、启用、停用或卸载只读文字扩展。 [下载资料卡示例](samples/extensions/reference-card.json)

## 多显示器分区

从托盘打开「桌面设置 → 分屏布局」，打开「分屏桌面」开关，然后应用。首次开启时，原有备忘显示在主备忘区。开启后可从分区桌面右上角的齿轮直接进入「分屏布局」。

- 「分屏布局」会同时显示各个显示器的布局。点预览中的分区即可选中。拖动分隔线调整大小，拖动分区可以交换位置，也支持跨显示器交换。拆分、改名和删除在分区设置里完成，点击「应用分屏布局」生效。
- 在桌面的某个分区点「新增」，备忘就保存到该分区。分区改名或交换位置时，备忘会跟着分区。
- 添加分区时，先选「新建分区类型」，再点击添加方向。普通分区用于直接存放条目。视图分区从整个备忘库汇集某一种条目类型或收藏，编辑会保存到原条目。
- 空白分区可用于留白。图片分区可选择一张本地图片，桌面按原比例显示。图片使用选中的文件路径，移动图片文件后可在「分屏布局」中重新选择。
- 删除分区后，相邻分区会补满空间。普通分区的条目会回到主备忘区。如果布局里只有特殊分区，可以添加普通分区或关闭分屏来查看原有条目。
- 每块显示器会记住自己的分区、大小和内容，重新接上显示器时会恢复。

### 三级管理

普通分区的标题按「PlainDesk → 分区名 → 分支名」显示。每个分区默认使用 `main` 分支，已有条目和草稿会保留在 `main`。

点击标题最右端的分支名可以切换分支，也可以选择「新建分支」。例如，在「工作」分区从 `main` 切到「项目命令」，就会显示该分支下的条目。各分支独立保存条目、顺序和草稿。

## 升级、备份和取回备忘

安装版可以用同架构的新安装包覆盖升级。便携版可以将新 ZIP 解压到另一个文件夹再启动。两种方式默认都读取当前 Windows 账户下的同一份数据。在启动另一个副本前，先从托盘退出正在运行的 PlainDesk。

要卸载安装版，在 Windows 设置的「应用 → 已安装的应用」中找到 PlainDesk 并卸载。

在文件资源管理器地址栏输入 `%LOCALAPPDATA%\PlainDesk`，即可打开数据目录。完整备份时，先从托盘退出 PlainDesk，再复制整个目录。

| 文件或文件夹 | 保存什么 |
| --- | --- |
| `notes/` | 每条备忘的 UTF-8 TXT 正文，可用记事本打开 |
| `notes.index.json` | 条目的顺序、标题、类型、颜色等属性 |
| `draft.json`、`preferences.json` | 未保存的草稿和桌面设置 |
| `workspaces.json`、`draft-*.json` | 各显示器的分区布局和各分区的草稿 |
| `notes.text.backup.json` | 上次保存前的备忘数据快照 |
| `recycle/` | `1.0.1` 起归档通过条目菜单删除的正文和属性 |

**取回删掉的正文**时，在 `recycle` 下找到对应备忘，将原 TXT 复制到 `notes`。PlainDesk 会把它载入为新条目。原来的标题、类型和颜色可在同一归档目录的 `memo.json` 中查到。

**用外部编辑器改备忘**时，请以 UTF-8 保存。从 `1.0.1` 起，无法解码的 TXT 会留在原位置，其余条目可以继续使用。将该文件另存为 UTF-8 后，PlainDesk 会重新载入。

## 开发和维护

<details>
<summary>源码构建、目录和发布签名</summary>

### 从源码运行

在 Windows 上安装 .NET 10 SDK，然后在仓库根目录执行以下命令。

```powershell
dotnet run --project src/PlainDesk
dotnet build PlainDesk.sln -c Release
dotnet run --project tests/PlainDesk.Checks -c Release
```

### 代码结构

| 路径 | 职责 |
| --- | --- |
| [`src/PlainDesk/Desktop`](src/PlainDesk/Desktop) | 桌面列表、编辑页、资料区与布局 |
| [`src/PlainDesk/Entries`](src/PlainDesk/Entries) | 条目模型、复制、打开和执行 |
| [`src/PlainDesk/Storage`](src/PlainDesk/Storage) | TXT 存储、迁移、备份与恢复 |
| [`src/PlainDesk/Windows`](src/PlainDesk/Windows) | Windows 桌面挂接、显示器、托盘和登录启动 |
| [`src/PlainDesk/UI`](src/PlainDesk/UI) | 共享控件和主题 |
| [`src/PlainDesk/Settings`](src/PlainDesk/Settings)、[`src/PlainDesk/Extensions`](src/PlainDesk/Extensions) | 桌面设置和扩展管理 |
| [`tests/PlainDesk.Checks`](tests/PlainDesk.Checks)、[`installer`](installer) | 功能验收与 Inno Setup 安装脚本 |

界面使用 Windows Terminal 的 One Half Dark 配色，参考 Oh My Posh 的 Powerline 风格。英文和命令优先使用等宽字体，中文备忘使用微软雅黑。 [主题定义](src/PlainDesk/UI/DesktopTheme.cs)

项目资料见 [第一轮功能规格](docs/next-release.md)、[第二轮路线图](docs/planning/round-2-roadmap.md) 和 [本地文字扩展格式](docs/extensions.md)。

### 发布签名

分别为 `win-x64` 和 `win-arm64` 生成自包含的单文件应用，在各自的暂存目录放入应用、快速开始、.NET 许可和资料卡示例。使用发布证书和 RFC 3161 时间戳服务签署应用，再制作便携包与安装包。

```powershell
signtool sign /sha1 $thumbprint /fd SHA256 /tr $timestampUrl /td SHA256 "$stage\PlainDesk.exe"
$signCommand = 'signtool.exe sign /sha1 {0} /fd SHA256 /tr {1} /td SHA256 $f' -f $thumbprint, $timestampUrl
ISCC "/DReleaseDir=$stage" "/DReleaseArch=$arch" "/DReleaseVersion=$version" /DReleaseSigning "-splaindesk=$signCommand" installer\PlainDesk.iss
signtool verify /pa /v "$stage\PlainDesk.exe"
signtool verify /pa /v $setup
```

发布文件包含两个架构的安装包和便携 ZIP，以及 `SHA256SUMS.txt`。应在签名和打包完成后计算这些文件的 SHA-256。

</details>
