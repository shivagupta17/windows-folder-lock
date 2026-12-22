using System;
using System.Diagnostics;
using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;

namespace FolderLock
{
    public static class NtfsLockService
    {
        private const string EveryoneSid = "*S-1-1-0";

        public static void LockFolder(string folderPath)
        {
            if (!Directory.Exists(folderPath))
            {
                throw new DirectoryNotFoundException("Folder not found: " + folderPath);
            }

            string userSid = "*" + WindowsIdentity.GetCurrent().User.Value;
            RunIcacls("\"" + folderPath + "\" /deny " + userSid + ":(RD,WD,AD,DC,DE) " + EveryoneSid + ":(RD,WD,AD,DC,DE)");
        }

        public static void UnlockFolder(string folderPath)
        {
            if (!Directory.Exists(folderPath))
            {
                throw new DirectoryNotFoundException("Folder not found: " + folderPath);
            }

            string userSid = "*" + WindowsIdentity.GetCurrent().User.Value;
            RunIcacls("\"" + folderPath + "\" /remove:d " + userSid + " " + EveryoneSid);
        }

        public static bool IsLocked(string folderPath)
        {
            if (!Directory.Exists(folderPath))
            {
                return false;
            }

            try
            {
                var dirInfo = new DirectoryInfo(folderPath);
                DirectorySecurity security = dirInfo.GetAccessControl();
                SecurityIdentifier currentUser = WindowsIdentity.GetCurrent().User;
                SecurityIdentifier everyone = new SecurityIdentifier(WellKnownSidType.WorldSid, null);

                AuthorizationRuleCollection rules = security.GetAccessRules(true, false, typeof(SecurityIdentifier));
                foreach (FileSystemAccessRule rule in rules)
                {
                    if (rule.AccessControlType == AccessControlType.Deny &&
                        (rule.IdentityReference.Equals(currentUser) || rule.IdentityReference.Equals(everyone)))
                    {
                        return true;
                    }
                }
                return false;
            }
            catch
            {
                return false;
            }
        }

        private static void RunIcacls(string arguments)
        {
            var psi = new ProcessStartInfo
            {
                FileName = "icacls.exe",
                Arguments = arguments,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };

            using (Process proc = Process.Start(psi))
            {
                string stdout = proc.StandardOutput.ReadToEnd();
                string stderr = proc.StandardError.ReadToEnd();
                proc.WaitForExit();
                if (proc.ExitCode != 0)
                {
                    throw new InvalidOperationException("icacls failed (" + proc.ExitCode + "): " + (string.IsNullOrWhiteSpace(stderr) ? stdout : stderr));
                }
            }
        }
    }
}
