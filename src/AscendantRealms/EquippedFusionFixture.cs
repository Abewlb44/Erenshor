#if KRAKENGARD_FIXTURE
using System;
using System.Collections.Generic;
using System.Linq;

namespace AscendantRealms
{
    internal static partial class KrakengardFixture
    {
        private static void VerifyChestRingFusion(Inventory inventory, NPC[] enemies, Action<string> log)
        {
            UnityEngine.Random.InitState(760);
            var rewards = new List<(Item Item, int Quality)>();
            foreach (var enemy in enemies.Where(npc => npc.NPCName is "Overseer Orlok" or "Molorai Captain Sigrid"))
                for (int i = 0; i < 80; i++) DungeonClear.Reroll(enemy.GetComponent<LootTable>(), 0, rewards);
            var rings = rewards.Where(reward => reward.Item.ItemName == "Vithean Sea Salt Ring" && reward.Quality == 1).ToArray();
            if (rings.Length < 3) throw new InvalidOperationException("Insufficient real chest-rerolled Vithean Sea Salt Rings.");
            var ring = rings[0].Item;
            log($"Chest generated {rings.Length} base Vithean Sea Salt Rings. No-trade/no-destroy {ring.NoTradeNoDestroy}, unique {ring.Unique}, template {ring.Template}.");
            var worn = inventory.EquipmentSlots.First(slot => slot.ThisSlotType == Item.SlotType.Ring);
            var slots = inventory.StoredSlots.Concat(inventory.EquipmentSlots).Where(slot => slot && !slot.TrashSlot).Distinct().ToArray();
            var before = slots.Select(slot => (slot.MyItem, slot.Quantity)).ToArray();
            IEnumerable<ItemIcon> BackpackRings() => inventory.StoredSlots.Where(slot => slot && slot.MyItem?.Id == ring.Id);
            try
            {
                foreach (var slot in slots) (slot.MyItem, slot.Quantity) = (inventory.Empty, 1);
                if (!inventory.AddItemToInv(rings[0].Item, rings[0].Quality)
                    || !inventory.AddItemToInv(rings[1].Item, rings[1].Quality))
                    throw new InvalidOperationException("The chest pickup could not award both base rings.");
                var legacyCopy = BackpackRings().Last();
                legacyCopy.Quantity = 0;
                if (EquipmentFusion.Options(inventory).Single(entry => entry.Slot.MyItem.Id == ring.Id).Count != 0)
                    throw new InvalidOperationException("The legacy raw rank should not count as a matching copy before repair.");
                inventory.UpdatePlayerInventory();
                var option = EquipmentFusion.Options(inventory).Single(entry => entry.Slot.MyItem.Id == ring.Id);
                if (option.Worn || option.Count != 1 || option.Required != 1)
                    throw new InvalidOperationException("The fusion list did not show both backpack copies together.");
                var single = EquipmentFusion.Review(inventory, option.Slot);
                if (single == null || !single.Commit(inventory))
                    throw new InvalidOperationException("Review Merge could not upgrade the repaired pair of backpack rings.");
                var upgraded = BackpackRings().Single();
                if (upgraded.Quantity != EquipmentFusion.StandardQuality(1))
                    throw new InvalidOperationException("The repaired ring pair did not produce +1.");
                log("PASS Druido's saved Base and raw-zero backpack pair was reproduced. After refresh, Fusion showed the matching copy and Review Merge produced +1.");

                (worn.MyItem, worn.Quantity) = (upgraded.MyItem, upgraded.Quantity);
                (upgraded.MyItem, upgraded.Quantity) = (inventory.Empty, 1);
                if (!inventory.AddItemToInv(rings[2].Item, EquipmentFusion.StandardQuality(1)))
                    throw new InvalidOperationException("Could not stage a matching +1 copy.");
                var bulk = EquipmentFusion.ReviewAll(inventory);
                if (bulk?.IncludesEquipped != true || bulk.CopyCount != 1 || bulk.EquippedConsumed != 0
                    || !bulk.Commit(inventory) || worn.MyItem != ring || worn.Quantity != EquipmentFusion.StandardQuality(2)
                    || BackpackRings().Any())
                    throw new InvalidOperationException("Merge All could not upgrade the equipped ring with two +1 copies.");
                log("PASS Merge All consumed the matching +1 copy and upgraded the same equipped ring to +2.");
            }
            finally
            {
                for (int i = 0; i < slots.Length; i++)
                    (slots[i].MyItem, slots[i].Quantity) = before[i];
                inventory.UpdatePlayerInventory();
            }
        }
    }
}
#endif
