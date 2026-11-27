param([string]$Destination=(Join-Path $PSScriptRoot 'publish\imPRESSED'))
$ErrorActionPreference='Stop'
if(Test-Path -LiteralPath $Destination){throw 'Destination already exists. Choose a new empty path.'}
New-Item -ItemType Directory -Path $Destination | Out-Null
$files=@('README.md','README.ru.md','LICENSE.txt','DEPENDENCIES.md','THIRD-PARTY-NOTICES.md','TESTING.md','CHANGELOG.md','CONTRIBUTING.md','.gitignore','.gitattributes','build.ps1','test.ps1','regressions.ps1','batch-tests.ps1','localization-tests.ps1','prepare-github.ps1')
foreach($file in $files){Copy-Item -LiteralPath (Join-Path $PSScriptRoot $file) -Destination $Destination}
foreach($folder in @('src','.github\workflows','design\icons')){New-Item -ItemType Directory -Force (Join-Path $Destination $folder) | Out-Null}
Get-ChildItem "$PSScriptRoot\src" -File | Where-Object {$_.Extension -in @('.cs','.xaml','.tsv')} | Copy-Item -Destination "$Destination\src"
Copy-Item "$PSScriptRoot\design\icons\option-1.ico" "$Destination\design\icons"
Copy-Item "$PSScriptRoot\.github\workflows\windows.yml" "$Destination\.github\workflows"
Compress-Archive -LiteralPath $Destination -DestinationPath ($Destination+'-source.zip')
Write-Output "GitHub source: $Destination"
Write-Output "Source ZIP: $Destination-source.zip"
