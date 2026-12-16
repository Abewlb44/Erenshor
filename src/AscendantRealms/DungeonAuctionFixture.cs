#if KRAKENGARD_FIXTURE
using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using TMPro;
using UnityEngine;

namespace AscendantRealms
{
    internal static partial class DungeonAuction
    {
        internal static IEnumerable<object> VerifyAuction(Stats player, HeroicProgression heroic, Action<string> log)
        {
            void Check(bool success, string message)
            {
                if (!success) throw new InvalidOperationException(message);
                log("PASS " + message);
            }
            var ui = UnityEngine.Object.FindObjectOfType<AuctionHouseUI>(true);
            Check(ui != null, "Found the native auction window.");
            ui.OpenAuctionHouse(player.Myself.transform.position);
            yield return new WaitForSecondsRealtime(1.5f);
            SyncProfile();
            float savedPlaytime = played;
            int savedCycle = cycle;
            var savedPurchases = Purchased.ToArray();
            try
            {
                foreach (int tier in new[] { 0, 1, 5, 10, 2 })
                {
                    if (heroic.Difficulty != tier && !heroic.ChangeTier(player, tier))
                        throw new InvalidOperationException("Cannot change auction test tier.");
                    AuctionHouse.GetItemList();
                    var listings = AuctionHouse.AllItems.Where(row => DungeonLoot.ItemTier(row.MyItem) > 0).ToArray();
                    Check(tier == 0 ? listings.Length == 0 : listings.Length == tier * 3
                            && listings.Max(row => DungeonLoot.ItemTier(row.MyItem)) == tier,
                        $"Active Tier {tier} listed {listings.Length} eligible dungeon items.");
                    if (tier == 1)
                    {
                        var listing = listings.First(row => !row.MyItem.RareItem);
                        var sellersGreed = listing.Seller.MyAvatar != null ? listing.Seller.MyAvatar.Greed : listing.Seller.Greed;
                        if (listing.Seller.MyAvatar != null || (sellersGreed != 1f && sellersGreed != 0f))
                            Check(Mathf.Approximately(listing.Greed, sellersGreed * 2.5f * Premium(1)),
                                "The native seller greed and 2.5× base price receive the Tier 1 premium.");
                        var row = Offers.Single(offer => offer.Row.itemID == listing.MyItem.Id);
                        var buyerSlot = new GameObject("Auction fixture row").AddComponent<AHItemSlot>();
                        try
                        {
                            buyerSlot.MyItem = listing.MyItem;
                            buyerSlot.SellerData = listing.Seller;
                            buyerSlot.Qual = listing.Qual;
                            buyerSlot.CostNumber = Mathf.RoundToInt(listing.MyItem.ItemValue * listing.Greed);
                            var activeSlot = AccessTools.Field(typeof(AuctionHouseUI), "ActiveSlot");
                            var oldSlot = activeSlot.GetValue(ui);
                            var inv = player.MyInv;
                            int previousGold = inv.Gold;
                            activeSlot.SetValue(ui, buyerSlot);
                            try
                            {
                                inv.Gold = Math.Max(previousGold, buyerSlot.CostNumber);
                                int before = inv.Gold;
                                AccessTools.DeclaredMethod(typeof(AuctionHouseUI), "BuyItem").Invoke(ui, null);
                                Check(inv.Gold == before - buyerSlot.CostNumber && Purchased.Contains(row.Row.itemID)
                                    && !row.Seller.ItemsForSale.Contains(row.Row),
                                    $"Bought {listing.MyItem.ItemName} for the displayed {buyerSlot.CostNumber} gold and removed its listing.");
                            }
                            finally
                            {
                                inv.Gold = previousGold;
                                activeSlot.SetValue(ui, oldSlot);
                            }
                        }
                        finally { UnityEngine.Object.Destroy(buyerSlot.gameObject); }
                        Purchased.Remove(row.Row.itemID);
                    }
                }
                var beforeRefresh = Offers.Select(offer => offer.Row.itemID).ToArray();
                played = RefreshSeconds - .1f;
                float deadline = Time.unscaledTime + 2f;
                while (cycle == savedCycle && Time.unscaledTime < deadline) yield return null;
                Check(cycle == savedCycle + 1 && played < 2f && !Offers.Select(offer => offer.Row.itemID).SequenceEqual(beforeRefresh),
                    "At two hours of accumulated gameplay, the live auction replaced the previous cycle’s stock.");
                var item = AuctionHouse.AllItems.First(row => DungeonLoot.ItemTier(row.MyItem) > 0);
                var slot = player.MyInv.EquipmentSlots.First();
                var oldItem = slot.MyItem;
                var previousListed = GameData.SlotToBeListed;
                try
                {
                    slot.MyItem = item.MyItem;
                    GameData.SlotToBeListed = slot;
                    AccessTools.DeclaredMethod(typeof(AuctionHouseUI), "OpenListItem").Invoke(ui, null);
                    var input = (TMP_InputField)AccessTools.Field(typeof(AuctionHouseUI), "ListPrice").GetValue(ui);
                    var suggested = SuggestedPrice(item.MyItem.ItemValue, GameData.GEcMngr.GetGEc());
                    Check(suggested > 0 && input.text == suggested.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        && suggested < 6L * item.MyItem.ItemValue && suggested < GameData.GEcMngr.GetGEc() / 80,
                        $"Native listing form suggested {suggested:N0} gold within both simulated buyer limits.");
                    AccessTools.DeclaredMethod(typeof(AuctionHouseUI), "CloseListItem").Invoke(ui, null);
                }
                finally
                {
                    slot.MyItem = oldItem;
                    GameData.SlotToBeListed = previousListed;
                }
            }
            finally
            {
                AccessTools.DeclaredMethod(typeof(AuctionHouseUI), "CloseWindow").Invoke(ui, null);
                ClearStock();
                played = savedPlaytime;
                cycle = savedCycle;
                Purchased.Clear();
                foreach (string item in savedPurchases) Purchased.Add(item);
                Flush();
            }
        }
    }
}
#endif
