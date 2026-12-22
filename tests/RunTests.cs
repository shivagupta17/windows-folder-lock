using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using FolderLock;

internal static class RunTests
{
    private static int Main()
    {
        int passed = 0;

        // 1. Password hashing test
        string hash, salt;
        CryptoService.HashPassword("MySecret123!", out hash, out salt);
        Assert(CryptoService.VerifyPassword("MySecret123!", hash, salt), "Correct password should verify");
        Assert(!CryptoService.VerifyPassword("WrongPass", hash, salt), "Wrong password should fail");
        passed++;
        Console.WriteLine("[PASS] Password hashing & verification");

        // 2. AES-256 + HMAC-SHA256 folder encryption/decryption test
        string encDir = Path.Combine(Path.GetTempPath(), "FolderLock_Test_Enc_" + Guid.NewGuid().ToString("N"));
        string subDir = Path.Combine(encDir, "Sub");
        Directory.CreateDirectory(subDir);
        string file1 = Path.Combine(encDir, "secret.txt");
        string file2 = Path.Combine(subDir, "notes.txt");
        File.WriteAllText(file1, "Top secret content 12345", Encoding.UTF8);
        File.WriteAllText(file2, "Nested secret content 67890", Encoding.UTF8);

        byte[] key = CryptoService.GenerateRandomBytes(32);
        byte[] wrongKey = CryptoService.GenerateRandomBytes(32);

        try
        {
            CryptoService.EncryptFolder(encDir, key);
            Assert(!File.Exists(file1) && File.Exists(file1 + ".flenc"), "file1 should be encrypted");
            Assert(!File.Exists(file2) && File.Exists(file2 + ".flenc"), "file2 should be encrypted");

            bool wrongKeyFailed = false;
            try
            {
                CryptoService.DecryptFolder(encDir, wrongKey);
            }
            catch (CryptographicException)
            {
                wrongKeyFailed = true;
            }
            Assert(wrongKeyFailed, "Decrypting with wrong key must throw CryptographicException");

            CryptoService.DecryptFolder(encDir, key);
            Assert(File.Exists(file1) && !File.Exists(file1 + ".flenc"), "file1 should be restored");
            Assert(File.ReadAllText(file1, Encoding.UTF8) == "Top secret content 12345", "file1 content mismatch");
            Assert(File.ReadAllText(file2, Encoding.UTF8) == "Nested secret content 67890", "file2 content mismatch");
            passed++;
            Console.WriteLine("[PASS] AES-256-CBC + HMAC-SHA256 folder encryption & decryption");
        }
        finally
        {
            if (Directory.Exists(encDir)) Directory.Delete(encDir, true);
        }

        // 3. Native NTFS lock/unlock test
        string ntfsDir = Path.Combine(Path.GetTempPath(), "FolderLock_Test_Ntfs_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(ntfsDir);
        File.WriteAllText(Path.Combine(ntfsDir, "data.txt"), "hello");

        try
        {
            NtfsLockService.LockFolder(ntfsDir);
            Assert(NtfsLockService.IsLocked(ntfsDir), "Folder should report locked");

            bool accessDenied = false;
            try
            {
                Directory.GetFiles(ntfsDir);
            }
            catch (UnauthorizedAccessException)
            {
                accessDenied = true;
            }
            Assert(accessDenied, "Locked folder must deny directory listing");

            NtfsLockService.UnlockFolder(ntfsDir);
            Assert(!NtfsLockService.IsLocked(ntfsDir), "Folder should report unlocked");
            Assert(Directory.GetFiles(ntfsDir).Length == 1, "Unlocked folder should allow listing");
            passed++;
            Console.WriteLine("[PASS] Native NTFS folder lock & unlock");
        }
        finally
        {
            try { NtfsLockService.UnlockFolder(ntfsDir); } catch { }
            if (Directory.Exists(ntfsDir)) Directory.Delete(ntfsDir, true);
        }

        // 4. Windows Hello availability check
        bool helloAvail = WindowsAuthService.IsWindowsHelloAvailableAsync().GetAwaiter().GetResult();
        passed++;
        Console.WriteLine("[PASS] Windows Hello availability check (Available = " + helloAvail + ")");

        Console.WriteLine("All " + passed + " tests passed.");
        return 0;
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
        {
            throw new Exception("Assertion failed: " + message);
        }
    }
}
