using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace AscendantRealms
{
    // Tiered pieces nobody wants become shards and essence. Shards stand in for the matching copies a fusion asks for. There is a kind
    // for every rarity, and each works only on equipment of its own: Normal ones on gear without a tier, the rest by the rarity of what its tier drops.
    internal static class Salvage
    {
        // Each rank costs 1.8 times the one before it.
        internal const float Steeper = 1.8f;
        private const float Returned = .3f;
        private static int RankCost(int rank) => Mathf.RoundToInt(3f * Mathf.Pow(Steeper, rank));

        // Trophies and relics look rarer than their tier. They take what the bosses of their tier give, or nothing there could fuse them.
        internal static int KindOf(Item item)
        {
            int tier = DungeonLoot.ItemTier(item);
            return tier <= 0 ? 0 : Math.Max(1, RareLootBeam.GradeOf(Math.Min(DungeonLoot.Rarity(item), tier + 1)));
        }

        internal static (int Shards, int Essence) Worth(Item item, int quality)
        {
            int rank = Math.Max(0, EquipmentFusion.RankOf(quality));
            // Part of what its ranks would have cost comes back.
            int spent = Enumerable.Range(0, rank).Sum(RankCost);
            int started = rank < EquipmentFusion.MaxRank ? Mathf.FloorToInt(RankCost(rank) * FusionProgress.Share(quality) * Returned) : 0;
            return (DungeonLoot.Scrap(item) + Math.Max(2 * rank, Mathf.RoundToInt(spent * Returned)) + started, 1 + DungeonLoot.ItemTier(item) / 3);
        }

        internal static (int Kind, int Count)[] ByKind(IEnumerable<(Item Item, int Quality)> pieces) => pieces.GroupBy(piece => KindOf(piece.Item))
            .Select(group => (Kind: group.Key, Count: group.Sum(piece => Worth(piece.Item, piece.Quality).Shards))).OrderBy(one => one.Kind).ToArray();

        internal static string Text((int Kind, int Count)[] shards) => string.Join(", ", shards.Select(one => $"{one.Count:N0} {EquipmentEnchantments.ShardName(one.Kind)}")) + (shards.Sum(one => one.Count) == 1 ? " shard" : " shards");

        // Shards for what the next rank still needs instead of copies, or 0 when there is no next rank.
        internal static int Cost(Item item, int quality)
        {
            int rank = EquipmentFusion.RankOf(quality);
            return item == null || !EquipmentFusion.CanFuse(item) || EquipmentFusion.NextQuality(quality) < 0 || rank < 0 ? 0
                : Math.Max(1, Mathf.CeilToInt(RankCost(rank) * (1f - FusionProgress.Share(quality)) - .001f));
        }

        internal static int Owned(Inventory inventory, int kind) => EquipmentEnchantments.CountMaterial(inventory, EquipmentEnchantments.ShardOf(kind));
        internal static int Old(Inventory inventory) => EquipmentEnchantments.CountMaterial(inventory, EquipmentEnchantments.ShardId);
        // What can be spent on an item: its own kind, and those from before there were kinds.
        internal static int Shards(Inventory inventory, Item item) => Owned(inventory, KindOf(item)) + Old(inventory);

        // The kinds in the bags; the last, with no kind, are the old ones.
        internal static (int Kind, string Name, int Count)[] Everything(Inventory inventory) => inventory == null ? new (int, string, int)[0]
            : Enumerable.Range(0, EquipmentEnchantments.ShardKinds).Select(kind => (kind, EquipmentEnchantments.ShardName(kind), Owned(inventory, kind))).Append((-1, "Old", Old(inventory))).Where(one => one.Item3 > 0).ToArray();
        internal static Color Tint(int kind) => kind <= 0 ? new Color(.86f, .86f, .86f) : (Color)RareLootBeam.ColorFor(kind * 2);

        // Only what the mod's own enemies and chests give, never what is worn. The game's own gear can be sold.
        internal static IEnumerable<ItemIcon> Candidates(Inventory inventory) => inventory == null ? Enumerable.Empty<ItemIcon>()
            : inventory.StoredSlots.Where(slot => slot != null && !slot.TrashSlot && slot != GameData.ItemOnCursor && slot.MyItem != null && slot.MyItem != inventory.Empty
                && !inventory.EquipmentSlots.Contains(slot) && CanBreak(slot.MyItem)).Distinct();
        internal static bool CanBreak(Item item) => item != null && !item.NoTradeNoDestroy && DungeonLoot.IsDungeonGear(item) && EquipmentFusion.CanFuse(item);

        // What "all ordinary pieces" takes: nothing special, fused or enchanted.
        internal static bool Ordinary(ItemIcon slot) => Ordinary(slot.MyItem, slot.Quantity);
        internal static bool Ordinary(Item item, int quality) => DungeonLoot.Prize(item) == 0 && EquipmentFusion.RankOf(quality) <= 1 && !EquipmentEnchantments.IsEnchanted(item);

        internal static bool Break(Inventory inventory, IEnumerable<(ItemIcon Slot, Item Item, int Quality)> chosen, out string message)
        {
            message = "Your items changed. Choose again.";
            var pieces = chosen.ToArray();
            if (inventory == null || inventory != GameData.PlayerInv || !FusionTestSession.IsActive(GameData.PlayerStats) || pieces.Length == 0) return false;
            var allowed = new HashSet<ItemIcon>(Candidates(inventory));
            if (pieces.Any(piece => !allowed.Contains(piece.Slot) || piece.Slot.MyItem != piece.Item || piece.Slot.Quantity != piece.Quality)) return false;
            foreach (var piece in pieces) { piece.Slot.MyItem = inventory.Empty; piece.Slot.Quantity = 1; piece.Slot.UpdateSlotImage(); }
            message = Turn(inventory, pieces.Select(piece => (piece.Item, piece.Quality)).ToArray());
            return true;
        }

        // Gives what the pieces are worth and says so. They must be gone already.
        internal static string Turn(Inventory inventory, (Item Item, int Quality)[] pieces)
        {
            var shards = ByKind(pieces);
            int essence = pieces.Sum(piece => Worth(piece.Item, piece.Quality).Essence);
            Gain(inventory, shards, essence);
            return $"Broke down {pieces.Length} {(pieces.Length == 1 ? "piece" : "pieces")}: {Text(shards)} and {essence} essence.";
        }

        internal static void Gain(Inventory inventory, IEnumerable<(int Kind, int Count)> shards, int essence)
        {
            foreach (var (item, count) in shards.Select(one => (EquipmentEnchantments.Material(EquipmentEnchantments.ShardOf(one.Kind)), one.Count)).Append((EquipmentEnchantments.Essence(), essence)))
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
            int kind = KindOf(slot.MyItem), own = Math.Min(cost, Owned(inventory, kind));
            string name = EquipmentEnchantments.ShardName(kind);
            if (Shards(inventory, slot.MyItem) < cost) { message = $"Requires {cost} {name} shards. You have {Shards(inventory, slot.MyItem)}."; return false; }
            // Its own kind first. The total was checked, so neither can fall short.
            if (own > 0 && !EquipmentEnchantments.SpendMaterial(inventory, EquipmentEnchantments.ShardOf(kind), own)
                || cost > own && !EquipmentEnchantments.SpendMaterial(inventory, EquipmentEnchantments.ShardId, cost - own)) return false;
            slot.Quantity = EquipmentFusion.NextQuality(slot.Quantity);
            EquipmentEnchantments.Invalidate();
            slot.UpdateSlotImage();
            inventory.UpdatePlayerInventory();
            message = $"{slot.MyItem.ItemName} is now {EquipmentFusion.RankLabel(slot.Quantity)}. {cost} {name} shards used.";
            return true;
        }
    }

    internal sealed partial class FusionPanel
    {
        private (ItemIcon Slot, Item Item, int Quality) shardChoice;
        private (ItemIcon Slot, Item Item, int Quality)[] breaking;
        // What is ticked on the Break down page. A piece that was moved or changed since is no longer ticked.
        private readonly HashSet<(ItemIcon Slot, Item Item, int Quality)> ticks = new HashSet<(ItemIcon, Item, int)>();
        private static (ItemIcon, Item, int) Tick(ItemIcon slot) => (slot, slot.MyItem, slot.Quantity);
        internal int TickedForTest => ticks.Count;
        internal void TickForTest(IEnumerable<ItemIcon> slots) { foreach (var slot in slots) ticks.Add(Tick(slot)); }

        private static GUIStyle countStyle;
        // What is owned of every kind, in its colour, or what the page is for while there is nothing.
        private void DrawShards(Inventory inventory, float width, string otherwise)
        {
            var owned = Salvage.Everything(inventory);
            if (owned.Length == 0) { GUI.Label(new Rect(25, 145, width, 24), otherwise); return; }
            countStyle ??= new GUIStyle(GUI.skin.label) { wordWrap = false };
            var former = GUI.contentColor;
            float x = 25f;
            void Write(string text, Color color)
            {
                GUI.contentColor = color;
                float size = countStyle.CalcSize(new GUIContent(text)).x;
                GUI.Label(new Rect(x, 145, size + 2f, 24), text, countStyle);
                x += size + 9f;
            }
            Write("Shards:", former);
            foreach (var (kind, name, count) in owned) Write($"{count:N0} {name}", Salvage.Tint(kind));
            GUI.contentColor = former;
            ShardsEndForTest = x - 25f - width;
        }
        internal static float ShardsEndForTest;

        private void DrawShardButton(ItemIcon slot, float y, Inventory inventory)
        {
            int cost = Salvage.Cost(slot.MyItem, slot.Quantity);
            if (cost <= 0) return;
            // The same item still has to be there: sorting the bags moves them.
            bool sure = shardChoice == (slot, slot.MyItem, slot.Quantity), enabled = GUI.enabled;
            string name = EquipmentEnchantments.ShardName(Salvage.KindOf(slot.MyItem));
            GUI.enabled = enabled && Salvage.Shards(inventory, slot.MyItem) >= cost;
            var former = GUI.contentColor;
            if (!sure) GUI.contentColor = Salvage.Tint(Salvage.KindOf(slot.MyItem));
            if (GUI.Button(new Rect(806, y + 5, 122, 25), sure ? $"Confirm: {cost}" : $"{cost} {name}", sure ? theme.Action : theme.Tab))
            {
                if (sure) { Salvage.Upgrade(inventory, slot, out status); shardChoice = default; }
                else { shardChoice = (slot, slot.MyItem, slot.Quantity); status = $"{slot.MyItem.ItemName}: use {cost} {name} shards instead of copies? Press again to confirm."; }
            }
            GUI.contentColor = former;
            GUI.enabled = enabled;
        }

        private void DrawBreakDown()
        {
            var inventory = GameData.PlayerInv;
            if (inventory == null) return;
            DrawShards(inventory, 705, "Turn dungeon gear into shards, which fuse other gear of the same rarity.");
            var slots = Salvage.Candidates(inventory).OrderBy(slot => DungeonLoot.Prize(slot.MyItem)).ThenBy(slot => DungeonLoot.ItemTier(slot.MyItem)).ThenBy(slot => slot.MyItem.ItemName, StringComparer.Ordinal).ToArray();
            var plain = slots.Where(Salvage.Ordinary).ToArray();
            bool enabled = GUI.enabled;
            if (breaking != null)
            {
                var worth = breaking.Select(piece => Salvage.Worth(piece.Item, piece.Quality)).ToArray();
                int dear = breaking.Count(piece => !Salvage.Ordinary(piece.Item, piece.Quality));
                GUI.Label(new Rect(25, 184, 900, 26), breaking.Length == 1 ? $"Break down {breaking[0].Item.ItemName} {EquipmentFusion.RankLabel(breaking[0].Quality)}?"
                    : $"Break down {breaking.Length} pieces? " + (dear == 0 ? "All of them are ordinary." : dear == 1 ? "One of them is special, enchanted or fused above +1." : $"{dear} of them are special, enchanted or fused above +1."), theme.RowName);
                GUI.Label(new Rect(25, 210, 900, 26), $"You receive {Salvage.Text(Salvage.ByKind(breaking.Select(piece => (piece.Item, piece.Quality))))} and {worth.Sum(one => one.Essence)} essence. This cannot be undone.");
                if (GUI.Button(new Rect(25, 246, 185, 29), "Break down", theme.Action)) { Salvage.Break(inventory, breaking, out status); breaking = null; }
                else if (GUI.Button(new Rect(222, 246, 94, 29), "Cancel")) breaking = null;
                return;
            }
            ticks.IntersectWith(slots.Select(Tick));
            GUI.enabled = enabled && plain.Length > 0;
            if (GUI.Button(new Rect(738, 113, 192, 25), $"Tick ordinary ({plain.Length})", theme.Tab))
            {
                if (plain.All(slot => ticks.Contains(Tick(slot)))) ticks.ExceptWith(plain.Select(Tick)); else ticks.UnionWith(plain.Select(Tick));
            }
            GUI.enabled = enabled && ticks.Count > 0;
            if (GUI.Button(new Rect(738, 146, 192, 25), $"Break down ticked ({ticks.Count})", theme.Action))
            {
                breaking = slots.Select(Tick).Where(ticks.Contains).ToArray();
                status = null;
            }
            GUI.enabled = enabled;
            Columns(("Item in your bags", 95), ("Gives", 552));
            if (slots.Length == 0) GUI.Label(new Rect(25, 212, 930, 24), "No dungeon gear in your bags. Worn pieces are not listed, and the game's own gear can be sold instead.");
            scroll = BeginList(slots.Length);
            for (int i = 0; i < slots.Length; i++)
            {
                var slot = slots[i];
                float y = i * RowHeight;
                PaintRow(y, i, 934);
                bool ticked = ticks.Contains(Tick(slot));
                if (LootBreakdown.TickBox(new Rect(8, y + 8, 20, 20), ticked, theme)) { if (ticked) ticks.Remove(Tick(slot)); else ticks.Add(Tick(slot)); }
                DrawIcon(slot.MyItem.ItemIcon, new Rect(38, y + 3, 29, 29));
                var former = GUI.contentColor;
                int prize = DungeonLoot.Prize(slot.MyItem), tier = DungeonLoot.ItemTier(slot.MyItem);
                if (prize > 0) GUI.contentColor = RareLootBeam.ColorFor(prize);
                GUI.Label(new Rect(75, y + 3, 454, 28), $"{slot.MyItem.ItemName}  {FusionProgress.Label(slot.Quantity)}{(tier > 0 ? $" · Tier {tier}" : "")}{(EquipmentEnchantments.IsEnchanted(slot.MyItem) ? " · Enchanted" : "")}", theme.RowName);
                GUI.contentColor = former;
                var (shards, essence) = Salvage.Worth(slot.MyItem, slot.Quantity);
                GUI.Label(new Rect(532, y + 3, 215, 28), $"{shards} {EquipmentEnchantments.ShardName(Salvage.KindOf(slot.MyItem))}, {essence} essence");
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
