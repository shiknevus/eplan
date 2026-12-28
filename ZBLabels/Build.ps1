$ErrorActionPreference="Stop"
Set-Location -LiteralPath $PSScriptRoot
$bin='D:\Program Files\EPLAN\Platform\2026.0.3\Bin'
New-Item -ItemType Directory -Path .\build -Force | Out-Null
$f='C:\Windows\Microsoft.NET\Framework64\v4.0.30319'
$refs='Base','DataModel','System','Starter','HEServices','AF','Gui','MasterData' | ForEach-Object {"/r:$bin\Eplan.EplApi.$($_)u.dll"}
& "$f\csc.exe" /nologo /codepage:65001 /platform:x64 /optimize+ /target:library "/r:$f\WPF\PresentationCore.dll" "/r:$f\WPF\WindowsBase.dll" /r:System.Windows.Forms.dll $refs /out:build\Eplan.EplAddIn.ZBLabels11.dll Layout.cs Addin.cs
if($LASTEXITCODE -ne 0){throw "Build failed"}
