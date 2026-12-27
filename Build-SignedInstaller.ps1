param([string]$Compiler="${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe")
$ErrorActionPreference='Stop'
if(!(Test-Path $Compiler)){$Compiler="$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"}
if(!(Test-Path $Compiler) -or !$env:FCAD_ARTIFACT_METADATA -or !$env:FCAD_ARTIFACT_DLIB){throw 'Configure Inno Setup and Artifact Signing first.'}
& "$PSScriptRoot\Publish-ViewerUpdate.ps1"
& $Compiler "$PSScriptRoot\Installer\FCAD3DViewer.iss"
if($LASTEXITCODE){throw 'Installer build failed'}
$exe="$PSScriptRoot\dist\FCAD3DViewer-Setup-1.0.0.exe"
& "$PSScriptRoot\Sign-Publisher.ps1" -Path $exe
Compress-Archive -LiteralPath $exe -DestinationPath "$PSScriptRoot\..\FantasyCAD\website\downloads\FCAD3DViewer-Setup-1.0.0.zip" -Force
