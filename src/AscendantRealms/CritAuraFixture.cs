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
    internal static partial class KrakengardFixture
    {
        private static IEnumerable<object> VerifyCritAura(Stats player, string logPath, Action<string> log)
        {
            void Check(bool success, string detail)
            {
                if (!success) throw new InvalidOperationException(detail);
                log("PASS " + detail);
            }
            var worldroot = (WorldrootGameplay)AccessTools.Field(typeof(WorldrootGameplay), "active").GetValue(null);
            var store = AccessTools.Field(typeof(WorldrootGameplay), "store");
            object originalStore = store.GetValue(worldroot);
            var inventory = player.MyInv;
            var slot = inventory.AuraSlot;
            var originalAura = slot.MyItem;
            int quality = slot.Quantity;
            var originalRandom = UnityEngine.Random.state;
            var slots = inventory.EquipmentSlots.Select(entry => (Slot: entry, entry.MyItem, entry.Quantity)).ToArray();
            string scratch = logPath + ".crit-aura";
            try
            {
                var atlas = new GrandAtlas();
                atlas.SetBudget(GrandAtlas.Cap);
                Check(atlas.BuyPath(0, GrandAtlas.ManaSecondary), "Worldroot's aura node allocates normally");
                File.WriteAllText(scratch, "AscendantRealms atlas v4\nxp:" + GrandAtlas.MaxAtlasXp + "\n"
                    + string.Concat(atlas.OrderedAllocations.Select(node => $"{node.Branch}:{node.Node}\n")));
                store.SetValue(worldroot, new AtlasStore(scratch));
                Check(atlas.RawPassive(AtlasStat.AuraPotency) == 8, "One aura node supplies 8% generic potency");
                var auraItems = GameData.ItemDB.ItemDB.Where(item => item && item.Aura && item.RequiredSlot == Item.SlotType.Aura).ToArray();
                var statAura = auraItems.First(item => item.Aura.Wis > 0 || item.Aura.HP > 0 || item.Aura.AC > 0);
                var procAura = auraItems.First(item => item.Aura.AddProc && item.Aura.AddProcChance is > 0 and < 100);
                var resistAura = auraItems.FirstOrDefault(item => item.Aura.MR > 0 || item.Aura.ER > 0 || item.Aura.PR > 0 || item.Aura.VR > 0);
                var previousAura = slot.MyItem?.Aura;
                void EquipAura(Item item)
                {
                    for (int i = player.StatusEffects.Length - 1; i >= 0; i--)
                        if (player.StatusEffects[i]?.Effect == previousAura && previousAura)
                            player.RemoveStatusEffect(i);
                    previousAura = item.Aura;
                    (slot.MyItem, slot.Quantity) = (item, 1);
                    inventory.UpdatePlayerInventory();
                    player.CheckAuras();
                    player.CalcStats();
                }
                foreach (var item in new[] { statAura, procAura, resistAura }.Where(item => item != null).Distinct())
                {
                    EquipAura(item);
                    string summary = worldroot.CurrentAuraBonus();
                    Check(WorldrootGameplay.IsEquippedAura(item.Aura, player)
                        && summary?.StartsWith("Equipped aura · ", StringComparison.Ordinal) == true
                        && !summary.Contains(item.Aura.SpellName), $"{item.Aura.SpellName} receives the same generic aura node");
                    if (item == resistAura)
                    {
                        var fields = new[] { ("seMR", item.Aura.MR), ("seER", item.Aura.ER), ("sePR", item.Aura.PR), ("seVR", item.Aura.VR) };
                        Check(fields.Any(pair => pair.Item2 > 0 && (int)AccessTools.Field(typeof(Stats), pair.Item1).GetValue(player)
                            >= WorldrootGameplay.BoostAuraStat(pair.Item2, 8)), "The equipped resistance aura grants the boosted resistance in native stats");
                    }
                    if (item == procAura)
                        Check(WorldrootGameplay.PreviewStatusProc(item.Aura, player) > item.Aura.AddProcChance,
                            "The equipped proc aura gains proc odds from the same node");
                }

                var eligible = GameData.ItemDB.ItemDB.Where(item => item && EquipmentEnchantments.Eligible(item)).ToArray();
                var head = eligible.First(item => item.RequiredSlot == Item.SlotType.Head
                    && EquipmentEnchantments.Options(item).Contains(EquipmentEnchantments.Kind.SpellPrecision));
                var weapon = eligible.First(item => item.RequiredSlot == Item.SlotType.PrimaryOrSecondary
                    && EquipmentEnchantments.Options(item).Contains(EquipmentEnchantments.Kind.Precise));
                foreach (var entry in slots.Where(entry => EquipmentEnchantments.IsEnchanted(entry.MyItem)))
                    entry.Slot.MyItem = inventory.Empty;
                var headSlot = inventory.EquipmentSlots.First(entry => AccessTools.FieldRefAccess<ItemIcon, Item.SlotType>("ThisSlotType")(entry)
                    == Item.SlotType.Head);
                void Refresh() { inventory.UpdatePlayerInventory(); player.CalcStats(); }
                (headSlot.MyItem, headSlot.Quantity) = (head, 1);
                (inventory.MH.MyItem, inventory.MH.Quantity) = (weapon, 1);
                Refresh();
                float spell = CriticalChanceSheet.DirectSpell(player);
                float melee = CriticalChanceSheet.Melee(player);
                headSlot.MyItem = GameData.ItemDB.GetItemByID(EquipmentEnchantments.VariantId(head.Id, EquipmentEnchantments.Kind.SpellPrecision, 10));
                inventory.MH.MyItem = GameData.ItemDB.GetItemByID(EquipmentEnchantments.VariantId(weapon.Id, EquipmentEnchantments.Kind.Precise, 10));
                Refresh();
                Check(CriticalChanceSheet.DirectSpell(player) > spell && CriticalChanceSheet.Melee(player) > melee,
                    $"Equipped crit affixes changed displayed odds ({spell:0.##}% spell, {melee:0.##}% melee before)");
                var meleeRoll = (Func<Stats, bool>)Delegate.CreateDelegate(typeof(Func<Stats, bool>), AccessTools.Method(typeof(Stats), "isCriticalAttack"));
                UnityEngine.Random.InitState(712);
                int landed = Enumerable.Range(0, 15000).Count(_ => meleeRoll(player));
                float displayedMelee = CriticalChanceSheet.Melee(player);
                Check(Math.Abs(landed / 150f - displayedMelee) < 1.5f,
                    $"Native melee rolls matched the sheet ({landed / 150f:0.##}% observed, {displayedMelee:0.##}% displayed)");
                Check(Math.Abs(CriticalChanceSheet.ExpectedMelee(180, 1, 0, 3, 90) - 90) < .001f,
                    "High Dexterity and additional chance respect the native roll ceiling");
                inventory.ForceOpenInv();
                GameData.PlayerStatDisp.UpdateDisplayStats();
                yield return new WaitForSecondsRealtime(.5f);
                var rows = inventory.InvWindow.GetComponentsInChildren<TMP_Text>()
                    .Where(row => row.name == "Atlas Spell Crit" || row.name == "Atlas Melee Crit").ToArray();
                foreach (var row in rows) row.ForceMeshUpdate();
                Check(rows.Length == 2 && rows.All(row => row.text.EndsWith("%") && !row.isTextTruncated),
                    $"Both crit chances fit on the Equipment sheet ({string.Join(" | ", rows.Select(row => row.text))})");
            }
            finally
            {
                UnityEngine.Random.state = originalRandom;
                store.SetValue(worldroot, originalStore);
                foreach (var entry in slots) (entry.Slot.MyItem, entry.Slot.Quantity) = (entry.MyItem, entry.Quantity);
                (slot.MyItem, slot.Quantity) = (originalAura, quality);
                inventory.UpdatePlayerInventory();
                player.CalcStats();
            }
        }
    }
}
#endif
