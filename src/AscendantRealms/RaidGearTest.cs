using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AscendantRealms
{
    internal static partial class DungeonLoot
    {
        // raidgear=1, in a raid on a Heroic Tier: its health and damage for one player, what its bosses leave, and that this is
        // better than the best dungeon's.
        internal static IEnumerable<object> CheckRaidGear(string scene, int tier, Stats player, Action<string> log, Action<bool, string> check)
        {
            yield return new WaitForSecondsRealtime(4f);
            var active = SceneManager.GetActiveScene();
            var table = Array.Find(Tables, entry => entry.Scene == scene);
            var best = Array.Find(Tables, entry => entry.Scene == "DuskenPortal");
            check(table != null && table.Raid, $"{scene} has gear of its own");
            var foes = UnityEngine.Object.FindObjectsOfType<NPC>().Where(npc => npc.gameObject.scene == active && RaidScaling.Enemy(npc.GetComponent<Character>()) && npc.GetComponent<Stats>().CurrentMaxHP > 0).ToArray();
            var snapshot = foes.Select(npc => npc.GetComponents<MonoBehaviour>().FirstOrDefault(part => part != null && part.GetType().Name == "DifficultySnapshot")).First(part => part != null).GetType();
            var original = HarmonyLib.AccessTools.Field(snapshot, "OriginalBaseHP");
            foreach (var group in foes.GroupBy(DungeonClear.BossName))
            {
                var npc = group.First(); var stats = npc.GetComponent<Stats>(); var part = npc.GetComponent(snapshot);
                if (part == null) continue;
                float raw = (int)original.GetValue(part), now = stats.BaseHP / raw, share = RaidScaling.HealthShare(RaidScaling.RankOf(npc), 0);
                // 2.5 at Tier 1, 1.5 more a tier. The game puts its own share on an enemy as it appears; a tier written anew leaves it out.
                float expected = share * (tier < 1 ? 1f : 1f + 1.5f * tier), own = GameData.HPScale * GameData.ServerHPMod;
                if (Mathf.Abs(now / (expected * own) - 1f) < .02f) expected *= own;
                if (Champions.IsChampion(npc.GetComponent<Character>())) continue;
                if (raw < 10000f) { log($"  {group.Key}: {stats.CurrentMaxHP} health from {raw:0}, a stand-in"); continue; }
                check(Mathf.Abs(now / expected - 1f) < .02f, $"{group.Key} ({RaidScaling.RankOf(npc)}): {stats.CurrentMaxHP} health, {now:0.000} of {raw:0} (expected {expected:0.000})");
            }
            var common = foes.First(npc => RaidScaling.RankOf(npc) == RaidScaling.Rank.Common).GetComponent<Character>();
            check(Mathf.Approximately(RaidScaling.DamageFactor(common), RaidScaling.DamageShare(RaidScaling.Rank.Common, tier, 0)) && RaidScaling.DamageFactor(player.Myself) == 1f, "enemies hit for their share, the player in full");
            check(RaidScaling.HealthShare(RaidScaling.Rank.Common, 4) > RaidScaling.HealthShare(RaidScaling.Rank.Common, 0) && RaidScaling.HealthShare(RaidScaling.Rank.Common, 500) == 1f, "companions raise their health, never above the game's own");
            check(HarmonyLib.Harmony.GetPatchInfo(HarmonyLib.AccessTools.DeclaredMethod(typeof(ZenithNadirScript), "BalanceLife"))?.Transpilers.Count > 0, "Zenith and Nadir's shared life is fitted");
            var twins = Resources.FindObjectsOfTypeAll<ZenithNadirScript>().FirstOrDefault(script => script.gameObject.scene == active);
            if (twins != null) { int gap = RaidScaling.BalanceGap(twins), life = twins.Zenith?.MyStats?.CurrentMaxHP ?? 0; check(gap >= 100000 && gap >= life / 4, $"Zenith and Nadir may drift {gap} apart, of {life}"); }
            check(!DungeonClear.IsRaid(DungeonContracts.BestDungeon(player)) && !DungeonClear.IsRaid(DungeonContracts.BestDungeon(45)), "contracts elsewhere never pay raid gear");
            foreach (var other in TravelZones.All.Where(area => !DungeonClear.IsRaid(area.Scene))) if (AreaRewards.Around(other.Scene).Any(DungeonClear.IsRaid)) check(false, $"{other.Scene} pays a raid's gear");

            var owners = Resources.FindObjectsOfTypeAll<NPC>().Where(npc => DungeonClear.RaidBossNames(scene).Contains(DungeonClear.BossName(npc)) && npc.GetComponent<LootTable>() != null)
                .GroupBy(DungeonClear.BossName).Select(group => group.OrderByDescending(npc => npc.gameObject.scene == active).First()).ToArray();
            foreach (var npc in owners)
            {
                string name = DungeonClear.BossName(npc);
                // One that waits outside the scene is brought in, switched off, for as long as the check takes.
                NPC here = npc;
                if (npc.gameObject.scene != active)
                {
                    var holder = new GameObject("holder"); holder.SetActive(false);
                    here = UnityEngine.Object.Instantiate(npc.gameObject, holder.transform).GetComponent<NPC>();
                }
                var loot = here.GetComponent<LootTable>(); var (drops, quality) = (loot.ActualDrops, loot.ActualDropsQual);
                int needed = name == RaidVows.LastBoss(scene) ? LastBossPieces : RaidPieces, fewest = int.MaxValue; bool ordinary = false, wrong = false;
                foreach (bool full in new[] { false, true })
                    for (int turn = 0; turn < 15; turn++)
                    {
                        var native = full ? Sources(loot).Take(3).ToList() : new List<Item>();
                        loot.ActualDrops = native; loot.ActualDropsQual = native.Select(_ => 1).ToList();
                        ReplaceRolledGear(loot, tier);
                        fewest = Math.Min(fewest, loot.ActualDrops.Count(item => ItemTier(item) == Math.Max(tier, 1)));
                        ordinary |= loot.ActualDrops.Any(item => VanillaGear(item)); wrong |= loot.ActualDrops.Count != loot.ActualDropsQual.Count;
                    }
                check(tier < 1 || fewest >= needed && !ordinary && !wrong, $"{name} always leaves {needed} or more raid pieces ({fewest}), and no ordinary gear on a Heroic Tier");
                (loot.ActualDrops, loot.ActualDropsQual) = (drops, quality);
                if (here != npc) UnityEngine.Object.Destroy(here.transform.parent.gameObject);
            }
            int at = Math.Max(1, tier), better = 0, all = 0;
            foreach (int family in Enumerable.Range(0, GroupBosses))
                foreach (int entry in Enumerable.Range(0, Bases.Length))
                {
                    var raid = Drop(table, family, at, entry); var dungeon = Drop(best, family, at, entry);
                    if (raid == null || dungeon == null || BaseIndex(table, family, at, entry) != BaseIndex(best, family, at, entry)) continue;
                    all++;
                    // An affix can be part of an item's own HP or AC, so the sum decides.
                    float Worth(Item item) => item.HP + 10f * item.AC + 20f * item.WeaponDmg + 5f * (item.Str + item.End + item.Dex + item.Agi + item.Int + item.Wis + item.Cha);
                    if (Worth(raid) > Worth(dungeon) * 1.08f && raid.WeaponDmg >= dungeon.WeaponDmg) better++; else log($"  weaker: {raid.ItemName} {Worth(raid):0} against {dungeon.ItemName} {Worth(dungeon):0}");
                }
            check(all > 60 && better >= all * .95f, $"raid pieces are better than the best dungeon's ({better} of {all})");
            foreach (var slot in new[] { Item.SlotType.Primary, Item.SlotType.Chest, Item.SlotType.Ring })
            {
                var piece = AreaLoot.Piece(scene, slot, at, player, 5, player.Level, DungeonContracts.Grade.Impossible);
                check(piece != null && SceneOf(piece) == scene && GameData.ItemDB.GetItemByID(piece.Id) == piece, $"the raid pays its own gear: {piece?.ItemName}, item level {piece?.ItemLevel}");
            }
        }
    }
}
