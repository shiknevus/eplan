[CmdletBinding()]
param(
    [string]$EplanBin = 'D:\Program Files\EPLAN\Platform\2026.0.3\Bin',
    [switch]$Deploy
)
$ErrorActionPreference = 'Stop'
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
$sources = 'Layout.cs','PageLabels.cs','ProjectAudit.cs','PdfOutput.cs','PdfExport.cs','Addin.cs' | ForEach-Object {
    Join-Path $PSScriptRoot $_
}
& $compiler /nologo /codepage:65001 /platform:x64 /optimize+ /target:library "/r:$framework\WPF\PresentationCore.dll" "/r:$framework\WPF\WindowsBase.dll" /r:System.Windows.Forms.dll $references "/out:$output" $sources
if ($LASTEXITCODE -ne 0) { throw '编译失败，未部署。' }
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
    Write-Output "已复制到 $live。请在 EPLAN 中注册或重新加载该 DLL。"
}
