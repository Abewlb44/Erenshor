#if KRAKENGARD_FIXTURE
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using TMPro;
using UnityEngine;

namespace AscendantRealms
{
    internal static partial class DungeonLoot
    {
        internal static IEnumerable<(string Dungeon, int Tier, Item Item)> WornTestItems(IEnumerable<string> ids)
        {
            foreach (string id in ids.Distinct())
            {
                if (!Decode(id, out var table, out _, out int tier, out _, out _)) continue;
                var item = GameData.ItemDB.GetItemByID(id);
                if (item?.WornEffect) yield return (table.Name, tier, item);
            }
        }
    }

    internal static partial class KrakengardFixture
    {
        private static IEnumerable<object> VerifyDungeonWorn(Stats player, Action<string> log)
        {
            string directory = Directory.GetParent(Application.dataPath).FullName;
            var drops = DungeonLoot.WornTestItems(File.ReadLines(Path.Combine(directory, "Dungeon-worn-item-ids.txt"))).ToArray();
            using (var csv = new StreamWriter(Path.Combine(directory, "Dungeon-worn-effects.csv")))
            {
                csv.WriteLine("Dungeon,Tier,Item,Effect,Worn description,ID");
                foreach (var drop in drops.OrderBy(drop => drop.Dungeon).ThenBy(drop => drop.Tier))
                {
                    var effect = drop.Item.WornEffect;
                    csv.WriteLine($"{drop.Dungeon},{drop.Tier},{drop.Item.ItemName},{effect.SpellName},{effect.SpellDesc},{drop.Item.Id}");
                }
            }
            var variants = drops.GroupBy(drop => drop.Item.WornEffect.Id).Select(group => group.First()).ToArray();
            var inventory = player.MyInv;
            var saved = inventory.EquipmentSlots.Select(slot => (Slot: slot, Item: slot.MyItem, Quality: slot.Quantity)).ToArray();
            var slotKind = AccessTools.FieldRefAccess<ItemIcon, Item.SlotType>("ThisSlotType");
            void Refresh() { inventory.UpdatePlayerInventory(); player.CheckAuras(); player.CalcStats(); }
            int hp = player.CurrentHP, mana = player.CurrentMana;
            string[] statusFields = { "seAC", "seHP", "seWis", "seEnd", "seMR", "seER", "sePR", "seVR", "seDS", "seAtkMod" };
            var fields = statusFields.Select(name => AccessTools.Field(typeof(Stats), name)).ToArray();
            int[] Read() => fields.Select(field => (int)field.GetValue(player)).ToArray();
            int[] ReadSheet() => new[] { player.GetCurrentAC(), player.CurrentMaxHP, player.GetCurrentWis(),
                player.GetCurrentEnd(), player.GetCurrentMR(), player.GetCurrentER(), player.GetCurrentPR(), player.GetCurrentVR(),
                player.GetCurrentDS(), player.AtkRollModifier };
            try
            {
                foreach (var slot in saved) { slot.Slot.MyItem = inventory.Empty; slot.Slot.Quantity = 1; }
                Refresh();
                foreach (var drop in variants)
                {
                    var item = drop.Item;
                    var effect = item.WornEffect;
                    if (GameData.SpellDatabase.GetSpellByID(effect.Id) != effect || GameData.ItemDB.GetItemByID(item.Id) != item
                        || !item.Lore.Contains(effect.SpellDesc))
                        throw new InvalidOperationException($"{item.ItemName} lost its tooltip or stable item/effect identity.");
                    var slot = item.RequiredSlot is Item.SlotType.Primary or Item.SlotType.PrimaryOrSecondary
                        ? inventory.MH : item.RequiredSlot == Item.SlotType.Secondary
                            ? inventory.OH : inventory.EquipmentSlots.First(entry => slotKind(entry) == item.RequiredSlot);
                    slot.MyItem = item;
                    try
                    {
                        item.WornEffect = null;
                        Refresh();
                        var before = Read();
                        var beforeSheet = ReadSheet();
                        item.WornEffect = effect;
                        Refresh();
                        var after = Read();
                        var afterSheet = ReadSheet();
                        var expected = new[] { effect.AC, effect.HP, effect.Wis, effect.End,
                            effect.MR, effect.ER, effect.PR, effect.VR, effect.DamageShield, effect.AtkRollModifier };
                        if (!player.StatusEffects.Any(status => status?.Effect == effect && status.Duration > 0))
                            throw new InvalidOperationException($"{effect.SpellName} did not apply on {item.ItemName}.");
                        for (int i = 0; i < expected.Length; i++)
                            if (expected[i] > 0 && after[i] - before[i] != expected[i])
                                throw new InvalidOperationException($"{item.ItemName} {effect.SpellName}: field {i} added {after[i] - before[i]}, expected {expected[i]}.");
                            else if (expected[i] > 0 && afterSheet[i] < beforeSheet[i])
                                throw new InvalidOperationException($"{effect.SpellName} lowered displayed {statusFields[i]}.");
                        if (effect.TargetHealing > 0)
                        {
                            player.CurrentHP = player.CurrentMaxHP / 2;
                            int previous = player.CurrentHP;
                            player.TickEffects(false);
                            if (player.CurrentHP - previous != effect.TargetHealing)
                                throw new InvalidOperationException($"{effect.SpellName} healed {player.CurrentHP - previous}, expected {effect.TargetHealing}.");
                        }
                        item.WornEffect = null;
                        Refresh();
                        if (!Read().SequenceEqual(before) || !ReadSheet().SequenceEqual(beforeSheet)
                            || player.StatusEffects.Any(status => status?.Effect == effect && status.Duration > 0))
                            throw new InvalidOperationException($"{effect.SpellName} remained active after removal.");
                        if (drop.Tier == 1 || drop.Tier == 10)
                            log($"PASS {drop.Dungeon} T{drop.Tier} · {effect.SpellName} · {effect.SpellDesc}");
                    }
                    finally
                    {
                        item.WornEffect = effect;
                        slot.MyItem = inventory.Empty;
                        Refresh();
                    }
                    yield return null;
                }
                log($"PASS {variants.Length} distinct worn variants equipped, scaled, resolved, and cleared on removal.");

                var sample = drops.First(drop => drop.Item.Lore.Contains("On hit ·")).Item;
                var details = GameData.ItemInfoWindow;
                var close = AccessTools.DeclaredMethod(typeof(ItemInfoWindow), "CloseItemWindow");
                close.Invoke(details, null);
                details.DisplayItem(sample, new Vector2(Screen.width * .4f, Screen.height * .6f), 1, inventory);
                Canvas.ForceUpdateCanvases();
                var window = (GameObject)AccessTools.Field(typeof(ItemInfoWindow), "ParentWindow").GetValue(details);
                if (!window.GetComponentsInChildren<TMP_Text>()
                    .Any(label => label.isActiveAndEnabled && label.text.Contains(sample.WornEffect.SpellDesc) && label.text.Contains("On hit ·")))
                    throw new InvalidOperationException("The item hover did not show the worn effect alongside the proc.");
                close.Invoke(details, null);
                log("PASS A native item hover showed the worn effect and on-hit proc together.");

                var regen = drops.Where(drop => drop.Item.WornEffect.SpellName == "Minor Regeneration").ToArray();
                var low = regen.First(drop => drop.Tier == 1).Item;
                var high = regen.First(drop => drop.Tier == 10 && drop.Item.RequiredSlot != low.RequiredSlot).Item;
                var lowSlot = inventory.EquipmentSlots.First(slot => slotKind(slot) == low.RequiredSlot);
                var highSlot = inventory.EquipmentSlots.First(slot => slotKind(slot) == high.RequiredSlot);
                lowSlot.MyItem = low;
                highSlot.MyItem = high;
                Refresh();
                if (inventory.WornEffects.Count != 1 || inventory.WornEffects[0] != high.WornEffect)
                    throw new InvalidOperationException("Two versions of the same worn effect stacked.");
                highSlot.MyItem = inventory.Empty;
                Refresh();
                if (!player.StatusEffects.Any(status => status?.Effect == low.WornEffect && status.Duration > 0)
                    || player.StatusEffects.Any(status => status?.Effect == high.WornEffect && status.Duration > 0))
                    throw new InvalidOperationException("Removing the highest worn effect did not restore the lower tier.");
                log("PASS Duplicate regeneration used only the stronger copy and restored the weaker equipped copy after removal.");
            }
            finally
            {
                foreach (var slot in saved) { slot.Slot.MyItem = slot.Item; slot.Slot.Quantity = slot.Quality; }
                Refresh();
                player.CurrentHP = Math.Min(hp, player.CurrentMaxHP);
                player.CurrentMana = Math.Min(mana, player.GetCurrentMaxMana());
            }
        }
    }
}
#endif
