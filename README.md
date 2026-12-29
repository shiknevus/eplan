# EPLAN 工程与插件

根目录使用 `main` 分支管理公共配置、文档和插件。每个工程目录都是同名分支的独立 Git 工作树，拥有自己的暂存区。在 VS Code 源代码管理中先选择对应的仓库，再暂存文件。

| 目录与分支 | 工程 | 相对工程目录的入口 |
| --- | --- | --- |
| [Y011](https://github.com/shiknevus/eplan/tree/Y011) | 250 kW 发射机 | `EPLAN/Y011.elk` |
| [Y034](https://github.com/shiknevus/eplan/tree/Y034) | 排气老炼电源系统 | `EPLAN/Y034.elk` |
| [Y042](https://github.com/shiknevus/eplan/tree/Y042) | FPGA 采集与闭环控制系统 | 首次拆分只提交配置，工程数据待导入 |
| [Y044](https://github.com/shiknevus/eplan/tree/Y044) | 120 keV 中性束离子源高压电源控制系统 | `EPLAN/Y044.elk`，使用前核对工程入口 |
| [Yedz](https://github.com/shiknevus/eplan/tree/Yedz) | 部件编辑和表格模板 | `EPLAN/edz_edit_cd.elk` |

## 日常使用

关闭对应的 EPLAN 工程后再检查和提交。根目录的状态只反映公共文件和插件，进入工程目录即可操作对应分支。

```powershell
git worktree list
git status -sb
git -C Y034 status -sb
git -C Y034 diff --cached --name-status
```

不要把单工程分支直接合并进 `main`，也不要在原目录切换到拆分前的版本。查看旧版本时请使用仓库外的新工作树。项目工作树依赖根目录的 `.git`，移动时请保持关联有效。

## 在新电脑上检出

安装 Git 和 Git LFS，在空目录的上一级执行。已有工作树无需重复创建。

```powershell
git lfs install
git clone --branch main https://github.com/shiknevus/eplan.git .eplanprj
Set-Location -LiteralPath .\.eplanprj
foreach ($id in 'Y011','Y034','Y042','Y044','Yedz') {
    git worktree add --track -b $id "./$id" "origin/$id"
    if ($LASTEXITCODE -ne 0) { throw "请检查 $id 的工作树和 LFS 状态" }
}
git worktree list
```

## 新建工程

确认目标目录和同名分支都不存在。以新编号 `Y099` 为例，在根目录运行 `git worktree add --orphan -b Y099 ./Y099`。先在新工作树中设置工程级 `.gitignore` 和 Git LFS 的 `.gitattributes`，然后导入审核过的文件并提交。用 `git -C Y099 push -u origin Y099` 发布。请在根目录的 `.gitignore` 增加 `/Y099/`，并将新工程加入本表和首次检出清单。

## 版本管理范围

- 工程库链接文件 `.flk`、`.slk`、`.xlk` 随对应工程提交。保留同名 `.edb` 目录。主库 `XBlob.eod` 仅在本机保存，完整恢复需要对应版本的原始资料。
- 根目录的 `common`、`commondoc`、`output`、`temp` 仅在本地保留。
- 项目下的 `PROD`、`doc`、`backup`、`buckup` 默认忽略。Yedz 的 [JL、DL、MX、通用目录及三册封面](Yedz/doc/output/fnbase/)和[图框及其他表格](Yedz/doc/output/fnextra/)单独纳入版本管理。
- 所有 `.ema` 文件仅保存在本地。EPLAN 主库中验证过可重建的索引、锁文件和编译输出按各工作树的忽略规则排除。Y044 保留 `Blob.eox` 和 `XBlob.eox`。大文件及换行规则见对应工作树的 `.gitattributes`。

## ZBPlugins 插件

[ZBPlugins](plugins/ZBPlugins/README.md) 页签提供「2D布局标注」「项目核查」「文件导出」三个功能组。点击「一键导出 PDF」，插件按主高层代号和主位置代号的组合对当前工程全部页面分册，保存到项目的 `doc\output`。文件名为 `高层代号_位置代号_时间戳.pdf`，如 `Y042_Prod_20261229_185358.pdf`。导出前可用「核查当前工程」只读核对当前数据。标注可按当前页、选中视图或视图部件补标，Y044 第 7 页保留断路器原生引线。

使用 EPLAN Electric P8 2026.0.3 和 Rust x64 工具链时，从仓库根目录运行以下 PowerShell 命令。

```powershell
.\plugins\ZBPlugins\Build.ps1
git diff -- plugins/ZBPlugins
```

运行 `.\plugins\ZBPlugins\Build.ps1 -Deploy` 可将编译结果从 `build` 同步到 `bin`。将 `ZBPlugins.dll` 与 `ZBPlugins.Layout.exe` 放在同一目录。在 EPLAN 的 API 插件管理中先注销旧版，再注册新 DLL。切换分支不会自动替换已加载的 DLL。

历史版本标签为 `ZBLabels/v1.0.0` 和 `ZBLabels/v1.1.0`。两个标签均早于目录迁移，源码位于标签根目录下的 `ZBLabels`。
