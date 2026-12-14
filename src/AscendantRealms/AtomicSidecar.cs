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
                if (!MoveFileEx(pending, destination, replaceExisting | writeThrough))
                    throw new IOException("Could not replace the mod's progress file.", new Win32Exception(Marshal.GetLastWin32Error()));
            }
            else if (File.Exists(destination)) File.Replace(pending, destination, null);
            else File.Move(pending, destination);
        }

        [DllImport("kernel32.dll", EntryPoint = "MoveFileExW", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool MoveFileEx(string existing, string replacement, int flags);
    }
}
