using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using UnityEngine.AI;
using Curse = AscendantRealms.DungeonTrials.Curse;

namespace AscendantRealms
{
    // Every curse, on a real elite: what its hits, wounds and death really do.
    internal static class CurseTest
    {
        private static int landed;
        private static readonly List<int> Blows = new List<int>();
        private static void Landed(Character __instance, int __0, int __result)
        {
            if (!TierBossMechanics.Resolving) landed = __0;
        }
        // The enemies around would kill the character: only the hits this test makes reach it.
        private static bool allowed;
        private static bool OnlyMeasured(Character __instance, ref int __result)
        {
            if (allowed || TierBossMechanics.Resolving || __instance != GameData.PlayerStats?.Myself) return true;
            __result = 0;
            return false;
        }
        // A measured hit takes 1 health, however hard it was.
        private static void Soften(Stats __instance, ref int __0) { if (allowed && __instance == GameData.PlayerStats && __0 > 1) __0 = 1; }
        // Before resistances lower it.
        private static void Blow(Character __instance, int __0) { if (TierBossMechanics.Resolving && __instance == GameData.PlayerStats.Myself) Blows.Add(__0); }

        internal static IEnumerable<object> Steps(string scene, Stats player, string home, Harmony harmony, Action<string> log, Action<bool, string> Check)
        {
            var caster = player.Myself;
            var last = new HarmonyMethod(typeof(CurseTest), nameof(Landed)) { priority = Priority.Last };
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Character), nameof(Character.DamageMe)), postfix: last);
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Character), nameof(Character.MagicDamageMe)), postfix: last);
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Character), nameof(Character.MagicDamageMe)), prefix: new HarmonyMethod(typeof(CurseTest), nameof(Blow)) { priority = Priority.Last });
            foreach (string name in new[] { nameof(Character.DamageMe), nameof(Character.MagicDamageMe), nameof(Character.BleedDamageMe) })
                harmony.Patch(AccessTools.DeclaredMethod(typeof(Character), name), prefix: new HarmonyMethod(typeof(CurseTest), nameof(OnlyMeasured)) { priority = Priority.First });
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Stats), "ReduceHP"), prefix: new HarmonyMethod(typeof(CurseTest), nameof(Soften)) { priority = Priority.Last });
            Champions.Paused = true;
            Champions.Reset();
            DungeonTwists.Force(DungeonTwists.Twist.None);
            yield return new WaitForSecondsRealtime(2.5f);

            // --- Words, and who gets what --------------------------------------------------------------------------------------
            Check(EnemyCurses.All.Length == 17 && EnemyCurses.All.All(one => EnemyCurses.Describe(one).Length > 0 && EnemyCurses.Describe(one).Length <= 88)
                && EnemyCurses.ForElites.All(one => EnemyCurses.DescribeOne(one).Length > 0), "17 curses, each explained");
            var met = new Dictionary<Curse, int>();
            bool rush = true;
            for (long when = 0; when < 200; when++)
                foreach (var trial in DungeonTrials.MakeDailies(when, 35, (int)(when % 11)).Concat(DungeonTrials.MakeGauntlet(when, 35, (int)(when % 11)).Runs))
                {
                    foreach (var one in DungeonTrials.Each(trial.Curses)) met[one] = (met.TryGetValue(one, out int count) ? count : 0) + 1;
                    rush &= trial.Kind != DungeonRuns.Kind.Rush || (trial.Curses & EnemyCurses.NeedsCrowd) == 0;
                }
            log("  in 200 days of contracts: " + string.Join(", ", met.Select(pair => $"{pair.Key} {pair.Value}")));
            Check(met.Count == 17 && rush, "contracts use every curse, and boss rushes none that need a crowd");
            Check(Champions.ReadList("5:3:64,6:1")[5] == (Champions.Trait.Vampiric | Champions.Trait.Frenzied) && Champions.CurseIn("5:3:64,6:1", 5) == Curse.Flickering
                && Champions.CurseIn("5:3:64,6:1", 6) == Curse.None && Champions.CurseIn("5:3:63", 5) == Curse.None, "a co-op party hears of an elite's curse");

            // --- The enemies ----------------------------------------------------------------------------------------------------
            var foes = new Queue<Character>(UnityEngine.Object.FindObjectsOfType<NPC>().Where(npc => npc.gameObject.scene.name == scene && DungeonClear.Combatant(npc) && !DungeonClear.Boss(npc, scene))
                .Select(npc => npc.GetComponent<Character>()).Where(one => one != null && one.Alive && one.MyStats != null && !one.Invulnerable && one.Master == null)
                .OrderBy(one => Vector3.Distance(one.transform.position, caster.transform.position)));
            log($"  {foes.Count} ordinary enemies");
            Character Next() { while (foes.Count > 0) { var one = foes.Dequeue(); if (one != null && one.Alive) return one; } return null; }
            void Warp(Character who, Vector3 at)
            {
                if (NavMesh.SamplePosition(at, out var ground, 4f, NavMesh.AllAreas)) at = ground.position;
                var agent = who.GetComponent<NavMeshAgent>();
                if (agent != null && agent.enabled && agent.isOnNavMesh) agent.Warp(at); else who.transform.position = at;
                Physics.SyncTransforms();
            }
            void Full(Character who) { who.MyStats.CurrentHP = who.MyStats.CurrentMaxHP; }
            var foe = Next();
            Check(foe != null, "an enemy to curse");
            if (foe == null) yield break;
            var rolls = Enumerable.Range(0, 1000).Select(_ => (Curse)AccessTools.DeclaredMethod(typeof(Champions), "RollCurse").Invoke(null, new object[] { foe })).ToArray();
            log($"  of 1000 elites {rolls.Count(one => one != Curse.None)} are cursed, with {rolls.Distinct().Count() - 1} curses");
            Check(rolls.Count(one => one != Curse.None) is > 420 and < 580 && rolls.Distinct().Count() == 17 && !rolls.Contains(Curse.Escalating), "about half of the elites carry one of 16 curses");
            Champions.Promote(foe, Champions.Trait.Frenzied, curse: Curse.Stalwart);
            Check(EnemyCurses.On(foe) == Curse.Stalwart, "an elite carries its curse");

            int Hit(GameData.DamageType kind = GameData.DamageType.Magic, int amount = 1000)
            {
                foe.Invulnerable = false;
                if (kind == GameData.DamageType.Physical) foe.DamageMe(amount, true, kind, caster, false, false, amount); else foe.MagicDamageMe(amount, true, kind, caster, 0f, amount);
                return landed;
            }
            int Struck(int amount = 100)
            {
                caster.Invulnerable = false;
                allowed = true;
                // A resisted hit does nothing: try until one lands.
                for (int i = 0; i < 40; i++) if (caster.MagicDamageMe(amount, false, GameData.DamageType.Magic, foe, 0f, amount) > 0) break;
                allowed = false;
                caster.Invulnerable = true;
                return landed;
            }
            float Median(Func<int> one, Action before) { var all = new List<int>(); for (int i = 0; i < 21; i++) { before(); all.Add(one()); } all.Sort(); return all[10]; }
            // The same measurement with and without the curse.
            float Ratio(Curse curse, Func<int> one, Action before)
            {
                Champions.CurseForTest(foe, Curse.None);
                float plain = Median(one, before);
                Champions.CurseForTest(foe, curse);
                float changed = Median(one, before);
                log($"  {curse}: {plain:0} becomes {changed:0} (x{changed / plain:0.00})");
                return changed / plain;
            }
            bool Is(float value, float wanted) => Mathf.Abs(value - wanted) < .03f;
            if (NavMesh.SamplePosition(foe.transform.position + 2f * Vector3.forward, out var beside, 6f, NavMesh.AllAreas)) caster.transform.position = beside.position + .2f * Vector3.up;
            Physics.SyncTransforms();
            yield return null;
            log($"  the enemy is {Vector3.Distance(foe.transform.position, caster.transform.position):0.0} m away");

            Check(Is(Ratio(Curse.Stalwart, () => Hit(), () => Full(foe)), .65f) && Is(Ratio(Curse.Stalwart, () => Hit(), () => foe.MyStats.CurrentHP = foe.MyStats.CurrentMaxHP / 2), 1f), "Stalwart: 35% less above 70% health only");
            Check(Is(Ratio(Curse.Merciless, () => Struck(), () => player.CurrentHP = player.CurrentMaxHP / 5), 1.4f) && Is(Ratio(Curse.Merciless, () => Struck(), () => player.CurrentHP = player.CurrentMaxHP), 1f), "Merciless: 40% harder on the wounded only");

            Champions.CurseForTest(foe, Curse.Thorned);
            yield return new WaitForSecondsRealtime(.7f);
            caster.Invulnerable = false;
            player.CurrentHP = player.CurrentMaxHP; Full(foe);
            // The character's own healing can follow at once.
            int lowest = player.CurrentHP;
            var steps = new List<int>();
            for (int i = 0; i < 10; i++) { int hit = Hit(i % 2 == 0 ? GameData.DamageType.Magic : GameData.DamageType.Physical); lowest = Math.Min(lowest, player.CurrentHP); steps.Add(player.CurrentHP); steps.Add(hit); }
            log("  health and damage after each hit: " + string.Join(" ", steps));
            float pricked = 1f - lowest / (float)player.CurrentMaxHP;
            caster.Invulnerable = true;
            yield return new WaitForSecondsRealtime(.7f);
            caster.Invulnerable = false;
            player.CurrentHP = player.CurrentMaxHP / 20; int low = player.CurrentHP;
            for (int i = 0; i < 10; i++) Hit(i % 2 == 0 ? GameData.DamageType.Magic : GameData.DamageType.Physical);
            log($"  Thorned: ten hits at once cost {pricked:P1}, at 5% health {low} -> {player.CurrentHP}");
            Check(pricked > .015f && pricked < .025f && player.CurrentHP >= low, "Thorned: 2% once per half second, never the last of it");
            caster.Invulnerable = true;
            player.CurrentHP = player.CurrentMaxHP;

            Champions.CurseForTest(foe, Curse.Flickering);
            var change = AccessTools.DeclaredMethod(typeof(EnemyCurses), "Change");
            float Through(GameData.DamageType kind) { var parts = new object[] { foe, caster, kind, 1000, 1000 }; change.Invoke(null, parts); return (int)parts[3] / 1000f; }
            var flicker = Enumerable.Range(0, 20).Select(_ => Mathf.RoundToInt(1000f * Through(GameData.DamageType.Magic))).ToList();
            Check(flicker.Count(one => one == 1) == 4 && flicker.Count(one => one == 1000) == 16, $"Flickering: every fifth hit does nothing ({flicker.Count(one => one == 1)} of 20)");

            Champions.CurseForTest(foe, Curse.Adaptive);
            Full(foe); Hit(GameData.DamageType.Physical);
            var factors = new List<float>();
            for (int i = 0; i < 7; i++) factors.Add(Through(GameData.DamageType.Magic));
            factors.Add(Through(GameData.DamageType.Physical));
            log("  Adaptive: " + string.Join(" ", factors.Select(one => one.ToString("0.00"))));
            Check(Is(factors[0], 1f) && Is(factors[1], .94f) && Is(factors[5], .7f) && Is(factors[6], .7f) && Is(factors[7], 1f), "Adaptive: weaker with each hit of a kind, and mixing resets it");

            var friends = new[] { Next(), Next() }.Where(one => one != null).ToArray();
            foreach (var friend in friends) Warp(friend, foe.transform.position + UnityEngine.Random.insideUnitSphere.normalized.x * Vector3.right);
            yield return new WaitForSecondsRealtime(1.5f);
            foreach (var friend in friends) Warp(friend, foe.transform.position + Vector3.right);
            Champions.CurseForTest(foe, Curse.Packbound);
            float pack = EnemyCurses.Taken(foe);
            Check(friends.Length == 2 && pack <= .81f && pack >= .59f && Is(Ratio(Curse.Packbound, () => Hit(), () => Full(foe)), pack), $"Packbound: friends near it protect it (x{pack:0.00})");

            Champions.CurseForTest(foe, Curse.Grudging);
            Full(foe);
            float calm = EnemyCurses.Dealt(foe, caster);
            foreach (var one in friends) Warp(one, foe.transform.position + Vector3.right);
            for (int i = 0; i < 60 && friends[0].Alive; i++) { friends[0].Invulnerable = false; int huge = friends[0].MyStats.CurrentMaxHP * 200; if (i % 2 == 0) friends[0].MagicDamageMe(huge, true, GameData.DamageType.Magic, caster, 0f, huge); else friends[0].DamageMe(huge, true, GameData.DamageType.Physical, caster, false, false, huge); yield return null; }
            log($"  Grudging: x{calm:0.00} becomes x{EnemyCurses.Dealt(foe, caster):0.00} after a friend's death");
            Check(Is(EnemyCurses.Dealt(foe, caster) - calm, .1f), "Grudging: angrier once for each friend that dies");

            int Healed() { player.CurrentHP = player.CurrentMaxHP / 2; int from = player.CurrentHP; player.HealMe(200); return player.CurrentHP - from; }
            Champions.CurseForTest(foe, Curse.None);
            Struck(); int usual = Healed();
            Champions.CurseForTest(foe, Curse.Withering);
            Struck(); int less = Healed();
            Check(usual > 0 && Is(less / (float)usual, .6f), $"Withering: a heal of {usual} becomes {less}");

            var reset = AccessTools.DeclaredMethod(typeof(Stats), "ResetMHAtkDelay", new[] { typeof(bool), typeof(float) });
            var delay = AccessTools.FieldRefAccess<Stats, float>("ActualMHAtkDelay");
            float Swing() { reset.Invoke(player, new object[] { false, 0f }); return delay(player); }
            float quick = Swing();
            Champions.CurseForTest(foe, Curse.Numbing);
            Struck();
            float slow = Swing();
            Check(quick > 0f && Is(slow / quick, 1.25f), $"Numbing: swings take x{slow / quick:0.00}");

            Champions.CurseForTest(foe, Curse.Draining);
            player.CurrentMana = player.GetCurrentMaxMana();
            Struck();
            float burnt = 1f - player.CurrentMana / (float)player.GetCurrentMaxMana();
            Check(burnt > .02f && burnt < .04f, $"Draining: a hit burns {burnt:P1} mana");
            player.CurrentHP = player.CurrentMaxHP;

            Champions.CurseForTest(foe, Curse.Undying);
            foe.MyStats.CurrentHP = Mathf.RoundToInt(foe.MyStats.CurrentMaxHP * .28f);
            // A small hit can miss or be resisted.
            void Graze() { int before = foe.MyStats.CurrentHP; for (int i = 0; i < 60 && foe.MyStats.CurrentHP == before; i++) Hit(i % 2 == 0 ? GameData.DamageType.Magic : GameData.DamageType.Physical, 10); }
            Graze();
            float back = foe.MyStats.CurrentHP / (float)foe.MyStats.CurrentMaxHP;
            foe.MyStats.CurrentHP = Mathf.RoundToInt(foe.MyStats.CurrentMaxHP * .28f);
            Graze();
            float once = foe.MyStats.CurrentHP / (float)foe.MyStats.CurrentMaxHP;
            Check(back > .5f && back < .55f && once < .3f, $"Undying: from 28% to {back:P0}, and only once ({once:P0})");

            // Its name and warning.
            Champions.CurseForTest(foe, Curse.Stormbound);
            Full(foe);
            GameData.PlayerControl.CurrentTarget = foe;
            float until = Time.realtimeSinceStartup + 4f;
            foe.MyNPC.NamePlateTxt.text = foe.MyNPC.NPCName;
            while (Time.realtimeSinceStartup < until && !foe.MyNPC.NamePlateTxt.text.Contains("Stormbound")) yield return null;
            Check(foe.MyNPC.NamePlateTxt.text.Contains("Champion") && foe.MyNPC.NamePlateTxt.text.Contains("Stormbound"), "its name plate shows the curse");

            // --- Lightning and explosions: only those who stay are hit ------------------------------------------------------------
            caster.Invulnerable = false;
            foreach (bool stay in new[] { true, false })
            {
                Blows.Clear();
                until = Time.realtimeSinceStartup + 25f;
                var home2 = caster.transform.position;
                while (Time.realtimeSinceStartup < until && EnemyCurses.Warnings == 0) { player.CurrentHP = player.CurrentMaxHP; Full(foe); foe.MyNPC.ForceAggroOn(caster); yield return null; }
                Check(EnemyCurses.Warnings > 0, "Stormbound: it calls lightning");
                if (stay) { yield return new WaitForSecondsRealtime(.9f); ScreenCapture.CaptureScreenshot(Path.Combine(home, "ascendant-curse-lightning.png")); }
                else { Champions.CurseForTest(foe, Curse.None); if (NavMesh.SamplePosition(home2 + 8f * Vector3.forward, out var away, 6f, NavMesh.AllAreas) && Vector3.Distance(away.position, home2) > 5f) caster.transform.position = away.position; else caster.transform.position = home2 + 7f * Vector3.up; }
                var spot = caster.transform.position;
                while (Time.realtimeSinceStartup < until && EnemyCurses.Warnings > 0) { player.CurrentHP = player.CurrentMaxHP; caster.transform.position = spot; yield return null; }
                log($"  lightning, {(stay ? "staying" : "leaving")}: {string.Join(",", Blows)} of {player.CurrentMaxHP}");
                // A real boss nearby can aim a move of its own at the character meanwhile.
                int struck = Blows.Count(one => Mathf.Abs(one - player.CurrentMaxHP * .15f) <= 1f);
                Check(struck == (stay ? 1 : 0), stay ? "staying costs 15%" : "leaving costs nothing");
                caster.transform.position = home2;
                Physics.SyncTransforms();
            }

            // Left alone it recovers.
            Champions.CurseForTest(foe, Curse.Mending);
            foe.MyStats.CurrentHP = foe.MyStats.CurrentMaxHP / 2;
            Hit(amount: 10);
            int wounded = foe.MyStats.CurrentHP;
            float mendFrom = Time.time;
            while (Time.time - mendFrom < 3.5f) { player.CurrentHP = player.CurrentMaxHP; foe.MyNPC.ForceAggroOn(caster); yield return null; }
            int early = foe.MyStats.CurrentHP - wounded;
            while (Time.time - mendFrom < 7.5f) { player.CurrentHP = player.CurrentMaxHP; foe.MyNPC.ForceAggroOn(caster); yield return null; }
            float mended = (foe.MyStats.CurrentHP - wounded) / (float)foe.MyStats.CurrentMaxHP;
            log($"  Mending: {early} in 3.5 s, {mended:P0} after 7.5 s");
            Check(early < foe.MyStats.CurrentMaxHP * .03f && mended > .07f, "Mending: left alone it recovers");
            caster.Invulnerable = true;

            // A fresh one for the first hit.
            var ambusher = friends.LastOrDefault(one => one != null && one.Alive) ?? Next();
            Champions.Promote(ambusher, Champions.Trait.Frenzied, curse: Curse.Ambushing);
            float first = EnemyCurses.Dealt(ambusher, caster);
            caster.Invulnerable = false;
            player.CurrentHP = player.CurrentMaxHP;
            allowed = true;
            for (int i = 0; i < 40; i++) if (caster.MagicDamageMe(20, false, GameData.DamageType.Magic, ambusher, 0f, 20) > 0) break;
            allowed = false;
            caster.Invulnerable = true;
            Check(Is(first, 1.8f) && Is(EnemyCurses.Dealt(ambusher, caster), 1f), "Ambushing: only the first hit is stronger");

            // Deaths.
            Champions.CurseForTest(foe, Curse.Vengeful | Curse.Volatile);
            Warp(foe, caster.transform.position + caster.transform.forward * 2f);
            log($"  the enemy is {Vector3.Distance(foe.transform.position, caster.transform.position):0.0} m away");
            Warp(ambusher, foe.transform.position + Vector3.right);
            ambusher.MyStats.CurrentHP = ambusher.MyStats.CurrentMaxHP / 4;
            int hurt = ambusher.MyStats.CurrentHP;
            Blows.Clear();
            for (int i = 0; i < 90 && foe.Alive; i++) { Hit(i % 2 == 0 ? GameData.DamageType.Magic : GameData.DamageType.Physical, foe.MyStats.CurrentMaxHP * 200); yield return null; }
            float healed = (ambusher.MyStats.CurrentHP - hurt) / (float)ambusher.MyStats.CurrentMaxHP;
            Check(!foe.Alive && healed > .15f && healed < .3f, $"Vengeful: its death heals a friend for {healed:P0}, once");
            Check(EnemyCurses.Warnings == 1, "Volatile: one explosion is coming");
            caster.Invulnerable = false;
            yield return new WaitForSecondsRealtime(.8f);
            ScreenCapture.CaptureScreenshot(Path.Combine(home, "ascendant-curse-explosion.png"));
            until = Time.realtimeSinceStartup + 6f;
            while (Time.realtimeSinceStartup < until && EnemyCurses.Warnings > 0) { player.CurrentHP = player.CurrentMaxHP; yield return null; }
            Check(Blows.Count == 1 && Mathf.Abs(Blows[0] - player.CurrentMaxHP * .2f) <= 1f, $"staying costs 20% ({string.Join(",", Blows)} of {player.CurrentMaxHP})");
            caster.Invulnerable = true;

            // A boss's move lands for the share it says too.
            Blows.Clear();
            player.CurrentHP = player.CurrentMaxHP;
            caster.Invulnerable = false;
            var boss = UnityEngine.Object.FindObjectsOfType<NPC>().FirstOrDefault(npc => npc.gameObject.scene.name == scene && DungeonClear.Boss(npc, scene) && npc.GetComponent<Character>()?.Alive == true);
            AccessTools.DeclaredMethod(typeof(TierBossMechanics), "HitMe").Invoke(null, new object[] { player, 40, DungeonClear.BossName(boss), "Slam", false });
            float left = player.CurrentHP / (float)player.CurrentMaxHP;
            caster.Invulnerable = true;
            log($"  {DungeonClear.BossName(boss)}'s 40% move: {string.Join(",", Blows)} of {player.CurrentMaxHP}, {left:P0} health left");
            Check(Blows.Count == 1 && Blows[0] <= player.CurrentMaxHP * .4f + 1f && Blows[0] > player.CurrentMaxHP * .2f && left >= .58f, "a boss's 40% move takes no more than 40%");
            player.CurrentHP = player.CurrentMaxHP;

            // --- The page with the longest texts ----------------------------------------------------------------------------------
            var plugin = UnityEngine.Object.FindObjectOfType<AscendantRealmsPlugin>();
            var longest = EnemyCurses.All.OrderByDescending(one => EnemyCurses.Describe(one).Length).ToArray();
            DungeonTrials.Dailies[1].Curses = longest[0];
            DungeonTrials.Dailies[2].Curses = longest[1] | longest[2];
            var weekly = DungeonTrials.Weekly;
            var (won, twists, curses) = (weekly.Won, weekly.Runs[4].Twists, weekly.Runs[4].Curses);
            (weekly.Won, weekly.Runs[4].Twists, weekly.Runs[4].Curses) = (4, DungeonTwists.MaskFor(scene), longest[0] | longest[1]);
            plugin.ShowTrialsForTest(true);
            yield return new WaitForSecondsRealtime(1f);
            ScreenCapture.CaptureScreenshot(Path.Combine(home, "ascendant-curse-page.png"));
            yield return new WaitForSecondsRealtime(.7f);
            plugin.ShowTrialsForTest(false);
            (weekly.Won, weekly.Runs[4].Twists, weekly.Runs[4].Curses) = (won, twists, curses);
            DungeonTwists.Force(null);
            Check(caster.Alive, "the character lived through it");
        }
    }
}
