#if KRAKENGARD_FIXTURE
using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AscendantRealms
{
    internal static partial class KrakengardFixture
    {
        private static IEnumerable<object> CheckRaidClear(Stats player, Action<string> log)
        {
            var atlas = AccessTools.Field(typeof(AscendantRealmsPlugin), "activeAtlas").GetValue(null);
            var finder = (DungeonFinder)AccessTools.Field(typeof(AscendantRealmsPlugin), "dungeonFinder").GetValue(atlas);
            var origin = SceneManager.GetActiveScene().name;
            var heroic = HeroicProgression.Connect(out string status);
            if (heroic == null || !heroic.EnsureProfile(player)) throw new InvalidOperationException(status);
            int originalTier = heroic.Difficulty;
            foreach (var wait in DungeonAuction.VerifyAuction(player, heroic, log)) yield return wait;
            var currentRun = AccessTools.Field(typeof(DungeonClear), "run");
            var chest = AccessTools.Field(typeof(DungeonClear), "chest");
            var boss = AccessTools.DeclaredMethod(typeof(DungeonClear), "Boss");
            var death = AccessTools.DeclaredMethod(typeof(Character), "DoDeath");
            var reset = AccessTools.DeclaredMethod(typeof(DungeonClear), "ResetArea");
            var key = AccessTools.DeclaredMethod(typeof(DungeonClear), "Key");
            var rewards = (List<(Item Item, int Quality)>)AccessTools.Field(typeof(DungeonClear), "Rewards").GetValue(null);
            foreach (var area in TravelZones.All.Where(area => area.Kind == TravelZones.Category.Raid))
            {
                int tier = area.Scene == "PlaneOfFernalla" ? 10 : 0;
                if (heroic.Difficulty != tier && !heroic.ChangeTier(player, tier))
                    throw new InvalidOperationException("Could not set the raid test tier.");
                if (!finder.TryEnter(player, area, out string error)) throw new InvalidOperationException(error);
                foreach (var wait in AscendantRealmsPlugin.WaitForTravelFixture(area.Scene)) yield return wait;
                player = GameData.PlayerStats;
                yield return new WaitForSecondsRealtime(4f);
                DungeonClear.Tick();
                var run = (DungeonClearRun)currentRun.GetValue(null);
                if (run == null || run.Bosses == 0 || run.Percent != 0)
                    throw new InvalidOperationException(area.Name + " did not start with a raid roster at 0%.");
                var roster = UnityEngine.Object.FindObjectsOfType<NPC>()
                    .Where(npc => npc.gameObject.scene.name == area.Scene && npc.GetComponent<Character>() is Character character
                        && character.Alive && character.MyStats != null && run.Contains((int)key.Invoke(null, new object[] { npc })))
                    .OrderByDescending(npc => (bool)boss.Invoke(null, new object[] { npc, area.Scene })).ToArray();
                long corpseGold = 0;
                foreach (var npc in roster)
                {
                    if (run.Complete) break;
                    var character = npc.GetComponent<Character>();
                    if (!character.Alive) continue;
                    character.LastHitBy = player.Myself;
                    character.MyStats.CurrentHP = 0;
                    death.Invoke(character, null);
                    corpseGold += npc.GetComponent<LootTable>().MyGold;
                }
                if (!run.Complete || run.Percent != 100 || !(chest.GetValue(null) is GameObject coffer)
                    || coffer == null || run.GoldRemaining != corpseGold / 2 || run.BossRerolls < run.Bosses)
                    throw new InvalidOperationException($"{area.Name} clear failed · {run.BossKills}/{run.Bosses} bosses · {run.ClearanceKills}/{run.TrashNeeded} trash · {run.GoldRemaining}/{corpseGold / 2} gold.");
                if (rewards.Count == 0) throw new InvalidOperationException(area.Name + " had no rerolled chest items.");
                log($"PASS {area.Name} T{tier} · {run.BossKills}/{run.Bosses} bosses, {run.ClearanceKills}/{run.TrashNeeded} trash, chest with {rewards.Count} items and {run.GoldRemaining:N0} gold.");
                GameData.PlayerControl.CurrentTarget = null;
                GameData.Autoattacking = false;
                foreach (var pause in WaitForSoloPeace()) yield return pause;
                if (area.Scene == "PlaneOfFernalla")
                {
                    var caster = player.Myself;
                    caster.transform.position = coffer.transform.position;
                    Physics.SyncTransforms();
                    var open = AccessTools.DeclaredMethod(typeof(DungeonClear), "Open");
                    var takeGold = AccessTools.DeclaredMethod(typeof(DungeonClear), "TakeGold");
                    var take = AccessTools.DeclaredMethod(typeof(DungeonClear), "Take");
                    int before = player.MyInv.Gold;
                    int beforeItems = rewards.Count;
                    if (!(bool)open.Invoke(null, null) || !(bool)takeGold.Invoke(null, null)
                        || player.MyInv.Gold - before != corpseGold / 2 || run.GoldRemaining != 0
                        || !(bool)take.Invoke(null, new object[] { 0 }) || rewards.Count != beforeItems - 1)
                        throw new InvalidOperationException("The Tier 10 raid chest failed to transfer its gold and item.");
                    log("PASS Claimed the exact half-gold amount and one rerolled item through the Tier 10 raid chest.");
                }
                int oldScene = SceneManager.GetActiveScene().handle;
                if (!(bool)reset.Invoke(null, null)) throw new InvalidOperationException(area.Name + " could not reset.");
                foreach (var wait in AscendantRealmsPlugin.WaitForTravelFixture(area.Scene)) yield return wait;
                player = GameData.PlayerStats;
                yield return new WaitForSecondsRealtime(4f);
                DungeonClear.Tick();
                var fresh = (DungeonClearRun)currentRun.GetValue(null);
                if (SceneManager.GetActiveScene().handle == oldScene || fresh == null || fresh.Percent != 0
                    || fresh.Bosses != run.Bosses || fresh.GoldRemaining != 0 || (GameObject)chest.GetValue(null) != null)
                    throw new InvalidOperationException(area.Name + " did not reset objectives and loot after reloading.");
                log($"PASS {area.Name} reset the raid and cleared the old chest.");
                if (!finder.TryReturn(player, out error)) throw new InvalidOperationException(error);
                foreach (var wait in AscendantRealmsPlugin.WaitForTravelFixture(origin)) yield return wait;
                player = GameData.PlayerStats;
            }
            if (heroic.Difficulty != originalTier) heroic.ChangeTier(player, originalTier);
        }
    }
}
#endif
