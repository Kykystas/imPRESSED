param([string]$Binaries=(Join-Path $PSScriptRoot 'release'))
$ErrorActionPreference='Stop'
$framework='C:\Windows\Microsoft.NET\Framework64\v4.0.30319'
New-Item -ItemType Directory -Force "$PSScriptRoot\checks" | Out-Null
& "$framework\csc.exe" /nologo /nowarn:0649 /target:exe /main:Tests /out:"$PSScriptRoot\checks\Tests.exe" /reference:"$framework\WPF\PresentationFramework.dll" /reference:"$framework\WPF\PresentationCore.dll" /reference:"$framework\WPF\WindowsBase.dll" /reference:System.Xaml.dll /reference:System.Web.Extensions.dll /reference:Microsoft.CSharp.dll "$PSScriptRoot\src\Engine.cs" "$PSScriptRoot\src\VideoState.cs" "$PSScriptRoot\src\Tests.cs"
if($LASTEXITCODE -ne 0){throw 'Test compilation failed'}
$run=Join-Path $PSScriptRoot ('checks\run-'+[guid]::NewGuid())
New-Item -ItemType Directory -Force $run | Out-Null
$fixture=Join-Path $run 'core-fixture.mp4'
& "$Binaries\ffmpeg.exe" -hide_banner -loglevel error -f lavfi -i "testsrc2=size=1280x720:rate=60:duration=180" -f lavfi -i "sine=frequency=440:duration=180" -c:v libx264 -preset ultrafast -crf 40 -c:a aac -shortest $fixture -y
if($LASTEXITCODE -ne 0){throw 'Fixture creation failed'}
& "$PSScriptRoot\checks\Tests.exe" $Binaries $fixture $run | Tee-Object "$PSScriptRoot\checks\tests.txt"
if($LASTEXITCODE -ne 0){throw 'Tests failed'}



