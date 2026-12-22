using System;
using System.Collections.Generic;
using System.Runtime.Serialization;

namespace FolderLock
{
    [DataContract]
    public enum AuthMode
    {
        [EnumMember]
        WindowsHello = 0,
        [EnumMember]
        CustomPassword = 1
    }

    [DataContract]
    public enum LockMode
    {
        [EnumMember]
        InstantNtfs = 0,
        [EnumMember]
        EncryptedAes256 = 1
    }

    [DataContract]
    public class LockedFolderEntry
    {
        [DataMember]
        public string Id { get; set; }

        [DataMember]
        public string FolderPath { get; set; }

        [DataMember]
        public AuthMode AuthMode { get; set; }

        [DataMember]
        public LockMode LockMode { get; set; }

        [DataMember]
        public bool IsLocked { get; set; }

        [DataMember]
        public string PasswordHash { get; set; }

        [DataMember]
        public string PasswordSalt { get; set; }

        /// <summary>
        /// DPAPI-protected random 32-byte key used for AES-256 encryption when AuthMode is WindowsHello.
        /// </summary>
        [DataMember]
        public string ProtectedMasterKey { get; set; }

        /// <summary>
        /// Random 16-byte salt used to derive AES-256 key from CustomPassword.
        /// </summary>
        [DataMember]
        public string EncryptionSalt { get; set; }

        [DataMember]
        public DateTime CreatedUtc { get; set; }

        [DataMember]
        public DateTime? LastUnlockedUtc { get; set; }

        public LockedFolderEntry()
        {
            Id = Guid.NewGuid().ToString("N");
            CreatedUtc = DateTime.UtcNow;
        }
    }

    [DataContract]
    public class VaultConfig
    {
        [DataMember]
        public bool AutoLockOnScreenLock { get; set; }

        [DataMember]
        public bool MinimizeToTray { get; set; }

        [DataMember]
        public bool ExplorerMenuEnabled { get; set; }

        [DataMember]
        public List<LockedFolderEntry> Folders { get; set; }

        public VaultConfig()
        {
            AutoLockOnScreenLock = true;
            MinimizeToTray = true;
            ExplorerMenuEnabled = true;
            Folders = new List<LockedFolderEntry>();
        }
    }
}
