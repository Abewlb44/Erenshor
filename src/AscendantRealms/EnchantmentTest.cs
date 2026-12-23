using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace AscendantRealms
{
    // Part of gear=1: every stat, damage type and buff has an enchantment, it fits something, and wearing it changes the stat it names.
    internal static class EnchantmentTest
    {
        internal static IEnumerable<object> Steps(Stats player, Action<ItemIcon, Item> wear, List<Item> pieces, string home, Action<string> log, Action<bool, string> Check)
        {
            const int tier = 4;
            var caster = player.Myself;
            var bags = GameData.PlayerInv;
            var kinds = (EquipmentEnchantments.Kind[])Enum.GetValues(typeof(EquipmentEnchantments.Kind));
            Check(kinds.All(kind => EquipmentEnchantments.Description(kind, 5).Length > 10 && EquipmentEnchantments.Percent(kind, 1) > 0f
                && Enumerable.Range(2, 9).All(at => EquipmentEnchantments.Percent(kind, at) >= EquipmentEnchantments.Percent(kind, at - 1))), $"{kinds.Length} enchantments, each growing with its tier");
            var schools = Enumerable.Range((int)AtlasStat.LightningDamage, 9).Select(index => (AtlasStat)index).ToArray();
            var gear = pieces.Where(EquipmentEnchantments.Eligible).ToList();
            var fits = kinds.ToDictionary(kind => kind, kind => gear.FirstOrDefault(item => EquipmentEnchantments.Options(item).Contains(kind)
                && item.RequiredSlot != Item.SlotType.Secondary && !item.Relic));
            foreach (var kind in kinds.Where(kind => fits[kind] == null)) fits[kind] = gear.FirstOrDefault(item => EquipmentEnchantments.Options(item).Contains(kind));
            Check(fits.All(entry => entry.Value != null), "each fits some equipment" + string.Join("", fits.Where(entry => entry.Value == null).Select(entry => " " + entry.Key)));
            int most = gear.GroupBy(item => (item.RequiredSlot, item.ThisWeaponType, item.Shield, item.IsWand, item.WeaponDmg > 0)).Max(group =>
                EquipmentEnchantments.Options(group.First()).GroupBy(EquipmentEnchantments.CategoryOf).Max(category => category.Count()));
            Check(most <= 12, $"at most {most} effects in one category, and the altar has room for 12");
            yield return null;

            var atlas = UnityEngine.Object.FindObjectOfType<AscendantRealmsPlugin>();
            var foe = UnityEngine.Object.FindObjectsOfType<NPC>().FirstOrDefault(npc => DungeonClear.Combatant(npc) && npc.GetComponent<Character>()?.Alive == true && npc.AggroTable != null);
            float Raw(AtlasStat stat) => DungeonLoot.AttunedBonus(stat);
            var dodge = AccessTools.DeclaredMethod(typeof(FusionGameplay), "PlayerDodgeRoll");
            var extraStrike = AccessTools.DeclaredMethod(typeof(FusionGameplay), "RollRebirthExtraStrike");
            float School(AtlasStat school) => WorldrootGameplay.StackedSpellDamage(player, "-", false, school) - WorldrootGameplay.StackedSpellDamage(player, "-", false);
            var read = new Dictionary<EquipmentEnchantments.Kind, Func<float>>
            {
                [EquipmentEnchantments.Kind.Stormbound] = () => School(AtlasStat.LightningDamage), [EquipmentEnchantments.Kind.Blazing] = () => School(AtlasStat.FireDamage),
                [EquipmentEnchantments.Kind.Frostbound] = () => School(AtlasStat.FrostDamage), [EquipmentEnchantments.Kind.Tidal] = () => School(AtlasStat.WaterDamage),
                [EquipmentEnchantments.Kind.Venomous] = () => School(AtlasStat.PoisonDamage), [EquipmentEnchantments.Kind.Astral] = () => School(AtlasStat.ArcaneDamage),
                [EquipmentEnchantments.Kind.Eldritch] = () => School(AtlasStat.MagicDamage), [EquipmentEnchantments.Kind.Abyssal] = () => School(AtlasStat.VoidDamage),
                [EquipmentEnchantments.Kind.Sanguine] = () => School(AtlasStat.BloodDamage),
                [EquipmentEnchantments.Kind.Primal] = () => DungeonLoot.SignatureSpellBonus(player, "-", false, null, GameData.DamageType.Elemental) - DungeonLoot.SignatureSpellBonus(player, "-", false, null, GameData.DamageType.Magic),
                [EquipmentEnchantments.Kind.Empowered] = () => RebirthBonuses.DamagePercent(player), [EquipmentEnchantments.Kind.Focused] = () => EquipmentEnchantments.Bonus(player, EquipmentEnchantments.Kind.Focused),
                [EquipmentEnchantments.Kind.Piercing] = () => player.ArmorPenPercentage, [EquipmentEnchantments.Kind.Unravelling] = () => RebirthBonuses.SpellPenetration(player),
                [EquipmentEnchantments.Kind.Flurry] = () => Enumerable.Range(0, 20000).Count(_ => (bool)extraStrike.Invoke(null, new object[] { 99, 0, 100, player })) / 200f,
                [EquipmentEnchantments.Kind.Fateful] = () => DungeonGearBonuses.AdjustProcChance(10f, player), [EquipmentEnchantments.Kind.Brisk] = () => Raw(AtlasStat.Recovery),
                [EquipmentEnchantments.Kind.Ironclad] = () => Raw(AtlasStat.Armor), [EquipmentEnchantments.Kind.Bulwark] = () => DungeonLoot.BlockChance(),
                [EquipmentEnchantments.Kind.Elusive] = () => (int)dodge.Invoke(null, new object[] { 5, caster }), [EquipmentEnchantments.Kind.Thorned] = () => player.GetCurrentDS(),
                [EquipmentEnchantments.Kind.Prismatic] = () => new[] { player.GetCurrentMR(), player.GetCurrentER(), player.GetCurrentPR(), player.GetCurrentVR() }.Sum() / 4f,
                [EquipmentEnchantments.Kind.Renewing] = () => Raw(AtlasStat.Regeneration), [EquipmentEnchantments.Kind.Merciful] = () => HealingCriticals.Chances(caster, false).Critical,
                [EquipmentEnchantments.Kind.Thrifty] = () => Raw(AtlasStat.ManaEfficiency), [EquipmentEnchantments.Kind.Packguard] = () => Raw(AtlasStat.CompanionGuard),
                [EquipmentEnchantments.Kind.Hearty] = () => DungeonLoot.PetBonus(DungeonLoot.PetStat.Health), [EquipmentEnchantments.Kind.Feral] = () => DungeonLoot.PetBonus(DungeonLoot.PetStat.Haste),
                [EquipmentEnchantments.Kind.Savage] = () => DungeonLoot.PetBonus(DungeonLoot.PetStat.Critical), [EquipmentEnchantments.Kind.Rending] = () => DungeonLoot.PetBonus(DungeonLoot.PetStat.CriticalDamage),
                [EquipmentEnchantments.Kind.Leeching] = () => DungeonLoot.PetBonus(DungeonLoot.PetStat.Leech), [EquipmentEnchantments.Kind.Auric] = () => Raw(AtlasStat.AuraPotency),
                [EquipmentEnchantments.Kind.Learned] = () => 100f * RebirthBonuses.XpMultiplier(player), [EquipmentEnchantments.Kind.Enduring] = () => player.CurrentMaxStamina,
                [EquipmentEnchantments.Kind.Defiant] = () =>
                {
                    if (foe == null) return 0f;
                    foe.AggroTable.Clear();
                    foe.ManageAggro(1000, caster);
                    float hate = (foe.GetAggroSlot(caster)?.Hate ?? 0) / 10f;
                    foe.AggroTable.Clear();
                    return hate;
                }
            };
            var added = kinds.Where(kind => kind > EquipmentEnchantments.Kind.Haste).ToArray();
            Check(added.All(read.ContainsKey), "every new enchantment has a reading");
            // Every enchantment, old and new, moves a line of the stat sheet, unless the equipment panel already shows its stat.
            var plugin = UnityEngine.Object.FindObjectOfType<AscendantRealmsPlugin>();
            var fusionGame = (FusionGameplay)AccessTools.Field(typeof(AscendantRealmsPlugin), "fusion").GetValue(plugin);
            var world = (WorldrootGameplay)AccessTools.Field(typeof(AscendantRealmsPlugin), "worldroot").GetValue(plugin);
            string[] Sheet() => StatSheet.Read(player, world.CurrentAtlas, fusionGame).SelectMany(group => group.Rows.Select(entry => group.Title + "|" + entry.Name + "|" + entry.Value)).ToArray();
            var onPanel = new[] { EquipmentEnchantments.Kind.Vitality, EquipmentEnchantments.Kind.Reservoir, EquipmentEnchantments.Kind.Plated, EquipmentEnchantments.Kind.Resonant, EquipmentEnchantments.Kind.Assault };
            var unseen = new List<string>();
            foreach (var kind in kinds.Where(kind => fits[kind] != null))
            {
                var item = fits[kind];
                var slot = bags.EquipmentSlots.FirstOrDefault(one => one != null && (one.ThisSlotType == item.RequiredSlot
                    || item.RequiredSlot == Item.SlotType.PrimaryOrSecondary && one.ThisSlotType == Item.SlotType.Primary));
                if (slot == null) { unseen.Add(kind + " (no slot)"); continue; }
                var (was, count) = (slot.MyItem, slot.Quantity);
                wear(slot, item);
                yield return null;
                var before = Sheet();
                wear(slot, GameData.ItemDB.GetItemByID(EquipmentEnchantments.AffixId(item.Id, kind, tier, EquipmentEnchantments.Primary.Charisma, "")));
                player.CalcStats();
                yield return new WaitForSeconds(.05f);
                var moved = Sheet().Except(before).Select(entry => entry.Substring(entry.IndexOf('|') + 1).Replace("|", " ")).ToArray();
                if (moved.Length == 0 && !onPanel.Contains(kind)) unseen.Add(kind.ToString());
                log($"  sheet {kind}: {string.Join(", ", moved.Take(4))}");
                wear(slot, was);
                slot.Quantity = count;
            }
            Check(unseen.Count == 0, "the stat sheet shows every enchantment" + string.Join("", unseen.Select(name => " " + name)));
            // Every spell an item can be enchanted for: its line appears, and moves as much as the cast itself.
            {
                var helm = fits.Values.First(item => item != null && item.RequiredSlot == Item.SlotType.Head);
                var slot = bags.EquipmentSlots.First(one => one != null && one.ThisSlotType == Item.SlotType.Head);
                var (was, count) = (slot.MyItem, slot.Quantity);
                StatSheet.Row? Line(string name) => StatSheet.Read(player, world.CurrentAtlas, fusionGame).First(group => group.Title == StatSheet.SingleSpells)
                    .Rows.Where(entry => entry.Name == name).Select(entry => (StatSheet.Row?)entry).FirstOrDefault();
                float Shown(string id) => fusionGame.SpellRaises(player).Where(one => one.Id == id).Select(one => one.Percent).DefaultIfEmpty(-1f).First();
                var ids = EquipmentEnchantments.TertiaryOptions(null);
                var off = new List<string>();
                foreach (string id in ids)
                {
                    string name = FusionGameplay.SpellNameFromId(id);
                    int[] tiers = { 1, 10 };
                    var shown = new float[2]; var cast = new float[2]; bool listed = true;
                    for (int i = 0; i < 2; i++)
                    {
                        wear(slot, GameData.ItemDB.GetItemByID(EquipmentEnchantments.AffixId(helm.Id, EquipmentEnchantments.Kind.Thrifty, tiers[i], EquipmentEnchantments.Primary.Charisma, id)));
                        yield return null;
                        shown[i] = Shown(id); cast[i] = fusionGame.SpellPayloadForTest(player, id);
                        listed &= shown[i] > 0f && Line(name) != null;
                    }
                    float sheet = (100f + shown[1]) / (100f + shown[0]), real = cast[1] / cast[0];
                    if (!listed || sheet <= 1f || Mathf.Abs(sheet / real - 1f) > .004f) off.Add($"{name} (sheet ×{sheet:0.000}, cast ×{real:0.000}, listed {listed})");
                }
                Check(ids.Length > 10 && off.Count == 0, $"each of {ids.Length} spells gets a line that follows its real damage" + string.Join("", off.Take(8).Select(one => " · " + one)));
                string sample = ids.FirstOrDefault(id => FusionGameplay.SpellNameFromId(id) == "Wither") ?? ids[0];
                wear(slot, GameData.ItemDB.GetItemByID(EquipmentEnchantments.AffixId(helm.Id, EquipmentEnchantments.Kind.Thrifty, tier, EquipmentEnchantments.Primary.Charisma, sample)));
                yield return null;
                foreach (var raise in fusionGame.SpellRaises(player).Take(6)) log($"  {raise.Name} +{raise.Percent:0.#}%: {raise.Detail}");
                plugin.ShowStatSheetForTest(true, 0f);
                yield return new WaitForSecondsRealtime(.6f);
                ScreenCapture.CaptureScreenshot(Path.Combine(home, "ascendant-gear-stats-spells.png"));
                yield return new WaitForSecondsRealtime(.4f);
                plugin.ShowStatSheetForTest(false);
                wear(slot, was);
                slot.Quantity = count;
                yield return null;
            }
            foreach (float at in new[] { 0f, 2000f })
            {
                plugin.ShowStatSheetForTest(true, at);
                yield return new WaitForSecondsRealtime(.6f);
                ScreenCapture.CaptureScreenshot(Path.Combine(home, $"ascendant-gear-stats-{at:0}.png"));
                yield return new WaitForSecondsRealtime(.4f);
            }
            plugin.ShowStatSheetForTest(false);

            int wrong = 0;
            foreach (var kind in added.Where(kind => read.ContainsKey(kind) && fits[kind] != null))
            {
                var item = fits[kind];
                var slot = bags.EquipmentSlots.FirstOrDefault(one => one != null && (one.ThisSlotType == item.RequiredSlot
                    || item.RequiredSlot == Item.SlotType.PrimaryOrSecondary && one.ThisSlotType == Item.SlotType.Primary));
                if (slot == null) { log($"  {kind}: no slot for {item.ItemName} ({item.RequiredSlot})"); wrong++; continue; }
                var (was, count) = (slot.MyItem, slot.Quantity);
                wear(slot, item);
                yield return null;
                float before = read[kind]();
                wear(slot, GameData.ItemDB.GetItemByID(EquipmentEnchantments.AffixId(item.Id, kind, tier, EquipmentEnchantments.Primary.Charisma, "")));
                yield return null;
                float gain = read[kind]() - before, wanted = EquipmentEnchantments.Percent(kind, tier) * EquipmentEnchantments.Hands(item);
                // A tenth of a 10% chance; stamina starts at 100.
                if (kind == EquipmentEnchantments.Kind.Fateful) gain *= 10f;
                // Tank classes start from more threat, and the bonus multiplies it.
                if (kind == EquipmentEnchantments.Kind.Defiant && before > 0f) gain *= 100f / before;
                bool fine = gain > 0f && gain <= wanted * 1.1f + 1f && gain >= wanted * .5f - 1f;
                if (!fine) wrong++;
                log($"  {(fine ? "" : "WRONG ")}{EquipmentEnchantments.Description(kind, tier, 0, EquipmentEnchantments.Hands(item))} on {item.RequiredSlot}: {gain:+0.##;-0.##}");
                wear(slot, was);
                slot.Quantity = count;
            }
            Check(wrong == 0, $"wearing each of the {added.Length} new enchantments raises its stat ({wrong} wrong)");
            Check(schools.All(school => EquipmentEnchantments.HasAtlas(school)) && ((DungeonLoot.PetStat[])Enum.GetValues(typeof(DungeonLoot.PetStat))).All(EquipmentEnchantments.HasPet), "every spell school and pet stat is covered");

            // The altar, with the weapon that has the most effects.
            var weapon = gear.Where(item => item.RequiredSlot == Item.SlotType.Primary || item.RequiredSlot == Item.SlotType.PrimaryOrSecondary).OrderByDescending(item => EquipmentEnchantments.Options(item).Count()).First();
            var bag = bags.StoredSlots.First(one => one != null && !one.TrashSlot);
            var (kept, keptCount) = (bag.MyItem, bag.Quantity);
            bag.MyItem = weapon; bag.Quantity = 1;
            foreach (var kind in new[] { EquipmentEnchantments.Kind.Abyssal, EquipmentEnchantments.Kind.Precise })
            {
                atlas.ShowAltarForTest(bag, kind);
                yield return new WaitForSecondsRealtime(.5f);
                ScreenCapture.CaptureScreenshot(Path.Combine(home, $"ascendant-gear-altar-{kind}.png"));
                yield return new WaitForSecondsRealtime(.5f);
            }
            atlas.ShowAltarForTest(null, default);
            bag.MyItem = kept; bag.Quantity = keptCount;
        }
    }
}
