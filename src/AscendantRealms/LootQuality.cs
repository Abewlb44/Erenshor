using System;
using System.Collections.Generic;
using HarmonyLib;

namespace AscendantRealms
{
    // The game stores a roll from 0 to 99 for every drop and only turns it into an item quality when the loot window opens. Fusion
    // ranks are 11 to 20, so a rank stored on a corpse was read as an ordinary roll and the item arrived plain. Here the roll
    // becomes the final quality as soon as the drops are rolled, and the loot window is given exactly that.
    internal static class LootQuality
    {
        internal static void Install(Harmony harmony) =>
            harmony.Patch(AccessTools.DeclaredMethod(typeof(LootWindow), nameof(LootWindow.LoadWindow)),
                prefix: new HarmonyMethod(typeof(LootQuality), nameof(BeforeWindow)));

        internal static void Settle(LootTable loot)
        {
            if (loot?.ActualDrops == null || loot.ActualDropsQual == null) return;
            int count = Math.Min(loot.ActualDrops.Count, loot.ActualDropsQual.Count);
            for (int i = 0; i < count; i++)
                loot.ActualDropsQual[i] = loot.ActualDrops[i] == null ? 1
                    : DungeonClear.ResolveRewardQuality(loot.ActualDrops[i].RequiredSlot, loot.ActualDropsQual[i], () => UnityEngine.Random.Range(0, 200));
            // The game can roll fewer or more qualities than drops; the mod's own drops need the two lists to match.
            while (loot.ActualDropsQual.Count < loot.ActualDrops.Count) loot.ActualDropsQual.Add(1);
            if (loot.ActualDropsQual.Count > loot.ActualDrops.Count)
                loot.ActualDropsQual.RemoveRange(loot.ActualDrops.Count, loot.ActualDropsQual.Count - loot.ActualDrops.Count);
        }

        internal static int Of(LootTable loot, int index)
        {
            var item = index < loot.ActualDrops.Count ? loot.ActualDrops[index] : null;
            if (item == null || !EquipmentFusion.CanFuse(item)) return 1;
            int quality = loot.qualUps != null && index < loot.qualUps.Count ? loot.qualUps[index]
                : index < loot.ActualDropsQual.Count ? loot.ActualDropsQual[index] : 1;
            return EquipmentFusion.RankOf(quality) >= 0 ? quality : 1;
        }

        private static void BeforeWindow(List<Item> __0, LootTable __1)
        {
            if (__1 == null || __0 == null || __1.qualUps == null || __1.qualUps.Count > 0 || __1.FromChest() || __1.ActualDropsQual == null) return;
            for (int i = 0; i < __0.Count; i++)
            {
                int quality = i < __1.ActualDropsQual.Count ? __1.ActualDropsQual[i] : 1;
                bool gear = __0[i] != null && __0[i].RequiredSlot != Item.SlotType.General;
                if (!gear || EquipmentFusion.RankOf(quality) < 0) quality = 1;
                if (quality == EquipmentFusion.BlessedQuality) SetAchievement.Unlock("SPARKLES");
                __1.qualUps.Add(quality);
            }
        }
    }
}
