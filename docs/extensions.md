# PlainDesk 本地文字扩展

在托盘中打开「扩展管理」，选择「安装 JSON 扩展」。安装后，扩展文字出现在常用区域下方。已分配资料屏时，扩展会显示在资料屏。扩展管理也提供停用、启用和卸载。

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

安装状态保存在数据目录的 `extensions` 子目录。扩展管理会显示无法加载的文件。可直接试用仓库里的[资料卡示例](../samples/extensions/reference-card.json)。
