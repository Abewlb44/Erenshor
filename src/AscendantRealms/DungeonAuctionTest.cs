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
            Purchased.Clear(); Flush();
            if (HeroicRewards.SelectedTier != first) heroic.ChangeTier(player, first);
        }
    }
}
