param(
    [switch]$Install,
    [switch]$RegisterDefaults
)

$ErrorActionPreference = "Stop"

$outDir = if ($Install) {
    Join-Path $env:LOCALAPPDATA "Programs\FCAD 3D Viewer"
} else {
    Join-Path $PSScriptRoot "publish"
}

Write-Host "Publishing FCAD 3D Viewer to $outDir ..." -ForegroundColor Cyan

dotnet publish "$PSScriptRoot\FCAD3DViewer.csproj" `
    -c Release `
    -r win-x64 `
    --self-contained false `
    -p:PublishSingleFile=true `
    -p:PublishReadyToRun=true `
    -p:DebugType=none `
    -o $outDir
if ($LASTEXITCODE) { throw "Viewer build failed" }

Write-Host "Building Windows Explorer 3D Thumbnail Provider..." -ForegroundColor Cyan

dotnet build "$PSScriptRoot\ThumbnailHandler\FCAD3DViewer.ThumbnailHandler.csproj" `
    -c Release `
    -r win-x64 `
    -p:DebugType=none `
    -o $outDir
if ($LASTEXITCODE) { throw "Viewer build failed" }

$exePath = Join-Path $outDir "FCAD3DViewer.exe"
if ($env:FCAD_ARTIFACT_METADATA -or $env:FCAD_ARTIFACT_DLIB) {
    foreach ($name in 'FCAD3DViewer.exe','FCAD3DViewer.ThumbnailHandler.dll','FCAD3DViewer.ThumbnailHandler.comhost.dll') {
        & "$PSScriptRoot\Sign-Publisher.ps1" -Path (Join-Path $outDir $name)
    }
}
Write-Host "`nBuilt: $exePath" -ForegroundColor Green

if ($Install) {
    # Create Start Menu & Desktop shortcuts
    $ws = New-Object -ComObject WScript.Shell
    $shortcutPaths = @(
        (Join-Path $env:APPDATA "Microsoft\Windows\Start Menu\Programs\FCAD 3D Viewer.lnk"),
        (Join-Path ([Environment]::GetFolderPath("Desktop")) "FCAD 3D Viewer.lnk")
    )
    foreach ($sp in $shortcutPaths) {
        $sc = $ws.CreateShortcut($sp)
        $sc.TargetPath = $exePath
        $sc.WorkingDirectory = $outDir
        $sc.IconLocation = "$exePath,0"
        $sc.Description = "FCAD 3D Viewer"
        $sc.Save()
        Write-Host "Shortcut created: $sp" -ForegroundColor Green
    }
}

if ($RegisterDefaults) {
    Write-Host "Registering file associations (.fcad, .stl, .obj, .3mf, .ply, .glb, .gltf)..." -ForegroundColor Cyan
    & $exePath --register
    Write-Host "Registered! You can also open Settings > Default apps to override any previously locked extensions." -ForegroundColor Green
}
