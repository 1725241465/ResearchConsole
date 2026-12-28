# Research Console · 科研终端

Windows x64 双栏桌面工具，用于只读查看 Antigravity 与 Codex 的公开消息。当前归档版本为 **v1.2.0**。

## 运行

在装有 .NET Framework 4.8 的 Windows 电脑上运行 [科研终端.exe](./科研终端.exe)。原生版无需 Python、浏览器或本地 HTTP 服务。再次启动会唤醒已打开的窗口。

| 操作 | 说明 |
| --- | --- |
| 实时查看 | 每 2 秒检查最近 8 个会话，每个会话读取日志末尾 2 MiB，每栏显示最近 30 条 |
| 历史查询 | 可选近 1 小时、6 小时、24 小时、7 天或全部历史。按消息时间筛选，按需建立内存索引，每页 30 条 |
| 分类与会话 | 支持决策、核验、关注、修正、进度、回复等筛选，也可以固定会话 |
| 搜索 | Ctrl+F 定位搜索框，输入后自动查询，Enter 立即查询，Esc 清空。英文不区分大小写，按连续文本匹配，摘要和展开内容均高亮 |
| 暂停 | 实时模式下按空格暂停或恢复。历史模式用“刷新历史”更新快照 |

## 数据与限制

程序按当前 Windows 用户目录读取以下位置。

- Codex 使用 `.codex/sessions/YYYY/MM/DD/rollout-*.jsonl` 中已完成的助理进度和答复。
- Antigravity 使用 `.gemini/antigravity/brain/<会话编号>/.system_generated/logs/transcript.jsonl` 中已完成的公开回复。

仓库不含本机会话数据。分类基于关键词，可能误判，不能作为科研核验结论。历史范围取决于客户端保留的日志和格式，单条超过 2 MiB 的记录可能跳过。默认正文展示上限为 12000 个字符，历史关键词检索会读取可解析消息的完整正文。

## 构建与测试

关闭正在运行的程序后，在仓库根目录使用 PowerShell 运行 `.\build.ps1`。脚本使用 Windows .NET Framework 自带的 64 位 C# 编译器，重新生成图标及程序文件。也可以通过 `-OutputName` 指定其他文件名以保留归档程序。

- [Desktop.cs](Desktop.cs) 实现 WPF 界面、交互和高亮。
- [Reader.cs](Reader.cs) 和 [History.cs](History.cs) 实现只读解析、分类、索引和搜索。
- [Check.cs](Check.cs) 和 [ViewCheck.cs](ViewCheck.cs) 为独立测试入口，编译时引用桌面程序，界面测试还需引用 WPF 程序集。测试依赖两端已有日志，部分断言依赖实际历史记录数量和内容。
- [server.py](server.py)、[index.html](index.html)、[check.py](check.py) 和 [启动科研终端.bat](启动科研终端.bat) 留存早期网页版。网页服务只监听本地 8765 端口，功能与桌面版不同。

## 版本留档

| 版本 | 归档内容 |
| --- | --- |
| v1.2 | 关键词搜索与高亮，含源码和可执行文件 |
| v1.1 | 时间范围、分类及分页，保留原有 EXE 备份 |
| v1.0 | 双栏实时监控，保留原有 EXE 备份 |

历史版本仅有二进制备份，未重建早期源码。要运行旧版，请复制对应的 .exe.bak 文件并从副本名称去掉末尾的 .bak。可用 [SHA256SUMS.txt](SHA256SUMS.txt) 核对三个程序文件。
