using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

namespace FolderLock
{
    public class MainForm : Form
    {
        private readonly FolderLockManager _manager;
        private ListView _listView;
        private Label _lblStatus;
        private Label _lblHelloBadge;
        private CheckBox _chkExplorer;
        private CheckBox _chkAutoLock;
        private CheckBox _chkTray;
        private NotifyIcon _trayIcon;
        private bool _allowClose;
        private bool _helloAvailable;

        public MainForm(FolderLockManager manager)
        {
            _manager = manager;
            InitializeComponent();
            InitializeTray();
            RefreshList();
            SystemEvents.SessionSwitch += OnSessionSwitch;
            Load += async (s, e) => await CheckHelloStatusAsync();
        }

        private void InitializeComponent()
        {
            Text = "FolderLock — Native Windows Folder Protection";
            ClientSize = new Size(840, 520);
            MinimumSize = new Size(720, 440);
            StartPosition = FormStartPosition.CenterScreen;
            Font = new Font("Segoe UI", 9.5f);
            BackColor = Color.FromArgb(248, 250, 252);
            Icon = SystemIcons.Shield;

            var header = new Panel
            {
                Dock = DockStyle.Top,
                Height = 68,
                BackColor = Color.FromArgb(15, 23, 42)
            };

            var lblTitle = new Label
            {
                Text = "FolderLock",
                ForeColor = Color.White,
                Font = new Font("Segoe UI", 16f, FontStyle.Bold),
                Location = new Point(20, 12),
                AutoSize = true
            };

            var lblSubtitle = new Label
            {
                Text = "Lock folders natively with Windows Hello (Fingerprint / PIN) or a custom password",
                ForeColor = Color.FromArgb(148, 163, 184),
                Font = new Font("Segoe UI", 9f),
                Location = new Point(22, 40),
                AutoSize = true
            };

            _lblHelloBadge = new Label
            {
                Text = "Checking Windows Hello...",
                ForeColor = Color.FromArgb(186, 230, 253),
                Font = new Font("Segoe UI", 8.5f, FontStyle.Bold),
                Anchor = AnchorStyles.Top | AnchorStyles.Right,
                Location = new Point(600, 24),
                AutoSize = true
            };

            header.Controls.Add(lblTitle);
            header.Controls.Add(lblSubtitle);
            header.Controls.Add(_lblHelloBadge);

            var toolbar = new Panel
            {
                Dock = DockStyle.Top,
                Height = 52,
                BackColor = Color.White,
                Padding = new Padding(16, 10, 16, 10)
            };

            var btnAdd = CreateButton("+ Add & Lock Folder", Color.FromArgb(30, 64, 175), Color.White, 16);
            btnAdd.Width = 155;
            btnAdd.Click += async (s, e) => await AddFolderAsync();

            var btnUnlock = CreateButton("Unlock & Open", Color.FromArgb(5, 150, 105), Color.White, 180);
            btnUnlock.Width = 125;
            btnUnlock.Click += async (s, e) => await UnlockSelectedAsync();

            var btnLock = CreateButton("Lock", Color.FromArgb(51, 65, 85), Color.White, 314);
            btnLock.Width = 85;
            btnLock.Click += (s, e) => LockSelected();

            var btnRemove = CreateButton("Remove", Color.FromArgb(220, 38, 38), Color.White, 408);
            btnRemove.Width = 90;
            btnRemove.Click += async (s, e) => await RemoveSelectedAsync();

            var btnLockAll = CreateButton("Lock All", Color.FromArgb(226, 232, 240), Color.FromArgb(15, 23, 42), 508);
            btnLockAll.Width = 95;
            btnLockAll.Click += (s, e) =>
            {
                _manager.LockAllUnlocked();
                RefreshList();
                SetStatus("All managed folders locked.");
            };

            toolbar.Controls.AddRange(new Control[] { btnAdd, btnUnlock, btnLock, btnRemove, btnLockAll });

            _listView = new ListView
            {
                Dock = DockStyle.Fill,
                View = View.Details,
                FullRowSelect = true,
                GridLines = true,
                MultiSelect = false,
                BackColor = Color.White,
                BorderStyle = BorderStyle.None
            };
            _listView.Columns.Add("Folder", 150);
            _listView.Columns.Add("Path", 290);
            _listView.Columns.Add("Status", 95);
            _listView.Columns.Add("Authentication", 145);
            _listView.Columns.Add("Protection Mode", 130);
            _listView.DoubleClick += async (s, e) => await ToggleSelectedAsync();

            var bottomPanel = new Panel
            {
                Dock = DockStyle.Bottom,
                Height = 68,
                BackColor = Color.FromArgb(241, 245, 249)
            };

            _chkExplorer = new CheckBox
            {
                Text = "Windows Explorer Right-Click Menu ('Lock / Unlock with FolderLock')",
                Location = new Point(16, 10),
                AutoSize = true,
                Checked = _manager.Config.ExplorerMenuEnabled
            };
            _chkExplorer.CheckedChanged += (s, e) =>
            {
                _manager.Config.ExplorerMenuEnabled = _chkExplorer.Checked;
                _manager.SyncExplorerRegistration();
                _manager.Save();
                SetStatus(_chkExplorer.Checked ? "Explorer context menu enabled." : "Explorer context menu disabled.");
            };

            _chkAutoLock = new CheckBox
            {
                Text = "Auto-lock when PC locks (Win+L)",
                Location = new Point(450, 10),
                AutoSize = true,
                Checked = _manager.Config.AutoLockOnScreenLock
            };
            _chkAutoLock.CheckedChanged += (s, e) =>
            {
                _manager.Config.AutoLockOnScreenLock = _chkAutoLock.Checked;
                _manager.Save();
            };

            _chkTray = new CheckBox
            {
                Text = "Minimize to System Tray",
                Location = new Point(675, 10),
                AutoSize = true,
                Checked = _manager.Config.MinimizeToTray
            };
            _chkTray.CheckedChanged += (s, e) =>
            {
                _manager.Config.MinimizeToTray = _chkTray.Checked;
                _manager.Save();
            };

            _lblStatus = new Label
            {
                Text = "Ready.",
                Location = new Point(16, 40),
                Size = new Size(800, 20),
                ForeColor = Color.FromArgb(71, 85, 105)
            };

            bottomPanel.Controls.AddRange(new Control[] { _chkExplorer, _chkAutoLock, _chkTray, _lblStatus });

            Controls.Add(_listView);
            Controls.Add(toolbar);
            Controls.Add(header);
            Controls.Add(bottomPanel);
        }

        private static Button CreateButton(string text, Color back, Color fore, int x)
        {
            var btn = new Button
            {
                Text = text,
                Location = new Point(x, 10),
                Height = 32,
                BackColor = back,
                ForeColor = fore,
                FlatStyle = FlatStyle.Flat,
                Cursor = Cursors.Hand
            };
            btn.FlatAppearance.BorderSize = 0;
            return btn;
        }

        private void InitializeTray()
        {
            var menu = new ContextMenuStrip();
            menu.Items.Add("Open FolderLock", null, (s, e) => RestoreFromTray());
            menu.Items.Add("Lock All Folders", null, (s, e) =>
            {
                _manager.LockAllUnlocked();
                RefreshList();
            });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Exit", null, (s, e) =>
            {
                _allowClose = true;
                Close();
            });

            _trayIcon = new NotifyIcon
            {
                Icon = SystemIcons.Shield,
                Text = "FolderLock",
                Visible = true,
                ContextMenuStrip = menu
            };
            _trayIcon.DoubleClick += (s, e) => RestoreFromTray();
        }

        private void RestoreFromTray()
        {
            Show();
            WindowState = FormWindowState.Normal;
            Activate();
            _manager.Reload();
            RefreshList();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!_allowClose && _manager.Config.MinimizeToTray && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                Hide();
                _trayIcon.ShowBalloonTip(1500, "FolderLock", "Running in the background. Right-click folders in Explorer to lock/unlock.", ToolTipIcon.Info);
                return;
            }

            SystemEvents.SessionSwitch -= OnSessionSwitch;
            if (_trayIcon != null)
            {
                _trayIcon.Visible = false;
                _trayIcon.Dispose();
            }
            base.OnFormClosing(e);
        }

        private void OnSessionSwitch(object sender, SessionSwitchEventArgs e)
        {
            if (e.Reason == SessionSwitchReason.SessionLock && _manager.Config.AutoLockOnScreenLock)
            {
                _manager.LockAllUnlocked();
                if (IsHandleCreated)
                {
                    BeginInvoke((Action)(() =>
                    {
                        RefreshList();
                        SetStatus("Auto-locked folders on Windows session lock.");
                    }));
                }
            }
        }

        private async Task CheckHelloStatusAsync()
        {
            _helloAvailable = await WindowsAuthService.IsWindowsHelloAvailableAsync();
            _lblHelloBadge.Text = _helloAvailable
                ? "Windows Hello: Available"
                : "Windows Hello: Password/PIN Fallback";
        }

        private void RefreshList()
        {
            _listView.Items.Clear();
            foreach (LockedFolderEntry entry in _manager.Config.Folders)
            {
                var item = new ListViewItem(Path.GetFileName(entry.FolderPath));
                item.SubItems.Add(entry.FolderPath);
                item.SubItems.Add(entry.IsLocked ? "Locked" : "Unlocked");
                item.SubItems.Add(entry.AuthMode == AuthMode.WindowsHello ? "Windows Hello / PIN" : "Custom Password");
                item.SubItems.Add(entry.LockMode == LockMode.InstantNtfs ? "Instant (NTFS)" : "AES-256 Encrypted");
                item.Tag = entry;
                item.ForeColor = entry.IsLocked ? Color.FromArgb(185, 28, 28) : Color.FromArgb(4, 120, 87);
                _listView.Items.Add(item);
            }
        }

        private LockedFolderEntry GetSelectedEntry()
        {
            if (_listView.SelectedItems.Count == 0)
            {
                MessageBox.Show(this, "Please select a folder from the list.", "FolderLock", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return null;
            }
            return _listView.SelectedItems[0].Tag as LockedFolderEntry;
        }

        private async Task AddFolderAsync()
        {
            using (var dlg = new AddFolderDialog(null, _helloAvailable))
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;

                try
                {
                    SetStatus("Locking folder...");
                    await Task.Run(() => _manager.AddAndLockFolder(
                        dlg.SelectedPath,
                        dlg.SelectedAuthMode,
                        dlg.SelectedLockMode,
                        dlg.CustomPassword));
                    RefreshList();
                    SetStatus("Locked: " + dlg.SelectedPath);
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, ex.Message, "FolderLock Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    SetStatus("Error locking folder.");
                }
            }
        }

        private async Task ToggleSelectedAsync()
        {
            LockedFolderEntry entry = GetSelectedEntry();
            if (entry == null) return;
            if (entry.IsLocked)
            {
                await UnlockSelectedAsync();
            }
            else
            {
                LockSelected();
            }
        }

        private async Task UnlockSelectedAsync()
        {
            LockedFolderEntry entry = GetSelectedEntry();
            if (entry == null) return;

            if (!entry.IsLocked)
            {
                Process.Start("explorer.exe", "\"" + entry.FolderPath + "\"");
                return;
            }

            SetStatus("Authenticating...");
            AuthResult result = await _manager.AuthenticateAndUnlockAsync(
                entry,
                PromptCustomPassword,
                Handle);

            if (result.Success)
            {
                RefreshList();
                SetStatus("Unlocked: " + entry.FolderPath);
                Process.Start("explorer.exe", "\"" + entry.FolderPath + "\"");
            }
            else
            {
                SetStatus(result.Message);
                MessageBox.Show(this, result.Message, "FolderLock", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void LockSelected()
        {
            LockedFolderEntry entry = GetSelectedEntry();
            if (entry == null) return;

            if (entry.IsLocked)
            {
                SetStatus("Folder is already locked.");
                return;
            }

            try
            {
                if (entry.LockMode == LockMode.EncryptedAes256 && entry.AuthMode == AuthMode.CustomPassword)
                {
                    string pass = PromptCustomPassword(entry.FolderPath);
                    if (pass == null) return;
                    if (!CryptoService.VerifyPassword(pass, entry.PasswordHash, entry.PasswordSalt))
                    {
                        MessageBox.Show(this, "Incorrect folder password.", "FolderLock", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        return;
                    }
                    _manager.LockEntry(entry, pass);
                }
                else
                {
                    _manager.LockEntry(entry);
                }

                RefreshList();
                SetStatus("Locked: " + entry.FolderPath);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "FolderLock Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private async Task RemoveSelectedAsync()
        {
            LockedFolderEntry entry = GetSelectedEntry();
            if (entry == null) return;

            AuthResult result = await _manager.AuthenticateAndRemoveAsync(
                entry,
                PromptCustomPassword,
                Handle);

            if (result.Success)
            {
                RefreshList();
                SetStatus("Removed from FolderLock: " + entry.FolderPath);
            }
            else
            {
                MessageBox.Show(this, result.Message, "FolderLock", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private string PromptCustomPassword(string folderPath)
        {
            using (var dlg = new PasswordPromptDialog(folderPath))
            {
                return dlg.ShowDialog(this) == DialogResult.OK ? dlg.EnteredPassword : null;
            }
        }

        private void SetStatus(string text)
        {
            _lblStatus.Text = text;
        }
    }
}
