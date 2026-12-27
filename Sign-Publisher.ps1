param([Parameter(Mandatory=$true)][string]$Path)
$ErrorActionPreference='Stop'
$tool=Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\*\x64\signtool.exe" | Sort-Object FullName -Descending | Select-Object -First 1
if(!$tool -or !$env:FCAD_ARTIFACT_DLIB -or !$env:FCAD_ARTIFACT_METADATA){throw 'Configure Artifact Signing and the Windows SDK first.'}
& $tool.FullName sign /fd SHA256 /tr http://timestamp.acs.microsoft.com /td SHA256 /dlib $env:FCAD_ARTIFACT_DLIB /dmdf $env:FCAD_ARTIFACT_METADATA $Path
if($LASTEXITCODE){throw "Signing failed for $Path"}
& $tool.FullName verify /pa /tw $Path
if($LASTEXITCODE){throw "Verification failed for $Path"}
