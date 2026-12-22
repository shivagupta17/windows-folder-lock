# FolderLock

A native Windows folder-locking utility written in C# (.NET Framework 4.8 + WinRT) that lets you lock any folder on Windows and unlock it using either **Windows Authentication (Windows Hello Fingerprint, PIN, or Password)** or a **Custom Folder Password**.

## Features

- **Two Authentication Options (per folder):**
  - **Windows Hello / Windows Authentication:** Uses `Windows.Security.Credentials.UI.UserConsentVerifier` for Fingerprint, Face, or PIN, with automatic fallback to `CredUIPromptForWindowsCredentials` for Windows Login Password/PIN.
  - **Custom Password:** Per-folder password hashed with PBKDF2-SHA256 (100,000 iterations + 16-byte random salt).
- **Two Protection Modes (per folder):**
  - **Instant Native Lock (NTFS Permissions):** Locks folders of any size in milliseconds using NTFS `Deny` ACLs (`icacls`).
  - **Encrypted Vault (AES-256-CBC + HMAC-SHA256 + NTFS):** Encrypts all files inside the folder in-place (`.flenc`) using a 256-bit key derived from your password or protected by Windows DPAPI + Windows Hello.
- **Native Windows Integrations:**
  - **Windows Explorer Right-Click Menu:** Right-click any folder -> **Lock / Unlock with FolderLock**.
  - **System Tray:** Minimizes to the system tray with quick **Lock All Folders** access.
  - **Auto-Lock on PC Lock:** Automatically re-locks unlocked folders when you lock Windows (`Win+L`).
  - **Encrypted Vault Config:** Folder metadata is stored in `%LOCALAPPDATA%\FolderLock\vault.dat` encrypted with Windows DPAPI (`ProtectedData`).

## Running & Building

- **Run:** Launch `bin\FolderLock.exe`.
- **Rebuild (no extra SDK required on Windows 10/11):**
  ```powershell
  powershell -ExecutionPolicy Bypass -File .\build.ps1
  ```
- **Visual Studio / MSBuild:** Open `FolderLock.csproj`.
