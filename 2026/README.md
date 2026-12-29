# 2026 年 EPLAN 工程

点击分支名查看对应工程的文件和提交记录。本机从仓库根目录按下表打开 `.elk`，保留入口旁的同名 `.edb` 工程库。

| 分支 | 工程 | 本机入口 |
| --- | --- | --- |
| [Y011](https://github.com/shiknevus/eplan/tree/Y011) | 250 kW 发射机 | `2026/Y011/EPLAN/Y011.elk` |
| [Y034](https://github.com/shiknevus/eplan/tree/Y034) | 排气老炼电源系统 | `2026/Y034/EPLAN/Y034.elk` |
| [Y042](https://github.com/shiknevus/eplan/tree/Y042) | FPGA 采集与闭环控制系统 | `2026/Y042/EPLAN/Y042.elk` |
| [Y044](https://github.com/shiknevus/eplan/tree/Y044) | 120 keV 中性束离子源高压电源控制系统 | `2026/Y044/EPLAN/Y044.elk` |
| [Yedz](https://github.com/shiknevus/eplan/tree/Yedz) | 部件编辑与表格模板 | `2026/Yedz/EPLAN/edz_edit_cd.elk` |

各工程使用独立工作树。仅检出 `main` 会看到本索引，工程数据需按[仓库说明](../README.md)分别检出，并补齐本机保留的 `XBlob.eod` 等资料。

[ZBPlugins](../plugins/ZBPlugins/README.md) 由根目录统一维护。PDF 输出到各工程自己的 `doc/output/`，例如 `2026/Y042/doc/output/`。
