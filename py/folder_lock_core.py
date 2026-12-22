import ctypes
from ctypes import wintypes
import hashlib
import hmac
import json
import os
import subprocess
import uuid
import winreg
from datetime import datetime, timezone

# --- Windows DPAPI (crypt32.dll) ---
class DATA_BLOB(ctypes.Structure):
    _fields_ = [("cbData", wintypes.DWORD), ("pbData", ctypes.POINTER(ctypes.c_byte))]

_crypt32 = ctypes.windll.crypt32
_kernel32 = ctypes.windll.kernel32
_crypt32.CryptProtectData.argtypes = [
    ctypes.POINTER(DATA_BLOB), wintypes.LPCWSTR, ctypes.POINTER(DATA_BLOB),
    ctypes.c_void_p, ctypes.c_void_p, wintypes.DWORD, ctypes.POINTER(DATA_BLOB)
]
_crypt32.CryptProtectData.restype = wintypes.BOOL
_crypt32.CryptUnprotectData.argtypes = [
    ctypes.POINTER(DATA_BLOB), ctypes.POINTER(wintypes.LPWSTR), ctypes.POINTER(DATA_BLOB),
    ctypes.c_void_p, ctypes.c_void_p, wintypes.DWORD, ctypes.POINTER(DATA_BLOB)
]
_crypt32.CryptUnprotectData.restype = wintypes.BOOL

_VAULT_ENTROPY = b"FolderLock.PyVault.v1"
_KEY_ENTROPY = b"FolderLock.PyKey.v1"


def _make_blob(data: bytes) -> DATA_BLOB:
    buf = (ctypes.c_byte * len(data)).from_buffer_copy(data)
    return DATA_BLOB(len(data), buf)


def dpapi_protect(data: bytes, entropy: bytes = _VAULT_ENTROPY) -> bytes:
    in_blob = _make_blob(data)
    ent_blob = _make_blob(entropy)
    out_blob = DATA_BLOB()
    if not _crypt32.CryptProtectData(ctypes.byref(in_blob), None, ctypes.byref(ent_blob), None, None, 0, ctypes.byref(out_blob)):
        raise ctypes.WinError()
    try:
        return ctypes.string_at(out_blob.pbData, out_blob.cbData)
    finally:
        _kernel32.LocalFree(out_blob.pbData)


def dpapi_unprotect(data: bytes, entropy: bytes = _VAULT_ENTROPY) -> bytes:
    in_blob = _make_blob(data)
    ent_blob = _make_blob(entropy)
    out_blob = DATA_BLOB()
    if not _crypt32.CryptUnprotectData(ctypes.byref(in_blob), None, ctypes.byref(ent_blob), None, None, 0, ctypes.byref(out_blob)):
        raise ctypes.WinError()
    try:
        return ctypes.string_at(out_blob.pbData, out_blob.cbData)
    finally:
        _kernel32.LocalFree(out_blob.pbData)


# --- Windows CNG AES-256-CBC (bcrypt.dll) + HMAC-SHA256 ---
_bcrypt = ctypes.windll.bcrypt
BCRYPT_AES_ALGORITHM = "AES"
BCRYPT_CHAINING_MODE = "ChainingMode"
BCRYPT_CHAIN_MODE_CBC = "ChainingModeCBC"
BCRYPT_BLOCK_PADDING = 0x00000001
FILE_MAGIC = b"FLENC1"
ENCRYPTED_EXT = ".flenc"


def _aes_cbc_transform(key: bytes, iv: bytes, data: bytes, encrypt: bool) -> bytes:
    h_alg = ctypes.c_void_p()
    h_key = ctypes.c_void_p()
    status = _bcrypt.BCryptOpenAlgorithmProvider(ctypes.byref(h_alg), BCRYPT_AES_ALGORITHM, None, 0)
    if status != 0:
        raise OSError(f"BCryptOpenAlgorithmProvider failed: 0x{status:08X}")
    try:
        mode_bytes = BCRYPT_CHAIN_MODE_CBC.encode("utf-16-le") + b"\x00\x00"
        status = _bcrypt.BCryptSetProperty(h_alg, BCRYPT_CHAINING_MODE, mode_bytes, len(mode_bytes), 0)
        if status != 0:
            raise OSError(f"BCryptSetProperty failed: 0x{status:08X}")

        status = _bcrypt.BCryptGenerateSymmetricKey(h_alg, ctypes.byref(h_key), None, 0, key, len(key), 0)
        if status != 0:
            raise OSError(f"BCryptGenerateSymmetricKey failed: 0x{status:08X}")
        try:
            iv_buf = ctypes.create_string_buffer(iv, len(iv))
            out_len = wintypes.ULONG(0)
            fn = _bcrypt.BCryptEncrypt if encrypt else _bcrypt.BCryptDecrypt
            status = fn(h_key, data, len(data), None, iv_buf, len(iv), None, 0, ctypes.byref(out_len), BCRYPT_BLOCK_PADDING)
            if status != 0:
                raise OSError(f"BCrypt size query failed: 0x{status:08X}")

            out_buf = ctypes.create_string_buffer(out_len.value)
            iv_buf = ctypes.create_string_buffer(iv, len(iv))
            written = wintypes.ULONG(0)
            status = fn(h_key, data, len(data), None, iv_buf, len(iv), out_buf, out_len.value, ctypes.byref(written), BCRYPT_BLOCK_PADDING)
            if status != 0:
                raise OSError(f"BCrypt transform failed: 0x{status:08X}")
            return out_buf.raw[:written.value]
        finally:
            _bcrypt.BCryptDestroyKey(h_key)
    finally:
        _bcrypt.BCryptCloseAlgorithmProvider(h_alg, 0)


def hash_password(password: str) -> tuple[str, str]:
    import base64
    salt = os.urandom(16)
    dk = hashlib.pbkdf2_hmac("sha256", password.encode("utf-8"), salt, 100000, dklen=32)
    return base64.b64encode(dk).decode("ascii"), base64.b64encode(salt).decode("ascii")


def verify_password(password: str, hash_b64: str, salt_b64: str) -> bool:
    import base64
    if not password or not hash_b64 or not salt_b64:
        return False
    salt = base64.b64decode(salt_b64)
    expected = base64.b64decode(hash_b64)
    actual = hashlib.pbkdf2_hmac("sha256", password.encode("utf-8"), salt, 100000, dklen=len(expected))
    return hmac.compare_digest(actual, expected)


def derive_key(password: str, salt_b64: str) -> bytes:
    import base64
    salt = base64.b64decode(salt_b64)
    return hashlib.pbkdf2_hmac("sha256", password.encode("utf-8"), salt, 100000, dklen=32)


def _split_keys(master_key: bytes) -> tuple[bytes, bytes]:
    expanded = hashlib.sha512(master_key).digest()
    return expanded[:32], expanded[32:]


def encrypt_folder(folder_path: str, master_key: bytes) -> None:
    enc_key, mac_key = _split_keys(master_key)
    for root, _, files in os.walk(folder_path):
        for name in files:
            if name.lower().endswith(ENCRYPTED_EXT):
                continue
            src = os.path.join(root, name)
            dst = src + ENCRYPTED_EXT
            with open(src, "rb") as f:
                plain = f.read()
            iv = os.urandom(16)
            cipher = _aes_cbc_transform(enc_key, iv, plain, encrypt=True)
            payload = FILE_MAGIC + iv + cipher
            tag = hmac.new(mac_key, payload, hashlib.sha256).digest()
            with open(dst, "wb") as f:
                f.write(payload + tag)
            os.remove(src)


def decrypt_folder(folder_path: str, master_key: bytes) -> None:
    enc_key, mac_key = _split_keys(master_key)
    for root, _, files in os.walk(folder_path):
        for name in files:
            if not name.lower().endswith(ENCRYPTED_EXT):
                continue
            src = os.path.join(root, name)
            dst = src[:-len(ENCRYPTED_EXT)]
            with open(src, "rb") as f:
                blob = f.read()
            if len(blob) < len(FILE_MAGIC) + 16 + 32:
                raise ValueError("Invalid encrypted file.")
            payload = blob[:-32]
            stored_tag = blob[-32:]
            computed_tag = hmac.new(mac_key, payload, hashlib.sha256).digest()
            if not hmac.compare_digest(stored_tag, computed_tag):
                raise ValueError("Authentication failed (wrong key or tampered file).")
            if not payload.startswith(FILE_MAGIC):
                raise ValueError("Unrecognized encrypted file header.")
            iv = payload[len(FILE_MAGIC):len(FILE_MAGIC) + 16]
            cipher = payload[len(FILE_MAGIC) + 16:]
            plain = _aes_cbc_transform(enc_key, iv, cipher, encrypt=False)
            with open(dst, "wb") as f:
                f.write(plain)
            os.remove(src)


# --- NTFS Lock (icacls.exe) ---
def _get_current_user_sid() -> str:
    out = subprocess.check_output(["whoami", "/user", "/fo", "csv", "/nh"], text=True, creationflags=0x08000000)
    parts = out.strip().split(",")
    return parts[-1].strip().strip('"')


def ntfs_lock(folder_path: str) -> None:
    user_sid = "*" + _get_current_user_sid()
    res = subprocess.run(
        ["icacls.exe", folder_path, "/deny", f"{user_sid}:(RD,WD,AD,DC,DE)", "*S-1-1-0:(RD,WD,AD,DC,DE)"],
        capture_output=True, text=True, creationflags=0x08000000
    )
    if res.returncode != 0:
        raise RuntimeError(res.stderr or res.stdout or "icacls lock failed")


def ntfs_unlock(folder_path: str) -> None:
    user_sid = "*" + _get_current_user_sid()
    res = subprocess.run(
        ["icacls.exe", folder_path, "/remove:d", user_sid, "*S-1-1-0"],
        capture_output=True, text=True, creationflags=0x08000000
    )
    if res.returncode != 0:
        raise RuntimeError(res.stderr or res.stdout or "icacls unlock failed")


def get_hidden_locked_path(folder_path: str) -> str:
    parent = os.path.dirname(folder_path)
    name = os.path.basename(folder_path)
    return os.path.join(parent, f".{name}.flocked")


def get_shortcut_path(folder_path: str) -> str:
    return folder_path + ".lnk"


def set_hidden_system(path: str, hidden: bool) -> None:
    FILE_ATTRIBUTE_HIDDEN = 0x2
    FILE_ATTRIBUTE_SYSTEM = 0x4
    attrs = _kernel32.GetFileAttributesW(path)
    if attrs == 0xFFFFFFFF:
        return
    if hidden:
        # Use HIDDEN only (avoid SYSTEM so Explorer does not probe desktop.ini inside the locked folder)
        new_attrs = (attrs | FILE_ATTRIBUTE_HIDDEN) & ~FILE_ATTRIBUTE_SYSTEM
    else:
        new_attrs = attrs & ~(FILE_ATTRIBUTE_HIDDEN | FILE_ATTRIBUTE_SYSTEM)
    _kernel32.SetFileAttributesW(path, new_attrs)


def create_unlock_shortcut(shortcut_path: str, script_path: str, entry_id: str) -> None:
    import sys
    pyw = os.path.join(os.path.dirname(sys.executable), "pythonw.exe")
    if not os.path.exists(pyw):
        pyw = sys.executable

    def ps_esc(s: str) -> str:
        return s.replace("'", "''")

    ps_cmd = (
        f"$w = New-Object -ComObject WScript.Shell; "
        f"$s = $w.CreateShortcut('{ps_esc(shortcut_path)}'); "
        f"$s.TargetPath = '{ps_esc(pyw)}'; "
        f"$s.Arguments = '\"{ps_esc(script_path)}\" --unlock-id \"{ps_esc(entry_id)}\"'; "
        f"$s.WorkingDirectory = '{ps_esc(os.path.dirname(script_path))}'; "
        f"$s.IconLocation = 'shell32.dll,47'; "
        f"$s.Description = 'Double-click to unlock with FolderLock'; "
        f"$s.Save()"
    )
    res = subprocess.run(
        ["powershell.exe", "-NoProfile", "-NonInteractive", "-Command", ps_cmd],
        capture_output=True, text=True, creationflags=0x08000000
    )
    if res.returncode != 0:
        raise RuntimeError(res.stderr or res.stdout or "Failed to create unlock shortcut")


# --- Windows Authentication (Windows Hello via WinRT COM + CredUI Fallback) ---
class GUID(ctypes.Structure):
    _fields_ = [
        ("Data1", wintypes.DWORD), ("Data2", wintypes.WORD),
        ("Data3", wintypes.WORD), ("Data4", ctypes.c_ubyte * 8)
    ]

    @classmethod
    def from_str(cls, s: str):
        u = uuid.UUID(s)
        d4 = (ctypes.c_ubyte * 8)(*u.bytes[8:])
        return cls(u.time_low, u.time_mid, u.time_hi_version, d4)


def _winrt_hello_check_and_verify(reason: str, hwnd: int = 0) -> tuple[bool, str, bool]:
    """
    Returns (verified, message, was_available).
    Uses Windows.Security.Credentials.UI.UserConsentVerifier via combase.dll.
    """
    combase = ctypes.windll.combase
    ro_init = combase.RoInitialize(1)  # RO_INIT_MULTITHREADED
    try:
        class HSTRING(ctypes.c_void_p):
            pass

        combase.WindowsCreateString.argtypes = [wintypes.LPCWSTR, wintypes.UINT, ctypes.POINTER(HSTRING)]
        combase.WindowsDeleteString.argtypes = [HSTRING]
        combase.RoGetActivationFactory.argtypes = [HSTRING, ctypes.POINTER(GUID), ctypes.POINTER(ctypes.c_void_p)]

        cls_name = "Windows.Security.Credentials.UI.UserConsentVerifier"
        h_cls = HSTRING()
        combase.WindowsCreateString(cls_name, len(cls_name), ctypes.byref(h_cls))

        # IUserConsentVerifierStatics: {AF4F3F91-564C-4DDC-B8B5-973447627C65}
        iid_statics = GUID.from_str("AF4F3F91-564C-4DDC-B8B5-973447627C65")
        statics_ptr = ctypes.c_void_p()
        hr = combase.RoGetActivationFactory(h_cls, ctypes.byref(iid_statics), ctypes.byref(statics_ptr))
        combase.WindowsDeleteString(h_cls)
        if hr != 0 or not statics_ptr.value:
            return False, "Windows Hello WinRT unavailable.", False

        # Vtable for IUserConsentVerifierStatics:
        # 0-2 IUnknown, 3-5 IInspectable, 6 CheckAvailabilityAsync, 7 RequestVerificationAsync
        vtbl = ctypes.cast(ctypes.cast(statics_ptr, ctypes.POINTER(ctypes.c_void_p))[0], ctypes.POINTER(ctypes.c_void_p))

        check_fn = ctypes.WINFUNCTYPE(ctypes.HRESULT, ctypes.c_void_p, ctypes.POINTER(ctypes.c_void_p))(vtbl[6])
        async_op = ctypes.c_void_p()
        hr = check_fn(statics_ptr, ctypes.byref(async_op))
        if hr != 0 or not async_op.value:
            return False, "CheckAvailabilityAsync failed.", False

        avail = _wait_async_op_int(async_op)
        if avail != 0:  # 0 == Available
            return False, "Windows Hello not configured.", False

        # RequestVerificationForWindowAsync via IUserConsentVerifierInterop when hwnd is available,
        # otherwise fall back to IUserConsentVerifierStatics.RequestVerificationAsync.
        h_msg = HSTRING()
        combase.WindowsCreateString(reason, len(reason), ctypes.byref(h_msg))
        req_op = ctypes.c_void_p()
        hr = -1
        try:
            if hwnd:
                iid_interop = GUID.from_str("39E050C3-4E74-441A-8DC0-B81104DF949C")
                interop_ptr = ctypes.c_void_p()
                qi = ctypes.WINFUNCTYPE(ctypes.HRESULT, ctypes.c_void_p, ctypes.POINTER(GUID), ctypes.POINTER(ctypes.c_void_p))(vtbl[0])
                if qi(statics_ptr, ctypes.byref(iid_interop), ctypes.byref(interop_ptr)) == 0 and interop_ptr.value:
                    vtbl_i = ctypes.cast(ctypes.cast(interop_ptr, ctypes.POINTER(ctypes.c_void_p))[0], ctypes.POINTER(ctypes.c_void_p))
                    iid_insp = GUID.from_str("AF86E2E0-B12D-4C6A-9C5A-D7AA65101E90")
                    req_win = ctypes.WINFUNCTYPE(
                        ctypes.HRESULT, ctypes.c_void_p, wintypes.HWND, HSTRING, ctypes.POINTER(GUID), ctypes.POINTER(ctypes.c_void_p)
                    )(vtbl_i[6])
                    hr = req_win(interop_ptr, hwnd, h_msg, ctypes.byref(iid_insp), ctypes.byref(req_op))

            if hr != 0 or not req_op.value:
                req_fn = ctypes.WINFUNCTYPE(ctypes.HRESULT, ctypes.c_void_p, HSTRING, ctypes.POINTER(ctypes.c_void_p))(vtbl[7])
                hr = req_fn(statics_ptr, h_msg, ctypes.byref(req_op))
        finally:
            combase.WindowsDeleteString(h_msg)

        if hr != 0 or not req_op.value:
            return False, "RequestVerificationAsync failed.", False

        result = _wait_async_op_int(req_op, timeout_sec=60.0)
        if result == 0:  # Verified
            return True, "Verified with Windows Hello.", True
        if result == 4:  # Canceled
            return False, "Windows Hello prompt was canceled.", True
        return False, f"Windows Hello verification failed (code {result}).", True
    except Exception:
        return False, "Windows Hello error.", False
    finally:
        if ro_init in (0, 1):
            combase.RoUninitialize()


def _wait_async_op_int(op_ptr: ctypes.c_void_p, timeout_sec: float = 30.0) -> int:
    import time
    # IAsyncInfo: {00000036-0000-0000-C000-000000000046}
    vtbl_op = ctypes.cast(ctypes.cast(op_ptr, ctypes.POINTER(ctypes.c_void_p))[0], ctypes.POINTER(ctypes.c_void_p))
    iid_info = GUID.from_str("00000036-0000-0000-C000-000000000046")
    qi = ctypes.WINFUNCTYPE(ctypes.HRESULT, ctypes.c_void_p, ctypes.POINTER(GUID), ctypes.POINTER(ctypes.c_void_p))(vtbl_op[0])
    info_ptr = ctypes.c_void_p()
    hr = qi(op_ptr, ctypes.byref(iid_info), ctypes.byref(info_ptr))
    if hr != 0:
        raise OSError(f"QI IAsyncInfo failed: 0x{hr:08X}")
    vtbl_info = ctypes.cast(ctypes.cast(info_ptr, ctypes.POINTER(ctypes.c_void_p))[0], ctypes.POINTER(ctypes.c_void_p))
    get_status = ctypes.WINFUNCTYPE(ctypes.HRESULT, ctypes.c_void_p, ctypes.POINTER(ctypes.c_int))(vtbl_info[7])

    status = ctypes.c_int(0)
    deadline = time.monotonic() + timeout_sec
    while time.monotonic() < deadline:
        get_status(info_ptr, ctypes.byref(status))
        if status.value != 0:  # 0 = Started
            break
        time.sleep(0.05)

    if status.value != 1:  # 1 = Completed
        cancel_fn = ctypes.WINFUNCTYPE(ctypes.HRESULT, ctypes.c_void_p)(vtbl_info[9])
        cancel_fn(info_ptr)
        raise TimeoutError(f"WinRT operation did not complete (status={status.value})")

    # IAsyncOperation<enum>::GetResults is at vtable index 8
    get_results = ctypes.WINFUNCTYPE(ctypes.HRESULT, ctypes.c_void_p, ctypes.POINTER(ctypes.c_int))(vtbl_op[8])
    res = ctypes.c_int(-1)
    hr = get_results(op_ptr, ctypes.byref(res))
    if hr != 0:
        raise OSError(f"GetResults failed: 0x{hr:08X}")
    return res.value


def prompt_windows_credentials(reason: str, hwnd: int = 0) -> tuple[bool, str]:
    class CREDUI_INFO(ctypes.Structure):
        _fields_ = [
            ("cbSize", wintypes.DWORD),
            ("hwndParent", wintypes.HWND),
            ("pszMessageText", wintypes.LPCWSTR),
            ("pszCaptionText", wintypes.LPCWSTR),
            ("hbmBanner", wintypes.HBITMAP),
        ]

    credui = ctypes.windll.credui
    advapi32 = ctypes.windll.advapi32
    ole32 = ctypes.windll.ole32

    ui = CREDUI_INFO(ctypes.sizeof(CREDUI_INFO), hwnd or 0, reason, "FolderLock - Windows Authentication", None)
    auth_pkg = wintypes.ULONG(0)
    out_buf = ctypes.c_void_p()
    out_size = wintypes.ULONG(0)
    save = wintypes.BOOL(False)

    err = credui.CredUIPromptForWindowsCredentialsW(
        ctypes.byref(ui), 0, ctypes.byref(auth_pkg), None, 0,
        ctypes.byref(out_buf), ctypes.byref(out_size), ctypes.byref(save), 0x1
    )
    if err == 1223:
        return False, "Authentication was canceled."
    if err != 0:
        return False, f"Windows credential prompt failed ({err})."

    try:
        user_buf = ctypes.create_unicode_buffer(256)
        dom_buf = ctypes.create_unicode_buffer(256)
        pass_buf = ctypes.create_unicode_buffer(256)
        u_len, d_len, p_len = wintypes.DWORD(256), wintypes.DWORD(256), wintypes.DWORD(256)
        ok = credui.CredUnPackAuthenticationBufferW(
            0, out_buf, out_size, user_buf, ctypes.byref(u_len),
            dom_buf, ctypes.byref(d_len), pass_buf, ctypes.byref(p_len)
        )
        if not ok:
            return False, "Unable to read Windows credentials."

        user, dom, pwd = user_buf.value, dom_buf.value, pass_buf.value
        if not dom and "\\" in user:
            dom, user = user.split("\\", 1)
        token = wintypes.HANDLE()
        logged = advapi32.LogonUserW(user, dom or os.environ.get("COMPUTERNAME", ""), pwd, 2, 0, ctypes.byref(token))
        if logged:
            _kernel32.CloseHandle(token)
            return True, "Verified with Windows credentials."
        return False, "Incorrect Windows username or password."
    finally:
        if out_buf.value:
            ole32.CoTaskMemFree(out_buf)


def verify_windows_auth(reason: str, hwnd: int = 0) -> tuple[bool, str]:
    ok, msg, available = _winrt_hello_check_and_verify(reason, hwnd)
    if available:
        return ok, msg
    return prompt_windows_credentials(reason, hwnd)


# --- Vault Storage ---
def get_vault_path() -> str:
    base = os.path.join(os.environ.get("LOCALAPPDATA", os.path.expanduser("~")), "FolderLock")
    os.makedirs(base, exist_ok=True)
    return os.path.join(base, "py_vault.dat")


def load_vault() -> dict:
    path = get_vault_path()
    if not os.path.exists(path):
        return {"explorer_menu": True, "auto_lock": True, "folders": []}
    try:
        with open(path, "rb") as f:
            enc = f.read()
        raw = dpapi_unprotect(enc, _VAULT_ENTROPY)
        data = json.loads(raw.decode("utf-8"))
        data.setdefault("folders", [])
        data.setdefault("explorer_menu", True)
        data.setdefault("auto_lock", True)
        return data
    except Exception:
        return {"explorer_menu": True, "auto_lock": True, "folders": []}


def save_vault(data: dict) -> None:
    path = get_vault_path()
    raw = json.dumps(data).encode("utf-8")
    enc = dpapi_protect(raw, _VAULT_ENTROPY)
    tmp = path + ".tmp"
    with open(tmp, "wb") as f:
        f.write(enc)
    os.replace(tmp, path)


# --- Explorer Context Menu ---
_REG_KEY = r"Software\Classes\Directory\shell\FolderLock"


def set_explorer_menu(enabled: bool, script_path: str) -> None:
    if enabled:
        import sys
        pyw = os.path.join(os.path.dirname(sys.executable), "pythonw.exe")
        if not os.path.exists(pyw):
            pyw = sys.executable
        with winreg.CreateKey(winreg.HKEY_CURRENT_USER, _REG_KEY) as k:
            winreg.SetValueEx(k, "", 0, winreg.REG_SZ, "Lock / Unlock with FolderLock")
            winreg.SetValueEx(k, "Icon", 0, winreg.REG_SZ, "shell32.dll,-48")
        with winreg.CreateKey(winreg.HKEY_CURRENT_USER, _REG_KEY + r"\command") as ck:
            winreg.SetValueEx(ck, "", 0, winreg.REG_SZ, f'"{pyw}" "{script_path}" --toggle "%1"')
    else:
        try:
            winreg.DeleteKey(winreg.HKEY_CURRENT_USER, _REG_KEY + r"\command")
        except FileNotFoundError:
            pass
        try:
            winreg.DeleteKey(winreg.HKEY_CURRENT_USER, _REG_KEY)
        except FileNotFoundError:
            pass


def now_utc_iso() -> str:
    return datetime.now(timezone.utc).isoformat()
