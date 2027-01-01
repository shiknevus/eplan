[CmdletBinding()]
param(
    [string]$EplanBin = $env:EPLAN_BIN,
    [switch]$Deploy,
    [switch]$TestDialogs,
    [string[]]$EdzSamples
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
$edzCore = 'ToolRules.cs','LibraryPaths.cs','EdzArchive.cs','EdzRepack.cs','Edz\Archive.cs','Edz\Batch.cs',
    'Edz\Catalogue.cs','Edz\ImportPlan.cs','Edz\IndexCache.cs','Edz\Package.cs','Edz\Review.cs','Edz\Standard.cs',
    'Edz\Step.cs','Edz\PartSelection.cs','Edz\MacroStream.cs','Edz\ArchiveCompare.cs','tests\EdzTests.cs'
$edzSources = $edzCore | ForEach-Object { Join-Path $PSScriptRoot $_ }
$edzTests = Join-Path $buildDir 'ZBPlugins.EdzTests.exe'
& $compiler /nologo /codepage:65001 /platform:x64 /optimize+ /target:exe /nowarn:0649 /r:System.Xml.Linq.dll /r:System.IO.Compression.dll "/out:$edzTests" $edzSources
if ($LASTEXITCODE -ne 0) { throw 'EDZ 管理测试编译失败。' }
& $edzTests
if ($LASTEXITCODE -ne 0) { throw 'EDZ 读写、标准化、质量检查或导入保护测试未通过。' }
if ($EdzSamples) {
    $benchmark = Join-Path $buildDir 'ZBPlugins.EdzBench.exe'
    & $compiler /nologo /codepage:65001 /platform:x64 /optimize+ /target:exe /main:EdzBench /nowarn:0649 /r:System.Xml.Linq.dll /r:System.IO.Compression.dll "/out:$benchmark" $edzSources "$PSScriptRoot\tests\EdzBench.cs"
    if ($LASTEXITCODE -ne 0) { throw 'EDZ 性能测试编译失败。' }
    & $benchmark @EdzSamples
    if ($LASTEXITCODE -ne 0) { throw 'EDZ 样本读取或缓存一致性验证失败。' }
}
$routing = 'RouteGeometry.cs','RouteGrid.cs','RouteDetour.cs','RoutePlanner.cs','BundlePlan.cs'
$routingSources = $routing | ForEach-Object { Join-Path $PSScriptRoot $_ }
$routingTests = Join-Path $buildDir 'ZBPlugins.RouteTests.exe'
& $compiler /nologo /codepage:65001 /platform:x64 /target:exe "/out:$routingTests" $routingSources "$PSScriptRoot\tests\RoutePlannerTests.cs"
if ($LASTEXITCODE -ne 0) { throw '三维布线路径测试编译失败。' }
& $routingTests
if ($LASTEXITCODE -ne 0) { throw '三维布线路径测试未通过。' }
$mounting = 'RailPlan.cs','RailWires.cs','RailRecommend.cs'
$railSources = $mounting | ForEach-Object { Join-Path $PSScriptRoot $_ }
$railTests = Join-Path $buildDir 'ZBPlugins.RailTests.exe'
& $compiler /nologo /codepage:65001 /platform:x64 /target:exe /r:System.Xml.Linq.dll "/out:$railTests" $railSources "$PSScriptRoot\tests\RailTests.cs"
if ($LASTEXITCODE -ne 0) { throw '导轨与接线检查测试编译失败。' }
& $railTests
if ($LASTEXITCODE -ne 0) { throw '导轨与接线检查测试未通过。' }
$design = 'CircuitBook.cs','InterfaceMatch.cs','InterfaceTable.cs','ScheduleReader.cs','WiringBook.cs','WirePreflight.cs','WireGeometry.cs'
$designSources = $design + 'AuditRules.cs','AuditReport.cs','ToolRules.cs','RouteGeometry.cs','tests\DesignRulesTests.cs' |
    ForEach-Object { Join-Path $PSScriptRoot $_ }
$designTests = Join-Path $buildDir 'ZBPlugins.DesignTests.exe'
& $compiler /nologo /codepage:65001 /platform:x64 /target:exe /nowarn:0649 /r:System.Xml.Linq.dll /r:System.IO.Compression.dll "/out:$designTests" $designSources
if ($LASTEXITCODE -ne 0) { throw '电气设计与布线检查测试编译失败。' }
& $designTests
if ($LASTEXITCODE -ne 0) { throw '接口表、针脚、追踪、布线工艺和局部重布保护测试未通过。' }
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
$files = $rules + $routing + $mounting + $design + 'Layout.cs','PageLabels.cs','NativeLeaders.cs','ProjectAudit.cs','AuditDialog.cs','PdfOutput.cs','PdfExport.cs','Addin.cs',
    'RailNative.cs','RailConnections.cs','RailPlacement.cs','RailCommands.cs','RailView.cs','RailDialog.cs','RailDiffDialog.cs','RailSuggestDialog.cs',
    'CircuitNative.cs','CircuitDialog.cs','DesignCommands.cs',
    'WireNative.cs','WireView.cs','WireTools.cs','WireDialog.cs','WireDetails.cs','DuctDialog.cs','BundleDialog.cs',
    'PluginTheme.cs','PaneSplit.cs','ToolUi.cs','CommandHost.cs','NativeProgress.cs','Navigation.cs','LabelReview.cs','TerminalDirection.cs','LayoutDetails.cs','NativeTemplates.cs',
    'DuctlessRoutes.cs','RouteDialog.cs','RouteSelection.cs','RouteView.cs','RouteStrokes.cs','RouteModel.cs','ModelRaster.cs','GpuRaster.cs','GpuRaster.Native.cs',
    'ReportFields.cs','MacroAlignment.cs','MacroExport.cs','PackageExport.cs','StepExport.cs','PdfOptionsDialog.cs'
$files += @(Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'Edz') -Filter '*.cs' -File | ForEach-Object { Join-Path 'Edz' $_.Name })
$sources = $files | ForEach-Object {
    Join-Path $PSScriptRoot $_
}
$desktop = @("/r:$framework\WPF\PresentationCore.dll", "/r:$framework\WPF\WindowsBase.dll",
    '/r:System.Windows.Forms.dll', '/r:System.Drawing.dll', '/r:System.Xml.Linq.dll', '/r:System.Data.dll', '/r:System.IO.Compression.dll','/r:System.Xaml.dll')
# EPLAN caches both module name and file name in the running AppDomain.
# Give this release a fresh identity while retaining the stable DLL path.
$entry = 'ZBPlugins.2026.v50.dll'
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
    & $compiler /nologo /codepage:65001 /platform:x64 /optimize+ /target:exe /main:RouteDialogTests $desktop $references $resources "/out:$dialogTests" $sources "$PSScriptRoot\tests\RouteDialogTests.cs" "$PSScriptRoot\tests\RouteDepthTests.cs" "$PSScriptRoot\tests\RailDialogTests.cs" "$PSScriptRoot\tests\DesignDialogTests.cs" "$PSScriptRoot\tests\EdzDialogTests.cs"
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
    # Some profiles still refer to the previous hard-link name. Never
    # overwrite an independent installation using that name.
    $prior = Join-Path $runtimeDir 'ZBPlugins.2026.v46.dll'
    if (Test-Path -LiteralPath $prior -PathType Leaf) {
        if ((Get-FileHash -LiteralPath $prior).Hash -ne (Get-FileHash -LiteralPath $dll).Hash) {
            Write-Warning '旧 v46 入口是独立文件，未替换。请核对注册路径。'
        } else {
            Write-Output '原 v46 入口已同步，现有注册可继续使用。'
        }
    }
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
