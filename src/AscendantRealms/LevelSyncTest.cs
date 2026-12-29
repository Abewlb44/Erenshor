using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using UnityEngine.AI;

namespace AscendantRealms
{
    // sync=1 in the live test, in an area far below the character: level sync and the contract tracker.
    internal static class LevelSyncTest
    {
        private static readonly List<int> Awards = new List<int>();
        private static void RecordExperience(int __0) => Awards.Add(__0);

        internal static IEnumerable<object> Steps(string scene, int tier, Stats player, string home, Harmony harmony, Action<string> log, Action<bool, string> Check)
        {
            Champions.Paused = ZoneEvents.Paused = true;
            DungeonTwists.Force(DungeonTwists.Twist.None);
            harmony.Patch(AccessTools.GetDeclaredMethods(typeof(GameData)).First(method => method.Name == "AddExperience"),
                prefix: new HarmonyMethod(typeof(LevelSyncTest), nameof(RecordExperience)));
            harmony.Patch(AccessTools.GetDeclaredMethods(typeof(Stats)).First(method => method.Name == "EarnedXP"),
                prefix: new HarmonyMethod(typeof(LevelSyncTest), nameof(RecordExperience)));
            var caster = player.Myself;
            var plugin = UnityEngine.Object.FindObjectOfType<AscendantRealmsPlugin>();
            float until = Time.realtimeSinceStartup + 15f;
            string saved = FusionTestSession.StoragePath(player) + ".level-sync-v1";
            while (!DungeonContracts.Ready && Time.realtimeSinceStartup < until) yield return null;
            var area = TravelZones.Find(scene);
            log($"{scene} level {area?.MinLevel}-{area?.MaxLevel}, character level {player.Level}");
            Check(LevelSync.IsOutgrown(scene), "the area is outgrown");
            var strength = Enumerable.Range(1, 40).Select(LevelSync.HealthAt).ToArray();
            Check(Enumerable.Range(1, 39).All(i => strength[i] >= strength[i - 1]), "enemy health never falls with level");

            void Set(bool on)
            {
                bool fighting = GameData.InCombat;
                GameData.InCombat = false;
                string why = LevelSync.Set(on);
                GameData.InCombat = fighting;
                if (why != null || LevelSync.On != on) Check(false, "level sync could not be set: " + why);
            }

            NPC[] Alive() => UnityEngine.Object.FindObjectsOfType<NPC>().Where(npc => npc.gameObject.scene.name == scene && DungeonClear.Combatant(npc) && !npc.SimPlayer
                && npc.GetComponent<Character>() is Character one && one.Alive && one.MyStats != null && one.MyStats.CurrentHP > 0 && one.Master == null
                && one.MyStats.Level < player.Level - 5 && one.MyStats.Level >= area.MinLevel && !one.Invulnerable).OrderBy(npc => Vector3.Distance(npc.transform.position, caster.transform.position)).ToArray();
            Character Next(bool boss = false) => Alive().FirstOrDefault(npc => DungeonClear.Boss(npc, scene) == boss)?.GetComponent<Character>();
            var foe = Next();
            if (foe == null) { Check(false, "no enemy to test on"); yield break; }
            int level = foe.MyStats.Level;
            log($"Enemy {foe.MyStats.MyName} level {level}, health {foe.MyStats.CurrentMaxHP}: {LevelSync.TougherForTest(foe.MyStats):0.0} times tougher, {LevelSync.Harder(level):0.0} times harder");

            // The player's hits: the same size, a smaller share of the enemy's health.
            int great = foe.MyStats.CurrentMaxHP;
            (float Shown, float Lost) Strike(int hits)
            {
                double shown = 0, lost = 0;
                int real = foe.MyStats.CurrentMaxHP;
                for (int i = 0; i < hits; i++)
                {
                    foe.MyStats.CurrentHP = 10000000;
                    int result = i % 3 == 0 ? foe.DamageMe(20000, true, GameData.DamageType.Physical, caster, false, false, 0)
                        : i % 3 == 1 ? foe.MagicDamageMe(20000, true, GameData.DamageType.Magic, caster, 0f, 20000) : foe.BleedDamageMe(20000, true, caster);
                    if (result > 0 && 10000000 - foe.MyStats.CurrentHP > 0) { shown += result; lost += 10000000 - foe.MyStats.CurrentHP; }
                }
                foe.MyStats.CurrentHP = real;
                return ((float)shown / hits, (float)lost / hits);
            }
            // The enemy's hits on the player.
            float Suffer(int hits, int size = 100, bool magic = false)
            {
                bool safe = caster.Invulnerable;
                caster.Invulnerable = false;
                int health = player.CurrentHP;
                double lost = 0;
                for (int i = 0; i < hits; i++)
                {
                    player.CurrentHP = 10000000;
                    if (!magic) caster.DamageMe(size, false, GameData.DamageType.Physical, foe, false, false, 0); else caster.MagicDamageMe(size, false, GameData.DamageType.Magic, foe, 0f, size);
                    // A heal set off by the hit puts health back at its maximum: leave that one out.
                    if (player.CurrentHP > 5000000) lost += 10000000 - player.CurrentHP;
                }
                player.CurrentHP = health;
                caster.Invulnerable = safe;
                return (float)lost / hits;
            }
            // The first blows can set off effects that raise the later ones: warm up, then take turns.
            Set(false);
            var warm = Strike(1500);
            yield return new WaitForSecondsRealtime(1f);
            var rounds = new List<(float Shown, float Lost)>();
            for (int round = 0; round < 6; round++) { Set(round % 2 == 1); rounds.Add(Strike(1500)); yield return null; }
            log($"  first {warm.Shown:0}, then off/on in turn: " + string.Join(", ", rounds.Select(entry => entry.Shown.ToString("0"))));
            Set(false);
            float plainShown = (rounds[0].Shown + rounds[2].Shown + rounds[4].Shown) / 3f, plainLost = (rounds[0].Lost + rounds[2].Lost + rounds[4].Lost) / 3f;
            float syncShown = (rounds[1].Shown + rounds[3].Shown + rounds[5].Shown) / 3f, syncLost = (rounds[1].Lost + rounds[3].Lost + rounds[5].Lost) / 3f;
            float plainHurt = Suffer(3000);
            // The same enemy, really of the player's level.
            int raised = Mathf.RoundToInt(100 * LevelSync.Harder(level));
            foe.MyStats.Level = player.Level - 1;
            float genuine = Suffer(3000, raised), genuineMagic = Suffer(3000, raised, true);
            foe.MyStats.Level = level;
            yield return null;
            Set(true);
            float syncHurt = Suffer(3000), syncMagic = Suffer(3000, 100, true);
            log($"  hits {plainShown:0} -> {syncShown:0}, health lost {plainLost:0} -> {syncLost:0}; hurt {plainHurt:0.0} -> {syncHurt:0.0}, by a real one {genuine:0.0}; by spells {syncMagic:0.0}, by a real one {genuineMagic:0.0}");
            Check(Mathf.Abs(plainLost / plainShown - 1f) < .05f, "off: an enemy loses what the hit says");
            Check(Mathf.Abs(syncShown / plainShown - 1f) < .15f, "on: hits show the same damage");
            Check(Mathf.Abs(syncLost / syncShown * LevelSync.TougherForTest(foe.MyStats) - 1f) < .05f, "on: they take the share of an enemy of your level");
            Check(plainHurt > 0f && syncHurt > plainHurt * 2f && Mathf.Abs(syncHurt / genuine - 1f) < .15f, "on: enemies hit as hard as a real one of your level");
            Check(syncMagic > 0f && syncMagic < genuineMagic * 1.15f, "on: their spells hit no harder than a real one's");
            Check(foe.MyStats.Level == level && LevelSync.Clean, "the enemy keeps its own level");
            var near = Alive().Length;
            float before = foe.MyStats.CurrentHP;
            foe.MyStats.CurrentHP = 1000000;
            LevelSync.Drain(foe, 10000, GameData.DamageType.Magic);
            Check(Mathf.Abs((1000000 - foe.MyStats.CurrentHP) * LevelSync.TougherForTest(foe.MyStats) / 10000f - 1f) < .05f, "echo damage follows too");
            foe.MyStats.CurrentHP = (int)before;

            // Death pays by the player's level only while it is on.
            IEnumerable<object> Slay(Character who)
            {
                for (int i = 0; i < 25 && who != null && Vector3.Distance(who.transform.position, caster.transform.position) > 20f; i++)
                {
                    if (NavMesh.SamplePosition(who.transform.position, out var beside, 8f, NavMesh.AllAreas)) caster.transform.position = beside.position + .2f * Vector3.up;
                    Physics.SyncTransforms();
                    yield return null;
                }
                for (int i = 0; i < 40 && who != null && who.Alive && who.MyNPC?.AggroTable?.Any(slot => slot != null && slot.Player == caster) != true; i++)
                {
                    who.DamageMe(5, true, GameData.DamageType.Physical, caster, false, false, 0);
                    yield return null;
                }
                Awards.Clear();
                for (int i = 0; i < 120 && who != null && who.Alive; i++)
                {
                    int amount = who.MyStats.CurrentMaxHP * 500;
                    if (i % 2 == 0) who.MagicDamageMe(amount, true, GameData.DamageType.Magic, caster, 0f, amount); else who.DamageMe(amount, true, GameData.DamageType.Physical, caster, false, false, 0);
                    yield return null;
                }
                Check(who == null || !who.Alive, "the enemy can be killed");
                yield return new WaitForSecondsRealtime(.4f);
            }
            var active = (List<DungeonContracts.Contract>)AccessTools.Field(typeof(DungeonContracts), "active").GetValue(null);
            active.Clear();
            DungeonContracts.Contract Cull(long id) => new DungeonContracts.Contract { Id = id, Kind = DungeonContracts.Kind.Cull, Grade = DungeonContracts.Grade.Medium, Scene = scene, Needed = 30, Tier = tier, Slot = Item.SlotType.Chest };
            Set(false);
            var low = Cull(9001);
            active.Add(low);
            foreach (var step in Slay(foe)) yield return step;
            log("  off: experience " + string.Join(",", Awards));
            Check(Awards.Sum() == 0, "off: an outgrown enemy pays no experience");
            int area3 = Math.Min(player.Level, area.MaxLevel + 3);
            Check(low.Progress == 1 && low.Outgrown && DungeonContracts.RewardLevel(low, player) == area3, $"off: the contract pays for the area's level ({DungeonContracts.RewardLevel(low, player)})");
            Check(!LevelSync.WholeVisit, "a clear with that kill in it does not count as synced");
            Set(true);
            Check(!LevelSync.WholeVisit, "turning it on afterwards does not change that");
            Check(DungeonContracts.RewardLevel(low, player) == area3, "nor the contract's reward");
            LevelSync.NewVisit();
            Check(LevelSync.WholeVisit, "resetting the area does");
            var high = Cull(9002);
            active.Clear();
            active.Add(high);
            foe = Next();
            if (foe == null) { Check(false, "no second enemy"); yield break; }
            level = foe.MyStats.Level;
            var stats = foe.MyStats;
            foreach (var step in Slay(foe)) yield return step;
            log($"  on: experience {string.Join(",", Awards)} from level {level}");
            Check(Awards.Sum() >= 5 * (player.Level - 1), "on: it pays like an enemy of your level");
            Check(LevelSync.Clean && (stats == null || stats.Level == level), "the corpse has its own level");
            Check(high.Progress == 1 && !high.Outgrown && DungeonContracts.RewardLevel(high, player) == player.Level, "on: the contract pays for your level");
            var paid = DungeonContracts.RewardOf(high, player);
            log($"  contract piece: {paid.Item?.ItemName} level {paid.Item?.ItemLevel}");
            foreach (var step in Slay(Next(true) ?? Next())) yield return step;
            log($"  a boss: experience {string.Join(",", Awards)}");

            // Tiered pieces of an outgrown dungeon are replaced by ones for the player's level.
            string source = LevelSync.GearScene(scene);
            log($"  gear comes from {source}");
            if (DungeonLoot.HasTable(scene))
            {
                Check(source != scene, "gear comes from a dungeon near your level");
                var table = Alive().Select(npc => npc.GetComponent<LootTable>()).FirstOrDefault(loot => loot != null && DungeonLoot.InLootGroup(loot));
                if (table != null)
                {
                    var drops = table.ActualDrops; var qualities = table.ActualDropsQual;
                    List<Item> Roll()
                    {
                        var got = new List<Item>();
                        for (int i = 0; i < 4000; i++)
                        {
                            table.ActualDrops = new List<Item>(); table.ActualDropsQual = new List<int>();
                            DungeonLoot.ReplaceRolledGear(table, tier);
                            got.AddRange(table.ActualDrops.Where(item => item != null && (tier == 0 || DungeonLoot.IsDungeonGear(item))));
                        }
                        table.ActualDrops = drops; table.ActualDropsQual = qualities;
                        return got;
                    }
                    var suited = Roll();
                    Set(false);
                    var plain = Roll();
                    Set(true);
                    float Power(List<Item> items) => items.Count == 0 ? 0f : (float)items.Average(item => item.HP + item.Mana + item.AC + 5f * (item.Str + item.End + item.Dex + item.Agi + item.Int + item.Wis + item.Cha));
                    log($"  {plain.Count} pieces off, {suited.Count} on; average strength {Power(plain):0} -> {Power(suited):0}; on: " + string.Join(", ", suited.Take(5).Select(item => item.ItemName)));
                    Check(plain.Count > 0 && suited.Count > 0 && Mathf.Abs((float)suited.Count / plain.Count - 1f) < .35f, "as many pieces drop");
                    Check(Power(suited) > Power(plain) * 1.1f, "and they are stronger");
                }
            }

            // The setting.
            GameData.InCombat = true;
            string refused = LevelSync.Set(false);
            GameData.InCombat = false;
            Check(refused != null && LevelSync.On, "it cannot be changed in a fight: " + refused);
            Check(File.Exists(saved) && File.ReadAllText(saved).Trim() == "1", "the choice is saved");
            AccessTools.Field(typeof(LevelSync), "path").SetValue(null, null);
            LevelSync.Tick();
            Check(LevelSync.On, "and loaded");

            // Enemies of one name that fall together are all counted; a co-op death seen twice is one.
            var kill = AccessTools.Method(typeof(DungeonContracts), "Kill");
            var repeated = AccessTools.Method(typeof(DungeonContracts), "Repeated");
            high.Progress = 0;
            for (int i = 0; i < 4; i++) if (!(bool)repeated.Invoke(null, new object[] { scene, "Same name", false })) kill.Invoke(null, new object[] { scene, "Same name", area.MaxLevel, false });
            Check(high.Progress == 4, $"four enemies of one name at once are four kills ({high.Progress})");
            var recent = (List<(string Key, bool Told, float At)>)AccessTools.Field(typeof(DungeonContracts), "recentKills").GetValue(null);
            recent.Add((scene + "|Same name", false, Time.time));
            recent.Add((scene + "|Same name", false, Time.time));
            var echoes = Enumerable.Range(0, 3).Select(_ => (bool)repeated.Invoke(null, new object[] { scene, "Same name", true })).ToArray();
            Check(echoes[0] && echoes[1] && !echoes[2], "a death told by the host is matched to the one seen here");
            recent.Clear();

            // --- The contract tracker ---------------------------------------------------------------------------------------
            var starts = (Dictionary<long, float>)AccessTools.Field(typeof(DungeonContracts), "onslaughtStart").GetValue(null);
            void Swift(float at) { AccessTools.Field(typeof(DungeonContracts), "swiftScene").SetValue(null, at < 0f ? null : scene); AccessTools.Field(typeof(DungeonContracts), "swiftStart").SetValue(null, Time.unscaledTime - at); }
            DungeonContracts.Contract Make(long id, DungeonContracts.Kind kind, DungeonContracts.Grade grade, int needed, int done, int bosses = 0) => new DungeonContracts.Contract
                { Id = id, Kind = kind, Grade = grade, Scene = scene, Target = "Test Lord", Needed = needed, Progress = done, Bosses = bosses, Tier = tier, Slot = Item.SlotType.Chest };
            var timed = Make(9101, DungeonContracts.Kind.Onslaught, DungeonContracts.Grade.Veteran, 25, 0);
            var swift = Make(9102, DungeonContracts.Kind.Swift, DungeonContracts.Grade.Elite, 1, 0);
            var cull = Make(9103, DungeonContracts.Kind.Cull, DungeonContracts.Grade.Impossible, 60, 12, 2);
            cull.BossKills = 1; cull.Deathless = true;
            var ready = Make(9104, DungeonContracts.Kind.Hunt, DungeonContracts.Grade.Easy, 1, 1);
            active.Clear();
            active.AddRange(new[] { timed, swift, cull, ready });
            Swift(-1f);
            Check(ContractTracker.Status(timed).Text.Contains("first kill") && DungeonContracts.SecondsLeft(timed) == null, "a timed contract waits for the first kill: " + ContractTracker.Status(timed).Text);
            timed.Progress = 7;
            starts[timed.Id] = Time.unscaledTime - 60f;
            Swift(65f);
            float window = DungeonContracts.TimeLimit(timed) * 60f - 60f;
            Check(Mathf.Abs(DungeonContracts.SecondsLeft(timed).Value - window) < 2f, "then counts down: " + ContractTracker.Status(timed).Text);
            Check(Mathf.Abs(DungeonContracts.SecondsLeft(swift).Value - (DungeonContracts.SwiftLimit(swift) * 60f - 65f)) < 2f, "so does a swift clear: " + ContractTracker.Status(swift).Text);
            var lines = ContractTracker.Steps(cull);
            Check(lines.Count == 2 && lines[0].Count == "12/60" && lines[1].Count == "1/2", "kills and bosses are listed: " + string.Join(", ", lines.Select(step => step.Text + " " + step.Count)));
            Check(ContractTracker.Status(ready).Text.StartsWith("Complete"), "a finished one says so");
            Check(ContractTracker.Clock(125f) == "2:05" && ContractTracker.Clock(90000f) == "1d 1h", "clocks read well");
            foreach (var contract in active) log($"  {DungeonContracts.Title(contract)} | {ContractTracker.Status(contract).Text} | {string.Join(", ", ContractTracker.Steps(contract).Select(step => step.Text + " " + step.Count))}");
            yield return new WaitForSecondsRealtime(1.2f);
            var panel = ContractTracker.Panel;
            Check(panel.xMin >= 0 && panel.yMin >= 0 && panel.xMax <= Screen.width && panel.yMax <= Screen.height, $"the tracker fits the screen ({panel} of {Screen.width}x{Screen.height})");
            Check(ContractTracker.Covers(new Vector2(panel.center.x, Screen.height - panel.center.y)), "clicks on it do not reach the world");
            ScreenCapture.CaptureScreenshot(Path.Combine(home, "ascendant-tracker.png"));
            yield return new WaitForSecondsRealtime(.7f);
            starts[timed.Id] = Time.unscaledTime - 36000f;
            yield return new WaitForSecondsRealtime(.5f);
            Check(timed.Progress == 0 && DungeonContracts.SecondsLeft(timed) == null, "when time runs out it starts over at once");
            Check(cull.Progress == 12, "the others are untouched");
            active.Clear();
            yield return null;
            Check(!ContractTracker.Covers(new Vector2(panel.center.x, Screen.height - panel.center.y)), "no contracts, no tracker");

            plugin.ShowHeroicForTest(true);
            yield return new WaitForSecondsRealtime(1.2f);
            ScreenCapture.CaptureScreenshot(Path.Combine(home, "ascendant-sync.png"));
            yield return new WaitForSecondsRealtime(.7f);
            plugin.ShowHeroicForTest(false);
            Set(false);
        }
    }
}
