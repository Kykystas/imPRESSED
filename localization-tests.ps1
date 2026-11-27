$ErrorActionPreference='Stop'
$framework='C:\Windows\Microsoft.NET\Framework64\v4.0.30319'
New-Item -ItemType Directory -Force "$PSScriptRoot\checks" | Out-Null
& "$framework\csc.exe" /nologo /target:exe /reference:System.Xaml.dll /main:LocalizationTests /out:"$PSScriptRoot\checks\LocalizationTests.exe" "/resource:$PSScriptRoot\src\Localization.en.tsv,VideoCompressor.English" /reference:"$framework\WPF\PresentationFramework.dll" /reference:"$framework\WPF\PresentationCore.dll" /reference:"$framework\WPF\WindowsBase.dll" "$PSScriptRoot\src\Localization.cs" "$PSScriptRoot\src\LocalizationTests.cs"
if($LASTEXITCODE -ne 0){throw 'Compile failed'}
& "$PSScriptRoot\checks\LocalizationTests.exe" | Tee-Object "$PSScriptRoot\checks\localization-tests.txt"
if($LASTEXITCODE -ne 0){throw 'Localization tests failed'}

