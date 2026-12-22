using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace FolderLock
{
    public static class CryptoService
    {
        private const int Pbkdf2Iterations = 100000;
        private const int SaltSize = 16;
        private const int KeySize = 32;
        private const int IvSize = 16;
        private const int HmacSize = 32;
        private const string EncryptedExtension = ".flenc";
        private static readonly byte[] FileMagic = Encoding.ASCII.GetBytes("FLENC1");
        private static readonly byte[] MasterKeyEntropy = Encoding.UTF8.GetBytes("FolderLock.MasterKey.v1");

        public static void HashPassword(string password, out string hashBase64, out string saltBase64)
        {
            byte[] salt = new byte[SaltSize];
            using (var rng = RandomNumberGenerator.Create())
            {
                rng.GetBytes(salt);
            }

            byte[] hash = DeriveKey(password, salt, KeySize);
            saltBase64 = Convert.ToBase64String(salt);
            hashBase64 = Convert.ToBase64String(hash);
        }

        public static bool VerifyPassword(string password, string hashBase64, string saltBase64)
        {
            if (string.IsNullOrEmpty(password) || string.IsNullOrEmpty(hashBase64) || string.IsNullOrEmpty(saltBase64))
            {
                return false;
            }

            byte[] salt = Convert.FromBase64String(saltBase64);
            byte[] expected = Convert.FromBase64String(hashBase64);
            byte[] actual = DeriveKey(password, salt, expected.Length);
            return FixedTimeEquals(actual, expected);
        }

        public static byte[] DeriveKey(string password, byte[] salt, int length)
        {
            using (var kdf = new Rfc2898DeriveBytes(password, salt, Pbkdf2Iterations, HashAlgorithmName.SHA256))
            {
                return kdf.GetBytes(length);
            }
        }

        public static byte[] GenerateRandomBytes(int length)
        {
            byte[] data = new byte[length];
            using (var rng = RandomNumberGenerator.Create())
            {
                rng.GetBytes(data);
            }
            return data;
        }

        public static string ProtectMasterKey(byte[] key)
        {
            byte[] protectedBytes = ProtectedData.Protect(key, MasterKeyEntropy, DataProtectionScope.CurrentUser);
            return Convert.ToBase64String(protectedBytes);
        }

        public static byte[] UnprotectMasterKey(string protectedBase64)
        {
            byte[] protectedBytes = Convert.FromBase64String(protectedBase64);
            return ProtectedData.Unprotect(protectedBytes, MasterKeyEntropy, DataProtectionScope.CurrentUser);
        }

        public static void EncryptFolder(string folderPath, byte[] masterKey)
        {
            byte[] encKey;
            byte[] macKey;
            SplitKeys(masterKey, out encKey, out macKey);

            string[] files = Directory.GetFiles(folderPath, "*", SearchOption.AllDirectories);
            foreach (string file in files)
            {
                if (file.EndsWith(EncryptedExtension, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                string dest = file + EncryptedExtension;
                EncryptFile(file, dest, encKey, macKey);
                File.Delete(file);
            }
        }

        public static void DecryptFolder(string folderPath, byte[] masterKey)
        {
            byte[] encKey;
            byte[] macKey;
            SplitKeys(masterKey, out encKey, out macKey);

            string[] files = Directory.GetFiles(folderPath, "*" + EncryptedExtension, SearchOption.AllDirectories);
            foreach (string file in files)
            {
                string originalPath = file.Substring(0, file.Length - EncryptedExtension.Length);
                DecryptFile(file, originalPath, encKey, macKey);
                File.Delete(file);
            }
        }

        private static void SplitKeys(byte[] masterKey, out byte[] encKey, out byte[] macKey)
        {
            using (var sha = SHA512.Create())
            {
                byte[] expanded = sha.ComputeHash(masterKey);
                encKey = new byte[32];
                macKey = new byte[32];
                Buffer.BlockCopy(expanded, 0, encKey, 0, 32);
                Buffer.BlockCopy(expanded, 32, macKey, 0, 32);
            }
        }

        private static void EncryptFile(string sourcePath, string destPath, byte[] encKey, byte[] macKey)
        {
            byte[] iv = GenerateRandomBytes(IvSize);

            using (var outFs = new FileStream(destPath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                outFs.Write(FileMagic, 0, FileMagic.Length);
                outFs.Write(iv, 0, iv.Length);

                using (var aes = Aes.Create())
                {
                    aes.KeySize = 256;
                    aes.Mode = CipherMode.CBC;
                    aes.Padding = PaddingMode.PKCS7;
                    aes.Key = encKey;
                    aes.IV = iv;

                    using (var cs = new CryptoStream(outFs, aes.CreateEncryptor(), CryptoStreamMode.Write, true))
                    using (var inFs = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read))
                    {
                        inFs.CopyTo(cs, 65536);
                    }
                }
            }

            // Append HMAC-SHA256 over Magic + IV + Ciphertext
            byte[] tag;
            using (var hmac = new HMACSHA256(macKey))
            using (var fs = new FileStream(destPath, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                tag = hmac.ComputeHash(fs);
            }

            using (var fs = new FileStream(destPath, FileMode.Append, FileAccess.Write, FileShare.None))
            {
                fs.Write(tag, 0, tag.Length);
            }
        }

        private static void DecryptFile(string sourcePath, string destPath, byte[] encKey, byte[] macKey)
        {
            long fileLen = new FileInfo(sourcePath).Length;
            int headerLen = FileMagic.Length + IvSize;
            if (fileLen < headerLen + HmacSize)
            {
                throw new CryptographicException("Invalid encrypted file format.");
            }

            long payloadLen = fileLen - HmacSize;
            byte[] storedTag = new byte[HmacSize];
            byte[] computedTag;

            using (var fs = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                byte[] magic = new byte[FileMagic.Length];
                ReadExact(fs, magic, 0, magic.Length);
                if (!FixedTimeEquals(magic, FileMagic))
                {
                    throw new CryptographicException("Unrecognized encrypted file header.");
                }

                fs.Position = payloadLen;
                ReadExact(fs, storedTag, 0, HmacSize);

                fs.Position = 0;
                using (var hmac = new HMACSHA256(macKey))
                {
                    byte[] buffer = new byte[65536];
                    long remaining = payloadLen;
                    while (remaining > 0)
                    {
                        int toRead = (int)Math.Min(buffer.Length, remaining);
                        int read = fs.Read(buffer, 0, toRead);
                        if (read <= 0) break;
                        hmac.TransformBlock(buffer, 0, read, null, 0);
                        remaining -= read;
                    }
                    hmac.TransformFinalBlock(new byte[0], 0, 0);
                    computedTag = hmac.Hash;
                }
            }

            if (!FixedTimeEquals(storedTag, computedTag))
            {
                throw new CryptographicException("Authentication failed or file was tampered with.");
            }

            using (var inFs = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                inFs.Position = FileMagic.Length;
                byte[] iv = new byte[IvSize];
                ReadExact(inFs, iv, 0, IvSize);

                long cipherLen = payloadLen - headerLen;
                using (var aes = Aes.Create())
                {
                    aes.KeySize = 256;
                    aes.Mode = CipherMode.CBC;
                    aes.Padding = PaddingMode.PKCS7;
                    aes.Key = encKey;
                    aes.IV = iv;

                    using (var outFs = new FileStream(destPath, FileMode.Create, FileAccess.Write, FileShare.None))
                    using (var cs = new CryptoStream(outFs, aes.CreateDecryptor(), CryptoStreamMode.Write))
                    {
                        byte[] buffer = new byte[65536];
                        long remaining = cipherLen;
                        while (remaining > 0)
                        {
                            int toRead = (int)Math.Min(buffer.Length, remaining);
                            int read = inFs.Read(buffer, 0, toRead);
                            if (read <= 0) break;
                            cs.Write(buffer, 0, read);
                            remaining -= read;
                        }
                    }
                }
            }
        }

        private static void ReadExact(Stream stream, byte[] buffer, int offset, int count)
        {
            int total = 0;
            while (total < count)
            {
                int read = stream.Read(buffer, offset + total, count - total);
                if (read <= 0)
                {
                    throw new EndOfStreamException("Unexpected end of encrypted stream.");
                }
                total += read;
            }
        }

        private static bool FixedTimeEquals(byte[] a, byte[] b)
        {
            if (a == null || b == null || a.Length != b.Length)
            {
                return false;
            }
            int diff = 0;
            for (int i = 0; i < a.Length; i++)
            {
                diff |= a[i] ^ b[i];
            }
            return diff == 0;
        }
    }
}
