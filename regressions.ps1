param([string]$Binaries=(Join-Path $PSScriptRoot 'release'))
$ErrorActionPreference='Stop'
$framework='C:\Windows\Microsoft.NET\Framework64\v4.0.30319'
New-Item -ItemType Directory -Force "$PSScriptRoot\checks" | Out-Null
$source=@('Engine.cs','VideoState.cs','Preferences.cs','PreviewService.cs','Regressions.cs')|ForEach-Object {Join-Path "$PSScriptRoot\src" $_}
& "$framework\csc.exe" /nologo /nowarn:0649 /target:exe /main:Regressions /out:"$PSScriptRoot\checks\Regressions.exe" /reference:"$framework\WPF\PresentationFramework.dll" /reference:"$framework\WPF\PresentationCore.dll" /reference:"$framework\WPF\WindowsBase.dll" /reference:System.Xaml.dll /reference:System.Web.Extensions.dll /reference:Microsoft.CSharp.dll $source
if($LASTEXITCODE -ne 0){throw 'Compile failed'}
$run=Join-Path $PSScriptRoot ('checks\regression-'+[guid]::NewGuid())
& "$PSScriptRoot\checks\Regressions.exe" $Binaries $run | Tee-Object "$PSScriptRoot\checks\regressions.txt"
if($LASTEXITCODE -ne 0){throw 'Regressions failed'}


