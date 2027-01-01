using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using TMPro;
using UnityEngine;

namespace AscendantRealms
{
    // Part of impact=1: copies of any rank fill an item's next one, and gear can be ticked to break it down.
    internal static class FusionProgressTest
    {
        internal static IEnumerable<object> Steps(AscendantRealmsPlugin plugin, FusionPanel panel, string home, Item tiered, Action<string> log, Action<bool, string> Check)
        {
            var bags = GameData.PlayerInv;
            int Q(int rank) => EquipmentFusion.StandardQuality(rank);
            void Shot(string name) => ScreenCapture.CaptureScreenshot(Path.Combine(home, $"ascendant-progress-{name}.png"));
            bool Reads(int quality, int rank, int progress) => EquipmentFusion.RankOf(quality) == rank && FusionProgress.Of(quality) == progress;

            // --- The arithmetic ---
            Check(Enumerable.Range(0, 10).All(rank => FusionProgress.Needed(Q(rank)) == 1 << rank) && FusionProgress.Worth(Q(10)) == 1024 && FusionProgress.Needed(Q(10)) == 0, "each rank is worth twice the last: 2 copies at +1, 16 at +4, 1024 at +10");
            int eighth = FusionProgress.Add(Q(4), FusionProgress.Worth(Q(1)));
            Check(Reads(eighth, 4, 2) && FusionProgress.Percent(FusionProgress.Share(eighth)) == "12%", $"a +1 into a +4 makes {FusionProgress.Label(eighth)}");
            Check(Reads(FusionProgress.Add(Q(4), 16), 5, 0) && Reads(FusionProgress.Add(eighth, 16), 5, 2), "a +4 into a +4 makes a +5, and progress is kept");
            var random = new System.Random(7);
            bool kept = true;
            for (int round = 0; round < 4000; round++)
            {
                int start = FusionProgress.With(Q(random.Next(10)), 0), more = random.Next(1, 300);
                start = FusionProgress.Add(start, random.Next(0, FusionProgress.Needed(start)));
                int after = FusionProgress.Add(start, more);
                if (FusionProgress.Worth(after) != Math.Min(1024, FusionProgress.Worth(start) + more) || (after & 0xFF) != FusionProgress.Plain(after) || after <= 0) kept = false;
            }
            Check(kept, "no copy is ever lost, and the lowest byte is the plain rank that co-op sends");
            int ascended = FusionProgress.Add(EquipmentFusion.AscendedQuality, 3);
            Check(EquipmentFusion.RankLabel(ascended) == "+5 Ascended" && EquipmentFusion.RankLabel(FusionProgress.Add(ascended, 29)) == "+6 Ascended" && FusionProgress.Needed(EquipmentFusion.BlessedQuality) == 0, "Ascended items stay Ascended, Blessed ones are left alone");

            // --- Nothing else about the item changes ---
            var ranks = Enumerable.Range(0, 10).ToArray();
            bool same = ranks.All(rank => FusionProgress.Add(Q(rank), FusionProgress.Needed(Q(rank)) - 1) is int part && new Func<int, int>[] { q => tiered.CalcStat(40, q), q => tiered.CalcAC(40, q), q => tiered.CalcACHPMC(400, q), q => tiered.CalcRes(9, q), q => tiered.CalcResists(9, q), q => tiered.CalcDmg(30, q) }
                .All(stat => stat(part) == stat(Q(rank))) && FusionGameplay.LootBeamRarity(tiered, part) == FusionGameplay.LootBeamRarity(tiered, Q(rank)) && DungeonAuction.FusionPrice(tiered, part) == DungeonAuction.FusionPrice(tiered, Q(rank)));
            Check(same, "stats, colour and price stay those of the rank until the next one");
            Check(FusionProgress.ReadsForTest >= 30, $"the game reads the plain rank in {FusionProgress.ReadsForTest} places");

            // --- Merging ---
            var free = bags.StoredSlots.Where(slot => slot != null && !slot.TrashSlot && slot.MyItem == bags.Empty).Take(12).ToArray();
            void Put(ItemIcon slot, Item item, int quality) { slot.MyItem = item; slot.Quantity = quality; slot.UpdateSlotImage(); }
            void Clear() { foreach (var slot in free) Put(slot, bags.Empty, 1); }
            Clear();
            Put(free[0], tiered, Q(4)); Put(free[1], tiered, Q(1)); Put(free[2], tiered, Q(0));
            var plan = EquipmentFusion.Review(bags, free[0]);
            Check(plan != null && plan.Commit(bags) && Reads(free[0].Quantity, 4, 3) && free[1].MyItem == bags.Empty && free[2].MyItem == bags.Empty, $"+4 with a +1 and a +0: {FusionProgress.Label(free[0].Quantity)}");
            Check(plan != null && !plan.Commit(bags) && Reads(free[0].Quantity, 4, 3), "and cannot be merged twice");
            Put(free[1], tiered, Q(3)); Put(free[2], tiered, Q(4)); Put(free[3], tiered, Q(5)); Put(free[4], tiered, Q(2));
            Check(EquipmentFusion.Copies(bags, free[0]).Length == 3 && EquipmentFusion.Suggested(bags, free[0]).Length == 3, "a better copy in the bags is not offered up");
            panel.SelectTab(2);
            plugin.ShowFusionPageForTest(2);
            yield return new WaitForSecondsRealtime(1f);
            Shot("list");
            yield return new WaitForSecondsRealtime(.6f);
            panel.OpenMerge(bags, free[0]);
            yield return new WaitForSecondsRealtime(.6f);
            Shot("merge");
            yield return new WaitForSecondsRealtime(.6f);
            plugin.ShowFusionPageForTest(-1);
            plan = EquipmentFusion.Review(bags, free[0], new[] { free[1] });
            Check(plan != null && plan.Commit(bags) && Reads(free[0].Quantity, 4, 11) && free[2].MyItem == tiered && free[4].MyItem == tiered, "only the ticked copy is used");

            // --- Shards fill what is left ---
            int whole = Salvage.Cost(tiered, Q(4)), part5 = Salvage.Cost(tiered, free[0].Quantity);
            Check(part5 == Mathf.CeilToInt(whole * 5 / 16f) && Salvage.Worth(tiered, free[0].Quantity).Shards >= Salvage.Worth(tiered, Q(4)).Shards, $"the rest of the rank costs {part5} shards instead of {whole}");
            Salvage.Gain(bags, new[] { (Salvage.KindOf(tiered), part5) }, 0);
            Check(Salvage.Upgrade(bags, free[0], out string message) && Reads(free[0].Quantity, 5, 0) && Salvage.Owned(bags, Salvage.KindOf(tiered)) == 0, message);

            // --- Worn, and Merge All ---
            var worn = bags.EquipmentSlots.First(slot => slot.ThisSlotType == tiered.RequiredSlot || tiered.RequiredSlot == Item.SlotType.PrimaryOrSecondary && slot.ThisSlotType == Item.SlotType.Primary);
            var (wasItem, wasQuality) = (worn.MyItem, worn.Quantity);
            Clear();
            Put(worn, tiered, Q(2));
            Put(free[0], tiered, Q(5)); Put(free[1], tiered, Q(1)); Put(free[2], tiered, Q(0));
            Check(EquipmentFusion.Copies(bags, worn).Length == 3 && EquipmentFusion.Suggested(bags, worn).Length == 2, "a better copy can go into what you wear, but is not ticked by itself");
            Check(!EquipmentFusion.Suggested(bags, free[0]).Contains(worn), "what you wear is never ticked by itself");
            GameData.InCombat = false;
            var all = EquipmentFusion.ReviewAll(bags);
            log("  Merge All: " + string.Join("; ", all?.Results.Select(one => $"{one.Item.ItemName} {one.Results}, {one.Consumed} used") ?? new string[0]));
            Check(all != null && all.EquippedConsumed == 0 && all.Commit(bags) && Reads(worn.Quantity, 2, 3) && free[0].MyItem == tiered && free[0].Quantity == Q(5) && free[1].MyItem == bags.Empty && free[2].MyItem == bags.Empty, $"Merge All feeds the worn piece and leaves the better one: {FusionProgress.Label(worn.Quantity)}");
            bags.UpdatePlayerInventory();

            // --- Tooltip ---
            var window = GameData.ItemInfoWindow;
            window.CloseItemWindow();
            yield return null;
            window.DisplayItem(tiered, new Vector2(Screen.width * .4f, Screen.height * .7f), worn.Quantity, bags);
            yield return new WaitForSecondsRealtime(.6f);
            string title = ((TMP_Text)AccessTools.Field(typeof(ItemInfoWindow), "ItemName").GetValue(window)).text;
            string body = string.Join("\n", UnityEngine.Object.FindObjectsOfType<TMP_Text>().Select(text => System.Text.RegularExpressions.Regex.Replace(text.text ?? "", "<[^>]*>", "")));
            Shot("tooltip");
            yield return new WaitForSecondsRealtime(.6f);
            Check(title.Contains("+2") && !title.Contains("+1073") && body.Contains("75%") && body.Contains("3 of 4 copies"), $"the tooltip shows the rank and how far the next one is: {title}");
            window.CloseItemWindow();

            // --- Carried, sorted and saved ---
            int carried = FusionProgress.Add(Q(4), 5);
            Clear();
            Check(bags.AddItemToInv(tiered, carried) && bags.StoredSlots.Any(slot => slot != null && slot.MyItem == tiered && slot.Quantity == carried), "it keeps its progress when it changes hands");
            GameData.GM.SaveGameData(true);
            yield return new WaitForSecondsRealtime(.5f);
            var save = GameData.CurrentCharacterSlot;
            var numbers = save.GetType().GetFields().Select(field => field.GetValue(save)).SelectMany(value => value is IEnumerable list && !(value is string) ? list.Cast<object>() : new[] { value }).OfType<int>().ToList();
            Check(numbers.Contains(carried) && numbers.Contains(worn.Quantity), $"both pieces are saved with their progress ({numbers.Count} plain numbers in the save)");
            foreach (var slot in bags.StoredSlots.Where(slot => slot != null && slot.MyItem == tiered)) Put(slot, bags.Empty, 1);
            Put(worn, wasItem, wasQuality);
            bags.UpdatePlayerInventory();

            // --- Ticking on the Break down page ---
            var pieces = DungeonLoot.SamplePieces(Math.Max(1, DungeonLoot.ItemTier(tiered))).Where(Salvage.CanBreak).Distinct().Take(4).ToArray();
            for (int i = 0; i < pieces.Length; i++) Put(free[i], pieces[i], 1);
            plugin.ShowFusionPageForTest(4);
            panel.TickForTest(free.Take(3));
            yield return new WaitForSecondsRealtime(1f);
            Shot("ticks");
            yield return new WaitForSecondsRealtime(.6f);
            Check(panel.TickedForTest == 3, "three of four pieces are ticked");
            Put(free[2], pieces[3], 1);
            yield return new WaitForSecondsRealtime(.3f);
            Check(panel.TickedForTest == 2, "a piece that changed is no longer ticked");
            plugin.ShowFusionPageForTest(-1);
            Clear();
        }
    }
}
