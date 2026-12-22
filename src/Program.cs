using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace FolderLock
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            var manager = new FolderLockManager();

            if (args != null && args.Length >= 2)
            {
                string command = args[0].ToLowerInvariant();
                string targetPath = args[1];

                if (command == "--toggle" || command == "--lock" || command == "--unlock")
                {
                    HandleCliCommandAsync(manager, command, targetPath).GetAwaiter().GetResult();
                    return;
                }
            }

            bool createdNew;
            using (var mutex = new Mutex(true, "FolderLock_SingleInstance_Mutex", out createdNew))
            {
                if (!createdNew)
                {
                    MessageBox.Show(
                        "FolderLock is already running in the system tray.",
                        "FolderLock",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information);
                    return;
                }

                Application.Run(new MainForm(manager));
            }
        }

        private static async Task HandleCliCommandAsync(FolderLockManager manager, string command, string targetPath)
        {
            LockedFolderEntry entry = manager.FindByPath(targetPath);

            if (entry == null)
            {
                if (command == "--unlock")
                {
                    MessageBox.Show("This folder is not managed by FolderLock.", "FolderLock", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }

                bool helloAvailable = await WindowsAuthService.IsWindowsHelloAvailableAsync();
                using (var dlg = new AddFolderDialog(targetPath, helloAvailable))
                {
                    if (dlg.ShowDialog() == DialogResult.OK)
                    {
                        try
                        {
                            manager.AddAndLockFolder(
                                dlg.SelectedPath,
                                dlg.SelectedAuthMode,
                                dlg.SelectedLockMode,
                                dlg.CustomPassword);
                            MessageBox.Show("Folder locked successfully.", "FolderLock", MessageBoxButtons.OK, MessageBoxIcon.Information);
                        }
                        catch (Exception ex)
                        {
                            MessageBox.Show(ex.Message, "FolderLock Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                        }
                    }
                }
                return;
            }

            bool shouldUnlock = command == "--unlock" || (command == "--toggle" && entry.IsLocked);

            if (shouldUnlock)
            {
                if (!entry.IsLocked)
                {
                    Process.Start("explorer.exe", "\"" + entry.FolderPath + "\"");
                    return;
                }

                AuthResult result = await manager.AuthenticateAndUnlockAsync(
                    entry,
                    PromptPasswordStatic,
                    IntPtr.Zero);

                if (result.Success)
                {
                    Process.Start("explorer.exe", "\"" + entry.FolderPath + "\"");
                }
                else
                {
                    MessageBox.Show(result.Message, "FolderLock", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
            else
            {
                if (entry.IsLocked)
                {
                    MessageBox.Show("Folder is already locked.", "FolderLock", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }

                try
                {
                    if (entry.LockMode == LockMode.EncryptedAes256 && entry.AuthMode == AuthMode.CustomPassword)
                    {
                        string pass = PromptPasswordStatic(entry.FolderPath);
                        if (pass == null) return;
                        if (!CryptoService.VerifyPassword(pass, entry.PasswordHash, entry.PasswordSalt))
                        {
                            MessageBox.Show("Incorrect folder password.", "FolderLock", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                            return;
                        }
                        manager.LockEntry(entry, pass);
                    }
                    else
                    {
                        manager.LockEntry(entry);
                    }

                    MessageBox.Show("Folder locked.", "FolderLock", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                catch (Exception ex)
                {
                    MessageBox.Show(ex.Message, "FolderLock Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }

        private static string PromptPasswordStatic(string folderPath)
        {
            using (var dlg = new PasswordPromptDialog(folderPath))
            {
                return dlg.ShowDialog() == DialogResult.OK ? dlg.EnteredPassword : null;
            }
        }
    }
}
