using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AscendantRealms
{
    // Heroic Tiers open one at a time. Normal and Tier 1 are always open. Every later tier asks for a full clear of every
    // dungeon, bosses included, on the highest open tier, and then for victory in the trial of that tier's host (TierTrial).
    // A dungeon far below the character's level only counts with level sync.
    internal static class TierLadder
    {
        internal const int Highest = 10, LevelsBelow = 10, HardestDungeon = 40;
        private const string Version = "v2";
        private static readonly HashSet<string> cleared = new HashSet<string>(StringComparer.Ordinal);
        private static string path;
        private static bool clearCounted, warned;
        private static int clearScene, visitTier;
        private static float clearSeen, checkAt;

        // Live tests choose any tier.
        internal static bool TestOpen;
        internal static bool Ready => path != null;
        internal static int Unlocked { get; private set; } = 1;
        // The world tier of this life is the lowest there is.
        internal static int Lowest => TestOpen ? 0 : Math.Min(Rebirth.WorldTier, Ready ? Unlocked : 1);
        internal static bool Allowed(int tier) => TestOpen || tier >= Lowest && tier <= (Ready ? Unlocked : 1);

        internal static string TierName(int tier) => tier <= 0 ? "Normal" : "Tier " + tier;

        // The dungeons a tier asks for, the easiest first. Portals are left out: they have no enemies of their own, only events that
        // have to be started, so a clear of them cannot be relied on.
        internal static TravelZones.Area[] Dungeons => TravelZones.All.Where(area => DungeonClear.IsDungeon(area.Scene) && !area.Scene.EndsWith("Portal", StringComparison.Ordinal) && area.MinLevel > 0 && area.MinLevel <= HardestDungeon)
            .OrderBy(area => area.MinLevel).ThenBy(area => area.MaxLevel).ThenBy(area => area.Name, StringComparer.Ordinal).ToArray();

        internal static bool Cleared(string scene) => cleared.Contains(scene);
        internal static int Done => Dungeons.Count(area => cleared.Contains(area.Scene));
        internal static bool AllCleared => Dungeons.All(area => cleared.Contains(area.Scene));
        internal static bool TrialOpen => Ready && Unlocked < Highest && AllCleared;

        internal static string Summary() => !Ready ? "" : Unlocked >= Highest ? "Every Heroic Tier is open."
            : AllCleared ? $"Every dungeon on Tier {Unlocked} is cleared. Win its trial to open Tier {Unlocked + 1}."
            : $"To open Tier {Unlocked + 1}: clear every dungeon on Tier {Unlocked} ({Done}/{Dungeons.Length}), then win its trial.";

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
            int tier = HeroicRewards.ActiveTier;
            if (clearScene != scene.handle) { clearScene = scene.handle; clearCounted = warned = false; visitTier = tier; }
            // A clear counts for the lowest tier any of it was done on.
            visitTier = Math.Min(visitTier, tier);
            if (DungeonClear.CompletedHere(scene.name))
            {
                clearSeen = Time.unscaledTime;
                if (!clearCounted)
                {
                    clearCounted = true;
                    if (NearLevel(scene.name, player) || LevelSync.WholeVisit) Count(scene.name, visitTier);
                    else if (!warned && visitTier >= Unlocked && Unlocked < Highest)
                    {
                        warned = true;
                        UpdateSocialLog.LogAdd($"{TravelZones.Find(scene.name)?.Name} is far below your level: turn on Level sync before the clear for it to count towards Tier {Unlocked + 1}.", "yellow");
                    }
                }
            }
            // Not at once: a co-op guest can miss the host's updates for a few seconds during a finished clear.
            else if (clearCounted && Time.unscaledTime - clearSeen > 15f) { clearCounted = false; visitTier = tier; }
            if (Time.unscaledTime < checkAt) return;
            checkAt = Time.unscaledTime + 2f;
            if (TestOpen || HeroicRewards.SelectedTier <= Unlocked && HeroicRewards.SelectedTier >= Lowest) return;
            bool high = HeroicRewards.SelectedTier > Unlocked;
            var progression = HeroicProgression.Connect(out _);
            if (progression?.ChangeTier(player, high ? Unlocked : Lowest) == true)
                UpdateSocialLog.LogAdd(high ? $"Heroic Tier {Unlocked} is the highest open to this character. {Summary()}"
                    : $"This life began on World Tier {Lowest}: the difficulty cannot go below it.", "yellow");
        }

        // Areas the character has long outgrown do not open tiers.
        internal static bool NearLevel(string scene, Stats player)
        {
            var area = TravelZones.Find(scene);
            return area == null || area.MaxLevel <= 0 || area.MaxLevel >= (player?.Level ?? 1) - LevelsBelow;
        }

        private static void Count(string scene, int tier)
        {
            if (!Ready || Unlocked >= Highest || tier < Unlocked || Dungeons.All(area => area.Scene != scene) || !cleared.Add(scene)) return;
            UpdateSocialLog.LogAdd($"{TravelZones.Find(scene).Name} is cleared on Tier {Unlocked}. {Summary()}"
                + (AllCleared ? " Begin it in the Atlas, under Heroic and Trials." : ""), "yellow");
            Save();
        }

        // The host of the highest open tier was beaten.
        internal static void TrialWon()
        {
            if (!TrialOpen) return;
            Unlocked++;
            cleared.Clear();
            Save();
            UpdateSocialLog.LogAdd($"Heroic Tier {Unlocked} is open! Raise the difficulty in the Atlas under Heroic. {Summary()}", "yellow");
            if (GameData.PlayerStats != null && GameData.PlayerStats.Level >= FusionGameplay.SpellResetCharacterLevel)
                UpdateSocialLog.LogAdd("You may also be reborn into it: see Rebirth in the Atlas under Heroic. It is your choice.", "yellow");
        }

        private static void Load(string file, Stats player, HeroicProgression heroic)
        {
            cleared.Clear();
            Unlocked = 1;
            try
            {
                if (File.Exists(file))
                {
                    var fields = File.ReadAllText(file).Trim().Split('|');
                    bool current = fields[0] == Version;
                    Unlocked = Math.Max(1, Math.Min(Highest, int.Parse(fields[current ? 1 : 0], CultureInfo.InvariantCulture)));
                    if (current) cleared.UnionWith(fields[2].Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries));
                    // Before, tiers asked for other goals: the zone journal knows which dungeons were cleared.
                    else cleared.UnionWith(Dungeons.Where(area => ZoneJournal.ClearsAt(area.Scene, Unlocked) > 0).Select(area => area.Scene));
                    return;
                }
            }
            catch (Exception ex) when (ex is IOException || ex is FormatException || ex is OverflowException || ex is IndexOutOfRangeException || ex is UnauthorizedAccessException)
            {
                Debug.LogWarning("[AscendantRealms] Heroic Tier progress. " + ex);
            }
            // Characters from before tiers had to be earned keep the tiers they were playing.
            if (player.Level > 1)
                Unlocked = Math.Max(1, Math.Min(Highest, new[] { heroic.Difficulty, heroic.UnlockedTier }
                    .Concat(DungeonContracts.Active.Select(contract => contract.Tier)).Max()));
        }

        // For the live test.
        internal static void Set(int unlocked, bool all = false) { Unlocked = unlocked; cleared.Clear(); if (all) cleared.UnionWith(Dungeons.Select(area => area.Scene)); }
        internal static void CountForTest(string scene, int tier) => Count(scene, tier);

        private static void Save()
        {
            if (path == null) return;
            try
            {
                SaveFile.Write(path, string.Join("|", Version, Unlocked.ToString(CultureInfo.InvariantCulture), string.Join(",", cleared.OrderBy(scene => scene, StringComparer.Ordinal))));
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                Debug.LogWarning("[AscendantRealms] Heroic Tier progress. " + ex);
            }
        }
    }
}
