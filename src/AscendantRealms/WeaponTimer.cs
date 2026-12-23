using System;
using HarmonyLib;
using UnityEngine;

namespace AscendantRealms
{
    // The weapon's delay runs on while a spell is cast, and a swing that is ready waits for the cast to end or the target to come
    // into reach, instead of being spent on nothing.
    internal sealed partial class FusionGameplay
    {
        private static readonly Func<PlayerCombat, bool, bool> WandInHand = AccessTools.MethodDelegate<Func<PlayerCombat, bool, bool>>(AccessTools.DeclaredMethod(typeof(PlayerCombat), "CheckForWand"));
        private static readonly Func<PlayerCombat, bool, bool> BowInHand = AccessTools.MethodDelegate<Func<PlayerCombat, bool, bool>>(AccessTools.DeclaredMethod(typeof(PlayerCombat), "CheckForBow"));
        private static readonly Func<PlayerCombat, bool, bool, Character, bool> InReach = AccessTools.MethodDelegate<Func<PlayerCombat, bool, bool, Character, bool>>(AccessTools.DeclaredMethod(typeof(PlayerCombat), "CheckForRange"));
        private static readonly Action<PlayerCombat> TellOutOfReach = AccessTools.MethodDelegate<Action<PlayerCombat>>(AccessTools.DeclaredMethod(typeof(PlayerCombat), "HandleInvalidTarget"));
        private static readonly AccessTools.FieldRef<PlayerCombat, float> ReachWarning = AccessTools.FieldRefAccess<PlayerCombat, float>("SpamAAWarningCD");

        private void InstallWeaponTimer() => harmony.Patch(AccessTools.DeclaredMethod(typeof(PlayerCombat), "DoAuto"), prefix: PatchMethod(nameof(KeepSwingReady)));

        internal bool CastingKeystone => pendingKeystoneCast.HasValue || paladinCast.HasValue;

        private static bool KeepSwingReady(PlayerCombat __instance, Stats ___myStats, PlayerControl ___MyControl)
        {
            var player = ___myStats;
            var self = player?.Myself;
            if (active == null || self == null || !FusionTestSession.IsActive(player) || player.GetMHAtkDelay() > 0f || player.CurrentHP <= 0 || !self.Alive) return true;
            bool multifocus = GameData.Misc?.Multifocus != null && self.MySkills?.KnownSkills?.Contains(GameData.Misc.Multifocus) == true;
            if (!multifocus && (active.CastingKeystone || self.MySpells != null && self.MySpells.isCasting())) return false;
            var target = ___MyControl?.CurrentTarget;
            if (target == null || target == self || player.MyInv == null || !player.MyInv.PrimaryWeapon
                || InReach(__instance, WandInHand(__instance, true), BowInHand(__instance, true), target)) return true;
            // Out of reach: the swing stays ready. A pet is still sent in, and resting stays off, as with a swing at thin air.
            float quiet = ReachWarning(__instance);
            TellOutOfReach(__instance);
            if (quiet <= 0f) ReachWarning(__instance) = 240f;
            player.RecentCast = 480f;
            var pet = self.MyCharmedNPC;
            if (pet != null && (int)target.MyFaction != 13 && (int)target.MyFaction != 0 && !target.MyStats.Charmed) pet.CurrentAggroTarget = target;
            return false;
        }
    }
}
