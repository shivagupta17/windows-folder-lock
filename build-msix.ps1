$ErrorActionPreference = "Stop"

# 1. Build FolderLock.exe
& "$PSScriptRoot\build.ps1"

# 2. Generate crisp Store PNG icon assets in msix\Assets
$AssetsDir = Join-Path $PSScriptRoot "msix\Assets"
New-Item -ItemType Directory -Path $AssetsDir -Force | Out-Null

Add-Type -AssemblyName System.Drawing

function New-LockLogoPng {
    param(
        [string]$Path,
        [int]$Width,
        [int]$Height
    )
    $bmp = New-Object System.Drawing.Bitmap($Width, $Height)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.Clear([System.Drawing.Color]::FromArgb(15, 23, 42))

    $minDim = [Math]::Min($Width, $Height)
    $cx = $Width / 2.0
    $cy = $Height / 2.0

    # Padlock body
    $bodyW = $minDim * 0.44
    $bodyH = $minDim * 0.34
    $bodyX = $cx - ($bodyW / 2.0)
    $bodyY = $cy - ($bodyH * 0.15)
    $bodyBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(59, 130, 246))

    # Shackle arc
    $shackleW = $bodyW * 0.62
    $shackleH = $bodyH * 0.85
    $shackleX = $cx - ($shackleW / 2.0)
    $shackleY = $bodyY - ($shackleH * 0.55)
    $penWidth = [Math]::Max(2.0, $minDim * 0.075)
    $shacklePen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(226, 232, 240), $penWidth)
    $g.DrawArc($shacklePen, [float]$shackleX, [float]$shackleY, [float]$shackleW, [float]$shackleH, 180, 180)

    # Body rectangle + keyhole
    $g.FillRectangle($bodyBrush, [float]$bodyX, [float]$bodyY, [float]$bodyW, [float]$bodyH)
    $holeSize = [Math]::Max(3.0, $minDim * 0.09)
    $holeBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(15, 23, 42))
    $g.FillEllipse($holeBrush, [float]($cx - $holeSize / 2.0), [float]($bodyY + $bodyH * 0.32), [float]$holeSize, [float]$holeSize)

    $g.Dispose()
    $bmp.Save($Path, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
}

New-LockLogoPng -Path (Join-Path $AssetsDir "StoreLogo.png") -Width 50 -Height 50
New-LockLogoPng -Path (Join-Path $AssetsDir "Square44x44Logo.png") -Width 44 -Height 44
New-LockLogoPng -Path (Join-Path $AssetsDir "Square150x150Logo.png") -Width 150 -Height 150
New-LockLogoPng -Path (Join-Path $AssetsDir "Wide310x150Logo.png") -Width 310 -Height 150

# 3. Stage files and pack MSIX
$Staging = Join-Path $PSScriptRoot "bin\msix-staging"
if (Test-Path $Staging) { Remove-Item $Staging -Recurse -Force }
New-Item -ItemType Directory -Path (Join-Path $Staging "Assets") -Force | Out-Null

Copy-Item (Join-Path $PSScriptRoot "bin\FolderLock.exe") (Join-Path $Staging "FolderLock.exe") -Force
Copy-Item (Join-Path $PSScriptRoot "msix\AppxManifest.xml") (Join-Path $Staging "AppxManifest.xml") -Force
Copy-Item (Join-Path $AssetsDir "*.png") (Join-Path $Staging "Assets") -Force

$MakeAppx = Get-ChildItem "C:\Program Files (x86)\Windows Kits\10\bin\*\x64\makeappx.exe" |
    Sort-Object FullName -Descending |
    Select-Object -First 1 -ExpandProperty FullName

if (-not $MakeAppx) {
    throw "makeappx.exe not found in Windows Kits 10."
}

$OutMsix = Join-Path $PSScriptRoot "bin\FolderLock.msix"
& $MakeAppx pack /d $Staging /p $OutMsix /o
if ($LASTEXITCODE -ne 0) {
    throw "makeappx failed with exit code $LASTEXITCODE"
}

Write-Host "Built $OutMsix successfully."
