using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace AscendantRealms
{
    internal sealed class EquipmentFusion
    {
        internal const int MaxRank = 10;
        internal const int BlessedQuality = 2;
        internal const int AscendedQuality = 3;
        private const int StandardOffset = 10;
        private const int AscendedOffset = 20;
        private static readonly int[] FusionOrder = Enumerable.Range(0, MaxRank).Select(StandardQuality)
            .Concat(new[] { AscendedQuality }).Concat(Enumerable.Range(6, MaxRank - 6).Select(rank => AscendedOffset + rank)).ToArray();
        private readonly Inventory inventory;
        private readonly SlotChange[] changes;
        private readonly Item item;
        private readonly int quality;
        private readonly SaveGameData characterSlot;

        private EquipmentFusion(Inventory inventory, ItemIcon target, SlotChange[] changes, bool all)
        {
            this.inventory = inventory;
            this.changes = changes;
            item = target != null ? target.MyItem : null;
            quality = target != null ? target.Quantity : 0;
            characterSlot = GameData.CurrentCharacterSlot;
            IsBulk = all;
        }

        internal string ItemName => item.ItemName;
        internal Sprite Icon => item.ItemIcon;
        internal bool IsBulk { get; }
        internal bool IncludesEquipped => changes.Any(change => change.Equipped);
        internal int Rank => RankOf(quality);
        internal int CopyCount => changes.Count(change => change.After == 0);
        internal int EquippedConsumed => changes.Count(change => change.After == 0 && change.Equipped);
        internal int EnchantedUpgrades => changes.Count(change => change.After > 0 && EquipmentEnchantments.IsEnchanted(change.Item));
        internal (Item Item, int Consumed, string Results)[] Results => changes.GroupBy(change => change.Item.Id)
            .Select(group => (group.First().Item, group.Count(change => change.After == 0),
                string.Join(", ", group.Where(change => change.After > 0).GroupBy(change => RankOf(change.After))
                    .OrderBy(result => result.Key).Select(result => $"{result.Count()} at +{result.Key}")))).ToArray();

        internal static int RankOf(int quality)
        {
            if (quality == 1) return 0;
            if (quality == BlessedQuality) return 4;
            if (quality == AscendedQuality) return 5;
            if (quality > StandardOffset && quality <= StandardOffset + MaxRank) return quality - StandardOffset;
            return IsAdvancedAscended(quality) ? quality - AscendedOffset : -1;
        }

        // How much stronger a rank makes everything on an item: its stats, affixes, enchantments and effects. Every step adds more
        // than the one before: +5% at +1, +35% at +5, +95% at +10.
        internal static float Growth(int rank)
        {
            int steps = Math.Max(0, Math.Min(MaxRank, rank));
            return .05f * steps + .005f * steps * (steps - 1);
        }
        internal static float Power(int rank) => 1f + Growth(rank);

        internal static int StandardQuality(int rank) => rank == 0 ? 1 : StandardOffset + rank;

        internal static int RepairInvalidLootQuality(Item item, int quality)
        {
            // Older clearance chests could save a raw loot roll in place of the equipment quality.
            if (quality < 0 || quality > 99 || RankOf(quality) >= 0 || item == null || item.Stackable
                || item.RequiredSlot == Item.SlotType.General || item.RequiredSlot == Item.SlotType.Aura) return quality;
            return StandardQuality(0);
        }

        internal static bool IsAdvancedAscended(int quality) => quality >= AscendedOffset + 6 && quality <= AscendedOffset + MaxRank;
        internal static string RankLabel(int quality) => quality == BlessedQuality ? "+4 Blessed"
            : quality == AscendedQuality || IsAdvancedAscended(quality) ? $"+{RankOf(quality)} Ascended" : $"+{RankOf(quality)}";

        internal static int NextQuality(int quality)
        {
            int rank = RankOf(quality);
            if (quality == BlessedQuality || rank < 0 || rank >= MaxRank) return -1;
            return quality == AscendedQuality || IsAdvancedAscended(quality) ? AscendedOffset + rank + 1 : StandardQuality(rank + 1);
        }

        internal static int CopiesRequired(int quality)
        {
            int rank = RankOf(quality);
            return NextQuality(quality) >= 0 ? Math.Min(5, Math.Max(1, rank)) : 0;
        }

        // The game keeps the charm slot apart from the other equipment.
        private static HashSet<ItemIcon> Worn(Inventory inventory)
        {
            var worn = new HashSet<ItemIcon>(inventory.EquipmentSlots);
            if (inventory.CharmSlot != null) worn.Add(inventory.CharmSlot);
            return worn;
        }

        internal static IEnumerable<ItemIcon> Candidates(Inventory inventory, bool includeEquipped = false)
        {
            var slots = includeEquipped ? inventory.StoredSlots.Concat(Worn(inventory)) : inventory.StoredSlots.AsEnumerable();
            return slots.Where(slot => slot != null && !slot.TrashSlot && slot != GameData.ItemOnCursor && slot.MyItem != null && slot.MyItem != inventory.Empty
                && CanFuse(slot.MyItem) && NextQuality(slot.Quantity) >= 0);
        }

        internal static (ItemIcon Slot, int Count, int Required, int EquippedCopies, bool Worn)[] Options(Inventory inventory)
        {
            var worn = Worn(inventory);
            return Candidates(inventory, includeEquipped: true).Distinct()
                .GroupBy(slot => (EquipmentEnchantments.OriginalId(slot.MyItem), slot.Quantity)).SelectMany(group =>
                {
                    var donors = group.Where(slot => !EquipmentEnchantments.IsEnchanted(slot.MyItem)).ToArray();
                    int equippedDonors = donors.Count(worn.Contains);
                    return group.GroupBy(slot => slot.MyItem.Id).Select(variant =>
                    {
                        var target = variant.OrderByDescending(worn.Contains).First();
                        bool isWorn = worn.Contains(target);
                        int excludeTarget = EquipmentEnchantments.IsEnchanted(target.MyItem) ? 0 : 1;
                        return (Slot: target, Count: donors.Length - excludeTarget, Required: CopiesRequired(target.Quantity),
                            EquippedCopies: equippedDonors - (isWorn ? excludeTarget : 0), Worn: isWorn);
                    });
                }).OrderByDescending(option => option.Count >= option.Required)
                .ThenBy(option => option.Slot.MyItem.ItemName).ToArray();
        }

        internal static bool CanFuse(Item item)
        {
            if (item == null) return false;
            int slot = Convert.ToInt32(item.RequiredSlot);
            return slot > 0 && slot != 16 && !item.Stackable && !item.NoTradeNoDestroy && !string.IsNullOrEmpty(item.Id)
                && (item.WeaponDmg > 0 || item.AC > 0 || item.HP > 0 || item.Mana > 0 || item.Str > 0
                    || item.Agi > 0 || item.Dex > 0 || item.End > 0 || item.Wis > 0 || item.Int > 0 || item.Cha > 0
                    || item.MR > 0 || item.PR > 0 || item.ER > 0 || item.VR > 0 || item.Res > 0
                    || CharmRanks.IsCharm(item) && CharmRanks.HasScaling(item));
        }

        internal static EquipmentFusion Review(Inventory inventory, ItemIcon target)
        {
            if (inventory == null || target == null || target.MyItem == null) return null;
            string identity = EquipmentEnchantments.OriginalId(target.MyItem);
            var matches = Candidates(inventory, includeEquipped: true)
                .Where(slot => EquipmentEnchantments.OriginalId(slot.MyItem) == identity).Distinct().ToArray();
            int preferred = Array.IndexOf(matches, target);
            if (preferred < 0) return null;
            var worn = Worn(inventory);
            var equipped = matches.Select(worn.Contains).ToArray();
            int[] result = PlanWithEnchants(matches.Select(slot => slot.Quantity).ToArray(), preferred, all: false, equipped,
                matches.Select(slot => EquipmentEnchantments.IsEnchanted(slot.MyItem)).ToArray());
            return ReviewChanges(inventory, target, matches, result, equipped);
        }

        internal static EquipmentFusion ReviewAll(Inventory inventory)
        {
            if (inventory == null) return null;
            var slots = Candidates(inventory, includeEquipped: true).Distinct().ToArray();
            var worn = Worn(inventory);
            var equipped = slots.Select(worn.Contains).ToArray();
            var result = PlanEquipment(slots.Select(slot => EquipmentEnchantments.OriginalId(slot.MyItem)).ToArray(),
                slots.Select(slot => slot.Quantity).ToArray(), equipped,
                slots.Select(slot => EquipmentEnchantments.IsEnchanted(slot.MyItem)).ToArray());
            return ReviewChanges(inventory, null, slots, result, equipped);
        }

        private static EquipmentFusion ReviewChanges(Inventory inventory, ItemIcon target, ItemIcon[] slots, int[] result, bool[] equipped)
        {
            var changes = slots.Select((slot, index) => new SlotChange(slot, result[index], equipped[index]))
                .Where(change => change.Before != change.After).ToArray();
            return changes.Length > 0 ? new EquipmentFusion(inventory, target, changes, target == null) : null;
        }

        internal static int[] PlanBackpack(string[] ids, int[] qualities, bool[] equipped) =>
            PlanEquipment(ids, qualities, equipped, new bool[ids.Length]);

        private static int[] PlanEquipment(string[] ids, int[] qualities, bool[] equipped, bool[] enchanted)
        {
            var result = (int[])qualities.Clone();
            foreach (var group in Enumerable.Range(0, ids.Length).GroupBy(index => ids[index], StringComparer.Ordinal))
            {
                var indices = group.ToArray();
                var groupResult = PlanWithEnchants(indices.Select(index => qualities[index]).ToArray(), -1, all: true,
                    indices.Select(index => equipped[index]).ToArray(), indices.Select(index => enchanted[index]).ToArray());
                for (int i = 0; i < indices.Length; i++) result[indices[i]] = groupResult[i];
            }
            return result;
        }

        internal static bool SameRank(int targetQuality, int copyQuality) =>
            NextQuality(targetQuality) >= 0 && targetQuality == copyQuality;

        internal static int[] PlanQualities(int[] qualities, int preferred, bool all, bool[] equipped = null) =>
            PlanWithEnchants(qualities, preferred, all, equipped, new bool[qualities.Length]);

        private static int[] PlanWithEnchants(int[] qualities, int preferred, bool all, bool[] equipped, bool[] enchanted)
        {
            var result = (int[])qualities.Clone();
            if (!all && (preferred < 0 || preferred >= qualities.Length || NextQuality(qualities[preferred]) < 0))
                return result;
            foreach (int quality in all ? FusionOrder : new[] { qualities[preferred] })
            {
                int groupSize = CopiesRequired(quality) + 1;
                var matching = Enumerable.Range(0, result.Length).Where(index => SameRank(quality, result[index])).ToArray();
                int donors = matching.Count(index => !enchanted[index] && (all || index != preferred));
                int upgrades = Math.Min(matching.Length / groupSize, donors / (groupSize - 1));
                if (!all) upgrades = Math.Min(1, upgrades);
                if (upgrades == 0) continue;
                var keep = new HashSet<int>(matching.OrderByDescending(index => index == preferred)
                    .ThenByDescending(index => enchanted[index])
                    .ThenByDescending(index => equipped != null && equipped[index]).Take(upgrades));
                foreach (int index in keep) result[index] = NextQuality(quality);
                foreach (int index in matching.Where(index => !enchanted[index] && !keep.Contains(index))
                    .OrderBy(index => equipped != null && equipped[index]).Take(upgrades * (groupSize - 1)))
                    result[index] = 0;
            }
            return result;
        }

        internal bool Commit(Inventory currentInventory)
        {
            if (!FusionTestSession.IsActive(GameData.PlayerStats) || (IncludesEquipped && GameData.InCombat) || inventory != currentInventory
                || GameData.CurrentCharacterSlot != characterSlot) return false;
            var current = new HashSet<ItemIcon>(Candidates(inventory, includeEquipped: IncludesEquipped));
            var worn = Worn(inventory);
            if (changes.Any(change => !current.Contains(change.Slot) || change.Slot.MyItem != change.Item
                || (change.After == 0 && EquipmentEnchantments.IsEnchanted(change.Item))
                || change.Slot.Quantity != change.Before || worn.Contains(change.Slot) != change.Equipped)) return false;

            try
            {
                foreach (var change in changes)
                {
                    // The item ID holds its enchantments. Change only the surviving item's fusion rank.
                    change.Slot.Quantity = change.After > 0 ? change.After : 1;
                    if (change.After == 0) change.Slot.MyItem = inventory.Empty;
                }
                Refresh();
                return true;
            }
            catch (Exception exception)
            {
                foreach (var change in changes)
                {
                    change.Slot.MyItem = change.Item;
                    change.Slot.Quantity = change.Before;
                }
                try { Refresh(); }
                catch (Exception refreshError) { Debug.LogError("[AscendantRealms] Could not redraw restored inventory. " + refreshError); }
                Debug.LogError("[AscendantRealms] Equipment fusion was rolled back. " + exception);
                return false;
            }
        }

        private void Refresh()
        {
            EquipmentEnchantments.Invalidate();
            foreach (var change in changes) change.Slot.UpdateSlotImage();
            inventory.UpdatePlayerInventory();
        }

        private readonly struct SlotChange
        {
            internal readonly ItemIcon Slot;
            internal readonly Item Item;
            internal readonly int Before;
            internal readonly int After;
            internal readonly bool Equipped;

            internal SlotChange(ItemIcon slot, int after, bool equipped)
            {
                Slot = slot;
                Item = slot.MyItem;
                Before = slot.Quantity;
                After = after;
                Equipped = equipped;
            }
        }
    }
}
