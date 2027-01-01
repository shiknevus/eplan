# EPLAN 工程与插件

根目录的 `main` 分支管理公共配置、文档和 [ZBPlugins](plugins/ZBPlugins/README.md)。[2026 年工程索引](2026/README.md)列出了 Y011、Y034、Y042、Y044 和 Yedz 的入口及分支链接。

每个工程目录都是独立的 Git 工作树。例如，`2026/Y034` 对应分支 `Y034`，跟踪 `origin/Y034`。各工作树有独立的暂存区。在 VS Code 源代码管理中先选择对应的仓库，再暂存文件。

## 日常使用

关闭对应的 EPLAN 工程后再检查和提交。根目录的状态只反映公共文件和插件，进入工程目录即可操作对应分支。

```powershell
git worktree list
git status -sb
git -C 2026/Y034 status -sb
git -C 2026/Y034 diff --cached --name-status
```

不要把单工程分支直接合并进 `main`，也不要在原目录切换到拆分前的版本。查看旧版本时请使用仓库外的新工作树。项目工作树依赖根目录的 `.git`。

## 迁移已有工作树

其他电脑拉取 `main` 后，已有工作树仍在原位置。先关闭 EPLAN 和 Cable proD，确认 `git worktree list` 中的路径，在仓库根目录执行以下命令。已经迁移的目录会跳过。移动后从新路径打开工程，检查本机的绝对路径和库连接。

```powershell
foreach ($id in 'Y011','Y034','Y042','Y044','Yedz') {
    if (!(Test-Path -LiteralPath "./$id/.git" -PathType Leaf)) { continue }
    if (Test-Path -LiteralPath "./2026/$id") { throw "目标目录已存在 2026/$id" }
    git worktree move "./$id" "./2026/$id"
    if ($LASTEXITCODE -ne 0) { throw "请检查 $id 的工作树状态" }
}
git worktree list
```

## 在新电脑上检出

安装 Git 和 Git LFS，在空目录的上一级执行。已有工作树无需重复创建。

```powershell
git lfs install
git clone --branch main https://github.com/shiknevus/eplan.git .eplanprj
Set-Location -LiteralPath .\.eplanprj
foreach ($id in 'Y011','Y034','Y042','Y044','Yedz') {
    git worktree add --track -b $id "./2026/$id" "origin/$id"
    if ($LASTEXITCODE -ne 0) { throw "请检查 $id 的工作树和 LFS 状态" }
}
git worktree list
```

## 新建工程

以 `2026/Y099` 为例，确认目录和同名分支都不存在，在根目录的 `.gitignore` 增加 `/2026/Y099/`，运行 `git worktree add --orphan -b Y099 ./2026/Y099`。在新工作树中设置工程级 `.gitignore` 和 Git LFS 的 `.gitattributes`，然后导入审核过的文件并提交。用 `git -C 2026/Y099 push -u origin Y099` 发布。同步更新年度索引、VS Code 的仓库清单和首次检出命令。

## 版本管理范围

- 工程库链接文件 `.flk`、`.slk`、`.xlk` 随对应工程提交。保留同名 `.edb` 目录。主库 `XBlob.eod` 仅在本机保存，完整恢复需要对应版本的原始资料。
- 根目录的 `common`、`commondoc`、`input`、`output`、`temp` 仅在本地保留。
- 项目下的 `PROD`、`doc`、`backup`、`buckup` 默认忽略。Yedz 分支单独管理[七份 V2 表格和封面](https://github.com/shiknevus/eplan/tree/Yedz/doc/output/fnbase)，同时保留 `doc/output/fnextra/` 的纳管规则。
- 所有 `.ema` 文件仅保存在本地。EPLAN 主库中验证过可重建的索引、锁文件和编译输出按各工作树的忽略规则排除。Y044 保留 `Blob.eox` 和 `XBlob.eox`。大文件及换行规则见对应工作树的 `.gitattributes`。

## ZBPlugins 插件

[ZBPlugins 5.1.0](plugins/ZBPlugins/README.md) 页签有 9 个功能组和 34 个按钮。「3D安装」位于「3D布线」左侧，也可以在「无槽布线路径」窗口左上角展开。加载插件不会自动写入工程。表格间的蓝色点状手柄可拖动，双击复位。接口管理器在导入有效表格后读取工程，三维查线可先查看走向。耗时记录见注册 DLL 旁的 `logs\ZBPlugins.log`。

- 「2D布局标注」提供检查标注、自动标注和布局明细。「项目核查」只读检查当前工程。检查标注、布局明细和核查结果支持从明细行定位到相应的图纸或三维对象。
- 「文件导出」保留一键分册 PDF。「PDF 导出选项」可合并全工程、选页或指定分册，设置颜色、输出目录和文件名。「一键导出 STP」仅导出选中或当前打开的布局空间。
- 「接线与报表」提供端子上下方向、补建报表模板和报表页属性。「宏管理」提供校准宏路径、生成窗口宏和批量导出 EDZ。
- 「[EDZ 管理](plugins/ZBPlugins/EDZ.md)」提供资源浏览、多部件提取、可视化预览、批量标准化、批量导入、版本比较、质量检查及 STEP 转 EDZ 向导。导入默认选择独立库，先预检再确认写入。
- 「[3D安装](plugins/ZBPlugins/README.md#3d安装)」提供导轨智能插入、成组移动、移位前接线核对和布线差异检查。「推荐位置…」按可用空间和接线距离比较多个位置，带入排布预览后再确认。移位后可从差异表进入局部重布线。
- 「[电气设计](plugins/ZBPlugins/README.md#电气设计)」支持导入接口表、检查连接器针脚和追踪跨页电路，只读核对多线原理图并导出结果。
- 「3D布线」增加[布线前检查和三维查线](plugins/ZBPlugins/README.md#布线前检查和三维查线)、局部重布线、布线工艺检查和[智能线束规划](plugins/ZBPlugins/README.md#智能线束规划)。重布需逐条勾选并确认，若未勾选的连接也被联动修改则回滚。
- 「3D布线 → [无槽布线路径](plugins/ZBPlugins/README.md#无槽布线路径)」在原模型上按连接或自由选点，查看两端出线方向，按需加入扎带位置。默认按模型深度显示路径，勾选「显示遮挡段」可追踪被挡住的部分。预览优先使用高性能显卡，窗口底部显示实际使用的 GPU。确认生成后，使用 EPLAN 的「生成布线路径网络」和布线命令。
- 原理图编辑、更新模型视图、生成项目报表和按布局空间布线使用 EPLAN 原生命令。生成前检查工作范围和关联数据，生成后复核接线表和线长。

点击「一键导出 PDF」，插件按主高层代号和主位置代号的组合对当前工程全部页面分册，保存到项目的 `doc\output`。文件名为 `高层代号_位置代号_时间戳.pdf`，无代号时使用工程名。标注按当前页、选中视图或视图部件补齐，优先使用随位号移动的 EPLAN 原生直引线。核查、宏路径和 EDZ 可使用工程自己的规则或清单，日常操作无需预置专用清单。

使用 EPLAN Electric P8 2026.0.3 和 Rust x64 工具链时，从仓库根目录运行以下 PowerShell 命令。

```powershell
.\plugins\ZBPlugins\Build.ps1
git diff -- plugins/ZBPlugins
```

运行 `.\plugins\ZBPlugins\Build.ps1 -TestDialogs -Deploy` 可在窗口测试通过后将编译结果从 `build` 同步到 `bin`。让插件 DLL 与 `ZBPlugins.Layout.exe` 保持同目录。首次安装时，在 EPLAN 的 API 插件管理中注册 `ZBPlugins.2026.v50.dll`。此名称与原 v46 入口均可作为 `ZBPlugins.dll` 的硬链接，只注册一个入口。目录不支持硬链接时可使用原名。更新同一路径的 DLL 后，保存工程并完全退出再启动 EPLAN。更换入口路径时才需先注销旧入口。切换分支不会自动替换已加载的 DLL。

历史版本标签为 `ZBLabels/v1.0.0` 和 `ZBLabels/v1.1.0`。两个标签均早于目录迁移，源码位于标签根目录下的 `ZBLabels`。
