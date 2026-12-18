using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private readonly Dictionary<Stats, (float End, int Percent)> armorCracks =
            new Dictionary<Stats, (float End, int Percent)>();

        private int ArmorCrackPercent(Stats target) =>
            target != null && armorCracks.TryGetValue(target, out var entry) && entry.End > Time.time
                ? entry.Percent : 0;

        private static void AfterArmorCrack(Stats __instance, ref int __result)
        {
            __result = RankedArmor(__instance, __result);
        }

        private static int RankedArmor(Stats stats, int armor)
        {
            int percent = active?.ArmorCrackPercent(stats) ?? 0;
            var fortify = active?.RankArmor(stats) ?? (Percent: 0, Flat: 0);
            // Paladin aura armor has its own slot and adds on top of every other armor buff.
            return armor >= 0 ? Math.Max(0, Scale(armor, fortify.Percent - percent) + fortify.Flat + AuraArmor(stats)) : armor;
        }

        private static IEnumerable<CodeInstruction> PatchPhysicalArmor(IEnumerable<CodeInstruction> instructions)
        {
            var armor = AccessTools.Field(typeof(Stats), nameof(Stats.CurrentAC));
            var adjust = AccessTools.DeclaredMethod(typeof(FusionGameplay), nameof(RankedArmor));
            foreach (var instruction in instructions)
            {
                if (!instruction.LoadsField(armor))
                {
                    yield return instruction;
                    continue;
                }
                yield return new CodeInstruction(OpCodes.Dup).MoveLabelsFrom(instruction).MoveBlocksFrom(instruction);
                yield return instruction;
                yield return new CodeInstruction(OpCodes.Call, adjust);
            }
        }

        internal static float HostileCastTime(float time, Stats caster)
        {
            int slow = Math.Max(active?.GlacialCastSlow(caster) ?? 0, active?.TierCastSlow(caster) ?? 0);
            return time * (1f + Math.Max(slow, active?.DreamPrisonSlowFor(caster) ?? 0) / 100f);
        }

        private void TrimArmorCracks()
        {
            TrimElementalReactions();
            TrimRankResists();
            foreach (var key in rankCountercast.Where(entry => entry.Value.End <= Time.time || entry.Key == null)
                .Select(entry => entry.Key).ToArray())
                rankCountercast.Remove(key);
            foreach (var key in rankThorns.Where(entry => entry.Value.End <= Time.time || entry.Key == null)
                .Select(entry => entry.Key).ToArray())
                rankThorns.Remove(key);
            foreach (var key in rankArmor.Where(entry => entry.Value.End <= Time.time || entry.Key == null
                || entry.Key.Myself == null || !entry.Key.Myself.Alive).Select(entry => entry.Key).ToArray())
                rankArmor.Remove(key);
            foreach (var key in armorCracks.Where(entry => entry.Value.End <= Time.time || entry.Key == null
                || entry.Key.Myself == null || !entry.Key.Myself.Alive).Select(entry => entry.Key).ToArray())
                armorCracks.Remove(key);
        }
    }
}
