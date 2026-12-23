using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;
using UnityEngine.SceneManagement;
using AscendantRealms;

namespace AscendantRealms
{
    // Dungeon contracts, on their own page of the Dungeon Finder. Nothing is accepted or collected along the way as on the
    // boards at the wells: each contract is one dungeon run with fixed twists, a medal to earn and few deaths allowed, and
    // it is met in a single run or not at all. The harder ones also carry curses, which nothing else has.
    //   Daily: a Veteran, an Elite and an Impossible contract, new at midnight UTC, each paid once. Try as often as you like.
    //   Meeting at least one on days in a row pays more, up to half again.
    //   Weekly: a gauntlet of five runs, each harder than the last, on one pool of lives. A death, a missed medal or a run
    //   given up costs one. Out of lives, it starts over from the first run; what was paid stays paid.
    // Normal and every Heroic Tier have their own three and their own gauntlet, played and paid only there.
    internal static class DungeonTrials
    {
        [Flags]
        internal enum Curse { None = 0, Escalating = 1, Stalwart = 2, Merciless = 4, Vengeful = 8 }

        internal const int Lives = 5, Stages = 5, StreakDays = 5;
        internal const float EscalatingStep = .04f, EscalatingMost = .6f, StalwartAbove = .7f, StalwartDamage = .65f, MercilessBelow = .4f, MercilessDamage = 1.4f,
            VengefulHeal = .2f, VengefulRadius = 15f, StreakStep = .1f;
        private static readonly Curse[] AllCurses = { Curse.Escalating, Curse.Stalwart, Curse.Merciless, Curse.Vengeful };

        // One run to win: a daily contract, or a stage of a gauntlet.
        internal sealed class Trial
        {
            internal string Scene;
            internal DungeonRuns.Kind Kind;
            internal DungeonRuns.Medal Medal;
            internal DungeonContracts.Grade Grade;
            internal int Twists, Deaths;
            internal Curse Curses;
            // The day it belongs to, or the gauntlet and its place in it.
            internal long Day;
            internal bool Done;
            // The difficulty it belongs to.
            internal int Tier;
            internal Gauntlet Of;
            internal int Stage;
            internal bool Daily => Of == null;
        }

        internal sealed class Gauntlet
        {
            internal long Week;
            // Runs won, runs already paid for, lives left, and the tier it belongs to.
            internal int Won, Paid, Left = Lives, Tier;
            internal readonly List<Trial> Runs = new List<Trial>();
            internal bool Finished => Runs.Count > 0 && Won >= Runs.Count;
            internal bool Begun => Won > 0 || Left < Lives;
            internal Trial Next => Won < Runs.Count ? Runs[Won] : null;
        }

        internal sealed class Reward
        {
            internal int Seals, Essence, Materials, Gold, Scrolls, Rebirths, Pieces, Rank;
            // Of the experience to the next level.
            internal float Experience;
            internal DungeonContracts.Grade Grade;
        }

        private sealed class Offer
        {
            internal readonly List<Trial> Dailies = new List<Trial>();
            internal Gauntlet Weekly = new Gauntlet();
        }

        // By tier.
        private static readonly Offer[] offers = Enumerable.Range(0, TierLadder.Highest + 1).Select(_ => new Offer()).ToArray();
        private static Offer At(int tier) => offers[Mathf.Clamp(tier, 0, TierLadder.Highest)];
        private static long day = -1, streakDay = -1;
        private static int streak;
        private static string path;

        internal static IReadOnlyList<Trial> Dailies => DailiesAt(DungeonContracts.ContractTier);
        internal static Gauntlet Weekly => WeeklyAt(DungeonContracts.ContractTier);
        internal static IReadOnlyList<Trial> DailiesAt(int tier) => At(tier).Dailies;
        internal static Gauntlet WeeklyAt(int tier) => At(tier).Weekly;
        internal static bool Ready => path != null;
        internal static float DaySecondsLeft => (float)(DateTime.UtcNow.Date.AddDays(1) - DateTime.UtcNow).TotalSeconds;

        // --- What is on offer -----------------------------------------------------------------------------------------------

        internal static void Tick()
        {
            var player = GameData.PlayerStats;
            string profile = FusionTestSession.StoragePath(player);
            if (profile == null || GameData.InCharSelect) { path = null; return; }
            string file = profile + ".dungeon-contracts-v1";
            if (path != file) { path = file; Load(); }
            // Chosen for the character's level when the day or week begins, and then kept.
            bool changed = day != DungeonTwists.Today;
            if (changed)
            {
                day = DungeonTwists.Today;
                foreach (var offer in offers) offer.Dailies.Clear();
            }
            for (int tier = 0; tier < offers.Length; tier++)
            {
                var offer = offers[tier];
                if (offer.Dailies.Count == 0)
                {
                    offer.Dailies.AddRange(MakeDailies(day, player.Level, tier));
                    changed = true;
                }
                if (offer.Weekly.Week == DungeonContracts.CurrentWeek && offer.Weekly.Runs.Count > 0) continue;
                offer.Weekly = MakeGauntlet(DungeonContracts.CurrentWeek, player.Level, tier);
                changed = true;
            }
            if (changed) Save();
        }

        // Dungeons for this level, nearest first; always at least three.
        internal static string[] Places(int level)
        {
            var all = TravelZones.All.Where(area => area.Kind == TravelZones.Category.Dungeon && area.MinLevel > 0 && area.Scene != DungeonLoot.IslandTombScene && DungeonRuns.Runnable(area.Scene))
                .OrderBy(area => level < area.MinLevel ? area.MinLevel - level : level > area.MaxLevel ? level - area.MaxLevel : 0).ThenBy(area => area.Scene, StringComparer.Ordinal).ToArray();
            int near = all.Count(area => area.MaxLevel >= level - TierLadder.LevelsBelow && area.MinLevel <= level + 2);
            return all.Take(Math.Max(3, near)).Select(area => area.Scene).ToArray();
        }

        // The dungeons of the day in one order for all, each tier starting one further on: neighbouring tiers never share a place.
        private static string[] PlacesFor(int seed, int level, int tier)
        {
            var places = Shuffled(Places(level), new System.Random(seed));
            return places.Select((_, i) => places[(i + tier) % places.Length]).ToArray();
        }

        internal static List<Trial> MakeDailies(long when, int level, int tier)
        {
            int seed = unchecked((int)(when * 7919 + 17));
            var random = new System.Random(unchecked(seed + 15485863 * (tier + 1)));
            var places = PlacesFor(seed, level, tier);
            Trial One(int place, DungeonContracts.Grade grade, int twists, int curses, DungeonRuns.Medal medal, int deaths, bool rush) =>
                Make(places[place % places.Length], grade, twists, curses, medal, deaths, rush, random, when, tier);
            bool rushElite = random.Next(2) == 0;
            return new List<Trial>
            {
                One(0, DungeonContracts.Grade.Veteran, 2, 0, DungeonRuns.Medal.Silver, 2, false),
                One(1, DungeonContracts.Grade.Elite, 3, 1, DungeonRuns.Medal.Silver, 1, rushElite),
                One(2, DungeonContracts.Grade.Impossible, 4, 2, DungeonRuns.Medal.Gold, 0, !rushElite)
            };
        }

        internal static Gauntlet MakeGauntlet(long week, int level, int tier)
        {
            int seed = unchecked((int)(week * 104729 + 31));
            var random = new System.Random(unchecked(seed + 15485863 * (tier + 1)));
            var places = PlacesFor(seed, level, tier);
            var made = new Gauntlet { Week = week, Tier = tier };
            for (int i = 0; i < Stages; i++)
            {
                var stage = Make(places[i % places.Length], i < 2 ? DungeonContracts.Grade.Veteran : i < 4 ? DungeonContracts.Grade.Elite : DungeonContracts.Grade.Impossible,
                    i + 1, i < 2 ? 0 : i < 4 ? 1 : 2, i == Stages - 1 ? DungeonRuns.Medal.Gold : DungeonRuns.Medal.Silver, Lives, i % 2 == 1 || i == Stages - 1, random, week, tier);
                stage.Of = made;
                stage.Stage = i;
                made.Runs.Add(stage);
            }
            return made;
        }

        private static T[] Shuffled<T>(IEnumerable<T> all, System.Random random) => all.Select(one => (one, random.Next())).ToArray().OrderBy(pair => pair.Item2).Select(pair => pair.one).ToArray();

        private static Trial Make(string scene, DungeonContracts.Grade grade, int twists, int curses, DungeonRuns.Medal medal, int deaths, bool rush, System.Random random, long when, int tier)
        {
            // Only where several bosses are known.
            rush &= TierBossMechanics.Bosses(scene).Count() > 1;
            int mask = Shuffled(DungeonTwists.Choices(scene), random).Take(twists).Sum(DungeonTwists.Bit);
            // Nobody is left to be healed by a death in a boss rush.
            var curse = Shuffled(AllCurses.Where(one => !rush || one != Curse.Vengeful), random).Take(curses).Aggregate(Curse.None, (all, one) => all | one);
            return new Trial { Scene = scene, Grade = grade, Kind = rush ? DungeonRuns.Kind.Rush : DungeonRuns.Kind.Timed, Twists = mask, Curses = curse, Medal = medal, Deaths = deaths, Day = when, Tier = tier };
        }

        // --- Rewards --------------------------------------------------------------------------------------------------------

        // Days in a row that count for a contract met on this day.
        private static int StreakBefore(long when) => streakDay == when ? Math.Max(0, streak - 1) : streakDay == when - 1 ? streak : 0;
        internal static int Streak => streakDay >= day - 1 ? streak : 0;
        internal static float StreakBonus(long when) => StreakStep * Math.Min(StreakDays, StreakBefore(when));

        // On top of what the run itself pays.
        internal static Reward RewardOf(Trial trial, int tier, int level)
        {
            float scale = 1f + .25f * tier, seals = 1f + tier / 6f, bonus = trial.Daily ? 1f + StreakBonus(trial.Day) : 1f;
            int gold = 25 * level + 10 * tier * level;
            int Many(float amount, float by) => amount <= 0f ? 0 : Math.Max(1, Mathf.RoundToInt(amount * by));
            if (trial.Daily)
            {
                int at = Math.Max(0, Math.Min(2, trial.Grade - DungeonContracts.Grade.Veteran));
                return new Reward
                {
                    Seals = Many(new[] { 5, 9, 16 }[at], seals * bonus), Essence = Many(new[] { 8, 16, 30 }[at], scale * bonus), Materials = Many(new[] { 2, 4, 7 }[at], scale),
                    Gold = Many(gold, new[] { 4f, 7f, 11f }[at] * bonus), Experience = new[] { .25f, .35f, .5f }[at], Scrolls = at, Pieces = 1, Rank = new[] { 3, 5, 7 }[at], Grade = trial.Grade
                };
            }
            bool last = trial.Stage == trial.Of.Runs.Count - 1;
            return last ? new Reward { Seals = Many(30, seals), Essence = Many(50, scale), Materials = Many(12, scale), Gold = Many(gold, 16f), Experience = .75f, Scrolls = 3, Rebirths = 1, Pieces = 2, Rank = 9, Grade = DungeonContracts.Grade.Impossible }
                : new Reward { Seals = Many(3 + trial.Stage, seals), Essence = Many(5 + 3 * trial.Stage, scale), Materials = Many(1 + trial.Stage, scale), Gold = Many(gold, 2f + trial.Stage), Experience = .15f, Grade = trial.Grade };
        }

        internal static string Describe(Reward reward, int tier)
        {
            var parts = new List<string>();
            if (reward.Pieces > 0) parts.Add($"{(reward.Pieces == 1 ? "a" : reward.Pieces.ToString(CultureInfo.InvariantCulture))} +{reward.Rank} {DungeonContracts.GradeName(reward.Grade)} piece{(reward.Pieces == 1 ? "" : "s")}");
            if (reward.Scrolls > 0) parts.Add(reward.Scrolls == 1 ? "a stat scroll" : reward.Scrolls + " stat scrolls");
            if (reward.Rebirths > 0) parts.Add("a Rebirth Scroll");
            parts.Add(DungeonContracts.SealName(reward.Seals, tier));
            parts.Add($"{reward.Essence} essence");
            parts.Add($"{reward.Gold:N0} gold");
            return string.Join(", ", parts);
        }

        private static string Pay(Trial trial, string scene, int tier)
        {
            var player = GameData.PlayerStats;
            int level = Math.Max(1, player.Level);
            var reward = RewardOf(trial, tier, level);
            var items = new List<(Item Item, int Quality)>();
            string source = LevelSync.GearScene(scene);
            if (!DungeonLoot.HasTable(source)) source = DungeonContracts.BestDungeon(player);
            foreach (var slot in DungeonContracts.RewardSlots.Where(slot => slot != Item.SlotType.Aura && slot != Item.SlotType.Charm).OrderBy(_ => UnityEngine.Random.value))
            {
                if (items.Count >= reward.Pieces) break;
                var item = DungeonContracts.RewardFor(source, slot, tier, player, UnityEngine.Random.Range(1, 100000), level, reward.Grade);
                if (item != null) items.Add((item, EquipmentFusion.CanFuse(item) ? EquipmentFusion.StandardQuality(reward.Rank) : 1));
            }
            items.Add((EquipmentEnchantments.Essence(), reward.Essence));
            items.Add((EquipmentEnchantments.Material(EquipmentEnchantments.ContractMaterial(tier)), reward.Materials));
            foreach (int stat in Enumerable.Range(0, FusionGameplay.StatScrollStats).OrderBy(_ => UnityEngine.Random.value).Take(reward.Scrolls)) items.Add((FusionGameplay.ContractStatScroll(stat, tier), 1));
            if (reward.Rebirths > 0) items.Add((FusionGameplay.ShopRebirthScroll(), reward.Rebirths));
            DungeonRuns.AddWaiting(items);
            DungeonContracts.AddSeals(reward.Seals, tier);
            if (GameData.PlayerInv != null) GameData.PlayerInv.Gold += reward.Gold;
            player.EarnedXP(Math.Max(1, (int)(player.ExperienceToLevelUp * reward.Experience)));
            TierLadder.ContractClaimed(scene, tier, true);
            return Describe(reward, tier);
        }

        // --- Around a run ---------------------------------------------------------------------------------------------------

        internal static string Block(Trial trial, int tier)
        {
            if (path == null || trial == null) return "Your character is still loading.";
            if (tier != trial.Tier) return $"This one belongs to {TierLadder.TierName(trial.Tier)}, and you are on {TierLadder.TierName(tier)}.";
            if (trial.Daily) return trial.Done ? "Done. New contracts at midnight UTC." : null;
            if (trial.Of.Finished) return "Finished. A new gauntlet begins next week.";
            return trial != trial.Of.Next ? "Win the earlier runs first." : null;
        }

        private static void Say(string text) => UpdateSocialLog.LogAdd("Dungeon contract: " + text, "yellow");

        internal static void Begun(Trial trial)
        {
            Say($"{Title(trial)}. {Terms(trial)}.{(trial.Curses == Curse.None ? "" : " " + string.Join(" ", Each(trial.Curses).Select(one => one + ": " + Describe(one))))}");
        }

        // A death during the run. True when it can no longer be won.
        internal static bool Died(Trial trial, int deaths)
        {
            if (trial.Daily)
            {
                if (deaths <= trial.Deaths) return false;
                Say("too many deaths. The curses lift, and the run goes on for its own reward.");
                return true;
            }
            return LoseLife(trial, "You died");
        }

        // True when that was the last one.
        private static bool LoseLife(Trial trial, string why)
        {
            var of = trial.Of;
            // It may have started over since.
            if (of.Finished || trial.Stage != of.Won) return true;
            of.Left--;
            bool over = of.Left <= 0;
            if (over) { of.Won = 0; of.Left = Lives; }
            Say(over ? $"{why}: no lives left. The gauntlet starts over from the first run." : $"{why}: {of.Left} {(of.Left == 1 ? "life" : "lives")} left.");
            Save();
            return over;
        }

        // The run was finished. Null when the contract was not met.
        internal static string Finished(Trial trial, string scene, int tier, DungeonRuns.Medal medal, bool lost, bool counts)
        {
            if (!counts) { Say("this dungeon is far below your level. Turn on level sync for the whole run to have it count."); return null; }
            if (lost) return null;
            if (medal < trial.Medal)
            {
                if (trial.Daily) Say($"too slow: it needs {trial.Medal}. You can try again.");
                else LoseLife(trial, $"Too slow, it needs {trial.Medal}");
                return null;
            }
            return Met(trial, scene, tier);
        }

        private static string Met(Trial trial, string scene, int tier)
        {
            string pay;
            if (trial.Daily)
            {
                if (trial.Done) return null;
                // Paid before the day is added to the streak: the page showed this amount.
                pay = Pay(trial, scene, tier);
                trial.Done = true;
                if (streakDay < trial.Day) { streak = streakDay == trial.Day - 1 ? streak + 1 : 1; streakDay = trial.Day; }
            }
            else
            {
                var of = trial.Of;
                if (of.Finished || trial.Stage != of.Won) return null;
                // It can only be played on its own tier.
                of.Won++;
                if (of.Won > of.Paid) { of.Paid = of.Won; pay = Pay(trial, scene, of.Tier); }
                else pay = "This run was already paid this week";
            }
            Save();
            Say($"{Title(trial)} met! {pay}.");
            return pay;
        }

        // The run was given up after its clock had started.
        internal static void GivenUp(Trial trial, bool lost) { if (!trial.Daily && !lost) LoseLife(trial, "The run was given up"); }

        // The dungeon has too few bosses now: the same contract becomes a full clear.
        internal static void NoRush(Trial trial)
        {
            if (trial.Kind != DungeonRuns.Kind.Rush) return;
            trial.Kind = DungeonRuns.Kind.Timed;
            Save();
            Say("not enough bosses are here for a boss rush. It is a timed run now: start it again.");
        }

        // A guest of the host's run: their own contract of the same grade counts as met with it.
        internal static void GuestMet(int grade, string scene, int tier)
        {
            var mine = At(tier).Dailies.FirstOrDefault(trial => (int)trial.Grade == grade && !trial.Done);
            if (mine != null) Met(mine, scene, tier);
        }

        // --- Curses (on the game that runs the enemies) ---------------------------------------------------------------------

        internal static float EnemyDamage(Character target)
        {
            var curses = DungeonRuns.Curses;
            if (curses == Curse.None) return 1f;
            float factor = 1f;
            if ((curses & Curse.Escalating) != 0) factor += Mathf.Min(EscalatingMost, EscalatingStep * Mathf.Floor(DungeonRuns.Elapsed / 60f));
            if ((curses & Curse.Merciless) != 0 && target?.MyStats != null && target.MyStats.CurrentHP < target.MyStats.CurrentMaxHP * MercilessBelow) factor *= MercilessDamage;
            return factor;
        }

        internal static float EnemyTaken(Character target) => (DungeonRuns.Curses & Curse.Stalwart) != 0 && target?.MyStats != null
            && target.MyStats.CurrentHP > target.MyStats.CurrentMaxHP * StalwartAbove ? StalwartDamage : 1f;

        internal static void FoeDied(Character dead)
        {
            if ((DungeonRuns.Curses & Curse.Vengeful) != 0 && Champions.Owner) DungeonTwists.HealNear(dead, VengefulRadius, VengefulHeal);
        }

        internal static IEnumerable<Curse> Each(Curse curses) => AllCurses.Where(one => (curses & one) != 0);

        internal static string Describe(Curse curse) => curse switch
        {
            Curse.Escalating => "Enemies hit 4% harder for every minute on the clock.",
            Curse.Stalwart => "Enemies above 70% health take 35% less damage.",
            Curse.Merciless => "Enemies hit 40% harder while their target is below 40% health.",
            Curse.Vengeful => "A dying enemy heals the others near it for 20% of their health.",
            _ => ""
        };

        // --- Words ----------------------------------------------------------------------------------------------------------

        internal static string Title(Trial trial) => $"{(trial.Daily ? DungeonContracts.GradeName(trial.Grade) : $"Gauntlet {trial.Stage + 1} of {trial.Of.Runs.Count}")}: {DungeonContracts.ZoneName(trial.Scene)}";

        internal static string Terms(Trial trial) => $"{DungeonRuns.Name(trial.Kind)}, {(trial.Medal == DungeonRuns.Medal.Gold ? "Gold" : trial.Medal + " or better")}"
            + (!trial.Daily ? "" : trial.Deaths == 0 ? ", without dying" : trial.Deaths == 1 ? ", at most 1 death" : $", at most {trial.Deaths} deaths");

        // For the panel of the run that is going.
        internal static string Status(Trial trial, bool lost, int deaths) => lost ? "Contract lost" : trial.Daily ? $"{DungeonContracts.GradeName(trial.Grade)} contract: {trial.Medal}, deaths {deaths}/{trial.Deaths}"
            : $"Gauntlet {trial.Stage + 1}/{trial.Of.Runs.Count}: {trial.Medal}, lives {trial.Of.Left}/{Lives}";

        // --- Saving ---------------------------------------------------------------------------------------------------------

        // day|number|streak|its last day, then for each tier: tier|number    week|number|won|paid|lives|tier
        // daily and stage|scene|kind|medal|grade|twists|deaths|curses|done
        private static void Load()
        {
            foreach (var offer in offers) { offer.Dailies.Clear(); offer.Weekly = new Gauntlet(); }
            day = streakDay = -1;
            streak = 0;
            try
            {
                if (!File.Exists(path)) return;
                // Files from before had one set for all tiers: it stays with the tier its gauntlet was begun on, or Normal.
                int tier = 0;
                bool byTier = false;
                foreach (string line in File.ReadAllLines(path))
                {
                    var fields = line.Split('|');
                    int Number(int at) => int.Parse(fields[at], CultureInfo.InvariantCulture);
                    try
                    {
                        if (fields[0] == "day" && fields.Length >= 4) { day = Number(1); streak = Number(2); streakDay = Number(3); }
                        else if (fields[0] == "tier" && fields.Length >= 2) { tier = Mathf.Clamp(Number(1), 0, TierLadder.Highest); byTier = true; }
                        else if (fields[0] == "week" && fields.Length >= 6)
                        {
                            if (!byTier) tier = Mathf.Clamp(Number(5), 0, TierLadder.Highest);
                            var gauntlet = At(tier).Weekly;
                            gauntlet.Week = Number(1);
                            gauntlet.Won = Number(2);
                            gauntlet.Paid = Number(3);
                            gauntlet.Left = Mathf.Clamp(Number(4), 1, Lives);
                            gauntlet.Tier = tier;
                        }
                        else if ((fields[0] == "daily" || fields[0] == "stage") && fields.Length >= 9 && TravelZones.Find(fields[1]) != null)
                        {
                            bool daily = fields[0] == "daily";
                            var gauntlet = At(tier).Weekly;
                            var trial = new Trial { Scene = fields[1], Kind = (DungeonRuns.Kind)Number(2), Medal = (DungeonRuns.Medal)Number(3), Grade = (DungeonContracts.Grade)Number(4),
                                Twists = Number(5), Deaths = Number(6), Curses = (Curse)Number(7), Done = Number(8) == 1, Day = daily ? day : gauntlet.Week, Tier = tier };
                            if (daily) { At(tier).Dailies.Add(trial); continue; }
                            trial.Of = gauntlet;
                            trial.Stage = gauntlet.Runs.Count;
                            gauntlet.Runs.Add(trial);
                        }
                    }
                    catch (Exception ex) when (ex is FormatException || ex is OverflowException) { Debug.LogWarning("[AscendantRealms] Dungeon contract. " + line); }
                }
                // A damaged file gives new ones instead of part of the old.
                foreach (var offer in offers)
                {
                    if (offer.Dailies.Count != 3) offer.Dailies.Clear();
                    if (offer.Weekly.Runs.Count != Stages) offer.Weekly = new Gauntlet();
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { Debug.LogWarning("[AscendantRealms] Dungeon contracts. " + ex); }
        }

        private static void Save()
        {
            if (path == null) return;
            var text = new StringBuilder();
            text.Append(FormattableString.Invariant($"day|{day}|{streak}|{streakDay}\n"));
            for (int tier = 0; tier < offers.Length; tier++)
            {
                var gauntlet = offers[tier].Weekly;
                text.Append(FormattableString.Invariant($"tier|{tier}\nweek|{gauntlet.Week}|{gauntlet.Won}|{gauntlet.Paid}|{gauntlet.Left}|{tier}\n"));
                foreach (var trial in offers[tier].Dailies.Concat(gauntlet.Runs))
                    text.Append(FormattableString.Invariant($"{(trial.Daily ? "daily" : "stage")}|{trial.Scene}|{(int)trial.Kind}|{(int)trial.Medal}|{(int)trial.Grade}|{trial.Twists}|{trial.Deaths}|{(int)trial.Curses}|{(trial.Done ? 1 : 0)}\n"));
            }
            try { SaveFile.Write(path, text.ToString()); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { Debug.LogWarning("[AscendantRealms] Dungeon contracts. " + ex); }
        }

        // For the live test.
        internal static void Reload() { path = null; Tick(); }
        internal static void Forget() { if (path != null && File.Exists(path)) File.Delete(path); Reload(); }
        internal static void SetStreak(int days, long last) { streak = days; streakDay = last; }
    }
}

public partial class AscendantRealmsPlugin
{
    private string trialMessage;
    private GUIStyle trialRow;

    internal void ShowTrialsForTest(bool show)
    {
        ShowFinderForTest(null);
        open = showDungeonFinder = finderTrials = show;
    }

    // The dungeon contracts: the three of the day on the left, the week's gauntlet on the right.
    private void DrawDungeonTrials(Stats player)
    {
        journalText ??= new GUIStyle(detail) { wordWrap = true, alignment = TextAnchor.UpperLeft };
        trialRow ??= new GUIStyle(detail) { wordWrap = false, clipping = TextClipping.Clip, alignment = TextAnchor.MiddleLeft };
        int tier = DungeonContracts.ContractTier, level = Math.Max(1, player?.Level ?? 1);
        int streak = DungeonTrials.Streak;
        Text(new Rect(41, 164, 660, 26), $"Daily contracts · new in {ContractTracker.Clock(DungeonTrials.DaySecondsLeft)} · {TierLadder.TierName(tier)}"
            + (streak == 0 ? "" : $" · {streak} day{(streak == 1 ? "" : "s")} in a row"), detail, AtlasBoardSkin.Gold);
        float y = 194;
        foreach (var trial in DungeonTrials.Dailies)
        {
            skin.Panel(new Rect(40, y, 661, 158));
            Text(new Rect(54, y + 7, 480, 26), DungeonTrials.Title(trial), theme.RowName, trial.Done ? AtlasBoardSkin.Muted : GradeColor(trial.Grade));
            float bonus = DungeonTrials.StreakBonus(trial.Day);
            Text(new Rect(54, y + 32, 480, 20), DungeonTrials.Terms(trial), trialRow, AtlasBoardSkin.Light);
            Text(new Rect(54, y + 52, 632, 20), "Twists: " + DungeonTwists.Names(trial.Twists), trialRow, AtlasBoardSkin.Muted);
            Text(new Rect(54, y + 73, 632, 38), trial.Curses == DungeonTrials.Curse.None ? "No curses." : string.Join("\n", DungeonTrials.Each(trial.Curses).Select(one => $"{one}: {DungeonTrials.Describe(one)}")), journalText, new Color(.86f, .55f, .95f));
            Text(new Rect(54, y + 113, 632, 40), $"Pays {DungeonTrials.Describe(DungeonTrials.RewardOf(trial, tier, level), tier)}{(bonus > 0f ? $" (streak +{100f * bonus:0}%)" : "")}, on top of the run.", journalText, AtlasBoardSkin.Gold);
            StartTrial(new Rect(546, y + 10, 140, 32), trial, tier, player, trial.Done ? "Done today" : "Start");
            y += 164;
        }

        var weekly = DungeonTrials.Weekly;
        skin.Panel(new Rect(719, 126, 437, 560));
        Text(new Rect(737, 134, 400, 30), "Weekly gauntlet", heading, AtlasBoardSkin.Gold);
        Text(new Rect(737, 166, 402, 22), $"New in {ContractTracker.Clock(DungeonContracts.GrandSecondsLeft)} · {TierLadder.TierName(weekly.Tier)} · {weekly.Left} of {DungeonTrials.Lives} lives", detail, AtlasBoardSkin.Light);
        Text(new Rect(737, 190, 402, 58), "Five runs in order, each harder. A death, a missed medal or giving up costs a life. Out of lives, it starts over.", journalText, AtlasBoardSkin.Muted);
        y = 230;
        for (int i = 0; i < weekly.Runs.Count; i++)
        {
            var stage = weekly.Runs[i];
            bool won = i < weekly.Won, next = i == weekly.Won;
            var color = won ? new Color(.62f, .92f, .55f) : next ? AtlasBoardSkin.Light : AtlasBoardSkin.Muted;
            Text(new Rect(737, y, 402, 20), $"{i + 1}. {DungeonContracts.ZoneName(stage.Scene)}{(won ? " · won" : "")}", trialRow, color);
            Text(new Rect(753, y + 18, 386, 20), $"{DungeonTrials.Terms(stage)} · {DungeonRuns.Count(stage.Twists)} twist{(DungeonRuns.Count(stage.Twists) == 1 ? "" : "s")}"
                + (stage.Curses == DungeonTrials.Curse.None ? "" : " · " + string.Join(", ", DungeonTrials.Each(stage.Curses))), trialRow, won ? AtlasBoardSkin.Muted : color);
            y += 40;
        }
        var current = weekly.Next;
        int payTier = weekly.Tier;
        if (current != null)
        {
            Text(new Rect(737, 432, 402, 102), "Next: " + DungeonTwists.Names(current.Twists) + "." + string.Concat(DungeonTrials.Each(current.Curses).Select(one => $"\n{one}: {DungeonTrials.Describe(one)}")), journalText, AtlasBoardSkin.Light);
            Text(new Rect(737, 532, 402, 36), current.Stage < weekly.Paid ? "This run was already paid this week." : "Pays " + DungeonTrials.Describe(DungeonTrials.RewardOf(current, payTier, level), payTier) + ".", journalText, AtlasBoardSkin.Gold);
        }
        if (weekly.Runs.Count > 0 && weekly.Won < weekly.Runs.Count - 1)
            Text(new Rect(737, 566, 402, 36), "The last run pays " + DungeonTrials.Describe(DungeonTrials.RewardOf(weekly.Runs[weekly.Runs.Count - 1], payTier, level), payTier) + ".", journalText, AtlasBoardSkin.Muted);
        StartTrial(new Rect(737, 602, 402, 32), current ?? weekly.Runs.LastOrDefault(), tier, player, weekly.Finished ? "Finished this week" : weekly.Begun ? $"Start run {weekly.Won + 1}" : "Begin the gauntlet");
        Text(new Rect(737, 638, 402, 42), trialMessage ?? DungeonRuns.Block(TravelZones.Find(current?.Scene ?? DungeonTrials.Dailies.FirstOrDefault()?.Scene), DungeonRuns.Kind.Timed)
            ?? "Starting takes you to the dungeon's entrance.", journalText, AtlasBoardSkin.Muted);
    }

    private void StartTrial(Rect place, DungeonTrials.Trial trial, int tier, Stats player, string label)
    {
        if (trial == null) return;
        var area = TravelZones.Find(trial.Scene);
        string blocked = DungeonTrials.Block(trial, tier) ?? DungeonRuns.Block(area, trial.Kind);
        bool gui = GUI.enabled;
        GUI.enabled = gui && blocked == null;
        if (GUI.Button(place, new GUIContent(label, blocked), theme.Action)
            && dungeonFinder.TryRun(player, area, trial.Kind, trial.Twists, out trialMessage, trial)) { open = false; trialMessage = null; }
        GUI.enabled = gui;
    }
}
