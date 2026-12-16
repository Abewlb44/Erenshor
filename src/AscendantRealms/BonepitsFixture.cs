#if KRAKENGARD_FIXTURE
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace AscendantRealms
{
    internal static partial class KrakengardFixture
    {
        private static IEnumerable<object> VerifyBonepits(Stats player, NPC[] enemies, Action<int> setTier, Action<string> log)
        {
            string directory = Directory.GetParent(Application.dataPath).FullName;
            string manifest = Path.Combine(directory, "Bonepits-loot.csv");
            string Csv(string value) => "\"" + value.Replace("\"", "\"\"") + "\"";
            using var catalog = new StreamWriter(manifest);
            catalog.WriteLine("Tier,Source,Gear,Slot,Weapon damage,AC,HP,Mana,Proc,Chance,Worn effect,Worn description,ID");
            var supported = enemies.Where(npc => DungeonLoot.Handles(npc.GetComponent<LootTable>(), 1))
                .GroupBy(npc => npc.NPCName).Select(group => group.First()).ToArray();
            if (supported.Length != 8 || supported.Count(npc => DungeonLoot.Boss(DungeonLoot.BonepitsScene, npc.NPCName)) != 2)
                throw new InvalidOperationException("The Bonepits does not include the expected eight loot families and two bosses.");
            var templates = Resources.FindObjectsOfTypeAll<SpawnPoint>()
                .Where(spawn => spawn && spawn.gameObject.scene.name == DungeonLoot.BonepitsScene)
                .SelectMany(spawn => (spawn.CommonSpawns ?? new List<GameObject>()).Concat(spawn.RareSpawns ?? new List<GameObject>()))
                .Where(prefab => prefab).Distinct().Select(prefab => prefab.GetComponent<NPC>()).Where(npc => npc);
            log("SPAWN TEMPLATES " + string.Join(", ", templates.Select(npc => npc.NPCName).Distinct().OrderBy(name => name)));
            var items = new HashSet<Item>();
            var profiles = new HashSet<string>();
            var icons = new HashSet<ulong>();
            var initLoot = AccessTools.Method(typeof(LootTable), "InitLootTable");
            foreach (int tier in Enumerable.Range(0, 11))
            {
                setTier(tier);
                var gear = new HashSet<Item>();
                foreach (var npc in supported)
                {
                    var table = npc.GetComponent<LootTable>();
                    var nativeItems = table.ActualDrops;
                    var nativeQuality = table.ActualDropsQual;
                    int guaranteed = table.NumberOfGuaranteedDrops;
                    var sources = DungeonLoot.Sources(table);
                    var progression = new[] { table.GuaranteeOneDrop, table.CommonDrop, table.UncommonDrop,
                        table.RareDrop, table.LegendaryDrop, table.UltraRareDrop }
                        .Where(pool => pool != null).SelectMany(pool => pool).Where(DungeonLoot.ProtectedBonepitsDrop)
                        .Distinct().ToArray();
                    try
                    {
                        table.ActualDrops = sources.Concat(progression).ToList();
                        table.ActualDropsQual = Enumerable.Repeat(1, table.ActualDrops.Count).ToList();
                        DungeonLoot.PreviewRolledGearCatalog(table, tier);
                        if (table.ActualDrops.Count != sources.Length + progression.Length
                            || table.ActualDropsQual.Count != table.ActualDrops.Count
                            || !table.ActualDrops.Skip(sources.Length).SequenceEqual(progression))
                            throw new InvalidOperationException($"{npc.NPCName} changed loot count or progression rewards.");
                        if (tier == 0)
                        {
                            if (!table.ActualDrops.Take(sources.Length).SequenceEqual(sources))
                                throw new InvalidOperationException("Normal loot was changed.");
                            continue;
                        }
                        foreach (var item in table.ActualDrops.Take(sources.Length))
                        {
                            if (item == null || !item.Id.StartsWith(DungeonLoot.BonepitsPrefix, StringComparison.Ordinal)
                                || item.ItemIcon == null || !item.ItemIcon.name.StartsWith("The Bonepits artwork", StringComparison.Ordinal)
                                || GameData.ItemDB.GetItemByID(item.Id) != item)
                                throw new InvalidOperationException("Tiered gear did not round-trip through native item lookup.");
                            gear.Add(item);
                            var effect = KrakenEffect(item);
                            catalog.WriteLine(string.Join(",", tier, Csv(npc.NPCName), Csv(item.ItemName), item.RequiredSlot,
                                item.WeaponDmg, item.AC, item.HP, item.Mana, Csv(effect.Spell?.SpellName ?? ""),
                                FormattableString.Invariant($"{effect.Chance:0.##}"),
                                Csv(item.WornEffect?.SpellName ?? ""), Csv(item.WornEffect?.SpellDesc ?? ""), item.Id));
                        }
                        if (DungeonLoot.Boss(DungeonLoot.BonepitsScene, npc.NPCName))
                        {
                            table.ActualDrops.Clear();
                            table.ActualDropsQual.Clear();
                            UnityEngine.Random.InitState(1200 + tier);
                            initLoot.Invoke(table, null);
                            if (table.ActualDrops.Count < guaranteed)
                                throw new InvalidOperationException($"{npc.NPCName} lost its {guaranteed} native guaranteed drops.");
                        }
                    }
                    finally
                    {
                        table.ActualDrops = nativeItems;
                        table.ActualDropsQual = nativeQuality;
                        table.NumberOfGuaranteedDrops = guaranteed;
                    }
                }
                if (tier == 0) { log("PASS Normal equipment and progression drops remain native."); continue; }
                var classes = gear.Where(item => item.WeaponDmg > 0 || item.Instrument)
                    .SelectMany(item => item.Classes).Select(kind => kind.name).Distinct().ToArray();
                if (classes.Length != 7 || !gear.All(item => items.Add(item) && profiles.Add(KrakenStatProfile(item))
                    && icons.Add(KrakenIconHash(item.ItemIcon))))
                    throw new InvalidOperationException($"Tier {tier} has duplicate gear or missing classes: {string.Join(", ", classes)}.");
                log($"PASS Tier {tier} · {gear.Count} unique pieces · seven-class weapon coverage · boss rolls and progression preserved.");
                yield return null;
            }
            log($"PASS {items.Count} separate item IDs, combat profiles, and painted icons.");
            var preview = new Texture2D(96 * 8, 96 * 4, TextureFormat.RGBA32, false);
            for (int set = 0; set < 2; set++)
            for (int basis = 0; basis < 16; basis++)
            {
                var icon = KrakengardArt.Gear(new KrakengardRelicProfile(1, set == 0 ? 1 : 10,
                    0, basis, true, bonepits: true));
                preview.SetPixels32((set * 4 + basis % 4) * 96, (3 - basis / 4) * 96, 96, 96, icon.texture.GetPixels32());
            }
            preview.Apply(false);
            File.WriteAllBytes(Path.Combine(directory, "Bonepits-icons.png"), preview.EncodeToPNG());
            UnityEngine.Object.Destroy(preview);
            setTier(1);
            foreach (var step in VerifyDungeonEquipment(player, enemies, items.OrderBy(item => item.Id).ToList(), log,
                tomb: false, bonepits: true)) yield return step;
        }
    }
}
#endif
