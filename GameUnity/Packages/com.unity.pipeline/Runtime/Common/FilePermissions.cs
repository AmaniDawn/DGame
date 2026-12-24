using System;
using System.IO;
using System.Runtime.InteropServices;
using UnityEngine;

namespace Unity.Pipeline
{
    /// <summary>
    /// Restricts a file so that only the user who started the process can read or write it.
    /// Used to protect the instance descriptor (port file), which carries the auth token.
    ///
    /// The managed ACL APIs (System.Security.AccessControl) are not part of Unity's runtime
    /// profile, and IL2CPP players cannot start processes, so Windows is handled by calling
    /// advapi32 directly and Unix via libc chmod.
    /// </summary>
    static class FilePermissions
    {
        /// <summary>
        /// Restrict the file at <paramref name="path"/> to the current user only.
        /// </summary>
        /// <param name="path">The file to restrict.</param>
        /// <exception cref="IOException">The permissions couldn't be applied.</exception>
        public static void RestrictToCurrentUser(string path)
        {
            try
            {
                switch (Application.platform)
                {
                    case RuntimePlatform.WindowsEditor:
                    case RuntimePlatform.WindowsPlayer:
                        RestrictWindows(path);
                        break;
                    default:
                        RestrictUnix(path);
                        break;
                }
            }
            catch (Exception ex) when (!(ex is IOException))
            {
                throw new IOException($"Could not restrict permissions on '{path}': {ex.Message}", ex);
            }
        }

        const int SE_FILE_OBJECT = 1;
        const uint DACL_SECURITY_INFORMATION = 0x4;
        const uint PROTECTED_DACL_SECURITY_INFORMATION = 0x80000000;
        const uint TOKEN_QUERY = 0x8;
        const int TokenUser = 1;

        private static void RestrictWindows(string path)
        {
            // A protected DACL ("P") holding one full-access ACE for the process's user: inherited
            // ACEs are dropped. Granted by SID, which also resolves for AzureAD/Entra accounts.
            var sddl = $"D:P(A;;FA;;;{GetCurrentUserSid()})";
            if (!ConvertStringSecurityDescriptorToSecurityDescriptorW(sddl, 1, out var descriptor, IntPtr.Zero))
                throw Win32Failure("build the access list for", path);

            try
            {
                if (!GetSecurityDescriptorDacl(descriptor, out _, out var dacl, out _))
                    throw Win32Failure("read the access list for", path);

                var error = SetNamedSecurityInfoW(path, SE_FILE_OBJECT,
                    DACL_SECURITY_INFORMATION | PROTECTED_DACL_SECURITY_INFORMATION,
                    IntPtr.Zero, IntPtr.Zero, dacl, IntPtr.Zero);
                if (error != 0)
                    throw new IOException($"Could not apply the access list to '{path}' (Win32 error {error}).");
            }
            finally
            {
                LocalFree(descriptor);
            }
        }

        private static string GetCurrentUserSid()
        {
            if (!OpenProcessToken(GetCurrentProcess(), TOKEN_QUERY, out var token))
                throw Win32Failure("open the process token to restrict", null);

            try
            {
                GetTokenInformation(token, TokenUser, IntPtr.Zero, 0, out var length);
                var buffer = Marshal.AllocHGlobal(length);
                try
                {
                    if (!GetTokenInformation(token, TokenUser, buffer, length, out _))
                        throw Win32Failure("read the current user to restrict", null);

                    // TOKEN_USER starts with a SID_AND_ATTRIBUTES whose first field is the SID.
                    if (!ConvertSidToStringSidW(Marshal.ReadIntPtr(buffer), out var sidString))
                        throw Win32Failure("format the current user's SID to restrict", null);

                    try
                    {
                        return Marshal.PtrToStringUni(sidString);
                    }
                    finally
                    {
                        LocalFree(sidString);
                    }
                }
                finally
                {
                    Marshal.FreeHGlobal(buffer);
                }
            }
            finally
            {
                CloseHandle(token);
            }
        }

        private static IOException Win32Failure(string action, string path) =>
            new IOException($"Could not {action} {(path == null ? "a file" : $"'{path}'")} (Win32 error {Marshal.GetLastWin32Error()}).");

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool ConvertStringSecurityDescriptorToSecurityDescriptorW(
            string stringSecurityDescriptor, uint revision, out IntPtr securityDescriptor, IntPtr securityDescriptorSize);

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool GetSecurityDescriptorDacl(
            IntPtr securityDescriptor, out bool daclPresent, out IntPtr dacl, out bool daclDefaulted);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
        private static extern uint SetNamedSecurityInfoW(
            string objectName, int objectType, uint securityInfo, IntPtr owner, IntPtr group, IntPtr dacl, IntPtr sacl);

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool OpenProcessToken(IntPtr processHandle, uint desiredAccess, out IntPtr tokenHandle);

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool GetTokenInformation(
            IntPtr tokenHandle, int tokenInformationClass, IntPtr tokenInformation, int tokenInformationLength, out int returnLength);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool ConvertSidToStringSidW(IntPtr sid, out IntPtr stringSid);

        [DllImport("kernel32.dll")]
        private static extern IntPtr GetCurrentProcess();

        [DllImport("kernel32.dll")]
        private static extern bool CloseHandle(IntPtr handle);

        [DllImport("kernel32.dll")]
        private static extern IntPtr LocalFree(IntPtr memory);

        [DllImport("libc", SetLastError = true)]
        private static extern int chmod(string pathname, uint mode);

        private static void RestrictUnix(string path)
        {
            // 0600 (octal) == owner read/write only.
            const uint ownerReadWrite = 0x180;
            if (chmod(path, ownerReadWrite) != 0)
                throw new IOException($"chmod could not restrict '{path}' (errno {Marshal.GetLastWin32Error()}).");
        }
    }
}
