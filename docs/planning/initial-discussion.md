我想把我的桌面改造为一个可以纯文本的东西，你提一些建议

我会按文字壁纸、可更新的桌面便签、键盘启动器这三种用法，看看哪种最适合你的 Windows 桌面。
◦ Browsing the web
• Searched the web for site:support.microsoft.com Windows change desktop background picture solid color desktop icons s…
我建议把两块屏幕做成 主屏留白，副屏放文字。主屏用深灰纯色背景，隐藏桌面图标。副屏左上角放几行待办和随手记，开机后一眼就能看到。Windows 支持按屏幕设置不同的图片背景。Windows 背景设置 (https://support.microsoft.com/en-au/windows/experience/personalization/change-the-desktop-background-in-windows) · 隐藏桌面图标 (https://support.microsoft.com/en-us/windows/experience/personalization/customize-the-desktop-icons-in-windows)

可以按你想怎么用文字来选：

1. 只想要文字壁纸。用 desktop.txt 编辑内容，需要更新时手动运行一个小脚本，把文字生成静态壁纸。日常无需后台程序。
2. 想随手改待办。让 Rainmeter 读取 desktop.txt，在副屏显示。你用记事本编辑并保存，桌面上的文字就能刷新。Rainmeter 需要在后台运行。Rainmeter 文字显示 (https://docs.rainmeter.net/manual/meters/string/) · 读取文本文件 (https://docs.rainmeter.net/snippets/read-write-file/)
3. 想用键盘操作桌面。隐藏图标后，先用 Windows 开始菜单搜索应用。如果还想在一个输入框里找文件、打开设置和运行命令，可以用 PowerToys 命令面板。PowerToys 命令面板 (https://learn.microsoft.com/en-us/windows/powertoys/command-palette/overview)

考虑到你刚关掉 Wallpaper Engine，我会先从第 1 种开始。副屏只放今天最想完成的三件事和几行随手记。如果你发现自己一天要改好几次，再换成实时更新的版本。