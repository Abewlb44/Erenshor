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
            foreach (int tier in new[] { 0, 1, 3, 5, 7, 10 })
            {
                var pieces = new List<Item>();
                foreach (var item in tier == 0 ? GameData.ItemDB.ItemDB.Where(item => DungeonLoot.VanillaGear(item) && item.ItemLevel <= level) : DungeonLoot.SamplePieces(tier))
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
                Check(pieces.Count > 100 && Effective(raw) <= 20f && Effective(fused) <= 30f, $"Tier {tier}: no single piece comes near the resistance cap");
                Check(Effective(set) < 55f && Effective(setFused) > 35f && Effective(setFused) < 66f, $"Tier {tier}: a full set built for one resistance is worth it, well below the limit");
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
                        if (!(line[0] == value && Enumerable.Range(1, 10).All(r => name == "resist" ? line[r] >= line[r - 1] && line[r] > value : line[r] > line[r - 1])
                            && line[10] >= Mathf.FloorToInt(value * (name == "weapon damage" || name == "resist" ? 1.45f : 1.9f)) && line[10] <= value * 2.3f + 60))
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
            Check(Mathf.Abs(DungeonLoot.AffixPower(0) - 1f) < .001f && Mathf.Abs(DungeonLoot.AffixPower(10) - 2.5f) < .001f, "affixes are 2.5 times as strong at +10");
            foreach (bool boss in new[] { false, true })
                foreach (var affix in DungeonLoot.AffixPool)
                {
                    var amounts = Enumerable.Range(0, 11).Select(at => DungeonLoot.AffixAmount(affix, at, boss)).ToArray();
                    if (!boss) log($"  affix {DungeonLoot.AffixText(affix, amounts[0])}: T0 {amounts[0]}, T5 {amounts[5]}, T10 {amounts[10]}, T10 +10 {amounts[10] * DungeonLoot.AffixPower(10):0.#}");
                    Check(Enumerable.Range(1, 10).All(at => amounts[at] >= amounts[at - 1]) && amounts[0] >= 1, DungeonLoot.AffixText(affix, amounts[0]) + " never shrinks with the tier");
                }
            float Boss(DungeonLoot.Affix affix, int at) => DungeonLoot.AffixAmount(affix, at, true);
            DungeonLoot.Affix Enchant(EquipmentEnchantments.Kind kind) => DungeonLoot.AffixPool.First(affix => affix.Hook == DungeonLoot.AffixHook.Enchant && affix.Enchant == kind);
            DungeonLoot.Affix Atlas(AtlasStat stat) => DungeonLoot.AffixPool.First(affix => affix.Hook == DungeonLoot.AffixHook.Atlas && affix.Atlas == stat);
            foreach (bool boss in new[] { false, true })
                Check(DungeonLoot.AffixPool.Where(affix => affix.Hook == DungeonLoot.AffixHook.Atlas || affix.Hook == DungeonLoot.AffixHook.Enchant && !EquipmentEnchantments.IsFlat(affix.Enchant))
                    .All(affix => Enumerable.Range(2, 9).All(at => DungeonLoot.AffixAmount(affix, at, boss) > DungeonLoot.AffixAmount(affix, at - 1, boss))), $"every percentage affix grows at every tier ({(boss ? "bosses" : "ordinary enemies")})");
            foreach (var (kind, stat) in new[] { (EquipmentEnchantments.Kind.Rejuvenating, AtlasStat.Healing), (EquipmentEnchantments.Kind.Withering, AtlasStat.PeriodicDamage), (EquipmentEnchantments.Kind.Beastmaster, AtlasStat.CompanionDamage),
                (EquipmentEnchantments.Kind.Guardian, AtlasStat.Guard), (EquipmentEnchantments.Kind.Swiftcast, AtlasStat.CastSpeed), (EquipmentEnchantments.Kind.Spiritual, AtlasStat.ManaRegeneration) })
                Check(Enumerable.Range(1, 10).All(at => Boss(Enchant(kind), at) == Boss(Atlas(stat), at)), $"both {stat} affixes are equally strong ({Boss(Enchant(kind), 10)}% at Tier 10)");
            Check(Boss(Enchant(EquipmentEnchantments.Kind.Arcane), 10) < Boss(Atlas(AtlasStat.FireDamage), 10), "one school gets more than every school at once");
            string mixed = DungeonLoot.RankedLore("Affixes · +3% attack and cast recovery · +20 HP · +3% block chance (blocks halve a physical hit)", 10);
            Check(mixed == "Affixes · +7.5% attack and cast recovery · +39 HP · +7.5% block chance (blocks halve a physical hit)", "tooltip at +10: " + mixed);
            foreach (int at in new[] { 1, 5, 10 })
            {
                float Mean(Item.WeaponType type) => (float)Enumerable.Range(0, 12).SelectMany(family => Enumerable.Range(0, 20).Select(entry => { try { return DungeonLoot.Drop(family, at, entry); } catch (Exception) { return null; } }))
                    .Where(item => item != null && item.WeaponDmg > 0 && item.ThisWeaponType == type).Select(item => item.WeaponDmg).DefaultIfEmpty(0).Average();
                float great = Mean(Item.WeaponType.TwoHandMelee), single = Mean(Item.WeaponType.OneHandMelee);
                Check(great > single * 1.15f, $"Tier {at} greatblades out-damage one-handers ({great:0} against {single:0})");
            }
            string half = DungeonLoot.RankedLore("Affixes · +4.4% healing", 10);
            Check(half == "Affixes · +11% healing", "a decimal affix at +10: " + half);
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
                Check(gained[0] > 0f && gained[10] >= gained[0] * 1.7f && gained[10] <= gained[0] * 2.6f && Enumerable.Range(1, 10).All(r => gained[r] >= gained[r - 1]), $"{label} from affixes grow with rank");
            }
            // Charms: every one can be fused, worn ranks count, and never past the game's limit.
            var charms = GameData.ItemDB.ItemDB.Where(item => CharmRanks.IsCharm(item)).ToArray();
            string[] names = { "Str", "End", "Dex", "Agi", "Int", "Wis", "Cha" };
            float Raw(Item charm, string name) => (float)AccessTools.Field(typeof(Item), name + "Scaling").GetValue(charm);
            foreach (var charm in charms) log($"  charm {charm.ItemName} L{charm.ItemLevel}: {string.Join(" ", names.Concat(new[] { "Mitigation", "Resist" }).Where(name => Raw(charm, name) > 0).Select(name => $"{name} {Raw(charm, name)} -> {CharmRanks.CharmValue(Raw(charm, name), 10)}"))}{(charm.NoTradeNoDestroy ? " no trade" : "")}{(EquipmentFusion.CanFuse(charm) ? "" : " CANNOT FUSE")}");
            Check(charms.Length > 0 && charms.All(charm => EquipmentFusion.CanFuse(charm) || charm.NoTradeNoDestroy), $"charms can be fused ({charms.Count(EquipmentFusion.CanFuse)} of {charms.Length})");
            var worn = inventory.CharmSlot;
            var testCharm = charms.Where(EquipmentFusion.CanFuse).OrderByDescending(charm => names.Sum(name => Raw(charm, name))).First();
            var oldCharm = worn.MyItem; int oldQuality = worn.Quantity;
            var spare = inventory.StoredSlots.First(slot => slot != null && !slot.TrashSlot && slot.MyItem == inventory.Empty);
            int[] Applied() => names.Select(name => (int)AccessTools.Field(typeof(Inventory), name + "ScaleMod").GetValue(inventory)).ToArray();
            int[] Spent() => names.Select(name => (int)AccessTools.Field(typeof(Stats), name + "ScaleSpent").GetValue(player)).ToArray();
            var before = names.Select(name => Raw(testCharm, name)).ToArray();
            var spentBefore = Spent();
            var lines = new List<int[]>();
            foreach (int rank in ranks)
            {
                worn.MyItem = testCharm; worn.Quantity = EquipmentFusion.StandardQuality(rank);
                inventory.UpdatePlayerInventory();
                player.CalcStats();
                yield return null;
                lines.Add(Applied());
            }
            log($"  {testCharm.ItemName} worn, by rank: {string.Join(" | ", lines.Select(line => string.Join("/", line)))}");
            // Rank by rank: exactly 1 more in each stat the charm has, up to the game's limit, and nothing in the others.
            int[] room = names.Select((name, i) => 40 - Convert.ToInt32(AccessTools.Field(typeof(Class), name + "Benefit").GetValue(player.CharacterClass)) - spentBefore[i]).ToArray();
            Check(ranks.All(rank => names.Select((name, i) => lines[rank][i] == (before[i] <= 0f ? 0 : Math.Max((int)before[i], Math.Min((int)before[i] + rank, room[i])))).All(fine => fine)), $"each rank of a worn charm adds 1 to its stats (room {string.Join("/", room)})");
            Check(charms.All(charm => names.Concat(new[] { "Mitigation", "Resist" }).Select(name => Raw(charm, name)).All(value => ranks.All(rank => Mathf.Approximately(CharmRanks.CharmValue(value, rank), value > 0f ? value + rank : value)))), "every charm gains 1 in each of its stats per rank");
            Check(lines[0].Zip(before, (now, value) => now == (int)value).All(same => same) && lines[10].Sum() > lines[5].Sum() && lines[5].Sum() > lines[0].Sum(), "a fused charm gives more when worn");
            Check(names.Select((name, i) => Convert.ToInt32(AccessTools.Field(typeof(Class), name + "Benefit").GetValue(player.CharacterClass)) + lines[10][i] + spentBefore[i] <= 40 || lines[10][i] == (int)before[i]).All(fine => fine)
                && Spent().SequenceEqual(spentBefore), "it stays within the game's limit and keeps the spent points");
            Check(names.Select(name => Raw(testCharm, name)).SequenceEqual(before), "the charm itself is unchanged");
            // Fused in the slot from a copy in the bags.
            worn.Quantity = EquipmentFusion.StandardQuality(0);
            // Copies left from earlier runs would be used first.
            var others = inventory.StoredSlots.Where(slot => slot != null && slot != spare && slot.MyItem == testCharm).Select(slot => (Slot: slot, slot.Quantity)).ToArray();
            foreach (var other in others) other.Slot.MyItem = inventory.Empty;
            spare.MyItem = testCharm; spare.Quantity = 1;
            var merge = EquipmentFusion.Review(inventory, worn);
            Check(merge != null && merge.Commit(inventory) && EquipmentFusion.RankOf(worn.Quantity) == 1 && worn.MyItem == testCharm && spare.MyItem == inventory.Empty, "a worn charm fuses with a copy from the bags");
            if (spare.MyItem == testCharm) spare.MyItem = inventory.Empty;
            foreach (var other in others) { other.Slot.MyItem = testCharm; other.Slot.Quantity = other.Quantity; }
            var window = GameData.ItemInfoWindow;
            if (window != null)
            {
                window.DisplayItem(testCharm, Vector2.zero, EquipmentFusion.StandardQuality(10), inventory);
                string shown = ((TMPro.TMP_Text)AccessTools.Field(typeof(ItemInfoWindow), "Lore").GetValue(window)).text;
                AccessTools.DeclaredMethod(typeof(ItemInfoWindow), "CloseItemWindow")?.Invoke(window, null);
                float most = before.Max();
                log("  tooltip at +10: " + shown.Replace("\n", " | "));
                Check(shown.Contains("+" + CharmRanks.CharmValue(most, 10)), "the tooltip shows the charm's values at its rank");
            }
            worn.MyItem = oldCharm; worn.Quantity = oldQuality;
            inventory.UpdatePlayerInventory();
            Check(DungeonContracts.ShopRank(testCharm, 10) == 10, "the seal shop sells charms up to +10");

            log("  +0:  " + signature.Lore.Replace("\n", " | "));
            log("  +10: " + DungeonLoot.RankedLore(signature.Lore, 10).Replace("\n", " | "));
            log("  pet +10: " + DungeonLoot.RankedLore(DungeonLoot.PetPiece("Krakengard", 0, 5).Lore, 10).Replace("\n", " | "));
            Check(DungeonLoot.RankedLore(signature.Lore, 0) == signature.Lore && DungeonLoot.RankedLore(signature.Lore, 10) != signature.Lore, "the tooltip shows the affixes at the item's rank");
            Check(EquipmentEnchantments.RankedPercent(EquipmentEnchantments.Kind.Arcane, 5, 10) > EquipmentEnchantments.Percent(EquipmentEnchantments.Kind.Arcane, 5) * 1.9f
                && Mathf.Abs(EquipmentEffectScaling.ProgressMultiplier(10, 0f) - 1.95f) < .001f, "enchantments, procs and worn effects grow by the same amount");
        }
    }
}
