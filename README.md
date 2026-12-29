# Y034 · 排气老炼电源系统

工程入口为 [EPLAN/Y034.elk](EPLAN/Y034.elk)，请保留同目录的 `Y034.edb`。

- 本机工作树位于仓库根目录下的 `2026/Y034/`，对应 `Y034` 分支。在本目录运行 `git status` 检查改动，提交前关闭工程。
- 本机 Cable proD 工程位于 `PROD/Y034_PROD/Y034_PROD.hxproj`，配套连接文件位于 `PROD/Library/Y034_Link_20261224.hxcn`。更换目录后请一并核对工程入口、库连接和 `PROD/source/` 下的宏路径。
- 数据库文件由 Git LFS 管理。检出后可运行 `git lfs pull`。
- 主库 `EPLAN/Y034.edb/XBlob.eod` 仅在本机保留。完整恢复需要同一版本的原始工程资料。
- 工程库链接文件和子库索引随工程保存。
