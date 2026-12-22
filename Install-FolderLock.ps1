$ErrorActionPreference = "Stop"

$InstallDir = Join-Path $env:LOCALAPPDATA "Programs\FolderLock"
$SourceDir = Split-Path -Parent $MyInvocation.MyCommand.Path

New-Item -ItemType Directory -Path $InstallDir -Force | Out-Null

Copy-Item (Join-Path $SourceDir "FolderLock.pyw") (Join-Path $InstallDir "FolderLock.pyw") -Force
Copy-Item (Join-Path $SourceDir "py") $InstallDir -Recurse -Force

$PythonW = (Get-Command pythonw.exe -ErrorAction SilentlyContinue).Source
if (-not $PythonW) {
    $PythonExe = (Get-Command python.exe).Source
    $PythonW = Join-Path (Split-Path -Parent $PythonExe) "pythonw.exe"
    if (-not (Test-Path $PythonW)) { $PythonW = $PythonExe }
}

$InstalledScript = Join-Path $InstallDir "FolderLock.pyw"

# Create Start Menu & Desktop Shortcuts
$WshShell = New-Object -ComObject WScript.Shell
$StartMenuShortcut = Join-Path $env:APPDATA "Microsoft\Windows\Start Menu\Programs\FolderLock.lnk"
$DesktopShortcut = Join-Path ([Environment]::GetFolderPath("Desktop")) "FolderLock.lnk"

foreach ($ShortcutPath in @($StartMenuShortcut, $DesktopShortcut)) {
    $Shortcut = $WshShell.CreateShortcut($ShortcutPath)
    $Shortcut.TargetPath = $PythonW
    $Shortcut.Arguments = "`"$InstalledScript`""
    $Shortcut.WorkingDirectory = $InstallDir
    $Shortcut.Description = "FolderLock - Native Windows Folder Protection"
    $Shortcut.IconLocation = "shell32.dll,47"
    $Shortcut.Save()
}

# Register Windows Explorer Right-Click Context Menu
$RegPath = "HKCU:\Software\Classes\Directory\shell\FolderLock"
$CmdPath = Join-Path $RegPath "command"
New-Item -Path $CmdPath -Force | Out-Null
Set-ItemProperty -Path $RegPath -Name "(Default)" -Value "Lock / Unlock with FolderLock"
Set-ItemProperty -Path $RegPath -Name "Icon" -Value "shell32.dll,-48"
Set-ItemProperty -Path $CmdPath -Name "(Default)" -Value "`"$PythonW`" `"$InstalledScript`" --toggle `"%1`""

Write-Host "FolderLock installed to: $InstallDir"
Write-Host "Start Menu & Desktop shortcuts created, and Explorer right-click menu registered."
