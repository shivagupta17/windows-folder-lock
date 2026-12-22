# Privacy Policy for FolderLock Native

**Effective Date:** December 22, 2026

FolderLock Native ("the App") is developed by Shiva Gupta.

## Data Collection & Storage
- **No data is collected, transmitted, or shared** with the developer or any third party.
- All folder configurations, password hashes, and encryption keys are stored **locally on your device** in `%LOCALAPPDATA%\FolderLock\` and encrypted using Windows Data Protection API (DPAPI).
- Windows Hello (fingerprint, face, or PIN) authentication is handled entirely by the Windows operating system (`UserConsentVerifier` / Windows Credential UI). The App never accesses or stores your biometric data or Windows account password.

## Network Access
- The App operates **100% offline** and does not make any network connections.

## Contact
For support or questions, please open an issue at:
https://github.com/shivagupta17/windows-folder-lock/issues
