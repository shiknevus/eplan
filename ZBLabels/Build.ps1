[CmdletBinding()]
param(
    [string]$EplanBin = 'D:\Program Files\EPLAN\Platform\2026.0.3\Bin',
    [switch]$Deploy
)
$ErrorActionPreference = 'Stop'
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$compiler = Join-Path $framework 'csc.exe'
$assembly = 'Eplan.EplAddIn.ZBLabels11.dll'
$buildDir = Join-Path $PSScriptRoot 'build'
$output = Join-Path $buildDir $assembly
$references = 'Base','DataModel','System','Starter','HEServices','AF','Gui','MasterData' | ForEach-Object {
    $path = Join-Path $EplanBin "Eplan.EplApi.$($_)u.dll"
    if (!(Test-Path -LiteralPath $path -PathType Leaf)) { throw "找不到 EPLAN 程序集 $path" }
    "/r:$path"
}
New-Item -ItemType Directory -Force -Path $buildDir | Out-Null
& $compiler /nologo /codepage:65001 /platform:x64 /optimize+ /target:library "/r:$framework\WPF\PresentationCore.dll" "/r:$framework\WPF\WindowsBase.dll" /r:System.Windows.Forms.dll $references "/out:$output" "$PSScriptRoot\Layout.cs" "$PSScriptRoot\Addin.cs"
if ($LASTEXITCODE -ne 0) { throw '编译失败，未部署。' }
$identity = [Reflection.AssemblyName]::GetAssemblyName($output)
Write-Output "编译完成 $output ($($identity.Version))"
if ($Deploy) {
    $runtimeDir = Join-Path $PSScriptRoot 'bin'
    New-Item -ItemType Directory -Force -Path $runtimeDir | Out-Null
    $live = Join-Path $runtimeDir $assembly
    Copy-Item -LiteralPath $output -Destination $live -Force
    if ((Get-FileHash -LiteralPath $output).Hash -ne (Get-FileHash -LiteralPath $live).Hash) {
        throw '部署后的文件校验失败。'
    }
    Write-Output "已复制到 $live。请在 EPLAN 中注册或重新加载该 DLL。"
}
