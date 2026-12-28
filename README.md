# EPLAN 工程与插件

`main` 分支统一管理 Y011、Y034、Y044、Yedz 的 EPLAN 工程、表格模板和插件源码。旧版 Y011 及相关资料保留在 `master` 分支。

## 工程入口

| 项目 | EPLAN |
| --- | --- |
| Y011 发射机 | [Y011.elk](Y011/EPLAN/Y011.elk) |
| Y034 排气台系统 | [Y034.elk](Y034/EPLAN/Y034.elk) |
| Y044 中性束离子源高压电源系统 | [Y044.elk](Y044/EPLAN/Y044.elk) |
| Yedz 部件编辑 | [edz_edit_cd.elk](Yedz/EPLAN/edz_edit_cd.elk) |

> **工程数据范围**
>
> 四个工程主库的 `XBlob.eod` 仅在本地保留。EPLAN 2026 打开副本时，页、连接和功能记录与原工程一致，但未自动生成这些文件。需要完整工程时，请使用对应版本的原始备份。

## 首次使用

在装有 Git 和 Git LFS 的电脑上运行以下命令。首次检出约需下载 511 MB 的 LFS 对象。

```powershell
git lfs install
git clone --branch main https://github.com/shiknevus/eplan.git
Set-Location -LiteralPath .\eplan
git lfs pull
git lfs fsck
```

在本地用 EPLAN 2026 打开对应的 `.elk`，并保留旁边完整的同名 `.edb` 目录。首次打开会创建索引和 `ProjectInfo.xml`。关闭工程后再提交或切换分支，避免数据库文件在操作期间发生变化。

## 版本管理范围

- 各项目的 `EPLAN` 和插件源码由根仓库管理。工程库链接文件 `.flk`、`.slk`、`.xlk` 随工程提交。
- 根目录的 `common`、`commondoc`、`output`、`tmp` 仅在本地保留。
- 项目下的 `PROD`、`doc`、`backup`、`buckup` 默认忽略。[Yedz 的表格和图框模板](Yedz/doc/output/fnbase/) 单独纳入版本管理。
- 所有 `.ema` 文件仅保存在本地。EPLAN 主库中验证过可重建的索引、锁文件和编译输出按根目录的 [.gitignore](.gitignore) 排除。Y044 保留 `Blob.eox` 和 `XBlob.eox`。大文件及换行规则见 [.gitattributes](.gitattributes)。

## ZBLabels 插件

[ZBLabels](plugins/ZBLabels/README.md) 用于 Y044 配电分机第 7 页的设备标注。使用 EPLAN Electric P8 2026.0.3 时，从仓库根目录运行以下 PowerShell 命令。

```powershell
.\plugins\ZBLabels\Build.ps1
git diff -- plugins/ZBLabels
```

编译结果位于 `plugins\ZBLabels\build`。确认后运行 `.\plugins\ZBLabels\Build.ps1 -Deploy` 部署至 `bin`，在 EPLAN 的 API 插件管理中注册或重新加载 DLL，再执行「检查标注」。切换分支不会自动替换已加载的 DLL。

历史版本标签为 `ZBLabels/v1.0.0` 和 `ZBLabels/v1.1.0`。两个标签均早于目录迁移，源码位于标签根目录下的 `ZBLabels`。
