$ErrorActionPreference = "SilentlyContinue"

$InstallDir = Join-Path $env:LOCALAPPDATA "Programs\FolderLock"
$StartMenuShortcut = Join-Path $env:APPDATA "Microsoft\Windows\Start Menu\Programs\FolderLock.lnk"
$DesktopShortcut = Join-Path ([Environment]::GetFolderPath("Desktop")) "FolderLock.lnk"
$RegPath = "HKCU:\Software\Classes\Directory\shell\FolderLock"

Remove-Item $StartMenuShortcut -Force
Remove-Item $DesktopShortcut -Force
Remove-Item $RegPath -Recurse -Force
Remove-Item $InstallDir -Recurse -Force

Write-Host "FolderLock shortcuts, Explorer menu, and program files removed."
Write-Host "Note: Your locked-folder vault config remains in $env:LOCALAPPDATA\FolderLock\py_vault.dat until deleted."
