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
                    postfix: name is nameof(Item.CalcStat) or nameof(Item.CalcDmg) ? PatchMethod(nameof(EnsureTieredRankGrowth)) : null);
        }

        private static void EnsureTieredRankGrowth(Item __instance, int __0, int __1,
            MethodBase __originalMethod, ref int __result)
        {
            int rank = EquipmentFusion.RankOf(__1);
            if (__0 <= 0 || rank <= 0 || !DungeonLoot.IsDungeonGear(__instance)) return;
            // Vanilla damage ignores standard fusion ranks, and attributes repeat at several early ranks.
            int advanced = Math.Max(0, rank - 5);
            int totalPercent = 100 * rank + 5 * advanced * (advanced + 1);
            int statPercentPerRank = __originalMethod.Name == nameof(Item.CalcDmg) ? 2 : 5;
            long stepPercent = Math.Max(100L, (long)__0 * statPercentPerRank);
            int scaled = __0 + (int)((stepPercent * totalPercent + 5000) / 10000);
            __result = Math.Max(__result, scaled);
        }

        private static bool ApplyAdvancedItemQuality(Item __instance, int __0, int __1,
            MethodBase __originalMethod, ref int __result)
        {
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
