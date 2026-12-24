using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AscendantRealms
{
    // trials=1 in the live test, in a dungeon with several bosses: the dungeon contracts, a daily one and the gauntlet, start to end.
    internal static class DungeonTrialsTest
    {
        internal static IEnumerable<object> Steps(string scene, int tier, Stats player, string home, Action<string> log, Action<bool, string> Check)
        {
            Champions.Paused = ZoneEvents.Paused = true;
            var plugin = UnityEngine.Object.FindObjectOfType<AscendantRealmsPlugin>();
            var finder = (DungeonFinder)AccessTools.Field(typeof(AscendantRealmsPlugin), "dungeonFinder").GetValue(plugin);
            var caster = player.Myself;
            string runs = FusionTestSession.StoragePath(player) + ".dungeon-runs-v1";
            if (File.Exists(runs)) File.Delete(runs);
            DungeonRuns.Reload();
            DungeonTrials.Forget();
            if (LevelSync.IsOutgrown(scene)) LevelSync.Set(true);
            var waiting = (List<(Item Item, int Quality)>)AccessTools.Field(typeof(DungeonRuns), "waiting").GetValue(null);

            // --- What is offered ----------------------------------------------------------------------------------------------
            foreach (int level in new[] { 1, 5, 12, 20, 35, 50 })
            {
                bool good = true, differ = true;
                for (long when = 0; when < 60; when++)
                {
                    int on = (int)(when % (TierLadder.Highest + 1));
                    var three = DungeonTrials.MakeDailies(when, level, on);
                    var week = DungeonTrials.MakeGauntlet(when, level, on);
                    good &= three.Count == 3 && three.Select(one => one.Scene).Distinct().Count() == 3 && week.Runs.Count == DungeonTrials.Stages;
                    foreach (var one in three.Concat(week.Runs))
                        good &= DungeonRuns.Runnable(one.Scene) && (one.Kind == DungeonRuns.Kind.Timed || TierBossMechanics.Bosses(one.Scene).Count() > 1) && one.Twists != 0
                            && (one.Twists & ~DungeonTwists.MaskFor(one.Scene)) == 0 && !(one.Kind == DungeonRuns.Kind.Rush && (one.Curses & EnemyCurses.NeedsCrowd) != 0);
                    good &= DungeonTrials.Each(three[2].Curses).Count() == 2 && DungeonTrials.Each(three[1].Curses).Count() == 1 && three[2].Medal == DungeonRuns.Medal.Gold && three[2].Deaths == 0;
                    good &= string.Join("|", three.Select(DungeonTrials.Title)) == string.Join("|", DungeonTrials.MakeDailies(when, level, on).Select(DungeonTrials.Title));
                    // Every tier has its own.
                    var days = Enumerable.Range(0, TierLadder.Highest + 1).Select(one => DungeonTrials.MakeDailies(when, level, one)).ToArray();
                    var weeks = Enumerable.Range(0, TierLadder.Highest + 1).Select(one => DungeonTrials.MakeGauntlet(when, level, one).Runs).ToArray();
                    string Of(DungeonTrials.Trial one) => one.Scene + one.Kind + one.Twists + one.Curses;
                    differ &= days.Select(set => string.Join("|", set.Select(Of))).Distinct().Count() == days.Length && weeks.Select(set => string.Join("|", set.Select(Of))).Distinct().Count() == weeks.Length;
                    for (int one = 1; one < days.Length; one++)
                        differ &= Enumerable.Range(0, 3).All(i => days[one][i].Scene != days[one - 1][i].Scene);
                    good &= DungeonTrials.Climbs(week) && week.Runs.Zip(week.Runs.Skip(1), (one, next) => TravelZones.Find(one.Scene).MaxLevel <= TravelZones.Find(next.Scene).MaxLevel).All(up => up);
                    for (int i = 1; i < week.Runs.Count; i++) good &= DungeonTrials.Each(week.Runs[i].Curses).Count() >= DungeonTrials.Each(week.Runs[i - 1].Curses).Count();
                }
                log($"  level {level}: {string.Join(", ", DungeonTrials.Places(level))}");
                Check(good, $"60 days and weeks of sound contracts at level {level}");
                Check(differ, "and on every one of them each tier has its own, with neighbouring tiers in different dungeons");
                yield return null;
            }
            bool rises = true;
            foreach (int at in new[] { 0, 1, 5, 10 })
            {
                var pays = DungeonTrials.MakeDailies(3, 35, at).Select(one => DungeonTrials.RewardOf(one, at, 35)).ToArray();
                for (int i = 1; i < 3; i++) rises &= pays[i].Seals > pays[i - 1].Seals && pays[i].Essence > pays[i - 1].Essence && pays[i].Rank > pays[i - 1].Rank && pays[i].Gold > pays[i - 1].Gold;
                var stages = DungeonTrials.MakeGauntlet(3, 35, at).Runs;
                rises &= DungeonTrials.RewardOf(stages[4], at, 35).Seals > pays[2].Seals && DungeonTrials.RewardOf(stages[4], at, 35).Rebirths == 1;
                log($"  tier {at}: {string.Join(" / ", pays.Select(pay => DungeonTrials.Describe(pay, at)))} / last run: {DungeonTrials.Describe(DungeonTrials.RewardOf(stages[4], at, 35), at)}");
            }
            Check(rises, "harder contracts and higher tiers pay more");

            Check(DungeonTrials.Dailies.Count == 3 && DungeonTrials.Weekly.Runs.Count == DungeonTrials.Stages && DungeonTrials.Weekly.Left == DungeonTrials.Lives, "three daily contracts and a gauntlet are up");
            plugin.ShowTrialsForTest(true);
            yield return new WaitForSecondsRealtime(1.2f);
            ScreenCapture.CaptureScreenshot(Path.Combine(home, "ascendant-trials-page.png"));
            yield return new WaitForSecondsRealtime(.7f);
            plugin.ShowTrialsForTest(false);

            NPC[] Alive() => UnityEngine.Object.FindObjectsOfType<NPC>().Where(npc => npc.gameObject.scene.name == scene && DungeonClear.Combatant(npc)
                && npc.GetComponent<Character>() is Character one && one.Alive && one.MyStats != null && one.MyStats.CurrentHP > 0).ToArray();
            void Hit(Character foe, int turn)
            {
                foe.Invulnerable = false;
                int amount = foe.MyStats.CurrentMaxHP * 400;
                if (turn % 2 == 0) foe.MagicDamageMe(amount, true, GameData.DamageType.Magic, caster, 0f, amount); else foe.DamageMe(amount, true, GameData.DamageType.Physical, caster, false, false, 0);
            }
            IEnumerable<object> Start(DungeonTrials.Trial trial)
            {
                DungeonClear.EmptyChestForTest();
                float until = Time.realtimeSinceStartup + 30f;
                while (Time.realtimeSinceStartup < until && (GameData.InCombat || GameData.Zoning)) { GameData.InCombat = false; yield return new WaitForSecondsRealtime(.3f); }
                yield return new WaitForSecondsRealtime(1.5f);
                GameData.InCombat = false;
                bool ok = finder.TryRun(player, TravelZones.Find(trial.Scene), trial.Kind, trial.Twists, out string message, trial);
                Check(ok, $"{DungeonTrials.Title(trial)} starts {message}");
                if (!ok) yield break;
                until = Time.realtimeSinceStartup + 70f;
                while (Time.realtimeSinceStartup < until && DungeonRuns.Stage == DungeonRuns.Phase.Travelling) yield return null;
                DungeonRuns.Skip(DungeonRuns.Countdown);
                while (Time.realtimeSinceStartup < until && DungeonRuns.Stage == DungeonRuns.Phase.Countdown) yield return null;
                Check(DungeonRuns.Stage == DungeonRuns.Phase.Running && DungeonRuns.Trial == trial && SceneManager.GetActiveScene().name == trial.Scene, "it runs");
                yield return new WaitForSecondsRealtime(2.5f);
            }
            IEnumerable<object> Win()
            {
                float until = Time.realtimeSinceStartup + 60f;
                for (int turn = 0; Time.realtimeSinceStartup < until && DungeonRuns.Stage == DungeonRuns.Phase.Running; turn++)
                {
                    foreach (var npc in Alive().Take(12)) Hit(npc.GetComponent<Character>(), turn);
                    yield return null;
                }
                Check(DungeonRuns.Stage == DungeonRuns.Phase.Over, "a full clear ends it");
            }
            IEnumerable<object> Die()
            {
                DungeonRuns.PretendDead = true;
                yield return null;
                yield return null;
                DungeonRuns.PretendDead = false;
                yield return null;
            }

            // --- A daily contract with every curse ------------------------------------------------------------------------------
            var daily = DungeonTrials.Dailies[1];
            daily.Scene = scene;
            daily.Kind = DungeonRuns.Kind.Timed;
            daily.Twists = DungeonTwists.Bit(DungeonTwists.Twist.Relentless);
            daily.Curses = DungeonTrials.Curse.Escalating | DungeonTrials.Curse.Stalwart | DungeonTrials.Curse.Merciless | DungeonTrials.Curse.Vengeful;
            foreach (var step in Start(daily)) yield return step;
            if (DungeonRuns.Stage != DungeonRuns.Phase.Running) yield break;
            Check(DungeonTwists.Mask == daily.Twists && DungeonRuns.Curses == daily.Curses, "with its twists and curses");
            var foes = Alive().Where(npc => !DungeonClear.Boss(npc, scene)).Select(npc => npc.GetComponent<Character>()).ToArray();
            var foe = foes[0];
            float met = Time.realtimeSinceStartup;
            log($"  {foes.Count(DungeonTwists.Knows)} of {foes.Length} enemies registered 2.5 s into the run");
            while (Time.realtimeSinceStartup - met < 8f && !foes.Take(2).All(DungeonTwists.Knows)) yield return null;
            Check(foes.Take(2).All(DungeonTwists.Knows), $"the enemies are registered after {Time.realtimeSinceStartup - met + 2.5f:0.0} s");
            int full = player.CurrentMaxHP;
            float Factor(float health) { int own = player.CurrentHP; player.CurrentHP = Mathf.Max(1, Mathf.RoundToInt(full * health)); float by = EnemyCurses.Dealt(foe, caster); player.CurrentHP = own; return by; }
            float Hurt(float health)
            {
                int max = foe.MyStats.CurrentMaxHP;
                foe.Invulnerable = false;
                int poke = Mathf.Max(2, max / 200);
                // What the hit reports: level sync makes the health lost too small to compare.
                double lost = 0;
                for (int i = 0; i < 300; i++)
                {
                    foe.MyStats.CurrentHP = Mathf.RoundToInt(max * health);
                    lost += Mathf.Max(0, foe.MagicDamageMe(poke, true, GameData.DamageType.Magic, caster, 0f, poke));
                }
                foe.MyStats.CurrentHP = max;
                return (float)lost;
            }
            foe.Invulnerable = false;
            foe.MyStats.CurrentHP = foe.MyStats.CurrentMaxHP;
            var change = AccessTools.DeclaredMethod(typeof(EnemyCurses), "Change");
            int Changed(float health)
            {
                foe.MyStats.CurrentHP = Mathf.RoundToInt(foe.MyStats.CurrentMaxHP * health);
                var parts = new object[] { foe, caster, GameData.DamageType.Magic, 1000, 1000 };
                change.Invoke(null, parts);
                foe.MyStats.CurrentHP = foe.MyStats.CurrentMaxHP;
                return (int)parts[3];
            }
            log($"  1000 damage becomes {Changed(.5f)} at 50% and {Changed(.95f)} at 95%");
            Check(Changed(.5f) == 1000 && Changed(.95f) == 650, "Stalwart changes a hit by its share");
            float low = 0f, high = 0f;
            for (int round = 0; round < 6; round++) { low += Hurt(.5f); high += Hurt(.95f); }
            log($"  damage at 95% health x{high / Mathf.Max(1f, low):0.00} of that at 50%");
            Check(low > 0f && Mathf.Abs(high / low - EnemyCurses.StalwartDamage) < .1f, "Stalwart: healthy enemies take less");
            Check(Mathf.Abs(Factor(.2f) / Factor(1f) - EnemyCurses.MercilessDamage) < .01f, "Merciless: enemies hit the wounded harder");
            float early = Factor(1f);
            DungeonRuns.Skip(120f);
            Check(Mathf.Abs(Factor(1f) - early - 2f * EnemyCurses.EscalatingStep) < .001f, $"Escalating: {early:0.00} becomes {Factor(1f):0.00} two minutes later");
            DungeonRuns.Skip(-120f);
            // Two that stand together.
            foe = foes.Where(one => one != null && one.Alive).OrderBy(one => foes.Where(other => other != one && other != null && other.Alive).Min(other => Vector3.Distance(one.transform.position, other.transform.position))).First();
            var friend = foes.Where(one => one != foe && one != null && one.Alive).OrderBy(one => Vector3.Distance(one.transform.position, foe.transform.position)).First();
            log($"  its friend is {Vector3.Distance(friend.transform.position, foe.transform.position):0.0} m away, {Vector3.Distance(foe.transform.position, caster.transform.position):0} m from the player, owner {Champions.Owner}, curses {DungeonRuns.Curses}");
            friend.MyStats.CurrentHP = friend.MyStats.CurrentMaxHP / 4;
            int hurt = friend.MyStats.CurrentHP;
            for (int turn = 0; turn < 30 && foe != null && foe.Alive; turn++) { Hit(foe, turn); yield return null; }
            int gained = friend == null ? 0 : friend.MyStats.CurrentHP - hurt;
            log($"  its friend gained {gained} of {friend?.MyStats.CurrentMaxHP}");
            Check(gained >= friend.MyStats.CurrentMaxHP * .15f, "Vengeful: a death heals the others near it");
            foreach (var step in Die()) yield return step;
            Check(DungeonRuns.Curses == daily.Curses && DungeonRuns.Now.Deaths == 1, "one death is allowed");
            yield return new WaitForSecondsRealtime(.3f);
            ScreenCapture.CaptureScreenshot(Path.Combine(home, "ascendant-trials-panel.png"));
            yield return new WaitForSecondsRealtime(.7f);
            foreach (var step in Die()) yield return step;
            Check(DungeonRuns.Curses == DungeonTrials.Curse.None && DungeonRuns.Stage == DungeonRuns.Phase.Running, "a second one loses the contract, not the run");
            foreach (var step in Win()) yield return step;
            Check(!daily.Done && DungeonTrials.Streak == 0, "it is not met");
            Check(DungeonTrials.Block(daily, tier) == null, "and can be tried again");

            daily.Twists = DungeonTwists.Bit(DungeonTwists.Twist.Brutal);
            daily.Curses = DungeonTrials.Curse.Stalwart;
            DungeonTrials.SetStreak(3, DungeonTwists.Today - 1);
            Check(Mathf.Abs(DungeonTrials.StreakBonus(daily.Day) - .3f) < .001f && DungeonTrials.Streak == 3, "three days in a row pay 30% more");
            foreach (var step in Start(daily)) yield return step;
            if (DungeonRuns.Stage != DungeonRuns.Phase.Running) yield break;
            var pay = DungeonTrials.RewardOf(daily, tier, player.Level);
            var usual = DungeonRuns.Pay(scene, DungeonRuns.Kind.Timed, tier, DungeonRuns.Medal.Gold, 1);
            int seals = DungeonContracts.SealsAt(tier), count = waiting.Count, gold = GameData.PlayerInv.Gold;
            foreach (var step in Win()) yield return step;
            var added = waiting.Skip(count).ToArray();
            log("  rewards: " + string.Join(", ", added.Select(entry => $"{entry.Item.ItemName} ({entry.Quality})")));
            Check(daily.Done && DungeonTrials.Streak == 4, "won, it is met and the streak grows");
            Check(DungeonContracts.SealsAt(tier) == seals + pay.Seals + usual.Seals, $"it pays its seals on top of the run's ({usual.Seals} + {pay.Seals})");
            Check(GameData.PlayerInv.Gold >= gold + pay.Gold, "and the gold shown");
            Check(added.Any(entry => !entry.Item.Stackable && EquipmentFusion.CanFuse(entry.Item) && EquipmentFusion.RankOf(entry.Quality) == pay.Rank && (tier == 0 || DungeonLoot.ItemTier(entry.Item) == tier))
                && added.Any(entry => entry.Quality == pay.Essence), $"with a +{pay.Rank} piece and essence");
            Check(DungeonTrials.Block(daily, tier) != null, "once a day: " + DungeonTrials.Block(daily, tier));
            yield return new WaitForSecondsRealtime(.5f);
            ScreenCapture.CaptureScreenshot(Path.Combine(home, "ascendant-trials-result.png"));
            yield return new WaitForSecondsRealtime(.7f);
            string words = string.Join("|", DungeonTrials.Dailies.Select(one => DungeonTrials.Title(one) + DungeonTrials.Terms(one) + one.Twists + one.Curses + one.Done));
            DungeonTrials.Reload();
            Check(string.Join("|", DungeonTrials.Dailies.Select(one => DungeonTrials.Title(one) + DungeonTrials.Terms(one) + one.Twists + one.Curses + one.Done)) == words && DungeonTrials.Streak == 4, "all of it is saved and loaded");
            var other = DungeonTrials.Dailies[0];
            DungeonTrials.GuestMet((int)other.Grade, scene, tier);
            Check(other.Done && DungeonTrials.Streak == 4, "a guest's own contract counts with the host's");
            int elsewhere = tier == 0 ? 1 : tier - 1;
            Check(DungeonTrials.DailiesAt(tier).Count(one => one.Done) == 2 && DungeonTrials.DailiesAt(elsewhere).All(one => !one.Done), "the ones of other tiers are still open");
            Check(DungeonTrials.Block(DungeonTrials.DailiesAt(elsewhere)[0], tier) != null && DungeonTrials.Block(DungeonTrials.DailiesAt(elsewhere)[0], elsewhere) == null, "and are met only there: " + DungeonTrials.Block(DungeonTrials.DailiesAt(elsewhere)[0], tier));

            // --- The gauntlet ---------------------------------------------------------------------------------------------------
            var weekly = DungeonTrials.Weekly;
            Check(DungeonTrials.Climbs(weekly) && weekly.Runs.Count == 5, "the gauntlet climbs: " + string.Join(", ", weekly.Runs.Select(run => $"{TravelZones.Find(run.Scene).Name} ({TravelZones.Find(run.Scene).MinLevel}-{TravelZones.Find(run.Scene).MaxLevel})")));
            log("  this week: " + string.Join(", ", weekly.Runs.Select(run => $"{TravelZones.Find(run.Scene).Name} ({TravelZones.Find(run.Scene).MinLevel}-{TravelZones.Find(run.Scene).MaxLevel})")));
            // One dungeon for all of them, to save the travelling.
            DungeonTrials.KeepForTest = true;
            foreach (var stage in weekly.Runs) { stage.Scene = scene; stage.Kind = DungeonRuns.Kind.Timed; stage.Twists = DungeonTwists.Bit(DungeonTwists.Twist.Brutal); }
            Check(DungeonTrials.Block(weekly.Runs[1], tier) != null, "the runs go in order");
            foreach (var step in Start(weekly.Runs[0])) yield return step;
            if (DungeonRuns.Stage != DungeonRuns.Phase.Running) yield break;
            foreach (var step in Die()) yield return step;
            Check(weekly.Left == 4 && weekly.Begun, "a death costs a life");
            GameData.InCombat = false;
            DungeonRuns.AreaReset();
            Check(weekly.Left == 3 && !DungeonRuns.Going, "so does giving up");
            foreach (var step in Start(weekly.Runs[0])) yield return step;
            if (DungeonRuns.Stage != DungeonRuns.Phase.Running) yield break;
            DungeonRuns.Skip(3000f);
            foreach (var step in Win()) yield return step;
            Check(weekly.Left == 2 && weekly.Won == 0, "and a missed medal");
            foreach (var step in Start(weekly.Runs[0])) yield return step;
            if (DungeonRuns.Stage != DungeonRuns.Phase.Running) yield break;
            seals = DungeonContracts.SealsAt(tier);
            foreach (var step in Win()) yield return step;
            Check(weekly.Won == 1 && weekly.Paid == 1 && weekly.Tier == tier && DungeonContracts.SealsAt(tier) > seals, "the first run is won and paid");
            Check(DungeonTrials.Block(weekly.Next, elsewhere) != null && !DungeonTrials.WeeklyAt(elsewhere).Begun, "it goes on only on its tier, and the others are not begun");
            yield return new WaitForSecondsRealtime(.5f);
            ScreenCapture.CaptureScreenshot(Path.Combine(home, "ascendant-trials-tracker.png"));
            yield return new WaitForSecondsRealtime(.7f);
            DungeonTrials.Reload();
            weekly = DungeonTrials.Weekly;
            // The page with the longest texts: the next run has five twists and two curses.
            (weekly.Won, weekly.Runs[4].Twists) = (4, DungeonTwists.MaskFor(scene));
            weekly.Runs[4].Curses = DungeonTrials.Curse.Escalating | DungeonTrials.Curse.Merciless;
            plugin.ShowTrialsForTest(true);
            yield return new WaitForSecondsRealtime(1f);
            ScreenCapture.CaptureScreenshot(Path.Combine(home, "ascendant-trials-last.png"));
            yield return new WaitForSecondsRealtime(.7f);
            plugin.ShowTrialsForTest(false);
            weekly.Won = 1;
            Check(weekly.Won == 1 && weekly.Left == 2 && weekly.Tier == tier && weekly.Runs.Count == DungeonTrials.Stages, $"the gauntlet is saved ({weekly.Won} won, {weekly.Left} left, tier {weekly.Tier} of {tier}, {weekly.Runs.Count} runs)");
            DungeonTrials.GivenUp(weekly.Next, false);
            DungeonTrials.GivenUp(weekly.Next, false);
            Check(weekly.Won == 0 && weekly.Left == DungeonTrials.Lives && weekly.Paid == 1 && weekly.Tier == tier, "out of lives, it starts over");
            for (int i = 0; i < DungeonTrials.Stages; i++)
            {
                seals = DungeonContracts.SealsAt(tier);
                count = waiting.Count;
                DungeonTrials.Finished(weekly.Runs[i], scene, tier, DungeonRuns.Medal.Gold, false, true);
                int got = DungeonContracts.SealsAt(tier) - seals;
                if (i == 0) Check(got == 0 && weekly.Won == 1, "a run paid before is not paid again");
                else if (got != DungeonTrials.RewardOf(weekly.Runs[i], tier, player.Level).Seals) Check(false, $"run {i + 1} pays what it shows ({got})");
            }
            added = waiting.Skip(count).ToArray();
            log("  last run: " + string.Join(", ", added.Select(entry => $"{entry.Item.ItemName} ({entry.Quality})")));
            Check(weekly.Finished && added.Count(entry => !entry.Item.Stackable && EquipmentFusion.CanFuse(entry.Item) && EquipmentFusion.RankOf(entry.Quality) == 9) == 2 && added.Length == 8, "the last one pays two +9 pieces, three scrolls and a Rebirth Scroll");
            Check(DungeonTrials.Block(weekly.Runs[4], tier) != null, "once a week");
            plugin.ShowTrialsForTest(true);
            yield return new WaitForSecondsRealtime(1.2f);
            ScreenCapture.CaptureScreenshot(Path.Combine(home, "ascendant-trials-done.png"));
            yield return new WaitForSecondsRealtime(.7f);
            plugin.ShowTrialsForTest(false);

            // A file from before, with one set for every tier.
            string saved = FusionTestSession.StoragePath(player) + ".dungeon-contracts-v1";
            var lines = File.ReadAllLines(saved);
            int from = Array.IndexOf(lines, $"tier|{tier}");
            File.WriteAllLines(saved, lines.Take(1).Concat(lines.Skip(from + 1).Take(9)));
            DungeonTrials.Reload();
            Check(DungeonTrials.WeeklyAt(tier).Finished && DungeonTrials.DailiesAt(tier).Count(one => one.Done) == 2 && DungeonTrials.Streak == 4 && Enumerable.Range(0, TierLadder.Highest + 1).Where(one => one != tier)
                .All(one => !DungeonTrials.WeeklyAt(one).Begun && DungeonTrials.WeeklyAt(one).Runs.Count == DungeonTrials.Stages && DungeonTrials.DailiesAt(one).Count == 3 && DungeonTrials.DailiesAt(one).All(trial => !trial.Done)), "progress from before is kept on its tier, and the others get their own");

            // --- From a town ----------------------------------------------------------------------------------------------------
            var town = TravelZones.Find("Azure");
            GameData.InCombat = false;
            DungeonClear.EmptyChestForTest();
            yield return new WaitForSecondsRealtime(1.5f);
            Check(finder.TryEnter(player, town, out string trip) || (trip = Go(town)) == null, "to town " + trip);
            float limit = Time.realtimeSinceStartup + 60f;
            while (Time.realtimeSinceStartup < limit && (GameData.Zoning || SceneManager.GetActiveScene().name != town.Scene)) yield return null;
            yield return new WaitForSecondsRealtime(4f);
            log($"  in {SceneManager.GetActiveScene().name}: tier here {HeroicRewards.ActiveTier}, chosen {DungeonContracts.ContractTier}");
            DungeonTrials.Forget();
            daily = DungeonTrials.Dailies[1];
            daily.Scene = scene;
            daily.Kind = DungeonRuns.Kind.Timed;
            foreach (var step in Start(daily)) yield return step;
            Check(DungeonRuns.Stage == DungeonRuns.Phase.Running && HeroicRewards.ActiveTier == tier, $"started from town, on tier {HeroicRewards.ActiveTier}");
        }

        private static string Go(TravelZones.Area area) { GameData.SceneChange.ChangeSceneSafe(area.Scene, area.Entrance, area.Sun, area.Heading); return null; }
    }
}
