# FolderLock

A native Windows folder-locking utility that lets you lock any folder on Windows and unlock it using either **Windows Authentication (Windows Hello Fingerprint, PIN, or Password)** or a **Custom Folder Password**.

Includes both a **Smart-App-Control-compatible Python edition** (`FolderLock.pyw` using Windows system DLLs via `ctypes`) and a **C# (.NET Framework 4.8 + WinRT) edition** (`src/`).

## Features

- **Two Authentication Options (per folder):**
  - **Windows Hello / Windows Authentication:** Uses `Windows.Security.Credentials.UI.UserConsentVerifier` for Fingerprint, Face, or PIN, with automatic fallback to `CredUIPromptForWindowsCredentials` for Windows Login Password/PIN.
  - **Custom Password:** Per-folder password hashed with PBKDF2-SHA256 (100,000 iterations + 16-byte random salt).
- **Two Protection Modes (per folder):**
  - **Instant Native Lock (NTFS Permissions):** Locks folders of any size in milliseconds using NTFS `Deny` ACLs (`icacls`).
  - **Encrypted Vault (AES-256-CBC + HMAC-SHA256 + NTFS):** Encrypts all files inside the folder in-place (`.flenc`) using a 256-bit key derived from your password or protected by Windows DPAPI + Windows Hello.
- **Two Lock Styles (per folder):**
  - **Normal Lock (Default):** Keeps the folder in-place as a standard folder. Unlock via the **FolderLock** desktop app or right-click -> **Show more options** -> **Lock / Unlock with FolderLock**.
  - **Double-Click Shortcut Lock:** Hides and locks the real folder (`.<Name>.flocked`) and places a padlock shortcut (`<Name>.lnk`) in the same location. Double-clicking it prompts for Windows Hello or your password, restores and unlocks the folder, and opens it in File Explorer.
- **Native Windows Integrations:**
  - **Windows Explorer Right-Click Menu:** Right-click any folder (**Show more options** on Windows 11) -> **Lock / Unlock with FolderLock**.
  - **Encrypted Vault Config:** Folder metadata is stored in `%LOCALAPPDATA%\FolderLock\` encrypted with Windows DPAPI (`CryptProtectData` / `ProtectedData`).

## Installation (Recommended for Windows 11 Smart App Control)

Windows 11 Smart App Control blocks unsigned `.exe` binaries. The Python edition runs via your installed, Microsoft-trusted `pythonw.exe` using native Windows system DLLs (`combase.dll`, `credui.dll`, `bcrypt.dll`, `crypt32.dll`, and `icacls.exe`).

1. Run the installer script in PowerShell:
   ```powershell
   powershell -ExecutionPolicy Bypass -File .\Install-FolderLock.ps1
   ```
   This installs `FolderLock.pyw` and `py\` to `%LOCALAPPDATA%\Programs\FolderLock`, creates **Start Menu** and **Desktop** shortcuts, and registers the **Explorer right-click menu**.
2. Or launch directly without installing via `Launch-FolderLock.bat` (or `pythonw.exe FolderLock.pyw`).
3. To uninstall shortcuts, Explorer menu, and installed files:
   ```powershell
   powershell -ExecutionPolicy Bypass -File .\Uninstall-FolderLock.ps1
   ```

## Building the C# Edition (Optional)

If Smart App Control is off or you sign the binary with a trusted Code Signing Certificate:

- **Compile with built-in Windows `csc.exe`:**
  ```powershell
  powershell -ExecutionPolicy Bypass -File .\build.ps1
  ```
- **Visual Studio / MSBuild:** Open `FolderLock.csproj`.
