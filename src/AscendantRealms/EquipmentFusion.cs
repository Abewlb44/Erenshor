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
        internal string Before => FusionProgress.Label(quality);
        internal string After => FusionProgress.Label(Reached);
        internal int Reached => changes.Single(change => change.After > 0).After;
        internal int CopyCount => changes.Count(change => change.After == 0);
        internal int EquippedConsumed => changes.Count(change => change.After == 0 && change.Equipped);
        internal int EnchantedUpgrades => changes.Count(change => change.After > 0 && EquipmentEnchantments.IsEnchanted(change.Item));
        internal (Item Item, int Consumed, string Results)[] Results => changes.GroupBy(change => EquipmentEnchantments.OriginalId(change.Item))
            .Select(group => (Kept: group.Single(change => change.After > 0), Consumed: group.Count(change => change.After == 0)))
            .Select(one => (one.Kept.Item, one.Consumed, $"{FusionProgress.Label(one.Kept.Before)} → {FusionProgress.Label(one.Kept.After)}")).ToArray();

        internal static int RankOf(int quality)
        {
            quality = FusionProgress.Plain(quality);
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
        private static bool Ascended(int quality) => FusionProgress.Plain(quality) is int plain && (plain == AscendedQuality || IsAdvancedAscended(plain));
        internal static string RankLabel(int quality) => quality == BlessedQuality ? "+4 Blessed"
            : Ascended(quality) ? $"+{RankOf(quality)} Ascended" : $"+{RankOf(quality)}";

        internal static int NextQuality(int quality)
        {
            int rank = RankOf(quality);
            if (quality == BlessedQuality || rank < 0 || rank >= MaxRank) return -1;
            return Ascended(quality) ? AscendedOffset + rank + 1 : StandardQuality(rank + 1);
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

        // Every item that can take copies, and how many there are for it. Equal ones share a row.
        internal static (ItemIcon Slot, int Count, int EquippedCopies, bool Worn)[] Options(Inventory inventory)
        {
            var worn = Worn(inventory);
            return Candidates(inventory, includeEquipped: true).Distinct().GroupBy(slot => (slot.MyItem.Id, slot.Quantity)).Select(same =>
            {
                var target = same.OrderByDescending(worn.Contains).First();
                var copies = Copies(inventory, target);
                return (Slot: target, Count: copies.Length, EquippedCopies: copies.Count(worn.Contains), Worn: worn.Contains(target));
            }).OrderByDescending(option => option.Count > 0).ThenBy(option => option.Slot.MyItem.ItemName)
                .ThenByDescending(option => FusionProgress.Worth(option.Slot.Quantity)).ToArray();
        }

        // What may go into an item, least first and worn ones last. Enchanted copies never do, and neither do Ascended ones into a lesser
        // item. Copies of a higher rank are offered only for an item that is worn or enchanted: any other would go into them instead.
        internal static ItemIcon[] Copies(Inventory inventory, ItemIcon target)
        {
            if (inventory == null || target?.MyItem == null) return new ItemIcon[0];
            string identity = EquipmentEnchantments.OriginalId(target.MyItem);
            var worn = Worn(inventory);
            bool dear = worn.Contains(target) || EquipmentEnchantments.IsEnchanted(target.MyItem);
            return Candidates(inventory, includeEquipped: true).Distinct()
                .Where(slot => slot != target && EquipmentEnchantments.OriginalId(slot.MyItem) == identity && !EquipmentEnchantments.IsEnchanted(slot.MyItem)
                    && (!Ascended(slot.Quantity) || Ascended(target.Quantity)) && (dear || RankOf(slot.Quantity) <= RankOf(target.Quantity)))
                .OrderBy(worn.Contains).ThenBy(slot => FusionProgress.Worth(slot.Quantity)).ToArray();
        }

        // Enough for the next rank, or all there are: never what is worn, nor a better piece.
        internal static ItemIcon[] Suggested(Inventory inventory, ItemIcon target)
        {
            var worn = Worn(inventory);
            var chosen = new List<ItemIcon>();
            int quality = target.Quantity;
            foreach (var slot in Copies(inventory, target).Where(slot => !worn.Contains(slot) && RankOf(slot.Quantity) <= RankOf(target.Quantity)))
            {
                if (RankOf(quality) > RankOf(target.Quantity)) break;
                chosen.Add(slot);
                quality = FusionProgress.Add(quality, FusionProgress.Worth(slot.Quantity));
            }
            return chosen.ToArray();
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

        internal static EquipmentFusion Review(Inventory inventory, ItemIcon target) =>
            inventory == null || target?.MyItem == null ? null : Review(inventory, target, Suggested(inventory, target));

        internal static EquipmentFusion Review(Inventory inventory, ItemIcon target, IEnumerable<ItemIcon> chosen)
        {
            if (inventory == null || target?.MyItem == null || !Candidates(inventory, includeEquipped: true).Contains(target)) return null;
            var copies = Copies(inventory, target).Intersect(chosen).ToArray();
            return copies.Length == 0 ? null : new EquipmentFusion(inventory, target, Changes(target, copies, Worn(inventory)).ToArray(), false);
        }

        private static IEnumerable<SlotChange> Changes(ItemIcon target, ItemIcon[] copies, HashSet<ItemIcon> worn) =>
            new[] { new SlotChange(target, FusionProgress.Add(target.Quantity, copies.Sum(slot => (long)FusionProgress.Worth(slot.Quantity))), worn.Contains(target)) }
                .Concat(copies.Select(slot => new SlotChange(slot, 0, worn.Contains(slot))));

        // Of every item the one that is worn, else the enchanted one, else the best takes all the copies in the bags that are no better.
        internal static EquipmentFusion ReviewAll(Inventory inventory)
        {
            if (inventory == null) return null;
            var worn = Worn(inventory);
            var changes = new List<SlotChange>();
            foreach (var group in Candidates(inventory, includeEquipped: true).Distinct().GroupBy(slot => EquipmentEnchantments.OriginalId(slot.MyItem), StringComparer.Ordinal))
            {
                var target = group.OrderByDescending(worn.Contains).ThenByDescending(slot => EquipmentEnchantments.IsEnchanted(slot.MyItem))
                    .ThenByDescending(slot => Ascended(slot.Quantity)).ThenByDescending(slot => FusionProgress.Worth(slot.Quantity)).First();
                var copies = new List<ItemIcon>();
                int quality = target.Quantity;
                foreach (var slot in Copies(inventory, target).Where(slot => !worn.Contains(slot) && RankOf(slot.Quantity) <= RankOf(target.Quantity)))
                {
                    if (NextQuality(quality) < 0) break;
                    copies.Add(slot);
                    quality = FusionProgress.Add(quality, FusionProgress.Worth(slot.Quantity));
                }
                if (copies.Count > 0) changes.AddRange(Changes(target, copies.ToArray(), worn));
            }
            return changes.Count == 0 ? null : new EquipmentFusion(inventory, null, changes.ToArray(), true);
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
