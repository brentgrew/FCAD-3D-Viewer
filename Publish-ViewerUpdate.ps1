param([string]$SigningBackup,[switch]$UseSignedBuild,[string]$Website = (Join-Path $PSScriptRoot '..\FantasyCAD\website'))
$ErrorActionPreference='Stop'
if ($PSVersionTable.PSEdition -eq 'Desktop') {
    Import-Module "$PSHOME\Modules\Microsoft.PowerShell.Utility\Microsoft.PowerShell.Utility.psd1"
    Import-Module "$PSHOME\Modules\Microsoft.PowerShell.Archive\Microsoft.PowerShell.Archive.psd1"
}
Push-Location $PSScriptRoot
try {
    if($SigningBackup){$SigningBackup=(Resolve-Path $SigningBackup).Path}else{
    $key = [Security.Cryptography.CngKey]::Open('FCAD3DViewer.PublicReleases.v1')
    $rsa = [Security.Cryptography.RSACng]::new($key)
    if (!(Get-Content ViewerUpdateKey.cs -Raw).Contains([Convert]::ToBase64String($rsa.ExportParameters($false).Modulus))) {
        throw 'This Windows account does not hold the pinned viewer signing key.'
    }
    }
    if ($UseSignedBuild) {
        # Package the same signed components used by the already-built installer.
        foreach ($file in 'FCAD3DViewer.exe','FCAD3DViewer.ThumbnailHandler.dll','FCAD3DViewer.ThumbnailHandler.comhost.dll') {
            $sig = Get-AuthenticodeSignature -LiteralPath (Resolve-Path "publish\$file").Path
            if ($sig.Status -ne 'Valid' -or !$sig.TimeStamperCertificate -or
                $sig.SignerCertificate.GetNameInfo('SimpleName',$false) -ne 'Printed Fire LLC') {
                throw "Expected a timestamped Printed Fire LLC signature on $file"
            }
        }
    } else {
        & .\Publish.ps1
    }
    $target = Join-Path (Resolve-Path $Website).Path 'updates\viewer'
    New-Item -ItemType Directory -Force $target | Out-Null
    Copy-Item Assets\FCAD3DViewer.ico publish\FCAD-Logo.ico -Force
    $names = @('FCAD3DViewer.exe','glfw3.dll','FCAD-Logo.ico','FCAD3DViewer.ThumbnailHandler.dll',
        'FCAD3DViewer.ThumbnailHandler.comhost.dll','FCAD3DViewer.ThumbnailHandler.deps.json','FCAD3DViewer.ThumbnailHandler.runtimeconfig.json')
    $hashes = [ordered]@{}
    $paths = foreach($n in $names){
        $path = (Resolve-Path "publish\$n").Path
        $hashes[$n] = (Get-FileHash -LiteralPath $path).Hash
        $path
    }
    $version = [long][DateTime]::UtcNow.ToString('yyyyMMddHHmmss')
    $manifest = Join-Path $target 'version.json'
    if(Test-Path $manifest){
        $prior = Get-Content $manifest -Raw | ConvertFrom-Json
        $old = [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($prior.Payload)) | ConvertFrom-Json
        if($old.Version -ge $version){throw 'Release timestamp must advance.'}
    }
    $zip = Join-Path $target "viewer-$version.zip"
    Compress-Archive -LiteralPath $paths -DestinationPath $zip
    $payload = [Text.Encoding]::UTF8.GetBytes((@{Version=$version;Sha256=(Get-FileHash $zip).Hash;Files=$hashes} | ConvertTo-Json -Compress))
    if($SigningBackup){
        $inputPath="$PSScriptRoot\dist\release-payload.json"
        [IO.File]::WriteAllBytes($inputPath,$payload)
        dotnet run --file tools/ViewerKey.cs -- sign $SigningBackup $inputPath
        if($LASTEXITCODE){throw 'Backup signing failed'}
        $sig=[IO.File]::ReadAllBytes("$inputPath.sig")
    }else{
    $sig = $rsa.SignData($payload,[Security.Cryptography.HashAlgorithmName]::SHA256,[Security.Cryptography.RSASignaturePadding]::Pkcs1)
    }
    $json = @{Payload=[Convert]::ToBase64String($payload);Signature=[Convert]::ToBase64String($sig)} | ConvertTo-Json
    [IO.File]::WriteAllText("$manifest.tmp",$json)
    Move-Item -LiteralPath "$manifest.tmp" -Destination $manifest -Force
    Write-Host "Viewer $version ready. Upload $zip first and $manifest last."
} finally {
    if($rsa){$rsa.Dispose()}
    if($key){$key.Dispose()}
    Pop-Location
}
