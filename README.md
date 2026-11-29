# PlainDesk

PlainDesk 是一个铺满 Windows 主屏的纯文本备忘桌面。普通应用窗口可以盖住它，切回桌面时就能使用。Windows 任务栏照常可用。

## 使用

1. 双击 `artifacts\win-x64\PlainDesk.exe`，然后切回桌面。
2. 点「新增」写入命令、路径或多行文字。点条目旁的「编辑」修改正文。
3. 单击条目的正文区域复制全文。桌面预览最多显示三行，复制会保留预览里省略的内容和缩进。
4. 点「排序」，再用上下箭头调整条目顺序。每次移动都会保存。
5. 要关闭 PlainDesk，右击系统托盘中的 PlainDesk 图标，选「退出 PlainDesk」。

备忘和顺序保存在 `%LOCALAPPDATA%\PlainDesk\notes.json`。

## 外观

桌面使用 Windows Terminal 的 One Half Dark 配色，页头和状态色参考 Oh My Posh 的 Powerline 分段。命令优先使用 JetBrainsMono Nerd Font，中文备忘使用微软雅黑。颜色和字体定义在 `DesktopTheme.cs`。

## 构建

使用支持 .NET 8 的 .NET SDK。在 Windows 上执行以下命令可生成自包含的 x64 版本。

```powershell
dotnet build -c Release
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=embedded -o artifacts/win-x64
```
