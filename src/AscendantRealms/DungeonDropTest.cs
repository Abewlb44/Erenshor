using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AscendantRealms
{
    // Unattended drop test. With "ascendant-drop-test.flag" in the game folder it runs at the main menu: for every
    // dungeon it makes an empty scene of that dungeon's name, fills it with stand-in bosses and trash (inactive, so no
    // game logic runs on them) that cover every loot group, gives them vanilla gear pools, and rolls the real drop code
    // at every Heroic Tier. It writes droptest.txt next to the flag, deletes the flag and closes the game.
    internal static partial class DungeonLoot
    {
        private const string DropTestFlag = "ascendant-drop-test.flag";
        private static bool dropTestChecked;

        internal static void TickDropTest()
        {
            if (dropTestChecked || GameData.ItemDB?.ItemDB == null || GameData.ItemDB.ItemDB.Length == 0 || GameData.SpellDatabase == null) return;
            dropTestChecked = true;
            string home = Directory.GetParent(Application.dataPath).FullName;
            string flag = Path.Combine(home, DropTestFlag);
            if (!File.Exists(flag)) return;
            string output = Path.Combine(home, "droptest.txt");
            try { File.WriteAllText(output, RunDropTest()); }
            catch (Exception exception) { File.WriteAllText(output, "DROPTEST CRASHED\n" + exception); }
            File.Delete(flag);
            Application.Quit();
        }

        private static string RunDropTest()
        {
            var report = new StringBuilder();
            var details = new StringBuilder();
            int pass = 0, fail = 0;
            void Check(bool ok, string what) { if (ok) pass++; else { fail++; if (fail <= 300) details.AppendLine("FAIL: " + what); } }
            UnityEngine.Random.InitState(20261220);
            Drop(Tables[0], 0, 1, 0);
            var vanillaGear = GameData.ItemDB.ItemDB.Where(item => item != null && Gear(item) && !GeneratedId(item.Id))
                .OrderBy(item => item.Id, StringComparer.Ordinal).ToArray();
            var filler = GameData.ItemDB.ItemDB.First(item => item != null && !Gear(item) && item.Stackable);
            const int bossRolls = 400, trashRolls = 1500;
            var created = new List<Scene>();
            try
            {
                foreach (var table in Tables)
                {
                    var scene = SceneManager.GetSceneByName(table.Scene);
                    if (!scene.IsValid()) { scene = SceneManager.CreateScene(table.Scene); created.Add(scene); }
                    var actors = StandIns(table, scene, vanillaGear, report);
                    int bosses = actors.Count(actor => table.Families[actor.Family].Boss), trash = actors.Count - bosses;
                    report.AppendLine($"== {table.Name}: {bosses} boss groups, {trash} trash groups");
                    for (int tier = 1; tier <= 10; tier++)
                    {
                        int attunedDrops = 0, bossKills = 0, trashTiered = 0, trashKills = 0, previousDesigns = 0;
                        foreach (var (loot, family) in actors)
                        {
                            bool boss = table.Families[family].Boss;
                            Check(Find(loot).Family == family, $"{table.Name} stand-in maps to its loot group {table.Families[family].Name}");
                            var sources = Sources(loot);
                            var attunedSeen = new HashSet<int>();
                            for (int roll = 0; roll < (boss ? bossRolls : trashRolls); roll++)
                            {
                                loot.ActualDrops = sources.Concat(new[] { filler }).ToList();
                                loot.ActualDropsQual = Enumerable.Repeat(1, loot.ActualDrops.Count).ToList();
                                ReplaceRolledGear(loot, tier);
                                string where = $"{table.Name} T{tier} {(boss ? "boss" : "trash")} {table.Families[family].Name}";
                                Check(loot.ActualDrops.Count == loot.ActualDropsQual.Count, where + " drop lists stay paired");
                                Check(loot.ActualDrops.Contains(filler), where + " keeps non-gear loot");
                                Check(!loot.ActualDrops.Any(item => item != null && Gear(item) && !GeneratedId(item.Id)), where + " leaves no vanilla gear");
                                var tiered = loot.ActualDrops.Where(item => item != null && GeneratedId(item.Id)).ToArray();
                                foreach (var item in tiered)
                                {
                                    bool decoded = Decode(item.Id, out var t2, out int f2, out int tier2, out int entry, out _);
                                    Check(decoded && t2 == table && tier2 == tier, where + " drop is this dungeon and tier: " + item.Id);
                                    if (!decoded) continue;
                                    if (boss)
                                    {
                                        Check(f2 == family && item.RareItem, where + " drop is this boss's gear: " + item.ItemName);
                                        if (IsAttuned(entry))
                                        {
                                            Check(AttunedEntries(table, family, tier).Contains(entry), where + " attuned drop is one of its three");
                                            attunedSeen.Add(entry);
                                        }
                                    }
                                    else
                                    {
                                        Check(!table.Families[f2].Boss && !item.RareItem && !IsAttuned(entry), where + " trash never drops boss gear: " + item.ItemName);
                                        if (item.Id.EndsWith("_p", StringComparison.Ordinal) || item.Id.Contains("_n")) previousDesigns++;
                                    }
                                }
                                if (boss)
                                {
                                    bossKills++;
                                    int attuned = tiered.Count(item => Decode(item.Id, out _, out _, out _, out int e, out _) && IsAttuned(e));
                                    Check(attuned <= 1, where + " at most one attuned piece per kill");
                                    attunedDrops += attuned;
                                    Check(tiered.Length - attuned >= Math.Min(1, sources.Length), where + " still drops its regular boss gear");
                                }
                                else
                                {
                                    trashKills++;
                                    Check(tiered.Length <= 1, where + " at most one tiered piece per trash kill");
                                    trashTiered += tiered.Length;
                                }
                            }
                            if (boss) Check(attunedSeen.Count == AttunedPieces, $"{table.Name} T{tier} {table.Families[family].Name} drops all three attuned pieces ({attunedSeen.Count})");
                        }
                        float attunedRate = attunedDrops / (float)Math.Max(1, bossKills), trashRate = trashTiered / (float)Math.Max(1, trashKills);
                        Check(Math.Abs(attunedRate - AttunedDropChance) < .05f, $"{table.Name} T{tier} attuned rate {attunedRate:P1}");
                        Check(Math.Abs(trashRate - TrashTieredChance(tier)) < .03f, $"{table.Name} T{tier} trash tiered rate {trashRate:P1} (expected {TrashTieredChance(tier):P1})");
                        report.AppendLine($"   T{tier}: attuned {attunedRate:P1} of {bossKills} boss kills · trash tiered {trashRate:P1} of {trashKills} kills (expected {TrashTieredChance(tier):P1}), {previousDesigns} older designs");
                    }
                    foreach (var (loot, _) in actors) UnityEngine.Object.Destroy(loot.gameObject);
                }
            }
            finally
            {
                foreach (var scene in created) SceneManager.UnloadSceneAsync(scene);
            }
            return $"DROPTEST: {pass} passed, {fail} failed\n{details}\n{report}";
        }

        // Inactive stand-ins covering every loot group: hand-made tables use their families' names; generic tables use
        // made-up names until each boss group (0-6) and trash group (7-14) is covered.
        private static List<(LootTable Loot, int Family)> StandIns(DungeonTable table, Scene scene, Item[] vanillaGear, StringBuilder report)
        {
            var actors = new List<(LootTable, int)>();
            var covered = new HashSet<int>();
            int seed = Array.IndexOf(Tables, table);
            LootTable Make(string name, bool boss)
            {
                var host = new GameObject("Drop test " + name);
                host.SetActive(false);
                SceneManager.MoveGameObjectToScene(host, scene);
                var character = host.AddComponent<Character>();
                character.MyFaction = Character.Faction.EvilHuman;
                character.isNPC = true;
                character.BossXp = boss ? 3f : 1f;
                var npc = host.AddComponent<NPC>();
                npc.NPCName = name;
                var loot = host.AddComponent<LootTable>();
                loot.hostChar = character;
                var pool = Enumerable.Range(0, 5).Select(i => vanillaGear[(seed * 37 + name.Length * 11 + i * 97) % vanillaGear.Length]).Distinct().ToList();
                loot.CommonDrop = pool;
                loot.GuaranteeOneDrop = new List<Item>();
                loot.UncommonDrop = new List<Item>();
                loot.RareDrop = new List<Item>();
                loot.LegendaryDrop = new List<Item>();
                loot.UltraRareDrop = new List<Item>();
                return loot;
            }
            if (!table.Generic)
            {
                for (int family = 0; family < table.Families.Length; family++)
                    actors.Add((Make(table.Families[family].Name, table.Families[family].Boss), family));
                return actors;
            }
            for (int i = 0; i < 4000 && covered.Count < table.Families.Length; i++)
            {
                bool boss = i % 2 == 0;
                string name = (boss ? "Test Boss " : "Test Raider ") + i;
                int family = GroupOf(boss, name);
                if (!covered.Add(family)) continue;
                actors.Add((Make(name, boss), family));
            }
            if (covered.Count < table.Families.Length) report.AppendLine("   (not every loot group was covered)");
            return actors;
        }
    }
}
