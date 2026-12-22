using System;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Threading.Tasks;
using Windows.Foundation;
using Windows.Security.Credentials.UI;

namespace FolderLock
{
    public static class WindowsAuthService
    {
        private static Task<T> RunWinRtAsync<T>(IAsyncOperation<T> operation)
        {
            var tcs = new TaskCompletionSource<T>();
            operation.Completed = delegate(IAsyncOperation<T> asyncInfo, AsyncStatus asyncStatus)
            {
                try
                {
                    if (asyncStatus == AsyncStatus.Completed)
                    {
                        tcs.TrySetResult(asyncInfo.GetResults());
                    }
                    else if (asyncStatus == AsyncStatus.Canceled)
                    {
                        tcs.TrySetCanceled();
                    }
                    else
                    {
                        tcs.TrySetException(asyncInfo.ErrorCode ?? new Exception("WinRT operation failed."));
                    }
                }
                catch (Exception ex)
                {
                    tcs.TrySetException(ex);
                }
            };
            return tcs.Task;
        }

        public static async Task<bool> IsWindowsHelloAvailableAsync()
        {
            try
            {
                UserConsentVerifierAvailability availability = await RunWinRtAsync(UserConsentVerifier.CheckAvailabilityAsync());
                return availability == UserConsentVerifierAvailability.Available;
            }
            catch
            {
                return false;
            }
        }

        public static async Task<AuthResult> VerifyAsync(string reason, IntPtr ownerHwnd)
        {
            try
            {
                UserConsentVerifierAvailability availability = await RunWinRtAsync(UserConsentVerifier.CheckAvailabilityAsync());
                if (availability == UserConsentVerifierAvailability.Available)
                {
                    UserConsentVerificationResult result = await RunWinRtAsync(UserConsentVerifier.RequestVerificationAsync(reason));
                    if (result == UserConsentVerificationResult.Verified)
                    {
                        return new AuthResult(true, "Verified with Windows Hello.");
                    }
                    if (result == UserConsentVerificationResult.Canceled)
                    {
                        return new AuthResult(false, "Windows Hello prompt was canceled.");
                    }
                }
            }
            catch
            {
                // Fall back to Windows Credential UI below.
            }

            return PromptWindowsCredentials(reason, ownerHwnd);
        }

        private static AuthResult PromptWindowsCredentials(string reason, IntPtr ownerHwnd)
        {
            var credUi = new CREDUI_INFO
            {
                cbSize = Marshal.SizeOf(typeof(CREDUI_INFO)),
                hwndParent = ownerHwnd,
                pszCaptionText = "FolderLock - Windows Authentication",
                pszMessageText = reason
            };

            uint authPackage = 0;
            IntPtr outCredBuffer = IntPtr.Zero;
            uint outCredSize = 0;
            bool save = false;

            const uint CREDUIWIN_GENERIC = 0x1;
            const uint CREDUIWIN_IN_CRED_ONLY = 0x20;
            const uint ERROR_CANCELLED = 1223;

            uint err = CredUIPromptForWindowsCredentialsW(
                ref credUi,
                0,
                ref authPackage,
                IntPtr.Zero,
                0,
                out outCredBuffer,
                out outCredSize,
                ref save,
                CREDUIWIN_GENERIC | CREDUIWIN_IN_CRED_ONLY);

            if (err == ERROR_CANCELLED)
            {
                return new AuthResult(false, "Authentication was canceled.");
            }
            if (err != 0)
            {
                return new AuthResult(false, "Windows authentication prompt failed (error " + err + ").");
            }

            try
            {
                var userSb = new StringBuilder(256);
                var domainSb = new StringBuilder(256);
                var passSb = new StringBuilder(256);
                uint userLen = (uint)userSb.Capacity;
                uint domainLen = (uint)domainSb.Capacity;
                uint passLen = (uint)passSb.Capacity;

                bool unpacked = CredUnPackAuthenticationBufferW(
                    0,
                    outCredBuffer,
                    outCredSize,
                    userSb,
                    ref userLen,
                    domainSb,
                    ref domainLen,
                    passSb,
                    ref passLen);

                if (!unpacked)
                {
                    return new AuthResult(false, "Unable to read Windows credentials.");
                }

                string username = userSb.ToString();
                string domain = domainSb.ToString();
                string password = passSb.ToString();

                if (string.IsNullOrEmpty(domain) && username.Contains("\\"))
                {
                    string[] parts = username.Split(new[] { '\\' }, 2);
                    domain = parts[0];
                    username = parts[1];
                }

                IntPtr token;
                const int LOGON32_LOGON_INTERACTIVE = 2;
                const int LOGON32_PROVIDER_DEFAULT = 0;

                bool loggedOn = LogonUserW(
                    username,
                    string.IsNullOrEmpty(domain) ? Environment.MachineName : domain,
                    password,
                    LOGON32_LOGON_INTERACTIVE,
                    LOGON32_PROVIDER_DEFAULT,
                    out token);

                if (loggedOn)
                {
                    CloseHandle(token);
                    string currentUserName = WindowsIdentity.GetCurrent().Name;
                    string enteredName = string.IsNullOrEmpty(domain) ? username : (domain + "\\" + username);
                    if (string.Equals(currentUserName, enteredName, StringComparison.OrdinalIgnoreCase) ||
                        currentUserName.EndsWith("\\" + username, StringComparison.OrdinalIgnoreCase))
                    {
                        return new AuthResult(true, "Verified with Windows credentials.");
                    }
                    return new AuthResult(false, "Credentials do not match the current Windows user.");
                }

                return new AuthResult(false, "Incorrect Windows username or password.");
            }
            finally
            {
                if (outCredBuffer != IntPtr.Zero)
                {
                    SecureZeroMemory(outCredBuffer, (UIntPtr)outCredSize);
                    CoTaskMemFree(outCredBuffer);
                }
            }
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct CREDUI_INFO
        {
            public int cbSize;
            public IntPtr hwndParent;
            public string pszMessageText;
            public string pszCaptionText;
            public IntPtr hbmBanner;
        }

        [DllImport("credui.dll", CharSet = CharSet.Unicode)]
        private static extern uint CredUIPromptForWindowsCredentialsW(
            ref CREDUI_INFO pUiInfo,
            uint dwAuthError,
            ref uint pulAuthPackage,
            IntPtr pvInAuthBuffer,
            uint ulInAuthBufferSize,
            out IntPtr ppvOutAuthBuffer,
            out uint pulOutAuthBufferSize,
            [MarshalAs(UnmanagedType.Bool)] ref bool pfSave,
            uint dwFlags);

        [DllImport("credui.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CredUnPackAuthenticationBufferW(
            uint dwFlags,
            IntPtr pAuthBuffer,
            uint cbAuthBuffer,
            StringBuilder pszUserName,
            ref uint pcchMaxUserName,
            StringBuilder pszDomainName,
            ref uint pcchMaxDomainName,
            StringBuilder pszPassword,
            ref uint pcchMaxPassword);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool LogonUserW(
            string lpszUsername,
            string lpszDomain,
            string lpszPassword,
            int dwLogonType,
            int dwLogonProvider,
            out IntPtr phToken);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CloseHandle(IntPtr hObject);

        [DllImport("ole32.dll")]
        private static extern void CoTaskMemFree(IntPtr pv);

        [DllImport("kernel32.dll")]
        private static extern void RtlZeroMemory(IntPtr dest, UIntPtr size);

        private static void SecureZeroMemory(IntPtr ptr, UIntPtr size)
        {
            RtlZeroMemory(ptr, size);
        }
    }

    public class AuthResult
    {
        public bool Success { get; private set; }
        public string Message { get; private set; }

        public AuthResult(bool success, string message)
        {
            Success = success;
            Message = message;
        }
    }
}
