using System;
using System.Reflection;
using HarmonyLib;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private void InstallEquipmentRankStats()
        {
            foreach (string name in new[] { nameof(Item.CalcStat), nameof(Item.CalcAC), nameof(Item.CalcACHPMC),
                nameof(Item.CalcRes), nameof(Item.CalcResists), nameof(Item.CalcDmg) })
                harmony.Patch(AccessTools.DeclaredMethod(typeof(Item), name, new[] { typeof(int), typeof(int) }),
                    prefix: PatchMethod(nameof(ApplyAdvancedItemQuality)),
                    postfix: PatchMethod(nameof(GrowWithRank)));
        }

        // Set while the game's own value is read as a step of a higher rank.
        private static bool nativeRankValue;
        // Weapon damage also strengthens many skills and spells, so it grows half as fast.
        internal const float WeaponDamageGrowth = .5f;
        // So do resistances, which are percentages: every slot can carry them.
        private static int RankedResistance(int value, int rank) =>
            value + Math.Max((rank + 1) / 2, (int)Math.Round(value * (double)EquipmentFusion.Growth(rank) * .5, MidpointRounding.AwayFromZero));

        // Erenshor adds about a point a rank, and nothing at all to weapon damage and Resonance. Every fused item grows by
        // EquipmentFusion.Growth on top of that, and never by less than a point a rank. Blessed and Ascended items already
        // have Erenshor's large bonus, so for them the growth is a minimum.
        private static void GrowWithRank(Item __instance, int __0, int __1, MethodBase __originalMethod, ref int __result)
        {
            int rank = EquipmentFusion.RankOf(__1);
            if (nativeRankValue || __0 <= 0 || rank <= 0 || __instance.Stackable || __instance.RequiredSlot == 0 || (int)__instance.RequiredSlot == 16) return;
            if (__originalMethod.Name == nameof(Item.CalcResists) && EquipmentFusion.StandardQuality(rank) == __1)
            {
                __result = RankedResistance(__0, rank);
                return;
            }
            float share = __originalMethod.Name == nameof(Item.CalcDmg) ? WeaponDamageGrowth : 1f;
            int growth = (int)Math.Round(__0 * (double)EquipmentFusion.Growth(rank) * share, MidpointRounding.AwayFromZero);
            bool standard = EquipmentFusion.StandardQuality(rank) == __1;
            __result = Math.Max(standard ? __result + growth : Math.Max(__result, __0 + growth), __0 + rank);
        }

        private static bool ApplyAdvancedItemQuality(Item __instance, int __0, ref int __1,
            MethodBase __originalMethod, ref int __result)
        {
            __1 = FusionProgress.Plain(__1);
            int rank = EquipmentFusion.RankOf(__1);
            string method = __originalMethod.Name;
            if (rank <= 5 || __instance.Stackable || __instance.RequiredSlot == 0 || (int)__instance.RequiredSlot == 16) return true;
            bool ascended = EquipmentFusion.IsAdvancedAscended(__1);
            int prior = ascended ? EquipmentFusion.BlessedQuality : EquipmentFusion.StandardQuality(4);
            int last = ascended ? EquipmentFusion.AscendedQuality : EquipmentFusion.StandardQuality(5);
            int value = NativeItemStat(__instance, method, __0, last);
            if (__0 <= 0 && (value <= 0 || method != nameof(Item.CalcACHPMC)))
            {
                __result = value;
                return false;
            }
            int difference = value - NativeItemStat(__instance, method, __0, prior);
            // Some vanilla stat paths plateau at +5. Begin those paths at one point per step.
            int step = Math.Max(1, difference);
            int steps = rank - 5;
            int totalPercent = 100 * steps + 5 * steps * (steps + 1);
            __result = value + (totalPercent * step + 50) / 100;
            return false;
        }

        private static int NativeItemStat(Item item, string method, int value, int quality)
        {
            nativeRankValue = true;
            try { return NativeStat(item, method, value, quality); }
            finally { nativeRankValue = false; }
        }

        private static int NativeStat(Item item, string method, int value, int quality)
        {
            switch (method)
            {
                case nameof(Item.CalcStat): return item.CalcStat(value, quality);
                case nameof(Item.CalcAC): return item.CalcAC(value, quality);
                case nameof(Item.CalcACHPMC): return item.CalcACHPMC(value, quality);
                case nameof(Item.CalcRes): return item.CalcRes(value, quality);
                case nameof(Item.CalcResists): return item.CalcResists(value, quality);
                default: return item.CalcDmg(value, quality);
            }
        }
    }
}
