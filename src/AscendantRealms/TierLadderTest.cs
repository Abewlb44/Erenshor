using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace AscendantRealms
{
    // ladder=1 in the live test: seals belong to one tier, tiers open through goals, and a locked tier cannot be played.
    internal static class TierLadderTest
    {
        internal static IEnumerable<object> Steps(int tier, Stats player, string home, Action<string> log, Action<bool, string> Check)
        {
            Champions.Paused = ZoneEvents.Paused = true;
            var plugin = UnityEngine.Object.FindObjectOfType<AscendantRealmsPlugin>();
            var heroic = HeroicProgression.Connect(out _);
            float until = Time.realtimeSinceStartup + 15f;
            while (!TierLadder.Ready && Time.realtimeSinceStartup < until) yield return new WaitForSecondsRealtime(.25f);
            Check(TierLadder.Ready, "tier progress is loaded");
            string profile = FusionTestSession.StoragePath(player);
            log($"open to Tier {TierLadder.Unlocked} (playing Tier {tier}); {TierLadder.Summary()}");

            IEnumerable<object> Play(int wanted)
            {
                TierLadder.TestOpen = true;
                if (heroic.Difficulty != wanted) Check(heroic.ChangeTier(player, wanted), $"now on {TierLadder.TierName(wanted)}");
                yield return new WaitForSecondsRealtime(.5f);
            }

            // Characters from before keep the tier they play on; a new one starts at Tier 1.
            var load = AccessTools.Method(typeof(TierLadder), "Load");
            foreach (var step in Play(4)) yield return step;
            string missing = profile + ".tier-ladder-none";
            load.Invoke(null, new object[] { missing, player, heroic });
            Check(TierLadder.Unlocked >= 4, $"a character already on Tier 4 keeps it (open to {TierLadder.Unlocked})");
            int level = player.Level;
            player.Level = 1;
            load.Invoke(null, new object[] { missing, player, heroic });
            Check(TierLadder.Unlocked == 1, "a new character starts at Tier 1");
            player.Level = level;

            // Seals of one tier are worth nothing on another.
            var by = (int[])AccessTools.Field(typeof(DungeonContracts), "sealsBy").GetValue(null);
            Array.Clear(by, 0, by.Length);
            foreach (var step in Play(1)) yield return step;
            DungeonContracts.AddSeals(200, 1);
            Check(DungeonContracts.Seals == 200 && DungeonContracts.SealsAt(1) == 200, "200 Tier 1 seals");
            foreach (var step in Play(5)) yield return step;
            Check(DungeonContracts.Seals == 0, "none of them count on Tier 5");
            bool bought = DungeonContracts.Buy(DungeonContracts.Purchase.Scroll, Item.SlotType.Head, 0, out string refused);
            Check(!bought && DungeonContracts.SealsAt(1) == 200, $"they buy nothing on Tier 5: {refused}");
            DungeonContracts.AddSeals(DungeonContracts.ShopBase(5), 5);
            bought = DungeonContracts.Buy(DungeonContracts.Purchase.Scroll, Item.SlotType.Head, 0, out string message);
            Check(bought && DungeonContracts.SealsAt(5) == 0 && DungeonContracts.SealsAt(1) == 200, $"Tier 5 seals do: {message}");
            foreach (var step in Play(0)) yield return step;
            Check(DungeonContracts.Seals == 0, "nor on Normal");
            DungeonContracts.AddSeals(3, 0);

            // Saved per tier; seals from before go to the tier being played.
            var reload = AccessTools.Method(typeof(DungeonContracts), "Load");
            reload.Invoke(null, null);
            Check(DungeonContracts.SealsAt(0) == 3 && DungeonContracts.SealsAt(1) == 200 && DungeonContracts.SealsAt(5) == 0, $"saved and loaded: {DungeonContracts.AllSeals()}");
            foreach (var step in Play(2)) yield return step;
            string file = profile + ".contracts-v1";
            File.WriteAllLines(file, File.ReadAllLines(file).Select(line => line.StartsWith("seals|") ? "seals|77|4" : line));
            reload.Invoke(null, null);
            yield return new WaitForSecondsRealtime(1f);
            Check(DungeonContracts.SealsAt(2) == 77 && DungeonContracts.SealsAt(1) == 0, $"77 old seals become Tier 2 seals: {DungeonContracts.AllSeals()}");
            reload.Invoke(null, null);
            yield return new WaitForSecondsRealtime(.5f);
            Check(DungeonContracts.SealsAt(2) == 77, "once");

            // A locked tier cannot be played.
            TierLadder.Set(2);
            foreach (var step in Play(6)) yield return step;
            TierLadder.TestOpen = false;
            Check(TierLadder.Allowed(2) && !TierLadder.Allowed(3), "Tier 2 is open, Tier 3 is not");
            yield return new WaitForSecondsRealtime(4f);
            Check(HeroicRewards.SelectedTier == 2, $"a locked tier goes back to the highest open one (Tier {HeroicRewards.SelectedTier})");

            // Full clears on the highest open tier count, each dungeon once; nothing else does.
            var dungeons = TierLadder.Dungeons;
            Check(dungeons.Length == 16 && dungeons.All(area => !area.Scene.EndsWith("Portal") && area.Scene != "Detention"), $"{dungeons.Length} dungeons: {string.Join(", ", dungeons.Select(area => $"{area.Name} {area.MinLevel}-{area.MaxLevel}"))}");
            TierLadder.CountForTest(dungeons[0].Scene, 1);
            Check(TierLadder.Done == 0, "a clear on Tier 1 does not count towards Tier 3");
            TierLadder.CountForTest(dungeons[0].Scene, 2);
            TierLadder.CountForTest(dungeons[0].Scene, 2);
            TierLadder.CountForTest("Stowaway", 2);
            Check(TierLadder.Done == 1 && TierLadder.Cleared(dungeons[0].Scene), "a dungeon counts once, an outdoor area not at all");
            log("  " + TierLadder.Summary());

            AccessTools.Field(typeof(AscendantRealmsPlugin), "heroicDifficultyFeedback").SetValue(plugin, "");
            plugin.ShowHeroicForTest(true);
            yield return new WaitForSecondsRealtime(1.5f);
            ScreenCapture.CaptureScreenshot(Path.Combine(home, "ascendant-ladder.png"));
            yield return new WaitForSecondsRealtime(.6f);
            plugin.ShowHeroicForTest(false);

            string awards = string.Join(" ", Enumerable.Range(0, TierLadder.Highest + 1).Select(FusionGameplay.StatScrollAward));
            Check(awards == "1 2 3 4 5 6 8 10 12 15 20" && FusionGameplay.ContractStatScroll(0, 0).ItemName == "Stat Scroll: Strength +1" && FusionGameplay.ContractStatScroll(6, 10).ItemName == "Stat Scroll: Charisma +20 (T10)", "stat scrolls give " + awards);
            // The same choice in the header of the dungeon finder.
            plugin.ShowTrialsForTest(true);
            yield return new WaitForSecondsRealtime(1.5f);
            Check(plugin.FinderTierBlockedForTest(player, 1)?.Contains("Tier 3 is locked") == true && !plugin.ChangeFinderTierForTest(player, 1) && heroic.Difficulty == 2, $"the finder keeps Tier 3 locked: {plugin.FinderTierBlockedForTest(player, 1)}");
            ScreenCapture.CaptureScreenshot(Path.Combine(home, "ascendant-ladder-finder-1.png"));
            yield return new WaitForSecondsRealtime(.6f);
            Check(plugin.ChangeFinderTierForTest(player, -1) && heroic.Difficulty == 1, "the finder lowers the difficulty");
            Check(plugin.ChangeFinderTierForTest(player, -1) && heroic.Difficulty == 0, "down to Normal");
            yield return new WaitForSecondsRealtime(1f);
            Check(DungeonContracts.ContractTier == 0 && plugin.FinderTierBlockedForTest(player, -1) != null && !plugin.ChangeFinderTierForTest(player, -1), "and no further");
            ScreenCapture.CaptureScreenshot(Path.Combine(home, "ascendant-ladder-finder-2.png"));
            yield return new WaitForSecondsRealtime(.6f);
            Check(plugin.ChangeFinderTierForTest(player, 1) && plugin.ChangeFinderTierForTest(player, 1) && heroic.Difficulty == 2, "and raises it again");
            yield return new WaitForSecondsRealtime(1f);
            Check(DungeonContracts.ContractTier == 2, "the contracts follow");
            plugin.ShowTrialsForTest(false);

            foreach (var area in dungeons.Skip(1).Take(dungeons.Length - 2)) TierLadder.CountForTest(area.Scene, 2);
            TierLadder.TrialWon();
            Check(!TierLadder.TrialOpen && TierLadder.Unlocked == 2, "one dungeon is missing: no trial");
            TierLadder.CountForTest(dungeons.Last().Scene, 3);
            Check(TierLadder.TrialOpen && TierLadder.Unlocked == 2, $"all cleared, one of them on a higher tier: {TierLadder.Summary()}");
            TierLadder.Set(1);
            load.Invoke(null, new object[] { profile + ".tier-ladder-v1", player, heroic });
            Check(TierLadder.Unlocked == 2 && TierLadder.Done == 16, "progress is saved and loaded");
            TierLadder.TrialWon();
            Check(TierLadder.Unlocked == 3 && TierLadder.Allowed(3) && !TierLadder.Allowed(4) && TierLadder.Done == 0, "the trial opens Tier 3, with its own dungeons to clear");
            TierLadder.TestOpen = true;
            string older = profile + ".tier-ladder-old";
            File.WriteAllText(older, "2|5|1|2|3");
            load.Invoke(null, new object[] { older, player, heroic });
            File.Delete(older);
            Check(TierLadder.Unlocked == 2 && TierLadder.Done == dungeons.Count(area => ZoneJournal.ClearsAt(area.Scene, 2) > 0), $"progress from before keeps its tier and the clears of the journal ({TierLadder.Done})");

            AccessTools.Field(typeof(AscendantRealmsPlugin), "sealShop").SetValue(plugin, true);
            AccessTools.Field(typeof(AscendantRealmsPlugin), "contractsOpen").SetValue(plugin, true);
            yield return new WaitForSecondsRealtime(3f);
            ScreenCapture.CaptureScreenshot(Path.Combine(home, "ascendant-ladder-shop.png"));
            yield return new WaitForSecondsRealtime(.6f);
            AccessTools.Field(typeof(AscendantRealmsPlugin), "contractsOpen").SetValue(plugin, false);
        }
    }
}

public partial class AscendantRealmsPlugin
{
    internal void ShowHeroicForTest(bool visible)
    {
        activeAtlas.open = activeAtlas.showHeroic = visible;
        activeAtlas.heroicDifficultyFeedback = "";
    }
}
