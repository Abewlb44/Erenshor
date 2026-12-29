using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace AscendantRealms
{
    // auction=1, in a town: what the auction house sells on several chosen tiers, and buying one piece.
    internal static partial class DungeonAuction
    {
        // The character's own listings: far more than the game's 18, on pages.
        private static IEnumerable<object> ListingSteps(AuctionHouseUI ui, Stats player, string home, Action<string> log, Action<bool, string> Check)
        {
            void Call(string name) => AccessTools.DeclaredMethod(typeof(AuctionHouseUI), name).Invoke(ui, null);
            var inventory = player.MyInv;
            ui.OpenPlayerListing();
            yield return new WaitForSecondsRealtime(.5f);
            var mine = ui.CurrentSellerData;
            Check(mine != null && mine.SellerName == player.MyName, "the character's own listings open");
            var before = mine.ItemsForSale.ToList();
            mine.ItemsForSale.Clear();
            var goods = GameData.ItemDB.ItemDB.Where(item => item != null && item.RequiredSlot != Item.SlotType.General && item.RequiredSlot != Item.SlotType.Aura && item.ItemValue > 0 && item.ItemLevel > 0 && !item.NoTradeNoDestroy && !item.Stackable)
                .GroupBy(item => item.Id).Select(group => group.First()).Take(60).ToArray();
            var bag = inventory.StoredSlots.First(slot => slot != null && !slot.TrashSlot && !slot.VendorSlot);
            var (kept, keptCount) = (bag.MyItem, bag.Quantity);
            int size = AuctionPages.PageSize, wrong = 0;
            log($"  the window has {ui.Slots.Count} slots, a page shows {size}");
            for (int i = 0; i < goods.Length; i++)
            {
                bag.MyItem = goods[i]; bag.Quantity = 1;
                GameData.SlotToBeListed = bag;
                ui.OpenListItem();
                ui.ListPrice.text = (1000 + i).ToString();
                ui.CommitItem();
                if (mine.ItemsForSale.Count != i + 1 || bag.MyItem != inventory.Empty || AuctionPages.Page != i / size) wrong++;
            }
            Check(goods.Length == 60 && wrong == 0 && mine.ItemsForSale.Count == 60, $"{mine.ItemsForSale.Count} items listed, {wrong} went wrong");
            string file = Path.Combine(Application.persistentDataPath, "ESSaveData", mine.SellerName + "-PAHD");
            var stored = System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(file), "\"itemPrice\"\\s*:\\s*(\\d+)").Cast<System.Text.RegularExpressions.Match>().Select(match => int.Parse(match.Groups[1].Value)).ToArray();
            Check(stored.SequenceEqual(Enumerable.Range(1000, 60)), $"all are in the save file ({stored.Length})");
            var seen = new List<int>();
            for (int page = 0; page < AuctionPages.Pages; page++)
            {
                AuctionPages.Turn(page);
                seen.AddRange(ui.Slots.Where(slot => slot.MyItem != inventory.Empty).Select(slot => slot.GetComponent<PriceOverride>().Price));
            }
            Check(AuctionPages.Pages == AuctionPages.PagesFor(60, size) && seen.SequenceEqual(Enumerable.Range(1000, 60)), $"{AuctionPages.Pages} pages show each once");
            AuctionPages.Turn(1);
            yield return new WaitForSecondsRealtime(.6f);
            log($"  page buttons at {AuctionPages.Bar()} of {Screen.width} x {Screen.height}");
            Check(AuctionPages.Bar().width > 0f, "the page buttons show");
            ScreenCapture.CaptureScreenshot(Path.Combine(home, "ascendant-auction-pages.png"));
            yield return new WaitForSecondsRealtime(1f);
            // Take one back from the second page, by clicking it.
            int Held(Item item) => inventory.StoredSlots.Count(slot => slot != null && slot.MyItem != null && slot.MyItem.Id == item.Id);
            var chosen = goods[size + 2];
            int held = Held(chosen);
            GameData.ActivateSlotForAuction(ui.Slots[2]);
            AuctionPages.Turn(2);
            Check(GameData.SlotActiveForAuction == null, "turning the page lets go of the chosen item");
            AuctionPages.Turn(1);
            GameData.ActivateSlotForAuction(ui.Slots[2]);
            ui.DelistItem();
            Check(mine.ItemsForSale.Count == 59 && mine.ItemsForSale.All(row => row.itemPrice != 1000 + size + 2) && Held(chosen) == held + 1 && AuctionPages.Page == 1, $"{chosen.ItemName} came back from the second page");
            if (inventory.StoredSlots.LastOrDefault(slot => slot != null && slot.MyItem != null && slot.MyItem.Id == chosen.Id) is ItemIcon back) { back.MyItem = inventory.Empty; back.UpdateSlotImage(); }
            // Emptying the last page goes back to the one before it.
            AuctionPages.Turn(99);
            int last = AuctionPages.Page;
            mine.ItemsForSale.RemoveRange(last * size, mine.ItemsForSale.Count - last * size);
            Call("UpdatePlayerSlots");
            Check(last > 0 && AuctionPages.Page == last - 1 && ui.Slots[0].MyItem != inventory.Empty, "an emptied last page shows the one before");
            mine.ItemsForSale.RemoveRange(5, mine.ItemsForSale.Count - 5);
            Call("UpdatePlayerSlots");
            Check(AuctionPages.Bar().width == 0f && ui.Slots.Count(slot => slot.MyItem != inventory.Empty) == 5, "few listings need no page buttons");
            mine.ItemsForSale.Clear();
            mine.ItemsForSale.AddRange(before);
            bag.MyItem = kept; bag.Quantity = keptCount; bag.UpdateSlotImage();
            GameData.SlotToBeListed = null; GameData.SlotActiveForAuction = null;
            Call("UpdatePlayerSlots");
            AuctionHouse.SavePlayerAHData(mine);
        }

        internal static IEnumerable<object> Steps(Stats player, string home, Action<string> log, Action<bool, string> Check)
        {
            yield return new WaitForSecondsRealtime(4f);
            TierLadder.Set(10);
            var heroic = HeroicProgression.Connect(out _);
            var ui = UnityEngine.Object.FindObjectOfType<AuctionHouseUI>(true);
            Check(heroic != null && ui != null, "the auction window is there");
            int first = HeroicRewards.SelectedTier;
            Purchased.Clear();
            ui.OpenAuctionHouse(player.Myself.transform.position);
            yield return new WaitForSecondsRealtime(1f);
            foreach (int tier in new[] { 0, 1, 3, 5, 10, 3 })
            {
                if (HeroicRewards.SelectedTier != tier) heroic.ChangeTier(player, tier);
                yield return new WaitForSecondsRealtime(.3f);
                AuctionHouse.GetItemList();
                var rows = AuctionHouse.AllItems.Where(row => DungeonLoot.ItemTier(row.MyItem) > 0 && Offers.Any(offer => offer.Row.itemID == row.MyItem.Id)).ToArray();
                int here = rows.Count(row => DungeonLoot.ItemTier(row.MyItem) == tier), below = rows.Count(row => DungeonLoot.ItemTier(row.MyItem) == tier - 1);
                log($"  chosen {HeroicRewards.SelectedTier}, this town reads {HeroicRewards.ActiveTier}: {here} pieces of Tier {tier}, {below} of the one below, {AuctionHouse.AllItems.Count} rows in all");
                if (tier == 0) { Check(rows.Length == 0, "Normal sells no tiered gear"); continue; }
                Check(HeroicRewards.SelectedTier == tier && here == OfTier && below == (tier > 1 ? OfTierBelow : 0) && rows.Length == here + below, $"Tier {tier}: {here} and {below} pieces");
                Check(rows.All(row => row.MyItem.Classes == null || row.MyItem.Classes.Count == 0 || row.MyItem.Classes.Contains(player.CharacterClass)), $"a {player.CharacterClass.ClassName} can wear all of them");
                Check(rows.Where(row => DungeonLoot.ItemTier(row.MyItem) == tier).Select(row => row.MyItem.RequiredSlot).Distinct().Count() >= 7, "for many slots");
                int Asked(AHItemData row) => Mathf.RoundToInt(row.MyItem.ItemValue * row.Greed);
                var plain = rows.Where(row => !row.MyItem.RareItem).ToArray(); var boss = rows.Where(row => row.MyItem.RareItem).ToArray();
                log($"  Tier {tier} prices: {plain.Length} ordinary {(plain.Length > 0 ? $"{plain.Min(Asked):N0} to {plain.Max(Asked):N0}" : "")}, {boss.Length} from bosses {(boss.Length > 0 ? $"{boss.Min(Asked):N0} to {boss.Max(Asked):N0}" : "")}; {rows.Count(row => WorthMore(row.MyItem, DungeonLoot.ItemTier(row.MyItem)))} priced by their vendor value");
                Check(rows.All(row => Math.Abs(Asked(row) - AskingPrice(row.MyItem, DungeonLoot.ItemTier(row.MyItem))) <= 1), "each asks the price of its tier and slot");
                Check(rows.All(row => Asked(row) > row.MyItem.ItemValue * VendorShare * 1.1f), "and more than a vendor pays for it");
                Check(rows.All(row => Asked(row) >= (8000 + 4000 * (tier - 1)) * .7f), "none is nearly free");
                foreach (var row in rows.Take(tier == 3 ? 14 : 4)) log($"    {row.MyItem.ItemName} ({row.MyItem.RequiredSlot}), {Mathf.RoundToInt(row.MyItem.ItemValue * row.Greed):N0} gold");
            }
            // The same two pieces at every fusion level: a vanilla one from another seller, and one of the tiered stock.
            var home1 = Offers.First(offer => offer.Tier == 3 && offer.Published);
            var tiered = GameData.ItemDB.GetItemByID(home1.Row.itemID);
            var plainRow = AuctionHouse.AllItems.First(row => row.Qual == 1 && row.MyItem.ItemValue > 1000 && DungeonLoot.ItemTier(row.MyItem) == 0 && EquipmentFusion.CanFuse(row.MyItem)
                && AuctionHouse.AllData.Any(one => one.SellerName == row.Seller.SimName && !one.isPlayer));
            var seller = AuctionHouse.AllData.First(one => one.SellerName == plainRow.Seller.SimName);
            foreach (int quality in new[] { EquipmentFusion.BlessedQuality, EquipmentFusion.AscendedQuality })
                Check(Mathf.Approximately(FusionPrice(tiered, quality), FusionPrice(tiered, EquipmentFusion.StandardQuality(EquipmentFusion.RankOf(quality)))), $"{EquipmentFusion.RankLabel(quality)} asks what its level says");
            foreach (var item in new[] { plainRow.MyItem, tiered })
            {
                var keeper = item == tiered ? home1.Seller : seller;
                float greed = 0f;
                var asked = new List<int>();
                foreach (int rank in new[] { 0, 1, 2, 3, 4, 5, 10 })
                {
                    int quality = EquipmentFusion.StandardQuality(rank);
                    var row = item == tiered ? home1.Row : new AHItemSaveData(item.Id, quality, item.ItemValue);
                    int was = row.itemQual;
                    row.itemQual = quality;
                    if (item != tiered) keeper.ItemsForSale.Insert(0, row);
                    var tracked = GameData.SimMngr.FindSimplayerByName(keeper.SellerName);
                    float usual = tracked.Greed, oldAvatar = tracked.MyAvatar != null ? tracked.MyAvatar.Greed : 0f;
                    // Some sellers ask something else each time: one price for all of them here.
                    tracked.Greed = 1.5f; if (tracked.MyAvatar != null) tracked.MyAvatar.Greed = 1.5f;
                    AuctionHouse.GetItemList();
                    var found = AuctionHouse.AllItems.First(one => one.MyItem.Id == item.Id && one.Qual == quality && one.Seller.SimName == keeper.SellerName);
                    asked.Add(Mathf.RoundToInt(item.ItemValue * found.Greed));
                    if (rank == 0) greed = found.Greed;
                    else Check(Mathf.Abs(found.Greed / greed / Mathf.Pow(1.5f, rank) - 1f) < .01f, $"{item.ItemName} +{rank}: {asked.Last():N0} gold");
                    tracked.Greed = usual; if (tracked.MyAvatar != null) tracked.MyAvatar.Greed = oldAvatar;
                    if (item != tiered) keeper.ItemsForSale.Remove(row);
                    row.itemQual = was;
                }
                log($"  {item.ItemName}, +0 +1 +2 +3 +4 +5 +10: {string.Join(", ", asked.Select(one => one.ToString("N0")))}");
            }
            AuctionHouse.GetItemList();
            log($"  fused pieces of other sellers now: {string.Join("; ", AuctionHouse.AllItems.Where(row => row.Qual > 1 && EquipmentFusion.CanFuse(row.MyItem)).Take(8).Select(row => $"{row.MyItem.ItemName} +{EquipmentFusion.RankOf(row.Qual)} {Mathf.RoundToInt(row.MyItem.ItemValue * row.Greed):N0}"))}");
            // Buy one, change the tier and back: it stays sold.
            var offer1 = Offers.First(offer => offer.Tier == 3 && offer.Published);
            var listing = AuctionHouse.AllItems.First(row => row.MyItem.Id == offer1.Row.itemID);
            var slot = new GameObject("Auction test row").AddComponent<AHItemSlot>();
            slot.MyItem = listing.MyItem; slot.SellerData = listing.Seller; slot.Qual = listing.Qual;
            slot.CostNumber = Mathf.RoundToInt(listing.MyItem.ItemValue * listing.Greed);
            var active = AccessTools.Field(typeof(AuctionHouseUI), "ActiveSlot");
            var old = active.GetValue(ui);
            var inventory = player.MyInv;
            int gold = inventory.Gold;
            int Held() => inventory.StoredSlots.Count(one => one != null && one.MyItem != null && one.MyItem.Id == listing.MyItem.Id);
            int held = Held();
            active.SetValue(ui, slot);
            inventory.Gold = slot.CostNumber + 5;
            AccessTools.DeclaredMethod(typeof(AuctionHouseUI), "BuyItem").Invoke(ui, null);
            Check(inventory.Gold == 5 && Held() == held + 1, $"bought {listing.MyItem.ItemName} for {slot.CostNumber:N0} gold");
            active.SetValue(ui, old);
            inventory.Gold = gold;
            UnityEngine.Object.Destroy(slot.gameObject);
            heroic.ChangeTier(player, 5); yield return null; AuctionHouse.GetItemList();
            heroic.ChangeTier(player, 3); yield return null; AuctionHouse.GetItemList();
            Check(!AuctionHouse.AllItems.Any(row => row.MyItem.Id == listing.MyItem.Id && Offers.Any(offer => offer.Row.itemID == row.MyItem.Id && offer.Published)), "it stays sold");
            AccessTools.DeclaredMethod(typeof(AuctionHouseUI), "UpdateSellerMerch").Invoke(ui, null);
            yield return new WaitForSecondsRealtime(.6f);
            ScreenCapture.CaptureScreenshot(Path.Combine(home, "ascendant-auction.png"));
            yield return new WaitForSecondsRealtime(1f);
            foreach (var step in ListingSteps(ui, player, home, log, Check)) yield return step;
            Purchased.Clear(); Flush();
            if (HeroicRewards.SelectedTier != first) heroic.ChangeTier(player, first);
        }
    }
}
