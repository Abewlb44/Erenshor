using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using HarmonyLib;

namespace AscendantRealms
{
    // Windows can hold a save file for a moment right after it was written, and the game gives up at once: the save is lost, and with it
    // whatever should have followed. It now tries again for up to half a second. A failure that lasts is reported as before.
    internal static class SteadySave
    {
        private const int Tries = 20, Pause = 25;

        internal static void Install(Harmony harmony) =>
            harmony.Patch(AccessTools.DeclaredMethod(typeof(GameData), nameof(GameData.SaveData)), transpiler: new HarmonyMethod(typeof(SteadySave), nameof(Retry)));

        private static IEnumerable<CodeInstruction> Retry(IEnumerable<CodeInstruction> instructions)
        {
            var types = new[] { typeof(string), typeof(string), typeof(string) };
            return instructions.MethodReplacer(AccessTools.Method(typeof(File), nameof(File.Replace), types), AccessTools.DeclaredMethod(typeof(SteadySave), nameof(Replace)));
        }

        internal static void Replace(string source, string destination, string backup)
        {
            for (int left = Tries; ; left--)
            {
                try { File.Replace(source, destination, backup); return; }
                // Only while the new save is still waiting beside the old one.
                catch (Exception exception) when (left > 1 && (exception is IOException || exception is UnauthorizedAccessException) && File.Exists(source) && File.Exists(destination)) { Thread.Sleep(Pause); }
            }
        }
    }
}
