#if KRAKENGARD_FIXTURE
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace AscendantRealms
{
    internal static partial class KrakengardFixture
    {
        private static IEnumerable<object> VerifyIslandTomb(Stats player, NPC[] enemies, Action<int> setTier, Action<string> log)
        {
            string directory = Directory.GetParent(Application.dataPath).FullName;
            string manifest = Path.Combine(directory, "Island-Tomb-loot.csv");
            string Csv(string value) => "\"" + value.Replace("\"", "\"\"") + "\"";
            File.WriteAllText(manifest, "Tier,Source,Gear,Slot,Weapon damage,AC,HP,Mana,Effect,Chance,ID" + Environment.NewLine);
            var supported = enemies.Where(npc => DungeonLoot.Handles(npc.GetComponent<LootTable>(), 1))
                .GroupBy(npc => npc.NPCName).Select(group => group.First()).ToArray();
            if (supported.Count(npc => DungeonLoot.Boss(DungeonLoot.IslandTombScene, npc.NPCName)) != 4)
                throw new InvalidOperationException("The four Island Tomb bosses were not all supported.");
            var keys = new[] { "Broken Key Blade", "Broken Key Bow", "Aetheria", "Coal", "Chunk of Iron Ore", "Torn Note" }
                .Select(name => GameData.ItemDB.ItemDB.First(item => item && item.ItemName == name)).ToArray();
            var ids = new HashSet<string>();
            var icons = new HashSet<ulong>();
            var profiles = new HashSet<string>();
            var allGear = new List<Item>();
            for (int tier = 0; tier <= 10; tier++)
            {
                setTier(tier);
                yield return null;
                var gear = new HashSet<Item>();
                foreach (var npc in supported)
                {
                    var table = npc.GetComponent<LootTable>();
                    var original = table.ActualDrops;
                    var originalQualities = table.ActualDropsQual;
                    var items = DungeonLoot.Sources(table);
                    try
                    {
                        table.ActualDrops = items.Concat(keys).ToList();
                        table.ActualDropsQual = Enumerable.Repeat(1, table.ActualDrops.Count).ToList();
                        DungeonLoot.PreviewRolledGearCatalog(table, tier);
                        int expected = items.Length + keys.Length + (tier > 0 && npc.NPCName == "Ghost of Wyland Sercher" && items.Length == 0 ? 1 : 0);
                        if (table.ActualDrops.Count != expected || table.ActualDropsQual.Count != expected)
                            throw new InvalidOperationException($"{npc.NPCName} changed the expected drop count at Tier {tier}.");
                        if (!table.ActualDrops.Skip(items.Length).Take(keys.Length).SequenceEqual(keys))
                            throw new InvalidOperationException("An Island Tomb quest item was replaced.");
                        if (tier == 0 && !table.ActualDrops.Take(items.Length).SequenceEqual(items))
                            throw new InvalidOperationException("Normal-mode Island Tomb equipment changed.");
                        if (tier == 0) continue;
                        foreach (var item in table.ActualDrops.Except(keys))
                        {
                            if (!item.Id.StartsWith("ar_itb_", StringComparison.Ordinal) || item.ItemIcon == null
                                || !item.ItemIcon.name.StartsWith("Island Tomb artwork", StringComparison.Ordinal)
                                || GameData.ItemDB.GetItemByID(item.Id) != item)
                                throw new InvalidOperationException($"Tier {tier} did not resolve Island Tomb art and saved identity for {item.ItemName}.");
                            gear.Add(item);
                            var effect = KrakenEffect(item);
                            File.AppendAllText(manifest, string.Join(",", tier, Csv(npc.NPCName), Csv(item.ItemName),
                                item.RequiredSlot, item.WeaponDmg, item.AC, item.HP, item.Mana, Csv(effect.Spell?.SpellName ?? ""),
                                FormattableString.Invariant($"{effect.Chance:0.##}"), item.Id) + Environment.NewLine);
                        }
                    }
                    finally
                    {
                        table.ActualDrops = original;
                        table.ActualDropsQual = originalQualities;
                    }
                }
                if (tier == 0)
                {
                    log("PASS Normal-mode gear and the six protected quest materials retain native identities.");
                    continue;
                }
                if (!gear.All(item => ids.Add(item.Id) && icons.Add(KrakenIconHash(item.ItemIcon)) && profiles.Add(KrakenStatProfile(item))))
                    throw new InvalidOperationException($"Duplicate item identity, icon or stats at Island Tomb Tier {tier}.");
                var classes = gear.Where(item => item.WeaponDmg > 0 || item.Instrument)
                    .SelectMany(item => item.Classes).Select(kind => kind.name).Distinct().OrderBy(kind => kind).ToArray();
                if (classes.Length != 7)
                    throw new InvalidOperationException($"Incomplete weapon coverage at Island Tomb Tier {tier}: {string.Join(", ", classes)}");
                allGear.AddRange(gear);
                log($"PASS Island Tomb Tier {tier} · {gear.Count} unique pieces · seven-class weapon coverage · quest drops preserved.");
            }

            var showcase = new Texture2D(96 * 8, 96 * 4, TextureFormat.RGBA32, false);
            for (int style = 0; style < 2; style++)
            for (int basis = 0; basis < 16; basis++)
            {
                var icon = KrakengardArt.Gear(new KrakengardRelicProfile(3, style == 0 ? 1 : 9, 0, basis, true, islandTomb: true));
                if (icon == null || !icon.name.StartsWith($"Island Tomb artwork {style + 4}/"))
                    throw new InvalidOperationException("An Island Tomb equipment collection is missing.");
                showcase.SetPixels32((style * 4 + basis % 4) * 96, (3 - basis / 4) * 96, 96, 96, icon.texture.GetPixels32());
            }
            showcase.Apply(false);
            File.WriteAllBytes(Path.Combine(directory, "Island-Tomb-icons.png"), showcase.EncodeToPNG());
            UnityEngine.Object.Destroy(showcase);
            var legacy = DungeonLoot.Drop(0, 1, 0);
            if (legacy == null || legacy.Id != "ar_krk_0_1_0_0" || GameData.ItemDB.GetItemByID(legacy.Id) != legacy)
                throw new InvalidOperationException("The shared system changed a Krakengard saved ID.");
            log($"PASS {ids.Count} generated rolls and both art sets. Existing Krakengard IDs still resolve.");
            if (Environment.GetEnvironmentVariable("AR_ISLAND_TOMB_EQUIP") == "1")
            {
                setTier(1);
                foreach (var step in VerifyDungeonEquipment(player, enemies, allGear, log, tomb: true)) yield return step;
            }
            if (Environment.GetEnvironmentVariable("AR_ISLAND_TOMB_CHEST") == "1")
                foreach (var step in VerifyChest(player, enemies, log, tomb: true)) yield return step;
        }
    }
}
#endif
