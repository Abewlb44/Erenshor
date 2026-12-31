using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace AscendantRealms
{
    // Tiered pieces nobody wants become fusion shards and essence. Shards stand in for the matching copies a fusion asks for.
    internal static class Salvage
    {
        private static readonly int[] Costs = { 3, 6, 10, 16, 24, 36, 52, 72, 96, 125 };

        private static float Scale(int tier) => 1f + Mathf.Clamp(tier, 0, 10) / 5f;

        internal static (int Shards, int Essence) Worth(Item item, int quality)
        {
            int tier = DungeonLoot.ItemTier(item), rank = Math.Max(0, EquipmentFusion.RankOf(quality));
            return (Mathf.Max(1, Mathf.RoundToInt((DungeonLoot.Scrap(item) + 2 * rank) * Scale(tier))), 1 + tier / 3);
        }

        // Shards for the next rank instead of copies, or 0 when there is no next rank.
        internal static int Cost(Item item, int quality)
        {
            int rank = EquipmentFusion.RankOf(quality);
            return item == null || !EquipmentFusion.CanFuse(item) || EquipmentFusion.NextQuality(quality) < 0 || rank < 0 || rank >= Costs.Length ? 0
                : Mathf.RoundToInt(Costs[rank] * Scale(DungeonLoot.ItemTier(item)));
        }

        internal static int Shards(Inventory inventory) => EquipmentEnchantments.CountMaterial(inventory, EquipmentEnchantments.ShardId);

        // Only what the mod's own enemies and chests give, never what is worn. The game's own gear can be sold.
        internal static IEnumerable<ItemIcon> Candidates(Inventory inventory) => inventory == null ? Enumerable.Empty<ItemIcon>()
            : inventory.StoredSlots.Where(slot => slot != null && !slot.TrashSlot && slot != GameData.ItemOnCursor && slot.MyItem != null && slot.MyItem != inventory.Empty
                && !inventory.EquipmentSlots.Contains(slot) && !slot.MyItem.NoTradeNoDestroy && DungeonLoot.IsDungeonGear(slot.MyItem) && EquipmentFusion.CanFuse(slot.MyItem)).Distinct();

        // What "all ordinary pieces" takes: nothing special, fused or enchanted.
        internal static bool Ordinary(ItemIcon slot) => DungeonLoot.Prize(slot.MyItem) == 0 && EquipmentFusion.RankOf(slot.Quantity) <= 1 && !EquipmentEnchantments.IsEnchanted(slot.MyItem);

        internal static bool Break(Inventory inventory, IEnumerable<(ItemIcon Slot, Item Item, int Quality)> chosen, out string message)
        {
            message = "Your items changed. Choose again.";
            var pieces = chosen.ToArray();
            if (inventory == null || inventory != GameData.PlayerInv || !FusionTestSession.IsActive(GameData.PlayerStats) || pieces.Length == 0) return false;
            var allowed = new HashSet<ItemIcon>(Candidates(inventory));
            if (pieces.Any(piece => !allowed.Contains(piece.Slot) || piece.Slot.MyItem != piece.Item || piece.Slot.Quantity != piece.Quality)) return false;
            int shards = pieces.Sum(piece => Worth(piece.Item, piece.Quality).Shards), essence = pieces.Sum(piece => Worth(piece.Item, piece.Quality).Essence);
            foreach (var piece in pieces) { piece.Slot.MyItem = inventory.Empty; piece.Slot.Quantity = 1; piece.Slot.UpdateSlotImage(); }
            Gain(inventory, shards, essence);
            message = $"Broke down {pieces.Length} {(pieces.Length == 1 ? "piece" : "pieces")}: {shards} fusion shards and {essence} essence.";
            return true;
        }

        internal static void Gain(Inventory inventory, int shards, int essence)
        {
            foreach (var (item, count) in new[] { (EquipmentEnchantments.Material(EquipmentEnchantments.ShardId), shards), (EquipmentEnchantments.Essence(), essence) })
                if (item != null && count > 0 && !inventory.AddItemToInv(item, count)) inventory.ForceItemToInv(item, count);
            inventory.UpdatePlayerInventory();
        }

        internal static bool Upgrade(Inventory inventory, ItemIcon slot, out string message)
        {
            message = "That piece cannot be fused further.";
            if (inventory == null || inventory != GameData.PlayerInv || slot?.MyItem == null || !FusionTestSession.IsActive(GameData.PlayerStats)
                || !EquipmentFusion.Candidates(inventory, includeEquipped: true).Contains(slot)) return false;
            bool worn = inventory.EquipmentSlots.Contains(slot) || slot == inventory.CharmSlot;
            if (worn && GameData.InCombat) { message = "Leave combat to merge equipped gear."; return false; }
            int cost = Cost(slot.MyItem, slot.Quantity);
            if (cost <= 0) return false;
            if (Shards(inventory) < cost) { message = $"Requires {cost} fusion shards. You have {Shards(inventory)}."; return false; }
            if (!EquipmentEnchantments.SpendMaterial(inventory, EquipmentEnchantments.ShardId, cost)) return false;
            slot.Quantity = EquipmentFusion.NextQuality(slot.Quantity);
            EquipmentEnchantments.Invalidate();
            slot.UpdateSlotImage();
            inventory.UpdatePlayerInventory();
            message = $"{slot.MyItem.ItemName} is now {EquipmentFusion.RankLabel(slot.Quantity)}. {cost} shards used.";
            return true;
        }
    }

    internal sealed partial class FusionPanel
    {
        private ItemIcon shardSlot;
        private (ItemIcon Slot, Item Item, int Quality)[] breaking;

        private void DrawShardButton(ItemIcon slot, float y, Inventory inventory)
        {
            int cost = Salvage.Cost(slot.MyItem, slot.Quantity);
            if (cost <= 0) return;
            bool sure = shardSlot == slot, enabled = GUI.enabled;
            GUI.enabled = enabled && Salvage.Shards(inventory) >= cost;
            if (GUI.Button(new Rect(806, y + 5, 122, 25), sure ? $"Confirm: {cost}" : $"Use {cost} shards", sure ? theme.Action : theme.Tab))
            {
                if (sure) { Salvage.Upgrade(inventory, slot, out status); shardSlot = null; }
                else { shardSlot = slot; status = $"{slot.MyItem.ItemName}: use {cost} fusion shards instead of copies? Press again to confirm."; }
            }
            GUI.enabled = enabled;
        }

        private void DrawBreakDown()
        {
            var inventory = GameData.PlayerInv;
            if (inventory == null) return;
            GUI.Label(new Rect(25, 145, 560, 24), $"Turn dungeon gear into fusion shards and essence. You have {Salvage.Shards(inventory):N0} shards.");
            var slots = Salvage.Candidates(inventory).OrderBy(slot => DungeonLoot.Prize(slot.MyItem)).ThenBy(slot => DungeonLoot.ItemTier(slot.MyItem)).ThenBy(slot => slot.MyItem.ItemName, StringComparer.Ordinal).ToArray();
            var plain = slots.Where(Salvage.Ordinary).ToArray();
            bool enabled = GUI.enabled;
            if (breaking != null)
            {
                var worth = breaking.Select(piece => Salvage.Worth(piece.Item, piece.Quality)).ToArray();
                GUI.Label(new Rect(25, 184, 900, 26), breaking.Length == 1 ? $"Break down {breaking[0].Item.ItemName} {EquipmentFusion.RankLabel(breaking[0].Quality)}?"
                    : $"Break down {breaking.Length} ordinary pieces? Special, enchanted and fused gear above +1 is kept.", theme.RowName);
                GUI.Label(new Rect(25, 210, 900, 26), $"You receive {worth.Sum(one => one.Shards)} fusion shards and {worth.Sum(one => one.Essence)} essence. This cannot be undone.");
                if (GUI.Button(new Rect(25, 246, 185, 29), "Break down", theme.Action)) { Salvage.Break(inventory, breaking, out status); breaking = null; }
                else if (GUI.Button(new Rect(222, 246, 94, 29), "Cancel")) breaking = null;
                return;
            }
            GUI.enabled = enabled && plain.Length > 0;
            if (GUI.Button(new Rect(738, 146, 192, 25), $"All ordinary pieces ({plain.Length})", theme.Action))
            {
                breaking = plain.Select(slot => (slot, slot.MyItem, slot.Quantity)).ToArray();
                status = null;
            }
            GUI.enabled = enabled;
            Columns(("Item in your bags", 65), ("Gives", 552));
            if (slots.Length == 0) GUI.Label(new Rect(25, 212, 930, 24), "No dungeon gear in your bags. Worn pieces are not listed, and the game's own gear can be sold instead.");
            scroll = BeginList(slots.Length);
            for (int i = 0; i < slots.Length; i++)
            {
                var slot = slots[i];
                float y = i * RowHeight;
                PaintRow(y, i, 934);
                DrawIcon(slot.MyItem.ItemIcon, new Rect(8, y + 3, 29, 29));
                var former = GUI.contentColor;
                int prize = DungeonLoot.Prize(slot.MyItem), tier = DungeonLoot.ItemTier(slot.MyItem);
                if (prize > 0) GUI.contentColor = RareLootBeam.ColorFor(prize);
                GUI.Label(new Rect(45, y + 3, 484, 28), $"{slot.MyItem.ItemName}  {EquipmentFusion.RankLabel(slot.Quantity)}{(tier > 0 ? $" · Tier {tier}" : "")}{(EquipmentEnchantments.IsEnchanted(slot.MyItem) ? " · Enchanted" : "")}", theme.RowName);
                GUI.contentColor = former;
                var (shards, essence) = Salvage.Worth(slot.MyItem, slot.Quantity);
                GUI.Label(new Rect(532, y + 3, 215, 28), $"{shards} shards, {essence} essence");
                if (GUI.Button(new Rect(756, y + 5, 151, 25), "Break down"))
                {
                    breaking = new[] { (slot, slot.MyItem, slot.Quantity) };
                    status = null;
                }
            }
            GUI.EndScrollView();
        }
    }
}
