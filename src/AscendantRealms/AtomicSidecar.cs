using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;

namespace AscendantRealms
{
    internal static class AtomicSidecar
    {
        internal static void Replace(string pending, string destination)
        {
            if (Environment.OSVersion.Platform == PlatformID.Win32NT)
            {
                const int replaceExisting = 1;
                const int writeThrough = 8;
                // Another program, such as a virus scanner, can hold the file for a moment: like SaveFile, try a few times more.
                const int accessDenied = 5, sharingViolation = 32, lockViolation = 33;
                for (int attempt = 0; !MoveFileEx(pending, destination, replaceExisting | writeThrough); attempt++)
                {
                    int error = Marshal.GetLastWin32Error();
                    if (attempt >= 5 || error != accessDenied && error != sharingViolation && error != lockViolation)
                        throw new IOException("Could not replace the mod's progress file.", new Win32Exception(error));
                    System.Threading.Thread.Sleep(10 + 15 * attempt);
                }
            }
            else if (File.Exists(destination)) File.Replace(pending, destination, null);
            else File.Move(pending, destination);
        }

        [DllImport("kernel32.dll", EntryPoint = "MoveFileExW", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool MoveFileEx(string existing, string replacement, int flags);
    }
}
