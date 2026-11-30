# PlainDesk 本地文字扩展

PlainDesk 启动时读取本地文字扩展，并把启用的扩展显示在参考区。已分配资料屏时，扩展会显示在资料屏。

## 编写一个资料卡

将下方内容存为 UTF-8 JSON 文件。

```json
{
  "apiVersion": 1,
  "id": "my-reference",
  "title": "项目资料",
  "type": "text-region",
  "text": "项目目录\nD:\\Projects\\PlainDesk"
}
```

版本 1 提供只读文字区域。`id` 在本机唯一，最多 48 个小写字母、数字或连字符。`title` 最多 80 个字符，`text` 最多 20,000 个字符。使用 `\n` 在正文中换行。

## 安装与启用

新数据目录默认是 `%LOCALAPPDATA%\PlainDesk-Rust`。把清单包在含有 `manifest` 和 `enabled` 的 JSON 对象里，并将文件保存为 `extensions/extension-<id>.json`。在仓库根目录执行下面的 PowerShell 命令可安装示例。

```powershell
$extensions = Join-Path $env:LOCALAPPDATA 'PlainDesk-Rust\extensions'
$manifest = Get-Content -LiteralPath 'samples/extensions/reference-card.json' -Raw -Encoding utf8 | ConvertFrom-Json
New-Item -ItemType Directory -Force -Path $extensions | Out-Null
@{ manifest = $manifest; enabled = $true } | ConvertTo-Json -Depth 5 |
    Set-Content -Encoding utf8 -LiteralPath (Join-Path $extensions "extension-$($manifest.id).json")
```

将 `enabled` 改为 `false` 后重启可停用。旧版本安装的扩展也会被读取，同 ID 的新目录记录优先，包括停用记录。应用会在状态栏报告无效的扩展文件。
