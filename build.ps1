$ErrorActionPreference = "Stop"

$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$fxDir = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319"
$winMeta = "C:\Windows\System32\WinMetadata"

if (-not (Test-Path "bin")) {
    New-Item -ItemType Directory -Path "bin" | Out-Null
}

$sources = @(
    "src\Models.cs",
    "src\VaultStore.cs",
    "src\CryptoService.cs",
    "src\NtfsLockService.cs",
    "src\WindowsAuthService.cs",
    "src\ExplorerIntegration.cs",
    "src\FolderLockManager.cs",
    "src\Dialogs.cs",
    "src\MainForm.cs",
    "src\Program.cs"
)

$args = @(
    "/nologo",
    "/target:winexe",
    "/optimize+",
    "/out:bin\FolderLock.exe",
    "/win32manifest:src\App.manifest",
    "/reference:$fxDir\System.dll",
    "/reference:$fxDir\System.Drawing.dll",
    "/reference:$fxDir\System.Runtime.dll",
    "/reference:$fxDir\System.Runtime.Serialization.dll",
    "/reference:$fxDir\System.Runtime.WindowsRuntime.dll",
    "/reference:$fxDir\System.Security.dll",
    "/reference:$fxDir\System.Windows.Forms.dll",
    "/reference:$winMeta\Windows.Foundation.winmd",
    "/reference:$winMeta\Windows.Security.winmd"
) + $sources

& $csc @args
if ($LASTEXITCODE -ne 0) {
    throw "Build failed with exit code $LASTEXITCODE"
}

Write-Host "Built bin\FolderLock.exe successfully."
