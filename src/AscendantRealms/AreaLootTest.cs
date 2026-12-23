using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AscendantRealms
{
    // arealoot=1 in the live test: rewards come from what the area drops, and a contract against the clock locks the area reset.
    internal static class AreaLootTest
    {
        internal static IEnumerable<object> Steps(string scene, int tier, Stats player, string home, Action<string> log, Action<bool, string> Check)
        {
            Champions.Paused = ZoneEvents.Paused = true;
            float until = Time.realtimeSinceStartup + 25f;
            while ((DungeonContracts.OfferScene != scene || DungeonContracts.Available.Count == 0 || !AreaLoot.Items(scene).Any()) && Time.realtimeSinceStartup < until) yield return new WaitForSecondsRealtime(.25f);
            var drops = new HashSet<string>(DungeonClear.DropTables(SceneManager.GetActiveScene()).SelectMany(DungeonLoot.Sources).Select(item => item.Id));
            var kept = AreaLoot.Items(scene).ToArray();
            log($"{scene} drops {kept.Length} pieces: " + string.Join(", ", kept.Take(25).Select(item => $"{item.ItemName} L{item.ItemLevel}")));
            Check(kept.Length > 0 && drops.All(id => kept.Any(item => item.Id == id)), "the area's drops are known");
            bool table = DungeonLoot.HasTable(scene);
            var level = new HashSet<string>(DungeonLoot.AllLevelPieces(scene).Where(item => item != null).Select(item => item.Id));
            bool Here(Item item, int at)
            {
                if (item == null) return false;
                if (at < 1) return drops.Contains(item.Id) || level.Contains(item.Id);
                if (table) return DungeonLoot.IsDungeonGear(item) && !DungeonLoot.IsAreaId(item.Id) && DungeonLoot.ItemTier(item) == at && DungeonLoot.SceneOf(item) == scene;
                return DungeonLoot.AreaSource(item, out string from, out string source) && from == scene && drops.Contains(source) && DungeonLoot.ItemTier(item) == at;
            }

            // --- Rewards ------------------------------------------------------------------------------------------------------
            int now = DungeonContracts.ContractTier;
            var offers = DungeonContracts.Available.ToArray();
            foreach (var offer in offers) { var pay = DungeonContracts.Preview(offer, player); log($"  [{offer.Grade}] {DungeonContracts.Title(offer)} pays {DungeonContracts.RankedName(pay.Item, pay.Quality)}"); }
            var strange = offers.Where(offer => !Here(DungeonContracts.Preview(offer, player).Item, now)).Select(offer => DungeonContracts.Preview(offer, player).Item?.ItemName ?? "nothing").ToArray();
            Check(offers.Length > 0 && strange.Length == 0, $"all {offers.Length} offers pay what drops here " + string.Join(", ", strange));
            Check(offers.All(offer => DungeonContracts.Preview(offer, player).Item is Item item && (item.Classes == null || item.Classes.Count == 0 || item.Classes.Contains(player.CharacterClass))), "and all of it suits the class");
            if (table)
            {
                var run = DungeonRuns.RewardFor(scene, DungeonRuns.Kind.Timed, now, DungeonRuns.Medal.Gold, 3, player).Items;
                log("  a run pays " + string.Join(", ", run.Select(entry => DungeonContracts.RankedName(entry.Item, entry.Quality))));
                Check(run.Count > 0 && run.All(entry => Here(entry.Item, now)), "a dungeon run pays what drops here");
            }
            var many = AreaLoot.Pieces(scene, 3, now, player, player.Level, DungeonContracts.Grade.Elite, () => UnityEngine.Random.Range(1, 100000));
            Check(many.Count == 3 && many.Select(item => item.Id).Distinct().Count() == 3, "three different pieces: " + string.Join(", ", many.Select(item => item.ItemName)));
            var boss = WorldBoss.ItemsFor(1, scene, player.Level, player, now, 5);
            log("  a world boss pays " + string.Join(", ", boss.Take(3).Select(entry => entry.Item?.ItemName)));
            Check(Here(boss[0].Item, now), "a world boss pays what drops here");

            // --- Strength of the area's own tiered items --------------------------------------------------------------------
            float Worth(Item item) => item == null ? 0f : item.HP + item.Mana + 4 * item.AC + 10 * item.WeaponDmg + 10 * (item.Str + item.End + item.Dex + item.Agi + item.Int + item.Wis + item.Cha);
            if (!table)
            {
                string near = AreaRewards.From(scene, 1, player.Level);
                foreach (int at in new[] { 1, 5, 10 })
                {
                    float mine = 0f, theirs = 0f; int counted = 0; var said = new List<string>();
                    foreach (var slot in DungeonContracts.RewardSlots)
                    {
                        var piece = AreaLoot.Piece(scene, slot, at, player, 3, player.Level, DungeonContracts.Grade.Easy);
                        var other = DungeonLoot.ContractPiece(near, slot, at, player.CharacterClass, 3);
                        if (piece == null || other == null) continue;
                        mine += Worth(piece); theirs += Worth(other); counted++;
                        said.Add($"{piece.ItemName} {Worth(piece):0}/{Worth(other):0}");
                        var again = GameData.ItemDB.GetItemByID(piece.Id);
                        if (again == null || again.Id != piece.Id || !Here(piece, at)) Check(false, $"{piece.ItemName} can be saved and loaded");
                    }
                    log($"  Tier {at}, against {near}: {string.Join("; ", said)}");
                    Check(counted > 0 && mine / theirs > .5f && mine / theirs < 1.5f, $"Tier {at}: {counted} area pieces are worth {mine / Math.Max(1f, theirs):0.00} of a dungeon's");
                }
                if (now > 0)
                {
                    var sample = DungeonContracts.Preview(offers[0], player).Item;
                    log("  " + sample.Lore.Replace("\n", " | "));
                    Check(GameData.ItemDB.GetItemByID(EquipmentEnchantments.AffixId(sample.Id, EquipmentEnchantments.Kind.Learned, 3, EquipmentEnchantments.Primary.Strength, ""))?.Str >= sample.Str, "it can be enchanted");
                }
            }

            // --- The reset ----------------------------------------------------------------------------------------------------
            until = Time.realtimeSinceStartup + 20f;
            while (!DungeonClear.Ready(SceneManager.GetActiveScene()) && Time.realtimeSinceStartup < until) yield return null;
            var active = (List<DungeonContracts.Contract>)AccessTools.Field(typeof(DungeonContracts), "active").GetValue(null);
            var mineBefore = active.ToArray();
            active.Clear();
            void Kill() => AccessTools.Method(typeof(DungeonContracts), "Kill").Invoke(null, new object[] { scene, "Test", Math.Max(1, player.Level), false });
            foreach (var kind in new[] { DungeonContracts.Kind.Cull, DungeonContracts.Kind.Onslaught, DungeonContracts.Kind.Swift })
            {
                GameData.InCombat = false;
                var contract = new DungeonContracts.Contract { Id = 990000 + (int)kind, Kind = kind, Grade = DungeonContracts.Grade.Elite, Scene = scene, Needed = kind == DungeonContracts.Kind.Swift ? 1 : 40, Slot = Item.SlotType.Head, Tier = tier, Minutes = 12 };
                active.Add(contract);
                bool idle = DungeonClear.ResetLocked == null || kind == DungeonContracts.Kind.Swift;
                Kill();
                string locked = DungeonClear.ResetLocked;
                if (kind == DungeonContracts.Kind.Cull) { Check(idle && locked == null && DungeonClear.BeginRun(), "an ordinary contract leaves the reset alone"); active.Clear(); continue; }
                Check(idle && locked != null && !DungeonClear.BeginRun(), $"{kind}: the reset is locked once the clock runs: {locked}");
                yield return new WaitForSecondsRealtime(.5f);
                ScreenCapture.CaptureScreenshot(Path.Combine(home, $"ascendant-arealoot-{kind}.png"));
                yield return new WaitForSecondsRealtime(.5f);
                // Clear everything on the roster: at 100% the reset opens.
                var run = (DungeonClearRun)AccessTools.Field(typeof(DungeonClear), "run").GetValue(null);
                var bosses = ((HashSet<string>)AccessTools.Field(typeof(DungeonClearRun), "requiredBosses").GetValue(run)).ToArray();
                var roster = ((Dictionary<int, bool>)AccessTools.Field(typeof(DungeonClearRun), "roster").GetValue(run)).ToArray();
                int life = 0;
                foreach (var entry in roster.Where(entry => !entry.Value)) run.Kill(entry.Key, ++life, life, null);
                bool half = bosses.Length == 0 || DungeonClear.ResetLocked != null;
                foreach (string name in bosses) run.Kill(roster[0].Key, ++life, life, name);
                Check(half && run.Percent == 100 && DungeonClear.ResetLocked == null && DungeonClear.BeginRun(), $"{kind}: at 100% the area can be reset ({run.Percent}%)");
                yield return null;
                active.Clear();
                if (kind == DungeonContracts.Kind.Onslaught) { active.Add(contract); Kill(); bool again = DungeonClear.ResetLocked != null; DungeonContracts.Abandon(contract); Check(again && DungeonClear.ResetLocked == null, "abandoning the contract opens the reset"); active.Clear(); }
            }
            active.AddRange(mineBefore);
            Champions.Paused = ZoneEvents.Paused = false;

            // The board, with the area's own items on it.
            var plugin = UnityEngine.Object.FindObjectOfType<AscendantRealmsPlugin>();
            AccessTools.Field(typeof(AscendantRealmsPlugin), "contractsOpen").SetValue(plugin, true);
            yield return new WaitForSecondsRealtime(1f);
            ScreenCapture.CaptureScreenshot(Path.Combine(home, "ascendant-arealoot-board.png"));
            yield return new WaitForSecondsRealtime(.5f);
        }
    }
}
