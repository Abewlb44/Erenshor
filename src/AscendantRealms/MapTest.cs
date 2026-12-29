using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;
using Danger = AscendantRealms.DungeonMaps.Danger;
using Bounty = AscendantRealms.DungeonMaps.Bounty;
using Curse = AscendantRealms.DungeonTrials.Curse;

namespace AscendantRealms
{
    // maps=1 in the live test, in a dungeon with several bosses: maps as items, rerolling and raising them, opening one, clearing it, and losing one.
    internal static class MapTest
    {
        internal static IEnumerable<object> Steps(string scene, int tier, Stats player, string home, Action<string> log, Action<bool, string> Check)
        {
            Champions.Paused = ZoneEvents.Paused = true;
            var plugin = UnityEngine.Object.FindObjectOfType<AscendantRealmsPlugin>();
            var finder = (DungeonFinder)AccessTools.Field(typeof(AscendantRealmsPlugin), "dungeonFinder").GetValue(plugin);
            var area = TravelZones.Find(scene);
            var caster = player.Myself;
            var bags = GameData.PlayerInv;
            if (LevelSync.IsOutgrown(scene)) LevelSync.Set(true);
            yield return new WaitForSecondsRealtime(2f);

            // --- Making them ----------------------------------------------------------------------------------------------------
            bool ids = true, counts = true, near = true, words = true;
            var dangers = new Dictionary<string, int>();
            for (int i = 0; i < 600; i++)
            {
                var one = DungeonMaps.Any(player, i % 3);
                var back = DungeonMaps.Read(one.Id);
                ids &= back != null && back.Id == one.Id && ReferenceEquals(GameData.ItemDB.GetItemByID(one.Id), DungeonMaps.ItemOf(one));
                counts &= one.Count == new[] { 2, 3, 5 }[one.Grade] && DungeonMaps.DangerLines(one).Count() == one.Count && DungeonMaps.BountyLines(one).Count() == one.Grade + 1;
                near &= DungeonRuns.Runnable(one.Scene) && DungeonTrials.Places(player.Level).Contains(one.Scene) && (one.Twists & ~DungeonTwists.MaskFor(one.Scene)) == 0;
                words &= !DungeonMaps.ItemOf(one).ItemName.Any(char.IsDigit);
                foreach (string line in DungeonMaps.DangerLines(one).Concat(DungeonMaps.BountyLines(one))) { string word = line.Split(':')[0]; dangers[word] = (dangers.TryGetValue(word, out int n) ? n : 0) + 1; }
            }
            log("  in 600 maps: " + string.Join(", ", dangers.OrderByDescending(pair => pair.Value).Select(pair => $"{pair.Key} {pair.Value}")));
            Check(ids, "a map is all in its id, and loads from it");
            Check(counts, "a grade sets how many dangers and bounties it has");
            Check(near && words, "maps lead to dungeons near the character's level, and have no numbers in their names");
            Check(Enum.GetValues(typeof(Danger)).Cast<Danger>().Where(one => one != Danger.None).All(one => dangers.ContainsKey(one.ToString())) && Enum.GetValues(typeof(Bounty)).Cast<Bounty>().Where(one => one != Bounty.None).All(one => dangers.ContainsKey(one.ToString())), "every danger and bounty is found");
            Check(DungeonMaps.Read("ar_dungeon_map_Nowhere_0_1_0_1") == null && DungeonMaps.Read("ar_dungeon_map_" + scene + "_7_1_0_1") == null && DungeonMaps.Read("ar_dungeon_map_" + scene) == null, "a damaged id is no map");
            var pays = Enumerable.Range(0, 3).Select(grade => DungeonMaps.Pay(new DungeonMaps.Map { Scene = scene, Grade = grade }, tier, 35)).ToArray();
            log("  pay: " + string.Join(" | ", Enumerable.Range(0, 3).Select(grade => DungeonMaps.Describe(new DungeonMaps.Map { Scene = scene, Grade = grade }, tier, 35))));
            var gold = DungeonRuns.Pay(scene, DungeonRuns.Kind.Timed, tier, DungeonRuns.Medal.Gold, 5);
            log($"  a gold run with five twists: {gold.Seals} seals, {gold.Essence} essence, {DungeonRuns.Pieces(DungeonRuns.Medal.Gold, 5)} pieces");
            Check(pays[0].Seals < pays[1].Seals && pays[1].Seals < pays[2].Seals && pays[0].Essence < pays[2].Essence && pays[0].Pieces < pays[2].Pieces && pays[0].Gold < pays[2].Gold, "a higher grade pays more");
            string from = tier >= 1 && DungeonLoot.HasTable(scene) ? LevelSync.GearScene(scene) : scene;
            for (int grade = 0; grade < 3; grade++)
            {
                var kind = new DungeonMaps.Map { Scene = scene, Grade = grade };
                var prize = DungeonMaps.Prize(kind);
                bool scrolls = true, better = true, many = true, once = true;
                for (int i = 0; i < 60; i++)
                {
                    var chest = DungeonMaps.Chest(kind, from, tier, player, player.Level);
                    var gear = chest.Where(entry => entry.Item.RequiredSlot != Item.SlotType.General).ToArray();
                    scrolls &= chest.Count - gear.Length == grade + 1 && chest.Except(gear).All(entry => entry.Item.ItemName.Contains("Scroll") && entry.Quality == 1);
                    many &= gear.Length == pays[grade].Pieces + 1;
                    once &= chest.Select(entry => entry.Item.Id).Distinct().Count() == chest.Count;
                    better &= EquipmentFusion.RankOf(gear[0].Quality) == prize.Rank && gear.Skip(1).All(entry => EquipmentFusion.RankOf(entry.Quality) < prize.Rank);
                    if (i == 0) log($"  {ClearanceCoffer.Names[pays[grade].Chest]}: " + string.Join(", ", chest.Select(entry => DungeonContracts.RankedName(entry.Item, entry.Quality))));
                }
                Check(scrolls && many && once && better, $"{ClearanceCoffer.Names[pays[grade].Chest]}: {grade + 1} scrolls {scrolls}, {pays[grade].Pieces + 1} pieces {many}, all different {once}, one at +{prize.Rank} {better}");
            }

            // --- In the bags ------------------------------------------------------------------------------------------------------
            foreach (var slot in bags.StoredSlots.Where(slot => slot != null && !slot.TrashSlot)) { slot.MyItem = bags.Empty; slot.Quantity = 1; }
            var small = DungeonMaps.Make(scene, 0);
            var give = new List<(Item, int)> { (DungeonMaps.ItemOf(small), 1), (DungeonMaps.ItemOf(DungeonMaps.Make("Bonepits", 1)), 1), (DungeonMaps.ItemOf(DungeonMaps.Make(scene, 2)), 1) };
            Check(DungeonContracts.Give(bags, give, out string why) && DungeonMaps.Held(bags).Length == 3, "three maps in the bags " + why);
            var mine = DungeonMaps.Held(bags).First(slot => slot.MyItem.Id == small.Id);
            Check(!DungeonMaps.Reroll(mine, out why) && mine.MyItem.Id == small.Id, "no reroll without essence: " + why);
            DungeonContracts.Give(bags, new List<(Item, int)> { (EquipmentEnchantments.Essence(), 200) }, out _);
            Check(DungeonMaps.Reroll(mine, out why) && mine.MyItem.Id != small.Id && DungeonMaps.Read(mine.MyItem.Id).Scene == scene && DungeonMaps.Read(mine.MyItem.Id).Grade == 0 && EquipmentEnchantments.CountEssence(bags) == 192, $"8 essence draws it anew: {why}");
            var was = DungeonMaps.Read(mine.MyItem.Id);
            Check(DungeonMaps.Raise(mine, out why) && EquipmentEnchantments.CountEssence(bags) == 167, "25 essence raises it");
            var now = DungeonMaps.Read(mine.MyItem.Id);
            Check(now.Grade == 1 && (now.Dangers & was.Dangers) == was.Dangers && (now.Curses & was.Curses) == was.Curses && (now.Bounties & was.Bounties) == was.Bounties && now.Count == 3 && DungeonMaps.BountyLines(now).Count() == 2, "it keeps what it had and gains more");
            Check(DungeonMaps.Raise(mine, out _) && !DungeonMaps.Raise(mine, out why) && DungeonMaps.Read(mine.MyItem.Id).Count == 5, "twice at most: " + why);
            plugin.ShowMapsForTest(true);
            yield return new WaitForSecondsRealtime(1.2f);
            ScreenCapture.CaptureScreenshot(Path.Combine(home, "ascendant-maps-page.png"));
            yield return new WaitForSecondsRealtime(.7f);
            plugin.ShowMapsForTest(false);

            // --- Opening one --------------------------------------------------------------------------------------------------------
            NPC[] Alive() => UnityEngine.Object.FindObjectsOfType<NPC>().Where(npc => npc.gameObject.scene.name == scene && DungeonClear.Combatant(npc)
                && npc.GetComponent<Character>() is Character one && one.Alive && one.MyStats != null && one.MyStats.CurrentHP > 0).ToArray();
            void Hit(Character foe, int turn)
            {
                foe.Invulnerable = false;
                int amount = (int)Math.Min(1000000000L, foe.MyStats.CurrentMaxHP * 400L);
                if (turn % 2 == 0) foe.MagicDamageMe(amount, true, GameData.DamageType.Magic, caster, 0f, amount); else foe.DamageMe(amount, true, GameData.DamageType.Physical, caster, false, false, 0);
            }
            string refused = null;
            IEnumerable<object> Open(DungeonMaps.Map map)
            {
                GameData.InCombat = false;
                yield return null;
                GameData.InCombat = false;
                int handle = SceneManager.GetActiveScene().handle;
                bool ok = finder.TryRun(player, area, DungeonRuns.Kind.Timed, map.Twists, out refused, null, map);
                Check(ok, $"{map.Name} opens {refused}");
                float until = Time.realtimeSinceStartup + 70f;
                while (ok && Time.realtimeSinceStartup < until && DungeonRuns.Stage == DungeonRuns.Phase.Travelling) yield return null;
                until = Time.realtimeSinceStartup + 15f;
                while (ok && Time.realtimeSinceStartup < until && DungeonRuns.Stage == DungeonRuns.Phase.Countdown) yield return null;
                Check(DungeonRuns.Stage == DungeonRuns.Phase.Running && SceneManager.GetActiveScene().handle != handle && DungeonMaps.Active?.Id == map.Id, "in a fresh dungeon");
                yield return null;
            }
            int health = player.CurrentMaxHP;
            float usualChance = .05f;
            bool usualFog = RenderSettings.fog;
            int own = DungeonTwists.MaskFor(scene) & (DungeonTwists.Bit(DungeonTwists.Twist.Fortified) | DungeonTwists.Bit(DungeonTwists.Twist.Tyrannical));
            var full = new DungeonMaps.Map
            {
                Scene = scene, Grade = 2, Curses = Curse.Stalwart, Bounties = Bounty.Hoard | Bounty.Riches | Bounty.Veins | Bounty.Seals | Bounty.Scribe | Bounty.Masterwork | Bounty.Atlas | Bounty.Trophies,
                Dangers = (Danger)own | Danger.Crowned | Danger.Parched | Danger.Moonless | Danger.Frail | Danger.Leaden | Danger.Haunted
            };
            foreach (var step in Open(full)) yield return step;
            if (DungeonRuns.Stage != DungeonRuns.Phase.Running) yield break;
            yield return new WaitForSecondsRealtime(1.5f);
            health = Mathf.RoundToInt(player.CurrentMaxHP / .75f);
            player.CalcStats();
            Check(DungeonTwists.Mask == own && DungeonRuns.Curses == Curse.Stalwart, $"its twists and curses are on ({DungeonTwists.Names(DungeonTwists.Mask)}, {DungeonRuns.Curses})");
            Check(Mathf.Abs(DungeonTwists.ChampionChance(usualChance) - usualChance * 3f) < .001f, $"champions x{DungeonTwists.ChampionChance(usualChance) / usualChance:0.0}");
            Check(RenderSettings.fog && RenderSettings.fogEndDistance < 30f, "Moonless: darkness closes in");
            Check(DungeonMaps.Scrolls(full) == 4 && DungeonMaps.Prize(full).Rank == 9, "Scribe and Masterwork: a fourth scroll, and the best piece at +9");
            player.CurrentHP = 10;
            player.HealMe(100);
            Check(player.CurrentHP == 70, $"Parched: 100 healing restores {player.CurrentHP - 10}");
            player.CurrentHP = player.CurrentMaxHP;
            GameData.InCombat = true;
            float limit = Time.time + 9f;
            var bombs = (System.Collections.ICollection)AccessTools.Field(typeof(EnemyCurses), "Bombs").GetValue(null);
            while (Time.time < limit && bombs.Count == 0) { GameData.InCombat = true; yield return null; }
            Check(bombs.Count > 0, "Haunted: the ground erupts in a fight");
            yield return new WaitForSecondsRealtime(.4f);
            ScreenCapture.CaptureScreenshot(Path.Combine(home, "ascendant-maps-run.png"));
            yield return new WaitForSecondsRealtime(.7f);
            GameData.InCombat = false;

            var boss = Alive().Where(npc => DungeonClear.Boss(npc, scene)).Select(npc => npc.GetComponent<Character>()).First();
            var purse = boss.GetComponent<LootTable>();
            for (int i = 0; i < 200 && boss != null && boss.Alive; i++) { Hit(boss, i); yield return null; }
            int trophies = purse == null ? 0 : purse.ActualDrops.Count(item => item != null && (tier == 0 || DungeonLoot.IsDungeonGear(item)));
            Check(purse != null && trophies >= 1, $"Trophies: the boss carries {trophies} pieces and {purse?.MyGold} gold");
            Check(!purse.ActualDrops.Any(item => item == null) && purse.ActualDrops.Count == purse.ActualDropsQual.Count, "its corpse is sound");
            DungeonRuns.PretendDead = true;
            yield return null; yield return null;
            DungeonRuns.PretendDead = false;
            yield return null;
            Check(BossBoons.Offer == null && BossBoons.Waiting == 0 && BossBoons.Mine.Count == 0, "the fallen boss offers no boon");
            Check(DungeonRuns.Now.Deaths == 1 && DungeonRuns.Stage == DungeonRuns.Phase.Running, "one death of three is not the end");
            int seals = DungeonContracts.SealsAt(tier), mapsBefore = DungeonMaps.Held(bags).Length, handed = DungeonRuns.Coins;
            var due = DungeonMaps.Pay(full, tier, player.Level);
            // Rewards of earlier runs may still be waiting.
            var waiting = (List<(Item Item, int Quality)>)AccessTools.Field(typeof(DungeonRuns), "waiting").GetValue(null);
            int older = waiting.Count;
            limit = Time.realtimeSinceStartup + 75f;
            for (int turn = 0; Time.realtimeSinceStartup < limit && DungeonRuns.Stage == DungeonRuns.Phase.Running; turn++)
            {
                foreach (var npc in Alive().Take(12)) Hit(npc.GetComponent<Character>(), turn);
                yield return null;
            }
            Check(DungeonRuns.Stage == DungeonRuns.Phase.Over, "a full clear finishes the map");
            Check(DungeonContracts.SealsAt(tier) == seals + due.Seals, $"it pays the seals shown (+{due.Seals})");
            waiting = waiting.Skip(older).ToList();
            log("  rewards: " + string.Join(", ", waiting.Select(entry => $"{entry.Item.ItemName} ({entry.Quality})")));
            Check(waiting.Count(entry => !entry.Item.Stackable && !DungeonMaps.IsMap(entry.Item)) >= 8 && waiting.Any(entry => entry.Item.Id == EquipmentEnchantments.EssenceId && entry.Quality == due.Essence), $"with eight pieces and {due.Essence} essence");
            var found = DungeonMaps.Held(bags).Select(slot => DungeonMaps.Read(slot.MyItem.Id)).Concat(waiting.Select(entry => DungeonMaps.Read(entry.Item.Id))).Where(one => one != null).ToArray();
            var top = DungeonMaps.Prize(full);
            Check(waiting.Count(entry => entry.Item.ItemName.Contains("Scroll")) == DungeonMaps.Scrolls(full) && waiting.Any(entry => EquipmentFusion.CanFuse(entry.Item) && EquipmentFusion.RankOf(entry.Quality) == top.Rank), $"with {DungeonMaps.Scrolls(full)} stat scrolls and a piece at +{top.Rank}");
            Check(found.Length >= mapsBefore + 1 && DungeonRuns.Chest != null, $"Atlas: another map is found ({found.Length - mapsBefore})");
            yield return null; yield return null;
            Check(DungeonMaps.Active == null && RenderSettings.fog == usualFog | RenderSettings.fogEndDistance > 30f && Mathf.Abs(player.CurrentMaxHP - health) <= health * .02f && DungeonTwists.ChampionChance(usualChance) < usualChance * 2.1f, $"then its dangers are gone ({player.CurrentMaxHP} of {health} health)");
            yield return new WaitForSecondsRealtime(.6f);
            GameData.InCombat = false;
            ScreenCapture.CaptureScreenshot(Path.Combine(home, "ascendant-maps-cleared.png"));
            yield return new WaitForSecondsRealtime(.7f);
            for (int i = 0; i < 20 && DungeonRuns.Waiting > 0; i++) { GameData.InCombat = false; DungeonRuns.TakeAll(); yield return new WaitForSecondsRealtime(.1f); }
            Check(DungeonRuns.Waiting == 0, "and everything can be taken");
            DungeonClear.EmptyChestForTest();
            float calm = Time.realtimeSinceStartup + 15f;
            AccessTools.Field(typeof(DungeonRuns), "returnAt").SetValue(null, Time.unscaledTime - 1f);
            while (Time.realtimeSinceStartup < calm && (DungeonRuns.Returning || GameData.Zoning)) { GameData.InCombat = false; yield return null; }
            yield return new WaitForSecondsRealtime(1f);

            // --- Losing one -----------------------------------------------------------------------------------------------------------
            seals = DungeonContracts.SealsAt(tier);
            var harsh = new DungeonMaps.Map { Scene = scene, Grade = 0, Dangers = Danger.Unforgiving | Danger.Frail, Bounties = Bounty.Seals };
            foreach (var step in Open(harsh)) yield return step;
            Check(BossBoons.Mine.Count == 0 && BossBoons.Offer == null, "no boon at the door");
            DungeonRuns.PretendDead = true;
            yield return null; yield return null;
            DungeonRuns.PretendDead = false;
            yield return null; yield return null;
            Check(!DungeonRuns.Going && DungeonMaps.Active == null && DungeonContracts.SealsAt(tier) == seals, "Unforgiving: the first death closes it, without pay");
            Check(DungeonMaps.HealthFactor == 1f && DungeonRuns.Block(area, DungeonRuns.Kind.Timed) == null, "and the next can be opened");

            // --- A trip that fails gives the map back ----------------------------------------------------------------------------------
            foreach (var slot in DungeonMaps.Held(bags)) DungeonMaps.Spend(slot);
            DungeonMaps.Refund(harsh);
            Check(DungeonMaps.Held(bags).Length == 1 && DungeonMaps.Held(bags)[0].MyItem.Id == harsh.Id, "a map that could not open comes back");

            // --- How often ----------------------------------------------------------------------------------------------------------------
            var foe = Alive().Select(npc => npc.GetComponent<Character>()).First(one => !DungeonClear.Boss(one.MyNPC, scene));
            var table = foe.GetComponent<LootTable>();
            int Drops(int times) { int n = 0; for (int i = 0; i < times; i++) { table.ActualDrops.Clear(); table.ActualDropsQual.Clear(); DungeonMaps.AddReward(table, foe); n += table.ActualDrops.Count(DungeonMaps.IsMap); } table.ActualDrops.Clear(); table.ActualDropsQual.Clear(); return n; }
            int common = Drops(1000);
            Champions.Promote(foe, Champions.Trait.Frenzied);
            int crowned = Drops(4000);
            var chief = Alive().Select(npc => npc.GetComponent<Character>()).First(one => DungeonClear.Boss(one.MyNPC, scene));
            table = chief.GetComponent<LootTable>();
            foe = chief;
            int bossy = Drops(2000);
            log($"  maps from 1000 ordinary enemies {common}, 4000 champions {crowned}, 2000 bosses {bossy}");
            Check(common == 0 && crowned is > 110 and < 215 && bossy is > 150 and < 255, "champions drop one in 25, bosses one in 10");
        }
    }
}
