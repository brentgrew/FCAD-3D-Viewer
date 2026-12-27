# Viewer releases

The installed launcher pins the public key in ViewerUpdateKey.cs. Keep this file under version control. The Windows signing key FCAD3DViewer.PublicReleases.v1 stays on the publisher account. Do not create another key for routine updates.

Before distributing the first installer, back up the key from the viewer project directory using the .NET 10+ SDK. Replace E: with your secure removable drive.

    dotnet run --file tools/ViewerKey.cs -- backup E:\FCAD-viewer-signing.p8

Enter a unique passphrase of 16 or more characters. The tool verifies decryption before writing a new file. Store the backup offline, separate from the passphrase. Never upload it. Without the key or backup, existing clients cannot trust a replacement signer.

For normal releases run npm run build:viewer-update in the FantasyCAD folder. This builds the application and Explorer handler, signs the manifest and stages the files without rebuilding Inno Setup. Upload the new viewer ZIP before version.json in website/updates/viewer. Keep the old ZIP available until caches expire. The manifest and downloads use HTTPS on fantasycad.com without redirects.

To sign from another Windows build PC with the original backup, run from the viewer project folder with the FantasyCAD repo beside it.

    powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Publish-ViewerUpdate.ps1 -SigningBackup E:\FCAD-viewer-signing.p8

Open the viewer normally to check for updates, then close and relaunch after the download completes. Explorer may retain the old handler until its host exits. Opening a folder alone never initiates downloads. Changes to the installed bootstrap, runtime requirements, or signing trust root can still require a new installer.
