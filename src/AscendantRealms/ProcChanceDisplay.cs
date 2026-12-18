using System;
using HarmonyLib;
using UnityEngine;

namespace AscendantRealms
{
    // Tooltip proc chances: the item's listed chance, then what your current stats add to it, e.g. "10% (+16%)".
    // The totals mirror the game's own rolls plus this mod's changes to them:
    //   Melee weapon procs (Stats.CheckProc):  rebirth( (listed + dungeon gear + Dex × DexScaleMod / 2000) × stance proc rate )
    //   Bow and wand procs (PlayerCombat):      listed + dungeon gear
    //   Status procs (auras, buffs) on hit:     rebirth( aura mastery/Aura Potency( listed + dungeon gear ) ) × stance proc rate
    internal static class ProcChanceDisplay
    {
        // Tooltip-only read of the private Dex total; plain reflection is fine here.
        private static readonly System.Reflection.FieldInfo CurrentDex = AccessTools.Field(typeof(Stats), "CurrentDex");

        internal static float StanceRate(Stats player) => player?.CombatStance != null ? player.CombatStance.ProcRateMod : 1f;

        internal static float DexChance(Stats player) => player == null || CurrentDex == null ? 0f : (int)CurrentDex.GetValue(player) * (player.DexScaleMod / 100f) / 20f;

        internal static float MeleeWeapon(float listed, Stats player)
        {
            if (player == null || listed <= 0f) return listed;
            float total = (DungeonGearBonuses.AdjustProcChance(listed, player) + DexChance(player)) * StanceRate(player);
            return Mathf.Min(100f, RebirthBonuses.ProcChance(total, RebirthBonuses.Progress(player)));
        }

        internal static float Ranged(float listed, Stats player) =>
            player == null || listed <= 0f ? listed : DungeonGearBonuses.AdjustProcChance(listed, player);

        internal static float Status(Spell effect, Stats player, bool onHit = true)
        {
            if (effect == null || effect.AddProcChance <= 0) return 0f;
            if (player == null) return effect.AddProcChance;
            float chance = WorldrootGameplay.RolledStatusProc(effect, player);
            return Mathf.Min(100f, onHit ? chance * StanceRate(player) : chance);
        }

        // "10%" when nothing changes it, otherwise "10% (+16%)".
        internal static string Format(float listed, float total)
        {
            float bonus = total - listed;
            if (Math.Abs(bonus) < .05f) return FormattableString.Invariant($"{listed:0.#}%");
            return FormattableString.Invariant($"{listed:0.#}% ({(bonus > 0f ? "+" : "-")}{Math.Abs(bonus):0.#}%)");
        }
    }
}
