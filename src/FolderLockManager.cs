using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace FolderLock
{
    public class FolderLockManager
    {
        public VaultConfig Config { get; private set; }

        public FolderLockManager()
        {
            Config = VaultStore.Load();
            SyncExplorerRegistration();
        }

        public void Reload()
        {
            Config = VaultStore.Load();
        }

        public void Save()
        {
            VaultStore.Save(Config);
        }

        public void SyncExplorerRegistration()
        {
            if (Config.ExplorerMenuEnabled && !ExplorerIntegration.IsRegistered())
            {
                ExplorerIntegration.Register();
            }
            else if (!Config.ExplorerMenuEnabled && ExplorerIntegration.IsRegistered())
            {
                ExplorerIntegration.Unregister();
            }
        }

        public LockedFolderEntry FindByPath(string folderPath)
        {
            string normalized = NormalizePath(folderPath);
            return Config.Folders.FirstOrDefault(f =>
                string.Equals(NormalizePath(f.FolderPath), normalized, StringComparison.OrdinalIgnoreCase));
        }

        public LockedFolderEntry AddAndLockFolder(
            string folderPath,
            AuthMode authMode,
            LockMode lockMode,
            string customPassword)
        {
            string normalized = NormalizePath(folderPath);
            if (!Directory.Exists(normalized))
            {
                throw new DirectoryNotFoundException("Selected folder does not exist.");
            }

            if (FindByPath(normalized) != null)
            {
                throw new InvalidOperationException("This folder is already managed by FolderLock.");
            }

            var entry = new LockedFolderEntry
            {
                FolderPath = normalized,
                AuthMode = authMode,
                LockMode = lockMode,
                IsLocked = false
            };

            if (authMode == AuthMode.CustomPassword)
            {
                if (string.IsNullOrEmpty(customPassword))
                {
                    throw new ArgumentException("A custom password is required.");
                }
                string hash, salt;
                CryptoService.HashPassword(customPassword, out hash, out salt);
                entry.PasswordHash = hash;
                entry.PasswordSalt = salt;

                if (lockMode == LockMode.EncryptedAes256)
                {
                    byte[] encSalt = CryptoService.GenerateRandomBytes(16);
                    entry.EncryptionSalt = Convert.ToBase64String(encSalt);
                }
            }
            else if (lockMode == LockMode.EncryptedAes256)
            {
                byte[] masterKey = CryptoService.GenerateRandomBytes(32);
                entry.ProtectedMasterKey = CryptoService.ProtectMasterKey(masterKey);
            }

            Config.Folders.Add(entry);
            LockEntry(entry, customPassword);
            Save();
            return entry;
        }

        public void LockEntry(LockedFolderEntry entry, string customPassword = null)
        {
            if (entry.IsLocked)
            {
                return;
            }

            if (entry.LockMode == LockMode.EncryptedAes256)
            {
                byte[] key = ResolveEncryptionKey(entry, customPassword);
                CryptoService.EncryptFolder(entry.FolderPath, key);
            }

            NtfsLockService.LockFolder(entry.FolderPath);
            entry.IsLocked = true;
            Save();
        }

        public async Task<AuthResult> AuthenticateAndUnlockAsync(
            LockedFolderEntry entry,
            Func<string, string> promptCustomPassword,
            IntPtr ownerHwnd)
        {
            string enteredPassword = null;

            if (entry.AuthMode == AuthMode.WindowsHello)
            {
                AuthResult winResult = await WindowsAuthService.VerifyAsync(
                    "Verify your identity to unlock \"" + Path.GetFileName(entry.FolderPath) + "\"",
                    ownerHwnd);

                if (!winResult.Success)
                {
                    return winResult;
                }
            }
            else
            {
                enteredPassword = promptCustomPassword(entry.FolderPath);
                if (enteredPassword == null)
                {
                    return new AuthResult(false, "Password entry was canceled.");
                }

                if (!CryptoService.VerifyPassword(enteredPassword, entry.PasswordHash, entry.PasswordSalt))
                {
                    return new AuthResult(false, "Incorrect folder password.");
                }
            }

            NtfsLockService.UnlockFolder(entry.FolderPath);

            if (entry.LockMode == LockMode.EncryptedAes256)
            {
                try
                {
                    byte[] key = ResolveEncryptionKey(entry, enteredPassword);
                    CryptoService.DecryptFolder(entry.FolderPath, key);
                }
                catch (Exception ex)
                {
                    NtfsLockService.LockFolder(entry.FolderPath);
                    return new AuthResult(false, "Decryption failed: " + ex.Message);
                }
            }

            entry.IsLocked = false;
            entry.LastUnlockedUtc = DateTime.UtcNow;
            Save();
            return new AuthResult(true, "Folder unlocked.");
        }

        public async Task<AuthResult> AuthenticateAndRemoveAsync(
            LockedFolderEntry entry,
            Func<string, string> promptCustomPassword,
            IntPtr ownerHwnd)
        {
            if (entry.IsLocked)
            {
                AuthResult unlockResult = await AuthenticateAndUnlockAsync(entry, promptCustomPassword, ownerHwnd);
                if (!unlockResult.Success)
                {
                    return unlockResult;
                }
            }

            Config.Folders.Remove(entry);
            Save();
            return new AuthResult(true, "Folder removed from FolderLock.");
        }

        public void LockAllUnlocked()
        {
            foreach (LockedFolderEntry entry in Config.Folders)
            {
                if (!entry.IsLocked && Directory.Exists(entry.FolderPath))
                {
                    // For AES-256 with CustomPassword, auto-lock applies NTFS lock if password isn't cached;
                    // for WindowsHello or InstantNtfs, full lock runs immediately.
                    if (entry.LockMode == LockMode.EncryptedAes256 && entry.AuthMode == AuthMode.CustomPassword)
                    {
                        NtfsLockService.LockFolder(entry.FolderPath);
                        entry.IsLocked = true;
                    }
                    else
                    {
                        LockEntry(entry);
                    }
                }
            }
            Save();
        }

        private static byte[] ResolveEncryptionKey(LockedFolderEntry entry, string customPassword)
        {
            if (entry.AuthMode == AuthMode.WindowsHello)
            {
                return CryptoService.UnprotectMasterKey(entry.ProtectedMasterKey);
            }

            if (string.IsNullOrEmpty(customPassword))
            {
                throw new InvalidOperationException("Password is required to derive the encryption key.");
            }

            byte[] salt = Convert.FromBase64String(entry.EncryptionSalt);
            return CryptoService.DeriveKey(customPassword, salt, 32);
        }

        private static string NormalizePath(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return string.Empty;
            return Path.GetFullPath(path.Trim().TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        }
    }
}
