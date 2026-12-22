using System;
using System.IO;
using System.Text;
using System.Threading;

namespace AscendantRealms
{
    // Writes a small save file whole or not at all. Another program, such as a virus scanner, can hold the file for a moment:
    // a few short retries keep that from losing progress. Throws what the last try threw.
    internal static class SaveFile
    {
        internal static void Write(string path, string text)
        {
            string temporary = path + ".tmp";
            for (int attempt = 0; ; attempt++)
            {
                try
                {
                    File.WriteAllText(temporary, text, new UTF8Encoding(false));
                    if (File.Exists(path)) File.Replace(temporary, path, null);
                    else File.Move(temporary, path);
                    return;
                }
                catch (Exception ex) when (attempt < 5 && (ex is IOException || ex is UnauthorizedAccessException)) { Thread.Sleep(10 + 15 * attempt); }
            }
        }
    }
}
