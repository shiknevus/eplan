# EPLAN 插件

每个插件独占一个子目录。当前项目为 [ZBLabels](ZBLabels/README.md)，用于 Y044 第 7 页的设备标注。

## 目录与版本

- Git 管理源码、构建脚本和使用说明。各插件的 `build` 是编译输出，`bin` 是本机 EPLAN 加载目录，两者都不入库。
- 已用 `ZBLabels/v1.0.0` 和 `ZBLabels/v1.1.0` 标记两个历史源码版本。后续版本沿用 `插件名/v主版本.次版本.修订号`。
- 本机加载路径为 `D:\eplanprj\plugins\ZBLabels\bin\Eplan.EplAddIn.ZBLabels11.dll`。切换 Git 分支不会自动替换运行中的 DLL。

## 构建和更新

在仓库根目录使用 PowerShell 进入插件目录后执行以下命令。

```powershell
Set-Location -LiteralPath .\plugins
.\ZBLabels\Build.ps1
git status --short
git diff -- ZBLabels
```

确认构建结果后，执行 `.\ZBLabels\Build.ps1 -Deploy` 将新编译的 DLL 复制到该插件的 `bin` 目录。在 EPLAN 的 API 插件管理中首次注册或重新加载对应 DLL，再运行「检查标注」验证。插件升级前保留当前可用的 DLL，便于回退。

初始两个历史标签保留了当时的构建脚本和说明。检出历史标签后直接执行对应的 Build.ps1，按该版本的程序集名称选择生成的文件。不要同时加载两个提供相同命令的版本。
