using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;

namespace AscendantRealms
{
    // story=1 in the live test. In a dungeon: its page and its envoy. Outdoors, from Tier 3: a meeting with the King.
    // On Tier 10, anywhere: the last fight as well.
    internal static class StoryTest
    {
        private static long hurt;
        private static void Measure(Stats __instance, ref int __0) { if (__instance == GameData.PlayerStats && __0 > 0) { hurt += __0; __0 = 0; } }

        internal static IEnumerable<object> Steps(string scene, int tier, Stats player, string home, Action<string> log, Action<bool, string> Check)
        {
            Champions.Paused = ZoneEvents.Paused = Nemesis.Paused = EnemyCamps.Paused = true;
            BossBoons.HoldForTest();
            var plugin = UnityEngine.Object.FindObjectOfType<AscendantRealmsPlugin>();
            var me = player.Myself;
            float until = Time.realtimeSinceStartup + 20f;
            while (!(TierLadder.Ready && VillainStory.Ready) && Time.realtimeSinceStartup < until) yield return new WaitForSecondsRealtime(.25f);
            Check(VillainStory.Ready, "the story is loaded");
            if (!VillainStory.Ready) yield break;
            VillainStory.Paused = true;
            me.Invulnerable = true;

            // --- The text and its places
            var asked = new HashSet<string>(TierLadder.Dungeons.Select(area => area.Scene));
            var all = StoryText.Chapters;
            Check(all.Length == TierLadder.Highest, $"{all.Length} chapters, one a tier");
            Check(all.All(one => one.Pages.Length == 3 && one.Pages.Select(page => page.Scene).Append(one.EnvoyScene).Distinct().Count() == 4), "three pages and an envoy, each in another dungeon");
            var unknown = all.SelectMany(one => one.Pages.Select(page => page.Scene).Append(one.EnvoyScene)).Where(name => !asked.Contains(name)).Distinct().ToArray();
            Check(unknown.Length == 0, "every place is a dungeon its tier asks for" + (unknown.Length > 0 ? ": not " + string.Join(", ", unknown) : ""));
            var unused = asked.Where(name => !all.Any(one => one.EnvoyScene == name || one.Pages.Any(page => page.Scene == name))).ToArray();
            log($"  dungeons without a part: {(unused.Length == 0 ? "none" : string.Join(", ", unused))}");
            Check(all.Select(one => one.Envoy).Distinct().Count() == all.Length && all.Where((one, i) => VillainStory.Meets(i + 1)).All(one => one.KingGreets != null && one.KingLeaves != null && one.KingGloats != null), "names and the King's words are complete");
            Check(VillainStory.KingPrefab != null, $"the King has a body ({VillainStory.KingPrefab?.name})");

            // --- The rules
            int was = TierLadder.Unlocked;
            TierLadder.Set(4); VillainStory.StartForTest(4);
            Check(VillainStory.Current == 4 && VillainStory.Done(3) && VillainStory.Pages(4) == 0, $"a character on Tier 4 begins with chapter 4, the others are told ({VillainStory.Current})");
            TierLadder.Set(1); VillainStory.StartForTest(1);
            Check(VillainStory.Current == 1, "a new one begins with the first");
            VillainStory.MarkForTest(1, true, true, false);
            Check(VillainStory.Current == 1 && VillainStory.Next().Contains("trial of Tier 1"), $"the trial closes a chapter ({VillainStory.Next()})");
            TierLadder.Set(2);
            Check(VillainStory.Current == 2, "won, the next begins");
            TierLadder.Set(10);
            VillainStory.MarkForTest(2, true, true, false); VillainStory.MarkForTest(3, true, true, false);
            Check(VillainStory.Current == 3 && (tier < 3 || VillainStory.Next().Contains("looking for you")), $"chapter 3 waits for the meeting ({VillainStory.Next()})");
            string saved = VillainStory.SavedForTest;
            VillainStory.ReloadForTest();
            Check(VillainStory.SavedForTest == saved, $"saved and read again ({saved})");
            Check(TierTrial.Begin(true) != null && !TierTrial.Going, $"no last fight yet ({TierTrial.Blocked(player, true)})");

            var lamp = DungeonLoot.KingsLamp(10);
            Check(lamp != null && !lamp.ItemName.Any(char.IsDigit) && DungeonLoot.IsGearId(lamp.Id), $"the reward: {lamp?.ItemName}, {lamp?.RequiredSlot}");
            if (lamp != null)
            {
                int Sum(Item item) => item.Str + item.End + item.Dex + item.Agi + item.Int + item.Wis + item.Cha;
                var like = asked.Concat(ZoneJournal.Zones("").Select(zone => zone.Scene)).Distinct().Select(name => DungeonLoot.Keepsake(name, 10)).Where(item => item != null && item.RequiredSlot == lamp.RequiredSlot).ToArray();
                log($"  {lamp.ItemName}: health {lamp.HP}, attributes {Sum(lamp)}; zone keepsakes of the slot: health {string.Join("/", like.Select(item => item.HP))}, attributes {string.Join("/", like.Select(Sum))}");
                Check(like.Length == 0 || Sum(lamp) <= like.Max(Sum) * 1.2f, "no stronger than what a finished zone journal gives");
                Check(GameData.ItemDB.GetItemByID(lamp.Id)?.ItemName == lamp.ItemName, "a saved one is found again");
            }

            var harmony = new Harmony("ascendant.storytest");
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Stats), nameof(Stats.ReduceHP)), prefix: new HarmonyMethod(typeof(StoryTest), nameof(Measure)) { priority = Priority.First });

            // What one ordinary enemy of the zone does to this character, to compare with.
            var usual = UnityEngine.Object.FindObjectsOfType<NPC>().Where(npc => DungeonClear.Combatant(npc) && !DungeonClear.Boss(npc, scene) && !npc.GetComponent<Character>().Invulnerable && npc.GetComponent<Character>().Alive)
                .OrderByDescending(npc => npc.GetComponent<Stats>().Level).Take(1).Select(npc => npc.GetComponent<Character>()).FirstOrDefault();
            if (usual != null)
            {
                log($"  ordinary: {usual.MyNPC.NPCName}, level {usual.MyStats.Level}, health {usual.MyStats.CurrentMaxHP:N0}");
                foreach (var step in Fight(usual, null)) yield return step;
                Strike(usual, me);
            }

            // --- A page of this dungeon, from a boss that falls here
            var bosses = UnityEngine.Object.FindObjectsOfType<NPC>().Where(npc => DungeonClear.Combatant(npc) && DungeonClear.Boss(npc, scene) && npc.GetComponent<Character>().Alive).OrderBy(npc => BossLinks.Owns(npc.GetComponent<Character>())).ToList();
            log($"  bosses here: {string.Join(", ", bosses.Select(npc => npc.NPCName))}");
            IEnumerable<object> Fell()
            {
                var one = bosses[0]; bosses.RemoveAt(0); string name = one.NPCName; var body = one.GetComponent<Character>();
                one.GetComponent<NavMeshAgent>()?.Warp(ZoneEvents.Around(me.transform.position, 0f, 6f));
                int last = 0;
                for (float end = Time.time + 6f; Time.time < end && body != null && body.Alive;)
                {
                    // Linked bosses only fall together.
                    foreach (var each in BossLinks.Owns(body) ? BossLinks.Pair.ToArray() : new[] { body })
                        if (each != null && each.Alive)
                        {
                            // Far from home an enemy gives up and nothing hurts it: this one lives here now.
                            ZoneEvents.Settle(each.MyNPC, each.transform.position);
                            each.Invulnerable = false; each.MyStats.SpellShield = 0;
                            last = Strike(each, me);
                        }
                    yield return null;
                }
                log($"  {name}: {(body == null ? "gone" : body.Alive ? $"alive, {body.MyStats.CurrentHP:N0}, protected {body.Invulnerable}" : "dead")}, {(body == null ? 0f : Vector3.Distance(body.transform.position, me.transform.position)):0} yards, sync {LevelSync.Active}, tier {HeroicRewards.ActiveTier}, chapter {VillainStory.Current}, last blow {last}, linked {BossLinks.Owns(body)}");
            }
            IEnumerable<object> Sync(bool on)
            {
                for (float end = Time.time + 20f; Time.time < end && LevelSync.On != on;) { GameData.InCombat = false; LevelSync.Set(on); yield return null; }
                yield return new WaitForSecondsRealtime(1f);
                Check(LevelSync.On == on, $"level sync is {(on ? "on" : "off")}");
            }
            int chapter = Enumerable.Range(1, Math.Min(tier, 10)).FirstOrDefault(i => all[i - 1].Pages.Any(page => page.Scene == scene));
            bool synced = LevelSync.On;
            if (chapter > 0 && bosses.Count > 0)
            {
                TierLadder.Set(10); VillainStory.StartForTest(chapter);
                int page = Array.FindIndex(all[chapter - 1].Pages, one => one.Scene == scene);
                if (!TierLadder.NearLevel(scene, player))
                {
                    foreach (var step in Sync(false)) yield return step;
                    VillainStory.Progress(scene);
                    Check(!VillainStory.HasPage(chapter, page), "far below the level, a boss here tells nothing");
                    Check(VillainStory.Next().Contains("Level sync"), $"and the page says why ({VillainStory.Next()})");
                    foreach (var step in Sync(true)) yield return step;
                }
                int gold = GameData.PlayerInv.Gold;
                foreach (var step in Fell()) yield return step;
                yield return new WaitForSecondsRealtime(1f);
                Check(VillainStory.HasPage(chapter, page) && VillainStory.Pages(chapter) == 1, $"the first boss carried the page of chapter {chapter}");
                Check(GameData.PlayerInv.Gold - gold >= VillainStory.PageGold * player.Level, "with a little gold");
                foreach (var step in Page(plugin, home, "story-page", chapter)) yield return step;
            }

            // --- The envoy of this dungeon
            chapter = Enumerable.Range(1, Math.Min(tier, 10)).FirstOrDefault(i => all[i - 1].EnvoyScene == scene);
            if (chapter > 0)
            {
                if (!TierLadder.NearLevel(scene, player)) foreach (var step in Sync(true)) yield return step;
                TierLadder.Set(10); VillainStory.StartForTest(chapter);
                VillainStory.Progress(scene); VillainStory.Progress(scene);
                VillainStory.MarkForTest(chapter, true, false, false);
                Check(!VillainStory.Here, "no envoy before a boss has fallen");
                if (bosses.Count > 0) { foreach (var step in Fell()) yield return step; } else VillainStory.Progress(scene);
                VillainStory.Paused = false;
                foreach (var step in Arrives()) yield return step;
                var envoy = VillainStory.Body;
                Check(envoy != null && envoy.MyNPC.NPCName == all[chapter - 1].Envoy, $"the envoy of chapter {chapter} comes: {envoy?.MyNPC.NPCName}");
                if (envoy != null)
                {
                    log($"  {envoy.MyNPC.name}: level {envoy.MyStats.Level}, health {envoy.MyStats.CurrentMaxHP:N0}, {Vector3.Distance(envoy.transform.position, me.transform.position):0} yards away");
                    Check(!DungeonClear.Combatant(envoy.MyNPC), "it is no part of the dungeon's clear");
                    int before = DungeonContracts.SealsAt(tier);
                    foreach (var step in Fight(envoy, "story-envoy")) yield return step;
                    Strike(envoy, me);
                    yield return new WaitForSecondsRealtime(1f);
                    Check(VillainStory.EnvoyDone(chapter) && !VillainStory.Here, "beaten, its part is done");
                    Check(DungeonContracts.SealsAt(tier) == before + VillainStory.EnvoySeals + chapter / 2, $"it pays {DungeonContracts.SealsAt(tier) - before} seals");
                }
                VillainStory.Paused = true;
            }
            if (LevelSync.On != synced) foreach (var step in Sync(synced)) yield return step;

            // --- The King, outdoors
            if (DungeonClear.IsOutdoor(scene) && tier >= 3)
                foreach (int at in new[] { 3, 5, 7, 9 }.Where(at => at <= tier))
                {
                    TierLadder.Set(10); VillainStory.StartForTest(at);
                    VillainStory.MarkForTest(at, true, true, false);
                    VillainStory.Wait = 2f;
                    VillainStory.Paused = false;
                    Hush(me);
                    foreach (var step in Arrives()) yield return step;
                    var king = VillainStory.Body;
                    Check(king != null && king.MyNPC.NPCName == StoryText.King, $"chapter {at}: the King appears ({VillainStory.HeldForTest})");
                    if (king == null) continue;
                    log($"  level {king.MyStats.Level}, health {king.MyStats.CurrentMaxHP:N0}");
                    if (at == 3)
                    {
                        Check(!king.MyStats.Myself.Invulnerable && king.MyNPC.CurrentAggroTarget == null, "he waits in his place");
                        foreach (var step in Fight(king, "story-king")) yield return step;
                        king.MyStats.CurrentHP = Mathf.CeilToInt(king.MyStats.CurrentMaxHP * (VillainStory.LeavesAt(at) + .05f));
                        yield return null; yield return null;
                        Check(VillainStory.Here && !VillainStory.Met(at), "above his limit he stays");
                    }
                    int before = DungeonContracts.SealsAt(tier);
                    // A blow that would kill him.
                    Blow(king, me);
                    yield return null; yield return null;
                    Check(VillainStory.Met(at) && !VillainStory.Here && king == null, "one great blow does not kill him: he escapes");
                    Check(DungeonContracts.SealsAt(tier) == before + VillainStory.MeetingSeals + at / 2, $"and leaves {DungeonContracts.SealsAt(tier) - before} seals");
                    if (at == 3) { ScreenCapture.CaptureScreenshot(Path.Combine(home, "ascendant-story-escape.png")); yield return new WaitForSecondsRealtime(.6f); }
                    VillainStory.Paused = true;
                    yield return new WaitForSecondsRealtime(1f);
                }

            // --- The last fight
            if (tier == 10)
            {
                TierLadder.Set(10); VillainStory.StartForTest(10); VillainStory.MarkForTest(10, true, true, false);
                Check(VillainStory.Current == 10 && VillainStory.FinalBlocked() == null, $"the story lets the last fight begin ({VillainStory.FinalBlocked()})");
                Hush(me);
                yield return new WaitForSecondsRealtime(1f);
                foreach (var step in Page(plugin, home, "story-final-page", 10)) yield return step;
                GameData.InCombat = false;
                string blocked = TierTrial.Begin(true);
                Check(blocked == null && TierTrial.Finale, $"it begins here ({blocked})");
                int seals = DungeonContracts.SealsAt(10), purse = GameData.PlayerInv.Gold;
                int free = GameData.PlayerInv.StoredSlots.Count(slot => slot != null && !slot.TrashSlot && slot.MyItem == GameData.PlayerInv.Empty);
                for (int wave = 1; wave <= TierTrial.FinalSquads + 2 && TierTrial.Going; wave++)
                {
                    float wait = Time.time + 25f;
                    while (Time.time < wait && !(TierTrial.Wave == wave && TierTrial.Enemies.Any())) yield return null;
                    yield return new WaitForSecondsRealtime(1.5f);
                    var foes = TierTrial.Enemies.ToArray();
                    Check(wave <= TierTrial.FinalSquads ? foes.Length >= 3 : foes.Length == 1, $"wave {wave}: {string.Join(", ", foes.Select(one => $"{one.MyNPC.NPCName} {one.MyStats.CurrentMaxHP:N0}"))}");
                    if (foes.Length == 0) break;
                    hurt = 0; float began = Time.time;
                    me.Invulnerable = false;
                    bool moved = false, shot = false;
                    while (Time.time - began < (wave <= TierTrial.FinalSquads ? 5f : 20f) && TierTrial.Going)
                    {
                        moved |= TierBossMechanics.WarningForTest;
                        if (!shot && Time.time - began > 7f) { shot = true; ScreenCapture.CaptureScreenshot(Path.Combine(home, $"ascendant-story-wave{wave}.png")); }
                        player.CurrentHP = player.CurrentMaxHP;
                        yield return null;
                    }
                    me.Invulnerable = true;
                    log($"  hurt {hurt / Math.Max(1f, Time.time - began) / player.CurrentMaxHP:P1} of health a second, standing still");
                    if (wave <= TierTrial.FinalSquads) { foreach (var step in Finish()) yield return step; continue; }
                    Check(moved, $"{foes[0].MyNPC.NPCName} uses boss moves");
                    if (wave == TierTrial.FinalSquads + 1) { Strike(foes[0], me); yield return null; continue; }
                    var king = foes[0];
                    Check(king.MyNPC.NPCName == StoryText.King, "the King comes last");
                    for (int kneel = 1; kneel <= 2; kneel++)
                    {
                        Blow(king, me);
                        float share = (float)king.MyStats.CurrentHP / king.MyStats.CurrentMaxHP;
                        Check(king.Alive && Mathf.Abs(share - (kneel == 1 ? .7f : .4f)) < .02f, $"no blow takes him past the moment he kneels ({share:P0})");
                        yield return new WaitForSecondsRealtime(2f);
                        var shades = TierTrial.Enemies.Where(one => one != king).ToArray();
                        Check(king.Invulnerable && shades.Length == 2 && TierTrial.Phase == kneel, $"he kneels: {string.Join(", ", shades.Select(one => $"{one.MyNPC.NPCName} {one.MyStats.CurrentMaxHP:N0}"))}");
                        ScreenCapture.CaptureScreenshot(Path.Combine(home, $"ascendant-story-kneel{kneel}.png"));
                        yield return new WaitForSecondsRealtime(1f);
                        int held = king.MyStats.CurrentHP;
                        king.MagicDamageMe(100000, true, GameData.DamageType.Magic, me, 0f, 100000);
                        Check(king.MyStats.CurrentHP >= held && king.MyStats.Stunned, "nothing hurts him meanwhile, and he holds still");
                        foreach (var shade in shades) Strike(shade, me);
                        yield return new WaitForSecondsRealtime(1f);
                        Check(king.Alive && !king.Invulnerable && !king.MyStats.Stunned, "his servants gone, he rises");
                    }
                    Check(king.MyNPC.NPCName == StoryText.Crownless, $"the crown is broken ({king.MyNPC.NPCName})");
                    yield return new WaitForSecondsRealtime(6f);
                    ScreenCapture.CaptureScreenshot(Path.Combine(home, "ascendant-story-crownless.png"));
                    yield return new WaitForSecondsRealtime(.6f);
                    Strike(king, me);
                    yield return new WaitForSecondsRealtime(1.5f);
                }
                Check(!TierTrial.Going && TierTrial.Result == "won" && VillainStory.Wins == 1 && VillainStory.Current == 0, $"won: the story is told ({TierTrial.Result})");
                Check(DungeonContracts.SealsAt(10) == seals + VillainStory.FinalSeals && GameData.PlayerInv.Gold > purse, $"it pays {DungeonContracts.SealsAt(10) - seals} seals and {GameData.PlayerInv.Gold - purse:N0} gold");
                bool holds = GameData.PlayerInv.StoredSlots.Any(slot => slot != null && slot.MyItem != null && slot.MyItem.Id == lamp?.Id);
                Check(free > 0 ? holds && !VillainStory.Owed : VillainStory.Owed, $"the lamp is {(holds ? "in the bag" : VillainStory.Owed ? "kept until there is room" : "lost")}");
                Check(TierLadder.Unlocked == 10 && !VillainStory.PaysAgain, "once a day from now on");
                yield return new WaitForSecondsRealtime(1.5f);
                foreach (var step in Page(plugin, home, "story-told", 10)) yield return step;

                // Leaving ends it, and nothing stays behind.
                GameData.InCombat = false;
                Hush(me);
                yield return new WaitForSecondsRealtime(.5f);
                Check(TierTrial.Begin(true) == null, "it can be fought again");
                float soon = Time.time + 12f;
                while (Time.time < soon && !TierTrial.Enemies.Any()) yield return null;
                var left = TierTrial.Enemies.Select(one => one.MyNPC).ToArray();
                TierTrial.End("test");
                yield return new WaitForSecondsRealtime(.5f);
                Check(left.Length > 0 && left.All(npc => npc == null) && !TierTrial.Finale, "given up, its enemies are gone");
            }
            harmony.UnpatchSelf();
            TierLadder.Set(was);
            VillainStory.StartForTest(was);
            me.Invulnerable = false;

            IEnumerable<object> Arrives()
            {
                float wait = Time.time + 45f;
                while (Time.time < wait && VillainStory.Body == null) { GameData.InCombat = false; VillainStory.HurryForTest(); yield return null; }
            }

            IEnumerable<object> Fight(Character foe, string picture)
            {
                foe.GetComponent<NavMeshAgent>()?.Warp(ZoneEvents.Around(me.transform.position, me.transform.eulerAngles.y, 5f));
                foe.MyNPC.ForceAggroOn(me);
                hurt = 0; float began = Time.time;
                me.Invulnerable = false;
                bool moved = false, shot = false;
                while (Time.time - began < (picture == null ? 10f : 16f) && foe != null && foe.Alive)
                {
                    moved |= TierBossMechanics.WarningForTest;
                    if (!shot && picture != null && Time.time - began > 7.5f) { shot = true; ScreenCapture.CaptureScreenshot(Path.Combine(home, $"ascendant-{picture}.png")); }
                    player.CurrentHP = player.CurrentMaxHP;
                    yield return null;
                }
                me.Invulnerable = true;
                log($"  hurt {hurt / Math.Max(1f, Time.time - began) / player.CurrentMaxHP:P1} of health a second, standing still");
                if (picture != null) Check(moved, $"{foe?.MyNPC.NPCName} uses boss moves");
            }

            IEnumerable<object> Finish()
            {
                int wave = TierTrial.Wave;
                for (int i = 0; i < 400 && TierTrial.Going && TierTrial.Wave == wave && TierTrial.Enemies.Any(); i++)
                {
                    foreach (var one in TierTrial.Enemies.ToArray()) Strike(one, me);
                    yield return null;
                }
            }
        }

        // One blow that would kill anything. Spells can be resisted altogether, so until one lands.
        private static void Blow(Character foe, Character me)
        {
            int before = foe.MyStats.CurrentHP;
            for (int i = 0; i < 200 && foe.MyStats.CurrentHP >= before; i++) foe.MagicDamageMe(2000000000, true, GameData.DamageType.Magic, me, 0f, 2000000000);
        }

        private static int Strike(Character foe, Character me)
        {
            int last = 0;
            for (int i = 0; i < 40 && foe != null && foe.Alive; i++)
            {
                foe.MyStats.CurrentHP = Math.Min(foe.MyStats.CurrentHP, 1);
                last = foe.MagicDamageMe(100000, true, GameData.DamageType.Magic, me, 0f, 100000);
                if (foe.MyStats.CurrentHP <= 0) break;
                // Some enemies of the higher tiers resist every spell.
                last = foe.DamageMe(100000, true, GameData.DamageType.Physical, me, false, false, 100000);
                if (foe.MyStats.CurrentHP <= 0) break;
            }
            return last;
        }

        private static void Hush(Character me)
        {
            foreach (var spawn in SpawnPointManager.SpawnPointsInScene) if (spawn != null) spawn.canSpawn = false;
            foreach (var npc in UnityEngine.Object.FindObjectsOfType<NPC>())
                if (DungeonClear.Combatant(npc) && Vector3.Distance(npc.transform.position, me.transform.position) < 150f) { NPCTable.LiveNPCs?.Remove(npc); UnityEngine.Object.Destroy(npc.gameObject); }
            GameData.InCombat = false;
        }

        private static IEnumerable<object> Page(AscendantRealmsPlugin plugin, string home, string name, int chapter)
        {
            plugin.ShowHeroicForTest(true);
            AccessTools.Field(typeof(AscendantRealmsPlugin), "heroicSection").SetValue(plugin, 5);
            AscendantRealmsPlugin.ShowStoryForTest(chapter);
            yield return new WaitForSecondsRealtime(1.2f);
            ScreenCapture.CaptureScreenshot(Path.Combine(home, $"ascendant-{name}.png"));
            yield return new WaitForSecondsRealtime(.7f);
            plugin.ShowHeroicForTest(false);
        }
    }
}
