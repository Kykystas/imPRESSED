param([string]$Binaries=(Join-Path $PSScriptRoot 'release'))
$ErrorActionPreference='Stop'
$framework='C:\Windows\Microsoft.NET\Framework64\v4.0.30319'
New-Item -ItemType Directory -Force "$PSScriptRoot\checks" | Out-Null
$sources=@('Engine.cs','VideoState.cs','BatchService.cs','BatchTests.cs')|ForEach-Object {Join-Path "$PSScriptRoot\src" $_}
& "$framework\csc.exe" /nologo /nowarn:0649 /target:exe /main:BatchTests /out:"$PSScriptRoot\checks\BatchTests.exe" /reference:"$framework\WPF\PresentationFramework.dll" /reference:"$framework\WPF\PresentationCore.dll" /reference:"$framework\WPF\WindowsBase.dll" /reference:System.Xaml.dll /reference:System.Web.Extensions.dll /reference:Microsoft.CSharp.dll $sources
if($LASTEXITCODE -ne 0){throw 'Compile failed'}
$run=Join-Path $PSScriptRoot ('checks\batch-'+[guid]::NewGuid())
& "$PSScriptRoot\checks\BatchTests.exe" $Binaries $run | Tee-Object "$PSScriptRoot\checks\batch-tests.txt"
if($LASTEXITCODE -ne 0){throw 'Batch tests failed'}

