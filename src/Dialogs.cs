using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace FolderLock
{
    public class AddFolderDialog : Form
    {
        private TextBox _txtPath;
        private Button _btnBrowse;
        private RadioButton _rbWinHello;
        private RadioButton _rbCustomPass;
        private TextBox _txtPassword;
        private TextBox _txtConfirm;
        private RadioButton _rbNtfs;
        private RadioButton _rbAes;
        private Label _lblPass;
        private Label _lblConfirm;
        private Button _btnOk;
        private Button _btnCancel;

        public string SelectedPath { get { return _txtPath.Text.Trim(); } }
        public AuthMode SelectedAuthMode { get { return _rbWinHello.Checked ? AuthMode.WindowsHello : AuthMode.CustomPassword; } }
        public LockMode SelectedLockMode { get { return _rbNtfs.Checked ? LockMode.InstantNtfs : LockMode.EncryptedAes256; } }
        public string CustomPassword { get { return _txtPassword.Text; } }

        public AddFolderDialog(string initialPath = null, bool windowsHelloAvailable = true)
        {
            Text = "Lock a Folder";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(490, 410);
            Font = new Font("Segoe UI", 9.5f);
            BackColor = Color.White;

            int y = 18;

            var lblFolder = new Label { Text = "Folder to Lock:", Location = new Point(20, y), AutoSize = true, Font = new Font("Segoe UI", 9.5f, FontStyle.Bold) };
            Controls.Add(lblFolder);
            y += 24;

            _txtPath = new TextBox { Location = new Point(20, y), Size = new Size(355, 25), Text = initialPath ?? "" };
            _btnBrowse = new Button { Text = "Browse...", Location = new Point(383, y - 1), Size = new Size(86, 27) };
            _btnBrowse.Click += OnBrowse;
            Controls.Add(_txtPath);
            Controls.Add(_btnBrowse);
            y += 40;

            var lblAuth = new Label { Text = "Unlock Authentication:", Location = new Point(20, y), AutoSize = true, Font = new Font("Segoe UI", 9.5f, FontStyle.Bold) };
            Controls.Add(lblAuth);
            y += 24;

            string helloText = windowsHelloAvailable
                ? "Windows Authentication (Windows Hello: Fingerprint, PIN, or Password)"
                : "Windows Authentication (Windows Login Password / PIN)";
            _rbWinHello = new RadioButton { Text = helloText, Location = new Point(24, y), AutoSize = true, Checked = true };
            y += 26;
            _rbCustomPass = new RadioButton { Text = "Custom Folder Password", Location = new Point(24, y), AutoSize = true };
            _rbWinHello.CheckedChanged += (s, e) => UpdatePasswordFields();
            _rbCustomPass.CheckedChanged += (s, e) => UpdatePasswordFields();
            Controls.Add(_rbWinHello);
            Controls.Add(_rbCustomPass);
            y += 28;

            _lblPass = new Label { Text = "Password:", Location = new Point(42, y + 3), AutoSize = true };
            _txtPassword = new TextBox { Location = new Point(160, y), Size = new Size(309, 25), UseSystemPasswordChar = true };
            Controls.Add(_lblPass);
            Controls.Add(_txtPassword);
            y += 32;

            _lblConfirm = new Label { Text = "Confirm Password:", Location = new Point(42, y + 3), AutoSize = true };
            _txtConfirm = new TextBox { Location = new Point(160, y), Size = new Size(309, 25), UseSystemPasswordChar = true };
            Controls.Add(_lblConfirm);
            Controls.Add(_txtConfirm);
            y += 40;

            var lblMode = new Label { Text = "Protection Method:", Location = new Point(20, y), AutoSize = true, Font = new Font("Segoe UI", 9.5f, FontStyle.Bold) };
            Controls.Add(lblMode);
            y += 24;

            _rbNtfs = new RadioButton
            {
                Text = "Instant Native Lock (NTFS Permissions — locks any size in milliseconds)",
                Location = new Point(24, y),
                AutoSize = true,
                Checked = true
            };
            y += 26;
            _rbAes = new RadioButton
            {
                Text = "Encrypted Vault (AES-256 + NTFS — encrypts all file contents)",
                Location = new Point(24, y),
                AutoSize = true
            };
            Controls.Add(_rbNtfs);
            Controls.Add(_rbAes);
            y += 46;

            _btnOk = new Button
            {
                Text = "Lock Folder",
                Location = new Point(275, y),
                Size = new Size(100, 32),
                BackColor = Color.FromArgb(30, 64, 175),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat
            };
            _btnOk.FlatAppearance.BorderSize = 0;
            _btnOk.Click += OnSubmit;

            _btnCancel = new Button
            {
                Text = "Cancel",
                Location = new Point(383, y),
                Size = new Size(86, 32),
                DialogResult = DialogResult.Cancel
            };

            Controls.Add(_btnOk);
            Controls.Add(_btnCancel);
            AcceptButton = _btnOk;
            CancelButton = _btnCancel;

            UpdatePasswordFields();
        }

        private void UpdatePasswordFields()
        {
            bool custom = _rbCustomPass.Checked;
            _lblPass.Enabled = custom;
            _txtPassword.Enabled = custom;
            _lblConfirm.Enabled = custom;
            _txtConfirm.Enabled = custom;
        }

        private void OnBrowse(object sender, EventArgs e)
        {
            using (var dlg = new FolderBrowserDialog())
            {
                dlg.Description = "Select a folder to lock";
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    _txtPath.Text = dlg.SelectedPath;
                }
            }
        }

        private void OnSubmit(object sender, EventArgs e)
        {
            if (string.IsNullOrWhiteSpace(_txtPath.Text) || !Directory.Exists(_txtPath.Text.Trim()))
            {
                MessageBox.Show(this, "Please select an existing folder.", "FolderLock", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (_rbCustomPass.Checked)
            {
                if (string.IsNullOrEmpty(_txtPassword.Text))
                {
                    MessageBox.Show(this, "Please enter a password.", "FolderLock", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                if (_txtPassword.Text != _txtConfirm.Text)
                {
                    MessageBox.Show(this, "Passwords do not match.", "FolderLock", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
            }

            DialogResult = DialogResult.OK;
            Close();
        }
    }

    public class PasswordPromptDialog : Form
    {
        private TextBox _txtPassword;

        public string EnteredPassword { get { return _txtPassword.Text; } }

        public PasswordPromptDialog(string folderPath)
        {
            Text = "FolderLock - Enter Password";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            TopMost = true;
            ClientSize = new Size(400, 165);
            Font = new Font("Segoe UI", 9.5f);
            BackColor = Color.White;

            var lblTitle = new Label
            {
                Text = "Enter password to unlock:",
                Location = new Point(20, 16),
                AutoSize = true,
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold)
            };
            var lblPath = new Label
            {
                Text = Path.GetFileName(folderPath) + "  (" + folderPath + ")",
                Location = new Point(20, 38),
                Size = new Size(360, 20),
                AutoEllipsis = true,
                ForeColor = Color.DimGray
            };

            _txtPassword = new TextBox
            {
                Location = new Point(20, 68),
                Size = new Size(360, 26),
                UseSystemPasswordChar = true
            };

            var btnOk = new Button
            {
                Text = "Unlock",
                Location = new Point(204, 112),
                Size = new Size(86, 30),
                BackColor = Color.FromArgb(30, 64, 175),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                DialogResult = DialogResult.OK
            };
            btnOk.FlatAppearance.BorderSize = 0;

            var btnCancel = new Button
            {
                Text = "Cancel",
                Location = new Point(296, 112),
                Size = new Size(84, 30),
                DialogResult = DialogResult.Cancel
            };

            Controls.Add(lblTitle);
            Controls.Add(lblPath);
            Controls.Add(_txtPassword);
            Controls.Add(btnOk);
            Controls.Add(btnCancel);

            AcceptButton = btnOk;
            CancelButton = btnCancel;
        }
    }
}
