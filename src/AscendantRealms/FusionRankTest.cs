using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace AscendantRealms
{
    // Part of contracts=1 in the live test: every fusion rank makes real items, their affixes, enchantments and effects stronger.
    internal static class FusionRankTest
    {
        // items=1: resistance across every generated piece. No single piece may come near the cap; a full set can.
        internal static IEnumerable<object> ResistSteps(Stats player, Action<string> log, Action<bool, string> Check)
        {
            int level = 35;
            int Most(Item item, int quality) => new[] { item.MR, item.ER, item.PR, item.VR }.Max(value => item.CalcResists(value, quality));
            float previous = float.MaxValue;
            foreach (int tier in new[] { 1, 3, 5, 7, 10 })
            {
                var pieces = new List<Item>();
                foreach (var item in DungeonLoot.SamplePieces(tier))
                {
                    pieces.Add(item);
                    if (pieces.Count % 100 == 0) yield return null;
                }
                yield return null;
                float Effective(float raw) => DefensePressure.EffectiveResistPercent(raw, level, tier, 0f);
                var best = pieces.OrderByDescending(item => Most(item, 1)).First();
                int raw = Most(best, 1), fused = Most(best, EquipmentFusion.StandardQuality(10));
                // The best piece of each slot for one resistance, as a set built for it.
                float SetOf(int quality) => pieces.GroupBy(item => item.RequiredSlot).Sum(group => (float)group.Max(item => item.CalcResists(item.MR, quality)));
                float set = SetOf(1), setFused = SetOf(EquipmentFusion.StandardQuality(10));
                log($"  Tier {tier}: {pieces.Count} pieces, average {pieces.Average(item => Most(item, 1)):0.0}, strongest {best.ItemName} {raw} ({Effective(raw):0}%), +10 {fused} ({Effective(fused):0}%);"
                    + $" best magic resist set {set:0} ({Effective(set):0}%), +10 {setFused:0} ({Effective(setFused):0}%)");
                Check(pieces.Count > 100 && Effective(raw) <= 20f && Effective(fused) <= 40f, $"Tier {tier}: no single piece comes near the resistance cap");
                Check(Effective(setFused) > 50f, $"Tier {tier}: a set built for a resistance still reaches the soft cap");
                float share = Effective(100f);
                Check(share < previous, $"100 resistance counts for less at Tier {tier} ({share:0}%)");
                previous = share;
            }
        }

        internal static IEnumerable<object> Steps(string scene, Stats player, Action<string> log, Action<bool, string> Check)
        {
            var ranks = Enumerable.Range(0, EquipmentFusion.MaxRank + 1).ToArray();
            Check(Mathf.Abs(EquipmentFusion.Growth(5) - .35f) < .001f && Mathf.Abs(EquipmentFusion.Growth(10) - .95f) < .001f
                && ranks.Skip(2).All(r => EquipmentFusion.Growth(r) - EquipmentFusion.Growth(r - 1) > EquipmentFusion.Growth(r - 1) - EquipmentFusion.Growth(r - 2)), "each rank adds more than the last");

            // Every kind of value on an ordinary item and on a dungeon item.
            var vanilla = GameData.ItemDB.ItemDB.First(item => DungeonLoot.VanillaGear(item) && item.WeaponDmg > 5);
            var tiered = Enumerable.Range(0, 6).Select(family => DungeonLoot.Drop(family, 5, 0)).First(item => item != null);
            var kinds = new (string Name, Func<Item, int, int, int> Calc)[]
            {
                ("stat", (item, value, quality) => item.CalcStat(value, quality)), ("AC", (item, value, quality) => item.CalcAC(value, quality)),
                ("HP", (item, value, quality) => item.CalcACHPMC(value, quality)), ("Resonance", (item, value, quality) => item.CalcRes(value, quality)),
                ("resist", (item, value, quality) => item.CalcResists(value, quality)), ("weapon damage", (item, value, quality) => item.CalcDmg(value, quality))
            };
            foreach (var item in new[] { vanilla, tiered })
                foreach (var (name, calc) in kinds)
                    foreach (int value in new[] { 1, 7, 40, 300 })
                    {
                        var line = ranks.Select(rank => calc(item, value, EquipmentFusion.StandardQuality(rank))).ToArray();
                        if (item == vanilla && value >= 40) log($"  {name} {value}: {string.Join(" ", line)}");
                        if (!(line[0] == value && Enumerable.Range(1, 10).All(r => line[r] > line[r - 1])
                            && line[10] >= Mathf.FloorToInt(value * (name == "weapon damage" ? 1.45f : 1.9f)) && line[10] <= value * 2.3f + 60))
                            Check(false, $"{item.ItemName} {name} {value} grows every rank: {string.Join(" ", line)}");
                    }
            Check(true, "stats, AC, HP, mana, Resonance, resists and weapon damage were read at every rank");
            var ascended = Enumerable.Range(5, 6).Select(rank => vanilla.CalcStat(100, rank == 5 ? EquipmentFusion.AscendedQuality : 20 + rank)).ToArray();
            log("  Ascended stat 100: " + string.Join(" ", ascended));
            Check(ascended[0] == 200 && Enumerable.Range(1, 5).All(i => ascended[i] > ascended[i - 1]), "Ascended items keep their own growth");

            // Worn: affixes, attunement, signature and pet bonuses.
            var inventory = GameData.PlayerInv;
            ItemIcon SlotFor(Item item) => inventory.EquipmentSlots.FirstOrDefault(icon => icon != null
                && DungeonLoot.SlotFits(item.RequiredSlot, AccessTools.FieldRefAccess<ItemIcon, Item.SlotType>("ThisSlotType")(icon)));
            int Totals() => Enumerable.Range(0, AtlasPassives.Count).Sum(stat => DungeonLoot.AttunedBonus((AtlasStat)stat));
            float Enchants() => Enum.GetValues(typeof(EquipmentEnchantments.Kind)).Cast<EquipmentEnchantments.Kind>()
                .Where(kind => kind != EquipmentEnchantments.Kind.Vampiric).Sum(kind => EquipmentEnchantments.RawBonus(player, kind));
            int own = Array.FindIndex(new[] { 0, 1, 2, 3, 4, 5, 6 }, index => DungeonLoot.SignaturePiece("Krakengard", 5, index)?.Lore.Contains(player.CharacterClass.DisplayName + " signature ·") == true);
            var signature = DungeonLoot.SignaturePiece("Krakengard", 5, Math.Max(0, own));
            var enchanting = Enumerable.Range(0, 6).SelectMany(family => Enumerable.Range(0, 3).Select(entry => DungeonLoot.Drop(family, 5, entry)))
                .First(item => item != null && SlotFor(item) != null && DungeonLoot.ItemAffixes(item).Any(affix => affix.Affix.Hook == DungeonLoot.AffixHook.Enchant
                    && affix.Affix.Enchant != EquipmentEnchantments.Kind.Vampiric));
            foreach (var (piece, read, label) in new (Item, Func<float>, string)[]
                { (signature, () => Totals(), "constellation stats"), (enchanting, Enchants, "enchantment stats"), (DungeonLoot.PetPiece("Krakengard", 0, 5), () => Totals(), "pet stats") })
            {
                var slot = SlotFor(piece);
                Check(slot != null, "a slot for " + piece.ItemName);
                if (slot == null) continue;
                var was = slot.MyItem; int quality = slot.Quantity;
                void Wear(Item item, int amount) { slot.MyItem = item; slot.Quantity = amount; inventory.UpdatePlayerInventory(); EquipmentEnchantments.Invalidate(); }
                Wear(inventory.Empty, 1);
                yield return null;
                float bare = read();
                var gained = new List<float>();
                foreach (int rank in ranks) { Wear(piece, EquipmentFusion.StandardQuality(rank)); yield return null; gained.Add(read() - bare); }
                Wear(was, quality);
                yield return null;
                log($"  {piece.ItemName}, {label} by rank: {string.Join(" ", gained.Select(value => value.ToString("0.#")))}");
                Check(gained[0] > 0f && gained[10] >= gained[0] * 1.7f && gained[10] <= gained[0] * 2.2f && Enumerable.Range(1, 10).All(r => gained[r] >= gained[r - 1]), $"{label} from affixes grow with rank");
            }
            log("  +0:  " + signature.Lore.Replace("\n", " | "));
            log("  +10: " + DungeonLoot.RankedLore(signature.Lore, 10).Replace("\n", " | "));
            log("  pet +10: " + DungeonLoot.RankedLore(DungeonLoot.PetPiece("Krakengard", 0, 5).Lore, 10).Replace("\n", " | "));
            Check(DungeonLoot.RankedLore(signature.Lore, 0) == signature.Lore && DungeonLoot.RankedLore(signature.Lore, 10) != signature.Lore, "the tooltip shows the affixes at the item's rank");
            Check(EquipmentEnchantments.RankedPercent(EquipmentEnchantments.Kind.Arcane, 5, 10) > EquipmentEnchantments.Percent(EquipmentEnchantments.Kind.Arcane, 5) * 1.9f
                && Mathf.Abs(EquipmentEffectScaling.ProgressMultiplier(10, 0f) - 1.95f) < .001f, "enchantments, procs and worn effects grow by the same amount");
        }
    }
}
