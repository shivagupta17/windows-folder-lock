using System;
using System.Reflection;
using Microsoft.Win32;

namespace FolderLock
{
    public static class ExplorerIntegration
    {
        private const string DirectoryShellKey = @"Software\Classes\Directory\shell\FolderLock";

        public static bool IsRegistered()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(DirectoryShellKey, false))
                {
                    return key != null;
                }
            }
            catch
            {
                return false;
            }
        }

        public static void Register()
        {
            string exePath = Assembly.GetExecutingAssembly().Location;
            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(DirectoryShellKey))
            {
                if (key == null) return;
                key.SetValue("", "Lock / Unlock with FolderLock");
                key.SetValue("Icon", exePath + ",0");

                using (RegistryKey cmdKey = key.CreateSubKey("command"))
                {
                    if (cmdKey != null)
                    {
                        cmdKey.SetValue("", "\"" + exePath + "\" --toggle \"%1\"");
                    }
                }
            }
        }

        public static void Unregister()
        {
            try
            {
                Registry.CurrentUser.DeleteSubKeyTree(DirectoryShellKey, false);
            }
            catch
            {
            }
        }
    }
}
