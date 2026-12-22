import base64
import ctypes
import os
import subprocess
import sys
import threading
import tkinter as tk
from tkinter import filedialog, messagebox, simpledialog, ttk
import uuid

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), "py"))
import folder_lock_core as core


def normalize_path(p: str) -> str:
    return os.path.normpath(os.path.abspath(p.strip()))


def find_entry(vault: dict, path: str):
    norm = normalize_path(path).lower()
    for f in vault["folders"]:
        if normalize_path(f["path"]).lower() == norm:
            return f
    return None


def find_entry_by_id(vault: dict, entry_id: str):
    for f in vault["folders"]:
        if f.get("id") == entry_id:
            return f
    return None


class AddFolderDialog(tk.Toplevel):
    def __init__(self, parent, initial_path: str = ""):
        super().__init__(parent)
        self.title("Lock a Folder")
        self.resizable(False, False)
        self.grab_set()
        self.result = None

        pad = {"padx": 14, "pady": 5}
        tk.Label(self, text="Folder to Lock:", font=("Segoe UI", 9, "bold")).grid(row=0, column=0, sticky="w", **pad)
        row_f = tk.Frame(self)
        row_f.grid(row=1, column=0, sticky="ew", padx=14)
        self.var_path = tk.StringVar(value=initial_path)
        tk.Entry(row_f, textvariable=self.var_path, width=46).pack(side="left")
        tk.Button(row_f, text="Browse...", command=self._browse).pack(side="left", padx=(6, 0))

        tk.Label(self, text="Unlock Authentication:", font=("Segoe UI", 9, "bold")).grid(row=2, column=0, sticky="w", **pad)
        self.var_auth = tk.StringVar(value="windows")
        tk.Radiobutton(self, text="Windows Authentication (Windows Hello Fingerprint, PIN, or Password)", variable=self.var_auth, value="windows", command=self._toggle_pwd).grid(row=3, column=0, sticky="w", padx=18)
        tk.Radiobutton(self, text="Custom Folder Password", variable=self.var_auth, value="custom", command=self._toggle_pwd).grid(row=4, column=0, sticky="w", padx=18)

        pwd_f = tk.Frame(self)
        pwd_f.grid(row=5, column=0, sticky="w", padx=36, pady=4)
        tk.Label(pwd_f, text="Password:").grid(row=0, column=0, sticky="w")
        self.ent_p1 = tk.Entry(pwd_f, show="*", width=28, state="disabled")
        self.ent_p1.grid(row=0, column=1, padx=8, pady=2)
        tk.Label(pwd_f, text="Confirm:").grid(row=1, column=0, sticky="w")
        self.ent_p2 = tk.Entry(pwd_f, show="*", width=28, state="disabled")
        self.ent_p2.grid(row=1, column=1, padx=8, pady=2)

        tk.Label(self, text="Protection Method:", font=("Segoe UI", 9, "bold")).grid(row=6, column=0, sticky="w", **pad)
        self.var_mode = tk.StringVar(value="ntfs")
        tk.Radiobutton(self, text="Instant Native Lock (NTFS Permissions — locks any size in milliseconds)", variable=self.var_mode, value="ntfs").grid(row=7, column=0, sticky="w", padx=18)
        tk.Radiobutton(self, text="Encrypted Vault (AES-256 + NTFS — encrypts all file contents)", variable=self.var_mode, value="aes").grid(row=8, column=0, sticky="w", padx=18)

        tk.Label(self, text="Lock Style:", font=("Segoe UI", 9, "bold")).grid(row=9, column=0, sticky="w", **pad)
        self.var_shortcut = tk.BooleanVar(value=False)
        tk.Radiobutton(self, text="Normal Lock (Default — keeps folder in-place; unlock via FolderLock or right-click)", variable=self.var_shortcut, value=False).grid(row=10, column=0, sticky="w", padx=18)
        tk.Radiobutton(self, text="Double-Click Shortcut Lock (hide folder & place padlock shortcut to unlock on double-click)", variable=self.var_shortcut, value=True).grid(row=11, column=0, sticky="w", padx=18)

        btns = tk.Frame(self)
        btns.grid(row=12, column=0, sticky="e", padx=14, pady=14)
        tk.Button(btns, text="Lock Folder", bg="#1e40af", fg="white", width=12, command=self._submit).pack(side="left", padx=6)
        tk.Button(btns, text="Cancel", width=10, command=self.destroy).pack(side="left")

    def _browse(self):
        d = filedialog.askdirectory(parent=self, title="Select Folder to Lock")
        if d:
            self.var_path.set(d)

    def _toggle_pwd(self):
        st = "normal" if self.var_auth.get() == "custom" else "disabled"
        self.ent_p1.config(state=st)
        self.ent_p2.config(state=st)

    def _submit(self):
        p = self.var_path.get().strip()
        if not p or not os.path.isdir(p):
            messagebox.showwarning("FolderLock", "Please select an existing folder.", parent=self)
            return
        pwd = self.ent_p1.get()
        if self.var_auth.get() == "custom":
            if not pwd:
                messagebox.showwarning("FolderLock", "Please enter a password.", parent=self)
                return
            if pwd != self.ent_p2.get():
                messagebox.showwarning("FolderLock", "Passwords do not match.", parent=self)
                return
        self.result = (normalize_path(p), self.var_auth.get(), self.var_mode.get(), pwd, self.var_shortcut.get())
        self.destroy()


def lock_entry(entry: dict, custom_password: str = None):
    if entry["locked"]:
        return
    if not entry.get("id"):
        entry["id"] = uuid.uuid4().hex

    folder_path = entry["path"]
    if entry["mode"] == "aes":
        if entry["auth"] == "windows":
            key = core.dpapi_unprotect(base64.b64decode(entry["protected_key"]), core._KEY_ENTROPY)
        else:
            key = core.derive_key(custom_password, entry["enc_salt"])
        core.encrypt_folder(folder_path, key)

    if entry.get("shortcut_lock"):
        hidden_path = core.get_hidden_locked_path(folder_path)
        shortcut_path = core.get_shortcut_path(folder_path)
        os.rename(folder_path, hidden_path)
        core.set_hidden_system(hidden_path, True)
        core.ntfs_lock(hidden_path)
        core.create_unlock_shortcut(shortcut_path, os.path.abspath(__file__), entry["id"])
    else:
        core.ntfs_lock(folder_path)

    entry["locked"] = True


def _finish_unlock(entry: dict, pwd: str = None) -> tuple[bool, str]:
    folder_path = entry["path"]
    shortcut_mode = bool(entry.get("shortcut_lock"))
    target_dir = core.get_hidden_locked_path(folder_path) if shortcut_mode else folder_path

    core.ntfs_unlock(target_dir)
    if entry["mode"] == "aes":
        try:
            if entry["auth"] == "windows":
                key = core.dpapi_unprotect(base64.b64decode(entry["protected_key"]), core._KEY_ENTROPY)
            else:
                key = core.derive_key(pwd, entry["enc_salt"])
            core.decrypt_folder(target_dir, key)
        except Exception as ex:
            core.ntfs_lock(target_dir)
            return False, f"Decryption failed: {ex}"

    if shortcut_mode:
        core.set_hidden_system(target_dir, False)
        shortcut_path = core.get_shortcut_path(folder_path)
        if os.path.exists(shortcut_path):
            os.remove(shortcut_path)
        if os.path.exists(target_dir):
            os.rename(target_dir, folder_path)

    entry["locked"] = False
    entry["last_unlocked"] = core.now_utc_iso()
    return True, "Folder unlocked."


def unlock_entry(entry: dict, hwnd: int = 0) -> tuple[bool, str]:
    pwd = None
    if entry["auth"] == "windows":
        ok, msg = core.verify_windows_auth(f'Verify your identity to unlock "{os.path.basename(entry["path"])}"', hwnd)
        if not ok:
            return False, msg
    else:
        pwd = simpledialog.askstring("FolderLock", f'Enter password to unlock:\n{entry["path"]}', show="*")
        if pwd is None:
            return False, "Password entry was canceled."
        if not core.verify_password(pwd, entry["pwd_hash"], entry["pwd_salt"]):
            return False, "Incorrect folder password."

    return _finish_unlock(entry, pwd)


def add_and_lock(vault: dict, path: str, auth: str, mode: str, password: str, shortcut_lock: bool = False):
    if find_entry(vault, path):
        raise ValueError("This folder is already managed by FolderLock.")
    entry = {
        "id": uuid.uuid4().hex,
        "path": normalize_path(path),
        "auth": auth,
        "mode": mode,
        "shortcut_lock": bool(shortcut_lock),
        "locked": False,
        "created": core.now_utc_iso(),
    }
    if auth == "custom":
        h, s = core.hash_password(password)
        entry["pwd_hash"] = h
        entry["pwd_salt"] = s
        if mode == "aes":
            entry["enc_salt"] = base64.b64encode(os.urandom(16)).decode("ascii")
    elif mode == "aes":
        mkey = os.urandom(32)
        entry["protected_key"] = base64.b64encode(core.dpapi_protect(mkey, core._KEY_ENTROPY)).decode("ascii")

    lock_entry(entry, password)
    vault["folders"].append(entry)
    core.save_vault(vault)


class FolderLockApp(tk.Tk):
    def __init__(self):
        super().__init__()
        self.title("FolderLock — Native Windows Folder Protection")
        self.geometry("820x500")
        self.minsize(700, 420)
        self.vault = core.load_vault()
        core.set_explorer_menu(self.vault.get("explorer_menu", True), os.path.abspath(__file__))
        self._build_ui()
        self._refresh()

    def _build_ui(self):
        hdr = tk.Frame(self, bg="#0f172a", height=64)
        hdr.pack(fill="x")
        hdr.pack_propagate(False)
        tk.Label(hdr, text="FolderLock", fg="white", bg="#0f172a", font=("Segoe UI", 16, "bold")).place(x=18, y=8)
        tk.Label(hdr, text="Lock folders natively with Windows Hello (Fingerprint / PIN) or a custom password", fg="#94a3b8", bg="#0f172a", font=("Segoe UI", 9)).place(x=20, y=38)

        tb = tk.Frame(self, bg="white", pady=8, padx=12)
        tb.pack(fill="x")
        tk.Button(tb, text="+ Add & Lock Folder", bg="#1e40af", fg="white", relief="flat", padx=12, pady=5, command=self._on_add).pack(side="left", padx=(0, 8))
        tk.Button(tb, text="Unlock & Open", bg="#059669", fg="white", relief="flat", padx=12, pady=5, command=self._on_unlock).pack(side="left", padx=(0, 8))
        tk.Button(tb, text="Lock", bg="#334155", fg="white", relief="flat", padx=12, pady=5, command=self._on_lock).pack(side="left", padx=(0, 8))
        tk.Button(tb, text="Remove", bg="#dc2626", fg="white", relief="flat", padx=12, pady=5, command=self._on_remove).pack(side="left", padx=(0, 8))
        tk.Button(tb, text="Lock All", bg="#e2e8f0", fg="#0f172a", relief="flat", padx=12, pady=5, command=self._on_lock_all).pack(side="left")

        cols = ("folder", "path", "status", "auth", "mode")
        self.tree = ttk.Treeview(self, columns=cols, show="headings", selectmode="browse")
        self.tree.heading("folder", text="Folder")
        self.tree.heading("path", text="Path")
        self.tree.heading("status", text="Status")
        self.tree.heading("auth", text="Authentication")
        self.tree.heading("mode", text="Protection Mode")
        self.tree.column("folder", width=140)
        self.tree.column("path", width=280)
        self.tree.column("status", width=90)
        self.tree.column("auth", width=140)
        self.tree.column("mode", width=130)
        self.tree.pack(fill="both", expand=True, padx=12, pady=8)
        self.tree.bind("<Double-1>", lambda e: self._on_toggle_selected())

        btm = tk.Frame(self, bg="#f1f5f9", pady=8, padx=12)
        btm.pack(fill="x")
        self.var_exp = tk.BooleanVar(value=self.vault.get("explorer_menu", True))
        tk.Checkbutton(btm, text="Windows Explorer Right-Click Menu ('Lock / Unlock with FolderLock')", bg="#f1f5f9", variable=self.var_exp, command=self._on_toggle_exp).pack(anchor="w")
        self.lbl_status = tk.Label(btm, text="Ready.", bg="#f1f5f9", fg="#475569")
        self.lbl_status.pack(anchor="w", pady=(4, 0))

    def _refresh(self):
        for item in self.tree.get_children():
            self.tree.delete(item)
        for idx, f in enumerate(self.vault["folders"]):
            status = "Locked" if f["locked"] else "Unlocked"
            auth = "Windows Hello / PIN" if f["auth"] == "windows" else "Custom Password"
            mode = "Instant (NTFS)" if f["mode"] == "ntfs" else "AES-256 Encrypted"
            if f.get("shortcut_lock"):
                mode += " + Shortcut"
            self.tree.insert("", "end", iid=str(idx), values=(os.path.basename(f["path"]), f["path"], status, auth, mode))

    def _selected_entry(self):
        sel = self.tree.selection()
        if not sel:
            messagebox.showinfo("FolderLock", "Please select a folder from the list.", parent=self)
            return None
        return self.vault["folders"][int(sel[0])]

    def _on_add(self):
        dlg = AddFolderDialog(self)
        self.wait_window(dlg)
        if not dlg.result:
            return
        p, auth, mode, pwd, shortcut_lock = dlg.result
        try:
            add_and_lock(self.vault, p, auth, mode, pwd, shortcut_lock)
            self._refresh()
            self.lbl_status.config(text=f"Locked: {p}")
        except Exception as ex:
            messagebox.showerror("FolderLock Error", str(ex), parent=self)

    def _on_toggle_selected(self):
        e = self._selected_entry()
        if not e:
            return
        if e["locked"]:
            self._on_unlock()
        else:
            self._on_lock()

    def _top_hwnd(self) -> int:
        try:
            return ctypes.windll.user32.GetAncestor(self.winfo_id(), 2) or self.winfo_id()
        except Exception:
            return self.winfo_id()

    def _run_unlock_async(self, entry: dict, on_done):
        if entry["auth"] == "custom":
            pwd = simpledialog.askstring("FolderLock", f'Enter password to unlock:\n{entry["path"]}', show="*", parent=self)
            if pwd is None:
                on_done(False, "Password entry was canceled.")
                return
            if not core.verify_password(pwd, entry["pwd_hash"], entry["pwd_salt"]):
                on_done(False, "Incorrect folder password.")
                return
            ok, msg = _finish_unlock(entry, pwd)
            on_done(ok, msg)
            return

        self.lbl_status.config(text="Waiting for Windows authentication...")
        hwnd = self._top_hwnd()
        result_box = [None]

        def worker():
            ok, msg = core.verify_windows_auth(f'Verify your identity to unlock "{os.path.basename(entry["path"])}"', hwnd)
            if ok:
                ok, msg = _finish_unlock(entry, None)
            result_box[0] = (ok, msg)

        t = threading.Thread(target=worker, daemon=True)
        t.start()

        def poll():
            if result_box[0] is None:
                self.after(50, poll)
            else:
                ok, msg = result_box[0]
                on_done(ok, msg)

        self.after(50, poll)

    def _on_unlock(self):
        e = self._selected_entry()
        if not e:
            return
        if not e["locked"]:
            subprocess.Popen(["explorer.exe", e["path"]])
            return

        def done(ok, msg):
            if ok:
                core.save_vault(self.vault)
                self._refresh()
                self.lbl_status.config(text=f"Unlocked: {e['path']}")
                subprocess.Popen(["explorer.exe", e["path"]])
            else:
                self.lbl_status.config(text=msg)
                messagebox.showwarning("FolderLock", msg, parent=self)

        self._run_unlock_async(e, done)

    def _on_lock(self):
        e = self._selected_entry()
        if not e:
            return
        if e["locked"]:
            self.lbl_status.config(text="Folder is already locked.")
            return
        pwd = None
        if e["mode"] == "aes" and e["auth"] == "custom":
            pwd = simpledialog.askstring("FolderLock", f'Enter password to re-lock:\n{e["path"]}', show="*", parent=self)
            if pwd is None:
                return
            if not core.verify_password(pwd, e["pwd_hash"], e["pwd_salt"]):
                messagebox.showwarning("FolderLock", "Incorrect folder password.", parent=self)
                return
        try:
            lock_entry(e, pwd)
            core.save_vault(self.vault)
            self._refresh()
            self.lbl_status.config(text=f"Locked: {e['path']}")
        except Exception as ex:
            messagebox.showerror("FolderLock Error", str(ex), parent=self)

    def _on_remove(self):
        e = self._selected_entry()
        if not e:
            return

        def finish_remove():
            self.vault["folders"].remove(e)
            core.save_vault(self.vault)
            self._refresh()
            self.lbl_status.config(text=f"Removed: {e['path']}")

        if e["locked"]:
            def done(ok, msg):
                if not ok:
                    messagebox.showwarning("FolderLock", msg, parent=self)
                    return
                finish_remove()
            self._run_unlock_async(e, done)
        else:
            finish_remove()

    def _on_lock_all(self):
        for e in self.vault["folders"]:
            if not e["locked"] and os.path.isdir(e["path"]):
                if e["mode"] == "aes" and e["auth"] == "custom":
                    core.ntfs_lock(e["path"])
                    e["locked"] = True
                else:
                    lock_entry(e)
        core.save_vault(self.vault)
        self._refresh()
        self.lbl_status.config(text="All managed folders locked.")

    def _on_toggle_exp(self):
        enabled = self.var_exp.get()
        self.vault["explorer_menu"] = enabled
        core.set_explorer_menu(enabled, os.path.abspath(__file__))
        core.save_vault(self.vault)
        self.lbl_status.config(text="Explorer context menu enabled." if enabled else "Explorer context menu disabled.")


def handle_cli(cmd: str, target: str):
    root = tk.Tk()
    root.withdraw()
    vault = core.load_vault()
    entry = find_entry_by_id(vault, target) if cmd == "--unlock-id" else find_entry(vault, target)

    if entry is None:
        if cmd in ("--unlock", "--unlock-id"):
            messagebox.showinfo("FolderLock", "This folder is not managed by FolderLock.")
            return
        dlg = AddFolderDialog(root, normalize_path(target))
        root.wait_window(dlg)
        if dlg.result:
            p, auth, mode, pwd, shortcut_lock = dlg.result
            try:
                add_and_lock(vault, p, auth, mode, pwd, shortcut_lock)
                messagebox.showinfo("FolderLock", "Folder locked successfully.")
            except Exception as ex:
                messagebox.showerror("FolderLock Error", str(ex))
        return

    should_unlock = cmd in ("--unlock", "--unlock-id") or (cmd == "--toggle" and entry["locked"])
    if should_unlock:
        if not entry["locked"]:
            subprocess.Popen(["explorer.exe", entry["path"]])
            return

        if entry["auth"] == "custom":
            ok, msg = unlock_entry(entry, 0)
            if ok:
                core.save_vault(vault)
                subprocess.Popen(["explorer.exe", entry["path"]])
            else:
                messagebox.showwarning("FolderLock", msg)
            return

        # Make a zero-alpha top-level window so IUserConsentVerifierInterop has a valid owner HWND
        # and pumps the Windows message loop for Windows Hello.
        root.attributes("-alpha", 0.0)
        root.geometry("1x1+0+0")
        root.deiconify()
        root.update_idletasks()
        hwnd = ctypes.windll.user32.GetAncestor(root.winfo_id(), 2) or root.winfo_id()
        result_box = [None]

        def worker():
            ok, msg = core.verify_windows_auth(
                f'Verify your identity to unlock "{os.path.basename(entry["path"])}"', hwnd
            )
            if ok:
                ok, msg = _finish_unlock(entry, None)
            result_box[0] = (ok, msg)

        threading.Thread(target=worker, daemon=True).start()

        def poll():
            if result_box[0] is None:
                root.after(50, poll)
            else:
                ok, msg = result_box[0]
                root.withdraw()
                if ok:
                    core.save_vault(vault)
                    subprocess.Popen(["explorer.exe", entry["path"]])
                else:
                    messagebox.showwarning("FolderLock", msg)
                root.destroy()

        root.after(50, poll)
        root.mainloop()
    else:
        if entry["locked"]:
            messagebox.showinfo("FolderLock", "Folder is already locked.")
            return
        pwd = None
        if entry["mode"] == "aes" and entry["auth"] == "custom":
            pwd = simpledialog.askstring("FolderLock", f'Enter password to re-lock:\n{entry["path"]}', show="*")
            if pwd is None:
                return
            if not core.verify_password(pwd, entry["pwd_hash"], entry["pwd_salt"]):
                messagebox.showwarning("FolderLock", "Incorrect folder password.")
                return
        try:
            lock_entry(entry, pwd)
            core.save_vault(vault)
            messagebox.showinfo("FolderLock", "Folder locked.")
        except Exception as ex:
            messagebox.showerror("FolderLock Error", str(ex))


if __name__ == "__main__":
    if len(sys.argv) >= 3 and sys.argv[1].lower() in ("--toggle", "--lock", "--unlock", "--unlock-id"):
        handle_cli(sys.argv[1].lower(), sys.argv[2])
    else:
        app = FolderLockApp()
        app.mainloop()
