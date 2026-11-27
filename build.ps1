param([string]$Output='release',[string]$FFmpegArchive)
$ErrorActionPreference='Stop'
$ProgressPreference='SilentlyContinue'
$framework='C:\Windows\Microsoft.NET\Framework64\v4.0.30319'
$hash='60F467265B1E312373DBCD92200C2618A74850F98D3D078E94296BB3FA2047BA'
if(!$FFmpegArchive){
 $FFmpegArchive=Join-Path $PSScriptRoot 'tools\ffmpeg.zip'
 if(!(Test-Path -LiteralPath $FFmpegArchive)){
  New-Item -ItemType Directory -Force (Split-Path $FFmpegArchive) | Out-Null
  [Net.ServicePointManager]::SecurityProtocol=[Net.SecurityProtocolType]::Tls12
  $download=$FFmpegArchive+'.download'
  try {
   Invoke-WebRequest 'https://www.gyan.dev/ffmpeg/builds/packages/ffmpeg-9.0.2-essentials_build.zip' -OutFile $download -UseBasicParsing
   if((Get-FileHash $download -Algorithm SHA256).Hash -ne $hash){throw 'FFmpeg archive checksum mismatch'}
   Move-Item -LiteralPath $download -Destination $FFmpegArchive -Force
  } finally {if(Test-Path -LiteralPath $download){Remove-Item -LiteralPath $download}}
 }
}
if((Get-FileHash -LiteralPath $FFmpegArchive -Algorithm SHA256).Hash -ne $hash){throw 'FFmpeg archive checksum mismatch'}
$vendor=Join-Path $PSScriptRoot 'tools\ffmpeg\ffmpeg-9.0.2-essentials_build'
# Read only the verified archive, including when an extracted cache already exists.
Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip=[IO.Compression.ZipFile]::OpenRead((Resolve-Path -LiteralPath $FFmpegArchive).Path)
try {
 foreach($name in @('bin/ffmpeg.exe','bin/ffprobe.exe','bin/ffplay.exe','LICENSE','README.txt')){
  $entry=$zip.GetEntry('ffmpeg-9.0.2-essentials_build/'+$name)
  if(!$entry){throw "Missing FFmpeg archive entry: $name"}
  $dest=Join-Path $vendor $name
  New-Item -ItemType Directory -Force (Split-Path $dest) | Out-Null
  [IO.Compression.ZipFileExtensions]::ExtractToFile($entry,$dest,$true)
 }
} finally {$zip.Dispose()}
$target=Join-Path $PSScriptRoot $Output
New-Item -ItemType Directory -Force $target | Out-Null
Copy-Item "$vendor\bin\*.exe" -Destination $target -Force
Copy-Item "$vendor\LICENSE" "$target\FFmpeg-LICENSE.txt" -Force
Copy-Item "$vendor\README.txt" "$target\FFmpeg-README.txt" -Force
& "$target\ffmpeg.exe" -version 2>&1 | Set-Content "$target\FFmpeg-buildconf.txt" -Encoding utf8
Copy-Item "$PSScriptRoot\LICENSE.txt","$PSScriptRoot\DEPENDENCIES.md" -Destination $target -Force
Copy-Item "$PSScriptRoot\src\Theme.xaml" "$target\Theme.xaml" -Force
Copy-Item "$PSScriptRoot\design\icons\option-1.ico" "$target\imPRESSED.ico" -Force
$sources=@('AssemblyInfo.cs','App.cs','AppTheme.cs','Localization.cs','Engine.cs','VideoState.cs','Preferences.cs','VideoTimeline.cs','PreviewService.cs','PlayerWindow.cs','PlayerEnhancements.cs','BatchService.cs','BatchWindow.cs')|ForEach-Object {Join-Path "$PSScriptRoot\src" $_}
& "$framework\csc.exe" /nologo /target:winexe /win32icon:"$PSScriptRoot\design\icons\option-1.ico" "/resource:$PSScriptRoot\src\Localization.en.tsv,VideoCompressor.English" /main:Entry /out:"$target\imPRESSED.exe" /reference:"$framework\WPF\PresentationFramework.dll" /reference:"$framework\WPF\PresentationCore.dll" /reference:"$framework\WPF\WindowsBase.dll" /reference:"$framework\WPF\UIAutomationProvider.dll" /reference:"$framework\WPF\UIAutomationTypes.dll" /reference:System.Xaml.dll /reference:System.Web.Extensions.dll /reference:Microsoft.CSharp.dll /reference:System.Windows.Forms.dll $sources
if($LASTEXITCODE -ne 0){throw 'Ошибка сборки'}
foreach($doc in @('README.md','README.ru.md','TESTING.md','THIRD-PARTY-NOTICES.md')){if(Test-Path "$PSScriptRoot\$doc"){Copy-Item "$PSScriptRoot\$doc" -Destination $target -Force}}





