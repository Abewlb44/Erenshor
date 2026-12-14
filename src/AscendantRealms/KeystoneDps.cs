using HarmonyLib;
using UnityEngine;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private static readonly AccessTools.FieldRef<Character, int> RollingDamage =
            AccessTools.FieldRefAccess<Character, int>("RollingDmg");
        private static readonly AccessTools.FieldRef<Character, float> RollingTime =
            AccessTools.FieldRefAccess<Character, float>("RollingDPSTimer");
        private static readonly AccessTools.FieldRef<Character, float> RollingRate =
            AccessTools.FieldRefAccess<Character, float>("RollingDPS");

        private Character trackedKeystoneDps;
        private float keystoneDpsExpires;

        private void RegisterKeystoneDps(Character player)
        {
            trackedKeystoneDps = player;
            keystoneDpsExpires = Time.time + 8f;
        }

        private static void BeforeDpsFrame(Character __instance, out float __state)
        {
            var game = active;
            __state = game != null && __instance == game.trackedKeystoneDps && Time.time <= game.keystoneDpsExpires
                ? RollingTime(__instance) : -1f;
        }

        private static void AfterDpsFrame(Character __instance, float __state)
        {
            if (__state < 0f || RollingTime(__instance) != __state || RollingDamage(__instance) <= 0) return;
            // The native player meter only advances during a native cast or autoattack.
            ref float elapsed = ref RollingTime(__instance);
            elapsed += Time.deltaTime;
            RollingRate(__instance) = RollingDamage(__instance) / Mathf.Max(1f, elapsed);
        }

        private static void AfterDpsReset(Character __instance)
        {
            if (active != null && active.trackedKeystoneDps == __instance) active.trackedKeystoneDps = null;
        }
    }
}
