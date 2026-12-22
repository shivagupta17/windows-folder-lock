using System;
using System.IO;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;

namespace FolderLock
{
    public static class VaultStore
    {
        private static readonly byte[] Entropy = System.Text.Encoding.UTF8.GetBytes("FolderLock.Vault.v1");

        public static string VaultDirectory
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "FolderLock");
            }
        }

        public static string VaultFilePath
        {
            get { return Path.Combine(VaultDirectory, "vault.dat"); }
        }

        public static VaultConfig Load()
        {
            try
            {
                if (!File.Exists(VaultFilePath))
                {
                    return new VaultConfig();
                }

                byte[] encrypted = File.ReadAllBytes(VaultFilePath);
                byte[] plain = ProtectedData.Unprotect(encrypted, Entropy, DataProtectionScope.CurrentUser);

                using (var ms = new MemoryStream(plain))
                {
                    var serializer = new DataContractJsonSerializer(typeof(VaultConfig));
                    var config = serializer.ReadObject(ms) as VaultConfig;
                    if (config == null)
                    {
                        return new VaultConfig();
                    }
                    if (config.Folders == null)
                    {
                        config.Folders = new System.Collections.Generic.List<LockedFolderEntry>();
                    }
                    return config;
                }
            }
            catch
            {
                return new VaultConfig();
            }
        }

        public static void Save(VaultConfig config)
        {
            if (!Directory.Exists(VaultDirectory))
            {
                Directory.CreateDirectory(VaultDirectory);
            }

            byte[] plain;
            using (var ms = new MemoryStream())
            {
                var serializer = new DataContractJsonSerializer(typeof(VaultConfig));
                serializer.WriteObject(ms, config);
                plain = ms.ToArray();
            }

            byte[] encrypted = ProtectedData.Protect(plain, Entropy, DataProtectionScope.CurrentUser);
            string tempPath = VaultFilePath + ".tmp";
            File.WriteAllBytes(tempPath, encrypted);
            if (File.Exists(VaultFilePath))
            {
                File.Replace(tempPath, VaultFilePath, null);
            }
            else
            {
                File.Move(tempPath, VaultFilePath);
            }
        }
    }
}
