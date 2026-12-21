using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;

namespace AscendantRealms
{
    internal static class FusionTestSession
    {
        private const string TestCharacter = "test";
        private static readonly Lazy<bool> TestInstall = new Lazy<bool>(DetectTestInstall);
        // The test copy runs mod features for every class when its live tests ask for it.
        private static readonly Lazy<bool> AllClasses = new Lazy<bool>(() => Environment.GetEnvironmentVariable("ASCENDANT_REALMS_TEST_ALL_CLASSES") == "1");
        private static Stats previous;
        private static int previousSlot = -1;
        private static string previousName;
        private static string previousPath;
        private static Class previousClass;

        internal static bool IsTestInstall => TestInstall.Value;
        internal static bool IsIsolatedProfile => IsTestInstall && string.Equals(
            Environment.GetEnvironmentVariable("ASCENDANT_REALMS_TEST_PROFILE"), Environment.UserName, StringComparison.OrdinalIgnoreCase);

        private static bool DetectTestInstall()
        {
            if (string.Equals(Application.productName, "ErenTest", StringComparison.Ordinal)) return true;
            string info = Path.Combine(Application.dataPath, "app.info");
            try { return File.Exists(info) && Array.Exists(File.ReadAllLines(info), line => line == "ErenTest"); }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        internal static bool IsActive(Stats player) => player != null && !GameData.InCharSelect && player == GameData.PlayerStats
            && player.Myself != null && !player.Myself.isNPC && GameData.CurrentCharacterSlot != null
            && GameData.SaveSlots != null && !string.IsNullOrEmpty(player.MyName)
            && (!IsTestInstall || (WorldrootGameplay.IsDruid(player) && string.Equals(player.MyName, TestCharacter, StringComparison.OrdinalIgnoreCase)) || FusionGameplay.IsPaladin(player) || AllClasses.Value);

        internal static string StoragePath(Stats player)
        {
            if (!IsActive(player)) return null;
            int slot = GameData.SaveSlots.IndexOf(GameData.CurrentCharacterSlot);
            if (slot < 0) return null;
            if (player == previous && slot == previousSlot && player.MyName == previousName && player.CharacterClass == previousClass) return previousPath;
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrEmpty(local)) throw new IOException("Windows did not return a local profile directory.");
            string path = IsTestInstall ? Path.Combine(Directory.GetParent(Application.dataPath).FullName, "0697-dream-prison-profile", "test-slot-" + slot + (FusionGameplay.IsPaladin(player) ? "-paladin" : ""))
                : Path.Combine(local, "AscendantRealms", "Characters", CharacterId(slot, player.MyName, GameData.CurrentCharacterSlot.CharClass));
            previous = player;
            previousSlot = slot;
            previousName = player.MyName;
            previousPath = path;
            previousClass = player.CharacterClass;
            return path;
        }

        internal static string CharacterId(int slot, string name, string characterClass)
        {
            string identity = FormattableString.Invariant($"{slot}\n{name.ToUpperInvariant()}\n{characterClass?.ToUpperInvariant()}");
            using (var sha = SHA256.Create())
                return "slot-" + slot + "-" + BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(identity))).Replace("-", "");
        }
    }
}
