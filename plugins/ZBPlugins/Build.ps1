[CmdletBinding()]
param(
    [string]$EplanBin = $env:EPLAN_BIN,
    [switch]$Deploy,
    [switch]$TestDialogs
)
$ErrorActionPreference = 'Stop'
if ([string]::IsNullOrWhiteSpace($EplanBin)) {
    $platform = 'HKLM:\SOFTWARE\EPLAN\EPLAN W3\Platform'
    $versions = Get-ChildItem -LiteralPath $platform -ErrorAction SilentlyContinue |
        Where-Object { $_.PSChildName -match '^\d+(\.\d+){1,3}$' } |
        Sort-Object { [version]$_.PSChildName } -Descending
    foreach ($version in $versions) {
        $directories = Join-Path $version.PSPath 'SystemDirectories'
        $root = (Get-ItemProperty -LiteralPath $directories -Name Root -ErrorAction SilentlyContinue).Root
        if ($root -and (Test-Path -LiteralPath (Join-Path $root 'Eplan.EplApi.DataModelu.dll') -PathType Leaf)) {
            $EplanBin = $root
            break
        }
    }
}
if ([string]::IsNullOrWhiteSpace($EplanBin)) { throw '没有找到 EPLAN 平台，请使用 -EplanBin 指定平台 Bin 目录。' }
Write-Output "EPLAN SDK $EplanBin"
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$compiler = Join-Path $framework 'csc.exe'
$assembly = 'ZBPlugins.dll'
$buildDir = Join-Path $PSScriptRoot 'build'
$output = Join-Path $buildDir $assembly
$rust = Join-Path $PSScriptRoot 'engine'
$engine = 'ZBPlugins.Layout.exe'
$localRust = Join-Path $PSScriptRoot '..\..\common\tools\rust-gnu-x64\bin'
if (!(Get-Command cargo.exe -ErrorAction SilentlyContinue) -and (Test-Path -LiteralPath "$localRust\cargo.exe")) {
    $env:Path = "$localRust;$env:Path"
}
if (!(Get-Command cargo.exe -ErrorAction SilentlyContinue)) { throw '需要 Rust x64 工具链和 Cargo。' }
$cargoArgs = @('--manifest-path', "$rust\Cargo.toml", '--target-dir', "$rust\target", '--locked', '--offline')
& cargo.exe test @cargoArgs
if ($LASTEXITCODE -ne 0) { throw 'Rust 排版测试未通过。' }
& cargo.exe build --release @cargoArgs
if ($LASTEXITCODE -ne 0) { throw 'Rust 编译失败。' }
$references = 'Base','DataModel','System','Starter','HEServices','AF','Gui','MasterData' | ForEach-Object {
    $path = Join-Path $EplanBin "Eplan.EplApi.$($_)u.dll"
    if (!(Test-Path -LiteralPath $path -PathType Leaf)) { throw "找不到 EPLAN 程序集 $path" }
    "/r:$path"
}
New-Item -ItemType Directory -Force -Path $buildDir | Out-Null
$pdfTests = Join-Path $buildDir 'ZBPlugins.PdfTests.exe'
& $compiler /nologo /codepage:65001 /platform:x64 /target:exe "/out:$pdfTests" "$PSScriptRoot\PdfOutput.cs" "$PSScriptRoot\tests\PdfOutputTests.cs"
if ($LASTEXITCODE -ne 0) { throw 'PDF 测试编译失败。' }
& $pdfTests
if ($LASTEXITCODE -ne 0) { throw 'PDF 分组和文件输出测试未通过。' }
# Only the blank native settings schema is included from the catalog.
$defaults = Join-Path $PSScriptRoot 'catalog\ReportDefaults.xml'
$resources = "/resource:$defaults,ZBPlugins.ReportDefaults.xml"
$rules = 'ToolRules.cs','LibraryPaths.cs','EdzArchive.cs','EdzRepack.cs','AuditRules.cs','AuditReport.cs','DetailGrid.cs'
$ruleSources = $rules | ForEach-Object { Join-Path $PSScriptRoot $_ }
$ruleTests = Join-Path $buildDir 'ZBPlugins.ToolRulesTests.exe'
& $compiler /nologo /codepage:65001 /platform:x64 /target:exe /r:System.Xml.Linq.dll "/out:$ruleTests" $resources $ruleSources "$PSScriptRoot\tests\ToolRulesTests.cs"
if ($LASTEXITCODE -ne 0) { throw '工程工具测试编译失败。' }
& $ruleTests
if ($LASTEXITCODE -ne 0) { throw '方向判断、导出及清单测试未通过。' }
$routing = 'RouteGeometry.cs','RouteGrid.cs','RouteDetour.cs','RoutePlanner.cs'
$routingSources = $routing | ForEach-Object { Join-Path $PSScriptRoot $_ }
$routingTests = Join-Path $buildDir 'ZBPlugins.RouteTests.exe'
& $compiler /nologo /codepage:65001 /platform:x64 /target:exe "/out:$routingTests" $routingSources "$PSScriptRoot\tests\RoutePlannerTests.cs"
if ($LASTEXITCODE -ne 0) { throw '三维布线路径测试编译失败。' }
& $routingTests
if ($LASTEXITCODE -ne 0) { throw '三维布线路径测试未通过。' }
$mounting = 'RailPlan.cs','RailWires.cs'
$railSources = $mounting | ForEach-Object { Join-Path $PSScriptRoot $_ }
$railTests = Join-Path $buildDir 'ZBPlugins.RailTests.exe'
& $compiler /nologo /codepage:65001 /platform:x64 /target:exe /r:System.Xml.Linq.dll "/out:$railTests" $railSources "$PSScriptRoot\tests\RailTests.cs"
if ($LASTEXITCODE -ne 0) { throw '导轨与接线检查测试编译失败。' }
& $railTests
if ($LASTEXITCODE -ne 0) { throw '导轨与接线检查测试未通过。' }
# Compile once, then embed the bytecode in both the add-in and its tests.
# The shadow-copied DLL does not need a shader compiler or auxiliary files.
$shaderCompiler = Join-Path $buildDir 'ZBPlugins.CompilePreview.exe'
& $compiler /nologo /codepage:65001 /platform:x64 /target:exe "/out:$shaderCompiler" "$PSScriptRoot\tools\CompilePreview.cs"
if ($LASTEXITCODE -ne 0) { throw '预览着色器编译工具生成失败。' }
& $shaderCompiler "$PSScriptRoot\RouteModel.hlsl" $buildDir
if ($LASTEXITCODE -ne 0) { throw '三维预览着色器编译失败。' }
$resources = @($resources)
foreach ($shader in 'Project','Light','Screen','Resolve') {
    $resources += "/resource:$buildDir\$shader.cso,ZBPlugins.$shader.cso"
}
$files = $rules + $routing + $mounting + 'Layout.cs','PageLabels.cs','NativeLeaders.cs','ProjectAudit.cs','AuditDialog.cs','PdfOutput.cs','PdfExport.cs','Addin.cs',
    'RailNative.cs','RailConnections.cs','RailPlacement.cs','RailCommands.cs','RailView.cs','RailDialog.cs','RailDiffDialog.cs',
    'PluginTheme.cs','PaneSplit.cs','ToolUi.cs','CommandHost.cs','NativeProgress.cs','Navigation.cs','LabelReview.cs','TerminalDirection.cs','LayoutDetails.cs','NativeTemplates.cs',
    'DuctlessRoutes.cs','RouteDialog.cs','RouteSelection.cs','RouteView.cs','RouteStrokes.cs','RouteModel.cs','ModelRaster.cs','GpuRaster.cs','GpuRaster.Native.cs',
    'ReportFields.cs','MacroAlignment.cs','MacroExport.cs','PackageExport.cs','StepExport.cs','PdfOptionsDialog.cs'
$sources = $files | ForEach-Object {
    Join-Path $PSScriptRoot $_
}
$desktop = @("/r:$framework\WPF\PresentationCore.dll", "/r:$framework\WPF\WindowsBase.dll",
    '/r:System.Windows.Forms.dll', '/r:System.Drawing.dll', '/r:System.Xml.Linq.dll', '/r:System.Data.dll')
# EPLAN caches both module name and file name in the running AppDomain.
# Give this release a fresh identity while retaining the stable DLL path.
$entry = 'ZBPlugins.2026.v46.dll'
$module = Join-Path $buildDir $entry
& $compiler /nologo /codepage:65001 /platform:x64 /optimize+ /target:library $desktop $references $resources "/out:$module" $sources
if ($LASTEXITCODE -ne 0) { throw '编译失败，未部署。' }
$activationTests = Join-Path $buildDir 'ZBPlugins.AddInLoadTests.exe'
& $compiler /nologo /codepage:65001 /platform:x64 /optimize+ /target:exe $references "/out:$activationTests" "$PSScriptRoot\tests\AddInLoadTests.cs"
if ($LASTEXITCODE -ne 0) { throw '插件加载测试编译失败，未部署。' }
& $activationTests ($EplanBin.TrimEnd('\')) $module
if ($LASTEXITCODE -ne 0) { throw 'EPLAN 插件入口实例化或注册测试失败，未部署。' }
Move-Item -LiteralPath $module -Destination $output -Force
if ($TestDialogs) {
    $dialogTests = Join-Path $buildDir 'ZBPlugins.RouteDialogTests.exe'
    & $compiler /nologo /codepage:65001 /platform:x64 /optimize+ /target:exe /main:RouteDialogTests $desktop $references $resources "/out:$dialogTests" $sources "$PSScriptRoot\tests\RouteDialogTests.cs" "$PSScriptRoot\tests\RouteDepthTests.cs" "$PSScriptRoot\tests\RailDialogTests.cs"
    if ($LASTEXITCODE -ne 0) { throw '插件窗口测试编译失败。' }
    & $dialogTests ($EplanBin.TrimEnd('\'))
    if ($LASTEXITCODE -ne 0) { throw '插件窗口测试未通过。' }
}
Copy-Item -LiteralPath "$rust\target\release\zb-layout.exe" -Destination "$buildDir\$engine" -Force
$identity = [Reflection.AssemblyName]::GetAssemblyName($output)
Write-Output "编译完成 $output ($($identity.Version))"
if ($Deploy) {
    $runtimeDir = Join-Path $PSScriptRoot 'bin'
    New-Item -ItemType Directory -Force -Path $runtimeDir | Out-Null
    foreach ($name in $engine,$assembly) {
        $source = Join-Path $buildDir $name
        $live = Join-Path $runtimeDir $name
        Copy-Item -LiteralPath $source -Destination $live -Force
        if ((Get-FileHash -LiteralPath $source).Hash -ne (Get-FileHash -LiteralPath $live).Hash) {
            throw "部署后的文件校验失败 $name"
        }
    }
    $dll = Join-Path $runtimeDir $assembly
    $p8 = Join-Path $runtimeDir $entry
    # This is a second name for the same file, not a second installation.
    if (!(Test-Path -LiteralPath $p8)) {
        try {
            New-Item -ItemType HardLink -Path $p8 -Target $dll -ErrorAction Stop | Out-Null
        } catch {
            Write-Warning "此目录无法建立硬链接，可用原入口 $dll。$($_.Exception.Message)"
        }
    }
    if (Test-Path -LiteralPath $p8 -PathType Leaf) {
        if ((Get-FileHash -LiteralPath $p8).Hash -ne (Get-FileHash -LiteralPath $dll).Hash) {
            throw "$entry 未同步，请核对本机使用的插件路径。"
        }
        Write-Output "本机 P8 入口已同步 $p8。请只加载一个入口。"
    } else {
        Write-Output "已复制到 $dll。请在 EPLAN 中注册或重新加载该 DLL。"
    }
}
