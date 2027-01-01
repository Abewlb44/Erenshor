using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace AscendantRealms
{
    // loot=1 in the live test: the quality of real drops, their glow, elites' fused gear, one window for several corpses, and
    // pictures of the coloured descriptions.
    internal static class LootTest
    {
        private static bool Refuse(ref bool __result) => __result = false;

        internal static IEnumerable<object> Steps(string scene, int tier, Stats player, string home, Action<string> log, Action<bool, string> Check)
        {
            var bags = GameData.PlayerInv;
            var caster = player.Myself;
            var window = GameData.LootWindow;
            Champions.Paused = ZoneEvents.Paused = true;
            foreach (var bag in bags.StoredSlots.Where(one => one != null)) { bag.MyItem = bags.Empty; bag.Quantity = 1; }

            // --- Every roll is a real quality ---
            var tables = UnityEngine.Object.FindObjectsOfType<LootTable>().Where(loot => loot.ActualDrops != null && loot.GetComponent<NPC>() != null).ToArray();
            int paired = tables.Count(loot => loot.ActualDrops.Count == loot.ActualDropsQual.Count), odd = 0, drops = 0;
            var spread = new SortedDictionary<int, int>();
            foreach (var loot in tables)
                for (int turn = 0; turn < 20; turn++)
                {
                    AccessTools.Method(typeof(LootTable), "InitLootTable").Invoke(loot, null);
                    if (loot.ActualDrops.Count != loot.ActualDropsQual.Count) paired--;
                    for (int i = 0; i < loot.ActualDropsQual.Count; i++)
                    {
                        drops++;
                        int rank = EquipmentFusion.RankOf(loot.ActualDropsQual[i]);
                        if (rank < 0 || rank > 5) odd++;
                        spread.TryGetValue(rank, out int seen);
                        spread[rank] = seen + 1;
                    }
                }
            log($"{tables.Length} enemies, {drops} drops, ranks: " + string.Join(", ", spread.Select(pair => $"+{pair.Key} ×{pair.Value}")));
            Check(paired == tables.Length && odd == 0 && drops > 50, $"every rolled drop has a real quality ({odd} odd)");
            Check(spread[0] > drops * .9f, "and nearly all are ordinary");
            yield return null;

            // --- Elites ---
            var gear = GameData.ItemDB.ItemDB.First(item => item != null && EquipmentFusion.CanFuse(item) && item.WeaponDmg > 0 && !item.Unique);
            var second = GameData.ItemDB.ItemDB.First(item => item != null && EquipmentFusion.CanFuse(item) && item.AC > 0 && item != gear && !item.Unique);
            var bench = new GameObject("Loot test");
            bench.SetActive(false);
            var sample = bench.AddComponent<LootTable>();
            foreach (int at in new[] { 0, 1, 3, 5, 8, 10 })
                foreach (bool great in new[] { false, true })
                {
                    int fused = 0, top = 0, above = 0;
                    float sum = 0f;
                    const int rolls = 6000;
                    for (int i = 0; i < rolls; i++)
                    {
                        sample.ActualDrops = new List<Item> { gear };
                        sample.ActualDropsQual = new List<int> { 1 };
                        HeroicRewards.FuseEliteDrops(sample, great, at, () => UnityEngine.Random.value);
                        int rank = EquipmentFusion.RankOf(sample.ActualDropsQual[0]);
                        if (rank > 0) { fused++; sum += rank; }
                        top = Math.Max(top, rank);
                        if (rank > Math.Max(1, at)) above++;
                    }
                    float usual = Enumerable.Range(1, 8).Sum(rank => HeroicRewards.RankedDropChance(at, rank));
                    log($"  T{at} {(great ? "warlord" : "elite")}: {fused / (float)rolls:P0} fused (usual {usual:P0}), average +{sum / Math.Max(1, fused):0.0}, best +{top}");
                    Check(fused / (float)rolls > usual + .1f && top <= Math.Min(8, Math.Max(1, at + 1)) && above < rolls * .08f, $"T{at} {(great ? "warlord" : "elite")} drops are fused more often and stay within the tier");
                }
            UnityEngine.Object.Destroy(bench);

            // --- Real kills: the glow is what the corpse holds ---
            NPC[] Alive() => UnityEngine.Object.FindObjectsOfType<NPC>().Where(npc => npc.gameObject.scene.name == scene && DungeonClear.Combatant(npc) && !DungeonClear.Boss(npc, scene)
                && npc.GetComponent<LootTable>() != null && npc.GetComponent<Character>() is Character one && one.Alive && one.MyStats != null && one.MyStats.CurrentHP > 0)
                .OrderBy(npc => Vector3.Distance(npc.transform.position, caster.transform.position)).ToArray();
            void Kill(Character foe)
            {
                caster.Alive = true;
                player.CurrentHP = player.CurrentMaxHP;
                foe.Invulnerable = false;
                for (int hit = 0; hit < 6 && foe.Alive; hit++) foe.DamageMe(foe.MyStats.CurrentMaxHP * 50, true, GameData.DamageType.Physical, caster, false, false, 0);
            }
            var foes = Alive().Take(16).Select(npc => npc.GetComponent<Character>()).ToArray();
            void Bring(Character body, Vector3 offset)
            {
                foreach (var agent in body.GetComponentsInChildren<UnityEngine.AI.NavMeshAgent>()) agent.enabled = false;
                foreach (var solid in body.GetComponentsInChildren<Rigidbody>()) solid.isKinematic = true;
                body.transform.position = caster.transform.position + offset;
            }
            for (int i = 0; i < 6 && i < foes.Length; i++) Champions.Promote(foes[i], i < 4 ? Champions.Trait.Frenzied : Champions.Trait.Warlord | Champions.Trait.Frenzied);
            foreach (var foe in foes) foe.GetComponent<LootTable>().special = true;
            foreach (var foe in foes) { Kill(foe); yield return null; }
            yield return new WaitForSecondsRealtime(1.2f);
            int wrong = 0, glowing = 0, native = 0, eliteFused = 0;
            foreach (var foe in foes)
            {
                if (foe == null || foe.Alive) { wrong++; continue; }
                var loot = foe.GetComponent<LootTable>();
                int best = 0;
                for (int i = 0; i < loot.ActualDrops.Count; i++)
                {
                    best = Math.Max(best, FusionGameplay.BeamRarity(loot, loot.ActualDrops[i], loot.ActualDropsQual[i]));
                    if (Array.IndexOf(foes, foe) < 6 && EquipmentFusion.CanFuse(loot.ActualDrops[i]) && EquipmentFusion.RankOf(loot.ActualDropsQual[i]) > 0) eliteFused++;
                }
                var beam = UnityEngine.Object.FindObjectsOfType<RareLootBeam>().FirstOrDefault(one => one.Belongs(loot));
                if (best > 0) glowing++;
                if ((beam != null ? beam.Showing : 0) != best) { wrong++; log($"  {foe.name}: glow {(beam != null ? beam.Showing : 0)}, best drop {best}"); }
                native += foe.GetComponentsInChildren<Transform>().Count(child => child.name.StartsWith(GameData.GM.SpecialLootBeam.name, StringComparison.Ordinal));
            }
            Check(wrong == 0, $"{foes.Length} corpses: each glow matches its best drop ({glowing} glow, {wrong} wrong)");
            Check(native == 0, $"the game's own yellow beam never appears ({native})");
            log($"  fused pieces on the 6 elites: {eliteFused}");

            // --- One window ---
            var stack = GameData.ItemDB.ItemDB.First(item => item != null && item.Stackable && item.RequiredSlot == Item.SlotType.General && item.TeachSpell == null && !item.Unique);
            var near = foes.Where(foe => foe != null && !foe.Alive).Take(5).ToArray();
            for (int i = 0; i < near.Length; i++)
            {
                Bring(near[i], Quaternion.Euler(0, 72 * i, 0) * Vector3.forward * 2.5f);
                var loot = near[i].GetComponent<LootTable>();
                loot.qualUps.Clear();
                loot.ActualDrops = new List<Item> { stack, i % 2 == 0 ? gear : second, stack };
                loot.ActualDropsQual = new List<int> { 1, EquipmentFusion.StandardQuality(i + 1), 1 };
                loot.MyGold = 10 + i;
            }
            foreach (var foe in foes.Skip(5)) if (foe != null && !near.Contains(foe)) { var loot = foe.GetComponent<LootTable>(); loot.ActualDrops.Clear(); loot.ActualDropsQual.Clear(); loot.MyGold = 0; }
            Physics.SyncTransforms();
            GameData.Autoattacking = false;
            int gold = bags.Gold;
            near[2].GetComponent<LootTable>().LoadLootTable();
            for (int frame = 0; frame < 40 && window.WindowParent.activeSelf; frame++) yield return null;
            if (!window.WindowParent.activeSelf) log($"  closed: distance {(near[2] == null ? -1f : Vector3.Distance(near[2].transform.position, caster.transform.position)):0.0}, attacking {GameData.Autoattacking}, casting {caster.MySpells.isCasting()}, moving {GameData.PlayerControl.GetComponent<CharacterController>()?.velocity}, combat {GameData.InCombat}");
            int Shown() => window.LootSlots.Count(slot => slot.MyItem != null && slot.MyItem != bags.Empty);
            log($"  window: '{window.LootSource.text}', {Shown()} shown, {CombinedLoot.WaitingItems} waiting; gold +{bags.Gold - gold}; " + string.Join(", ", window.LootSlots.Select(slot => $"{slot.MyItem?.ItemName}/{slot.Quantity}")));
            Check(window.WindowParent.activeSelf && Shown() == 8 && CombinedLoot.WaitingItems == 7, "five corpses open as one window with 15 items");
            Check(bags.Gold - gold == 60, $"with all their gold ({bags.Gold - gold})");
            Check(near.Where((foe, i) => i != 2).All(foe => foe == null || foe.GetComponent<LootTable>().ActualDrops.Count == 0 && foe.GetComponent<LootTable>().MyGold == 0), "and nothing stays behind on the others");
            Check(window.LootSlots.Take(5).Select(slot => EquipmentFusion.RankOf(slot.Quantity)).SequenceEqual(new[] { 5, 4, 3, 2, 1 }), "fused gear keeps its rank and comes first");
            ScreenCapture.CaptureScreenshot(Path.Combine(home, "ascendant-loot-window.png"));
            yield return new WaitForSecondsRealtime(.6f);

            AccessTools.Method(typeof(ItemIcon), "LootItemFromSlot").Invoke(window.LootSlots[0], null);
            yield return new WaitForSecondsRealtime(.3f);
            int Held(Item item) => bags.StoredSlots.Where(slot => slot != null && slot.MyItem == item).Sum(slot => item.Stackable ? slot.Quantity : 1);
            Check(Shown() == 8 && CombinedLoot.WaitingItems == 6 && bags.StoredSlots.Any(slot => slot?.MyItem == gear && slot.Quantity == EquipmentFusion.StandardQuality(5)), "taking one item brings up the next, and it arrives at +5");
            window.CloseWindow();
            yield return new WaitForSecondsRealtime(.2f);
            var kept = near[2].GetComponent<LootTable>();
            Check(!window.WindowParent.activeSelf && kept.ActualDrops.Count == 14 && kept.ActualDropsQual.Count(quality => quality > 10) == 4, $"closing leaves the other 14 on that corpse ({kept.ActualDrops.Count})");
            kept.LoadLootTable();
            yield return new WaitForSecondsRealtime(.2f);
            Check(Shown() == 8 && CombinedLoot.WaitingItems == 6, "and they are still there when it is opened again");
            window.LootAll();
            yield return new WaitForSecondsRealtime(.3f);
            var ranks = bags.StoredSlots.Where(slot => slot != null && (slot.MyItem == gear || slot.MyItem == second)).Select(slot => EquipmentFusion.RankOf(slot.Quantity)).OrderBy(rank => rank).ToArray();
            Check(!window.WindowParent.activeSelf && Held(stack) == 10 && ranks.SequenceEqual(new[] { 1, 2, 3, 4, 5 }), $"Loot All takes everything at once ({Held(stack)} of 10, gear +{string.Join(" +", ranks)})");
            Check(kept.ActualDrops.All(item => item == null || item == bags.Empty), "and the corpse is empty");


            // Full bags: nothing is lost.
            foreach (var bag in bags.StoredSlots.Where(one => one != null)) { bag.MyItem = second; bag.Quantity = 1; }
            var fresh = foes.Skip(5).Where(foe => foe != null && !foe.Alive).Take(3).ToArray();
            foreach (var foe in fresh)
            {
                Bring(foe, 2f * Vector3.forward);
                var loot = foe.GetComponent<LootTable>();
                loot.qualUps.Clear();
                loot.ActualDrops = Enumerable.Repeat(gear, 5).ToList();
                loot.ActualDropsQual = Enumerable.Repeat(EquipmentFusion.StandardQuality(2), 5).ToList();
            }
            fresh[0].GetComponent<LootTable>().LoadLootTable();
            yield return new WaitForSecondsRealtime(.2f);
            int opened = Shown() + CombinedLoot.WaitingItems;
            // The mod's bags grow, so a full bag is acted out: every item is refused.
            var full = new Harmony("atlas.loot-test.full");
            foreach (var method in AccessTools.GetDeclaredMethods(typeof(Inventory)).Where(method => method.Name == "AddItemToInv"))
                full.Patch(method, prefix: new HarmonyMethod(typeof(LootTest), nameof(Refuse)));
            window.LootAll();
            full.UnpatchSelf();
            yield return new WaitForSecondsRealtime(.2f);
            int left = fresh.Sum(foe => foe == null ? 0 : foe.GetComponent<LootTable>().ActualDrops.Count(item => item != null && item != bags.Empty));
            log($"  full bags: {bags.StoredSlots.Count(slot => slot != null && slot.MyItem == gear)} in bags of {bags.StoredSlots.Count}, corpses {string.Join(", ", fresh.Select(foe => foe == null ? "gone" : foe.GetComponent<LootTable>().ActualDrops.Count.ToString()))}, waiting {CombinedLoot.WaitingItems}, open {window.WindowParent.activeSelf}");
            Check(opened == 15 && left == 15, $"with full bags all of it stays on the corpse ({left} of {opened})");
            foreach (var bag in bags.StoredSlots.Where(one => one != null)) { bag.MyItem = bags.Empty; bag.Quantity = 1; }

            // --- Broken down in the window ---
            var body = fresh[0].GetComponent<LootTable>();
            var breakable = DungeonLoot.SamplePieces(Math.Max(1, tier)).Where(item => Salvage.CanBreak(item) && Salvage.Ordinary(item, 1)).Distinct().Take(3).ToArray();
            foreach (var bag in bags.StoredSlots.Where(one => one != null && !one.TrashSlot)) { bag.MyItem = bags.Empty; bag.Quantity = 1; }
            body.qualUps.Clear();
            body.ActualDrops = new List<Item> { breakable[0], breakable[1], stack, second }.Concat(Enumerable.Repeat(breakable[2], 8)).Concat(new[] { stack }).ToList();
            body.ActualDropsQual = body.ActualDrops.Select((item, i) => i == 0 ? EquipmentFusion.StandardQuality(4) : 1).ToList();
            body.LoadLootTable();
            yield return new WaitForSecondsRealtime(.4f);
            int all = Shown() + CombinedLoot.WaitingItems;
            LootBreakdown.Tick(Enumerable.Range(0, 8).First(i => window.LootSlots[i].MyItem == stack || window.LootSlots[i].MyItem == second || !Salvage.CanBreak(window.LootSlots[i].MyItem) || i == 7));
            log($"  {all} items, {LootBreakdown.TickedCount} ticked");
            LootBreakdown.TickOrdinary();
            int ticked = LootBreakdown.TickedCount;
            Check(all == 13 && ticked == 9, $"Tick ordinary marks the 9 plain pieces, also those not shown yet, and not the +4 ({ticked})");
            yield return new WaitForSecondsRealtime(.3f);
            ScreenCapture.CaptureScreenshot(Path.Combine(home, "ascendant-loot-breakdown.png"));
            yield return new WaitForSecondsRealtime(.6f);
            Check(window.LootTitles.Take(8).All(title => !title.enableWordWrapping && !title.isTextTruncated && title.textInfo.lineCount == 1), "every name fits on its own line");
            var barRect = LootBreakdown.Bar();
            Check(barRect.width > 0f && LootBreakdown.Covers(new Vector2(barRect.center.x, Screen.height - barRect.center.y)), "the buttons are on the screen and clicks on them do not reach the game");
            var expect = Salvage.ByKind(Enumerable.Repeat((breakable[1], 1), 1).Concat(Enumerable.Repeat((breakable[2], 1), 8)));
            bool broke = LootBreakdown.BreakTicked(out string told);
            yield return new WaitForSecondsRealtime(.3f);
            Check(broke && expect.All(one => Salvage.Owned(bags, one.Kind) == one.Count), told);
            Check(Shown() + CombinedLoot.WaitingItems == 4 && window.WindowParent.activeSelf && window.LootSlots.Any(slot => slot.MyItem == breakable[0] && slot.Quantity == EquipmentFusion.StandardQuality(4)), "the other 4 items are still in the window, the +4 among them");
            Check(!LootBreakdown.BreakTicked(out _) && LootBreakdown.TickedCount == 0, "nothing stays ticked");
            LootBreakdown.Tick(Enumerable.Range(0, 8).First(i => window.LootSlots[i].MyItem == breakable[0]));
            Check(LootBreakdown.TickedCount == 1 && LootBreakdown.BreakTicked(out told) && Shown() == 3, "a single +4 can be ticked by hand: " + told);
            window.CloseWindow();
            yield return new WaitForSecondsRealtime(.2f);
            Check(body.ActualDrops.Count == 3 && LootBreakdown.Bar().width == 0f, $"what was broken down does not come back to the corpse ({body.ActualDrops.Count} left)");
            body.ActualDrops = new List<Item> { breakable[1] }; body.ActualDropsQual = new List<int> { 1 }; body.qualUps.Clear();
            body.LoadLootTable();
            yield return new WaitForSecondsRealtime(.3f);
            LootBreakdown.TickOrdinary();
            Check(LootBreakdown.BreakTicked(out _) && !window.WindowParent.activeSelf, "the window closes once it is empty");

            // --- Rarity colours ---
            var names = Enumerable.Range(1, 11).Select(RareLootBeam.NameFor).Distinct().ToArray();
            Check(names.SequenceEqual(new[] { "Uncommon", "Rare", "Epic", "Legendary", "Mythic", "Ascendant" }), "six rarities: " + string.Join(", ", names));
            Check(FusionGameplay.GlowRarity(null, gear, 1) == 0 && FusionGameplay.LootBeamRarity(gear, 1) == 0 && FusionGameplay.LootBeamRarity(stack, 1) == 0 && FusionGameplay.LootBeamRarity(stack, 14) == 0, "ordinary items never glow");

            // --- Coloured descriptions ---
            var pieces = DungeonLoot.SamplePieces(Math.Max(1, tier)).Concat(DungeonLoot.AllLevelPieces(scene)).Where(item => item != null).ToArray();
            int plain = 0, broken = 0;
            foreach (var piece in pieces)
            {
                string painted = TooltipColors.Paint(piece.Lore);
                if (System.Text.RegularExpressions.Regex.Replace(painted, "</?(color|b|i)[^>]*>", "") != piece.Lore) broken++;
                if (painted.Split(new[] { "<color=" }, StringSplitOptions.None).Length < 5) plain++;
            }
            Check(broken == 0 && plain == 0, $"{pieces.Length} descriptions are coloured without changing a word ({broken} changed, {plain} plain)");
            var info = GameData.ItemInfoWindow;
            var shots = new[] { pieces.First(item => item.WeaponDmg > 0 && (item.WeaponProcOnHit != null || item.WandEffect != null)), pieces.First(item => item.WornEffect != null),
                pieces.First(item => DungeonLoot.IsLevelId(item.Id)), GameData.ItemDB.GetItemByID(EquipmentEnchantments.AffixId(pieces.First(item => EquipmentEnchantments.Eligible(item) && item.WeaponDmg > 0).Id, EquipmentEnchantments.Kind.Vampiric, 5, EquipmentEnchantments.Primary.Strength, "")) };
            for (int i = 0; i < shots.Length; i++)
            {
                info.DisplayItem(shots[i], new Vector2(Screen.width * .45f, Screen.height * .85f), EquipmentFusion.StandardQuality(3), bags);
                yield return new WaitForSecondsRealtime(.4f);
                ScreenCapture.CaptureScreenshot(Path.Combine(home, $"ascendant-tooltip-{i}.png"));
                yield return new WaitForSecondsRealtime(.5f);
                info.CloseItemWindow();
                yield return null;
            }
        }
    }
}
