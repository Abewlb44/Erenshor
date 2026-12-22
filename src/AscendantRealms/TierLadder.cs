using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AscendantRealms
{
    // Heroic Tiers open one at a time. Normal and Tier 1 are always open; every later tier asks for a set of goals finished
    // on the highest open tier: bosses, full clears, contracts and champions. Only areas near the character's level count.
    internal static class TierLadder
    {
        internal enum Goal { Bosses, Clears, Contracts, Champions }

        internal const int Highest = 10, LevelsBelow = 10;
        private static readonly int[] progress = new int[4];
        private static readonly Dictionary<string, float> recent = new Dictionary<string, float>(StringComparer.Ordinal);
        private static string path;
        private static bool clearCounted;
        private static int clearScene;
        private static float clearSeen, checkAt;

        // Live tests choose any tier.
        internal static bool TestOpen;
        internal static bool Ready => path != null;
        internal static int Unlocked { get; private set; } = 1;
        internal static bool Allowed(int tier) => TestOpen || tier <= (Ready ? Unlocked : 1);

        internal static string TierName(int tier) => tier <= 0 ? "Normal" : "Tier " + tier;

        // What the highest open tier asks before the next one opens.
        internal static int Needed(Goal goal, int tier) => goal switch
        {
            Goal.Bosses => 8 + 2 * tier,
            Goal.Clears => 2 + tier / 3,
            Goal.Contracts => 3 + tier / 2,
            _ => 4 + tier
        };

        internal static int Done(Goal goal) => Math.Min(progress[(int)goal], Needed(goal, Unlocked));
        private static bool Finished => Enum.GetValues(typeof(Goal)).Cast<Goal>().All(goal => Done(goal) >= Needed(goal, Unlocked));

        private static string GoalName(Goal goal) => goal switch
        {
            Goal.Bosses => "bosses",
            Goal.Clears => "full clears",
            Goal.Contracts => "contracts",
            _ => "champions"
        };

        internal static string Summary() => !Ready ? "" : Unlocked >= Highest ? "Every Heroic Tier is open."
            : $"To open Tier {Unlocked + 1}, on Tier {Unlocked}: " + string.Join(" · ", Enum.GetValues(typeof(Goal)).Cast<Goal>()
                .Select(goal => $"{Done(goal)}/{Needed(goal, Unlocked)} {GoalName(goal)}"));

        internal static void Tick()
        {
            var player = GameData.PlayerStats;
            string profile = FusionTestSession.StoragePath(player);
            if (profile == null || GameData.InCharSelect) { path = null; return; }
            if (GameData.Zoning) return;
            string file = profile + ".tier-ladder-v1";
            if (path != file)
            {
                path = null;
                if (Time.unscaledTime < checkAt) return;
                checkAt = Time.unscaledTime + 1f;
                // The tier the character plays on is only known once its Heroic profile is loaded.
                var heroic = HeroicProgression.Connect(out _);
                if (heroic == null || !heroic.EnsureProfile(player)) return;
                Load(file, player, heroic);
                path = file;
                clearCounted = false;
                Save();
            }
            var scene = SceneManager.GetActiveScene();
            if (clearScene != scene.handle) { clearScene = scene.handle; clearCounted = false; }
            if (DungeonClear.CompletedHere(scene.name))
            {
                clearSeen = Time.unscaledTime;
                if (!clearCounted)
                {
                    clearCounted = true;
                    if (NearLevel(scene.name, player)) Count(Goal.Clears, HeroicRewards.ActiveTier);
                }
            }
            // Not at once: a co-op guest can miss the host's updates for a few seconds during a finished clear.
            else if (Time.unscaledTime - clearSeen > 15f) clearCounted = false;
            if (Time.unscaledTime < checkAt) return;
            checkAt = Time.unscaledTime + 2f;
            if (TestOpen || HeroicRewards.SelectedTier <= Unlocked) return;
            var progression = HeroicProgression.Connect(out _);
            if (progression?.ChangeTier(player, Unlocked) == true)
                UpdateSocialLog.LogAdd($"Heroic Tier {Unlocked} is the highest open to this character. {Summary()}", "yellow");
        }

        // Areas the character has long outgrown do not open tiers.
        private static bool NearLevel(string scene, Stats player)
        {
            var area = TravelZones.Find(scene);
            return area == null || area.MaxLevel <= 0 || area.MaxLevel >= (player?.Level ?? 1) - LevelsBelow;
        }

        // A kill near the player, seen by this game or told by the co-op zone owner.
        internal static void Kill(string scene, string name, int level, bool boss, int marks)
        {
            bool champion = (marks & (ZoneJournal.ChampionKill | ZoneJournal.SecretKill)) != 0;
            if (!boss && !champion || level < (GameData.PlayerStats?.Level ?? 1) - LevelsBelow) return;
            if (CoopInvites.Running)
            {
                // The same death can arrive twice.
                string key = $"{scene}|{name}|{marks}";
                if (recent.TryGetValue(key, out float at) && Time.time - at < 2.5f) return;
                if (recent.Count > 64) recent.Clear();
                recent[key] = Time.time;
            }
            if (boss || (marks & ZoneJournal.SecretKill) != 0) Count(Goal.Bosses, HeroicRewards.ActiveTier);
            if (champion) Count(Goal.Champions, HeroicRewards.ActiveTier);
        }

        internal static void ContractClaimed(string scene, int tier)
        {
            if (scene == null || NearLevel(scene, GameData.PlayerStats)) Count(Goal.Contracts, tier);
        }

        private static void Count(Goal goal, int tier)
        {
            if (!Ready || Unlocked >= Highest || tier < Unlocked) return;
            int needed = Needed(goal, Unlocked);
            if (progress[(int)goal] >= needed) return;
            progress[(int)goal]++;
            if (Finished)
            {
                Unlocked++;
                Array.Clear(progress, 0, progress.Length);
                UpdateSocialLog.LogAdd($"Heroic Tier {Unlocked} is open! Raise the difficulty in the Atlas under Heroic. {Summary()}", "yellow");
            }
            else if (progress[(int)goal] >= needed)
                UpdateSocialLog.LogAdd($"Heroic Tier {Unlocked}: {needed} {GoalName(goal)} done. {Summary()}", "yellow");
            Save();
        }

        private static void Load(string file, Stats player, HeroicProgression heroic)
        {
            Array.Clear(progress, 0, progress.Length);
            Unlocked = 1;
            try
            {
                if (File.Exists(file))
                {
                    var fields = File.ReadAllText(file).Trim().Split('|');
                    Unlocked = Math.Max(1, Math.Min(Highest, int.Parse(fields[0], CultureInfo.InvariantCulture)));
                    for (int i = 0; i < progress.Length && i + 1 < fields.Length; i++) progress[i] = Math.Max(0, int.Parse(fields[i + 1], CultureInfo.InvariantCulture));
                    return;
                }
            }
            catch (Exception ex) when (ex is IOException || ex is FormatException || ex is OverflowException || ex is UnauthorizedAccessException)
            {
                Debug.LogWarning("[AscendantRealms] Heroic Tier progress. " + ex);
            }
            // Characters from before tiers had to be earned keep the tiers they were playing.
            if (player.Level > 1)
                Unlocked = Math.Max(1, Math.Min(Highest, new[] { heroic.Difficulty, heroic.UnlockedTier }
                    .Concat(DungeonContracts.Active.Select(contract => contract.Tier)).Max()));
        }

        // For the live test.
        internal static void Set(int unlocked) { Unlocked = unlocked; Array.Clear(progress, 0, progress.Length); }

        private static void Save()
        {
            if (path == null) return;
            try
            {
                SaveFile.Write(path, string.Join("|", new[] { Unlocked }.Concat(progress).Select(value => value.ToString(CultureInfo.InvariantCulture))));
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                Debug.LogWarning("[AscendantRealms] Heroic Tier progress. " + ex);
            }
        }
    }
}
