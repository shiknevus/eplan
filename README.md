# Yedz · 部件编辑与表格模板

工程入口为 [EPLAN/edz_edit_cd.elk](EPLAN/edz_edit_cd.elk)，请保留同目录的 `edz_edit_cd.edb`。

本分支的 [fnbase](doc/output/fnbase/) 包含三册封面、目录和 JL、DL、MX 表格。另为 `doc/output/fnextra/` 保留版本管理规则。其他输出留在本机。

- 本机工作树位于仓库根目录下的 `2026/Yedz/`，对应 `Yedz` 分支。在本目录运行 `git status` 检查改动，提交前关闭工程。
- 数据库文件由 Git LFS 管理。检出后可运行 `git lfs pull`。
- 主库 `EPLAN/edz_edit_cd.edb/XBlob.eod` 仅在本机保留。完整恢复需要同一版本的原始工程资料。
- 工程库链接文件和子库索引随工程保存。
