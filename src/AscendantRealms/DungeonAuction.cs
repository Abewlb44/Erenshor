using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection.Emit;
using HarmonyLib;
using TMPro;
using UnityEngine;

namespace AscendantRealms
{
    internal static partial class DungeonAuction
    {
        internal const float RefreshSeconds = 7200f;
        private sealed class Offer
        {
            internal readonly AuctionHouseSave Seller;
            internal readonly AHItemSaveData Row;
            internal readonly int Tier;
            internal bool Published;
            internal Offer(AuctionHouseSave seller, Item item, int tier)
            {
                Seller = seller;
                Row = new AHItemSaveData(item.Id, 1, item.ItemValue);
                Tier = tier;
            }
        }

        private static readonly List<Offer> Offers = new List<Offer>();
        private static readonly HashSet<string> Purchased = new HashSet<string>(StringComparer.Ordinal);
        private static string profile;
        private static int cycle, stockTier, shownTier = -1;
        private static float played, pendingSave;
        private static Offer buying;

        internal static void Install(Harmony harmony)
        {
            HarmonyMethod Hook(string name) => new HarmonyMethod(typeof(DungeonAuction), name);
            harmony.Patch(AccessTools.DeclaredMethod(typeof(AuctionHouse), "GetItemList"),
                prefix: Hook(nameof(PrepareListings)), transpiler: Hook(nameof(PriceListings)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(AuctionHouse), "ChangeFilters"),
                prefix: Hook(nameof(FilterTier)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(AuctionHouse), "SaveAHData", new[] { typeof(AuctionHouseSave) }),
                prefix: Hook(nameof(ExcludeTemporaryStock)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(AuctionHouseUI), "BuyItem"),
                prefix: Hook(nameof(BeforePurchase)), finalizer: Hook(nameof(AfterPurchase)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(AuctionHouseUI), "OpenListItem"),
                postfix: Hook(nameof(SuggestListingPrice)));
        }

        internal static void Tick()
        {
            if (GameData.InCharSelect || GameData.Zoning || GameData.PlayerStats?.Myself == null || Time.timeScale <= 0f) return;
            SyncProfile();
            if (profile == null) return;
            float delta = Time.unscaledDeltaTime;
            played += delta;
            pendingSave += delta;
            bool refreshed = played >= RefreshSeconds;
            if (refreshed)
            {
                played -= RefreshSeconds;
                cycle++;
                ClearStock();
                Purchased.Clear();
            }
            if (refreshed || pendingSave >= 60f) Flush();
            if (GameData.AuctionWindowOpen && (refreshed || shownTier != HeroicRewards.ActiveTier))
            {
                var ui = UnityEngine.Object.FindObjectOfType<AuctionHouseUI>();
                if (ui == null) return;
                AccessTools.DeclaredMethod(typeof(AuctionHouseUI), "ClearSelection").Invoke(ui, null);
                AuctionHouse.GetItemList();
                AccessTools.DeclaredMethod(typeof(AuctionHouseUI), "UpdateSellerMerch").Invoke(ui, null);
            }
        }

        internal static void Flush()
        {
            if (profile == null) return;
            PlayerPrefs.SetFloat(profile + ".played", played);
            PlayerPrefs.SetInt(profile + ".cycle", cycle);
            PlayerPrefs.SetString(profile + ".purchased", string.Join("|", Purchased));
            PlayerPrefs.Save();
            pendingSave = 0f;
        }

        private static void SyncProfile()
        {
            var player = GameData.PlayerStats;
            if (player == null || string.IsNullOrEmpty(player.MyName)) return;
            string key = "AscendantRealms.DungeonAuction." + player.MyName;
            if (profile == key) return;
            Flush();
            ClearStock();
            profile = key;
            played = Mathf.Clamp(PlayerPrefs.GetFloat(key + ".played"), 0f, RefreshSeconds);
            cycle = PlayerPrefs.GetInt(key + ".cycle");
            Purchased.Clear();
            foreach (string id in PlayerPrefs.GetString(key + ".purchased").Split('|'))
                if (id.Length > 0) Purchased.Add(id);
        }

        private static void ClearStock()
        {
            foreach (var offer in Offers) offer.Seller.ItemsForSale?.Remove(offer.Row);
            Offers.Clear();
            stockTier = 0;
            shownTier = -1;
        }

        private static void PrepareListings()
        {
            if (GameData.InCharSelect || GameData.PlayerStats == null || AuctionHouse.AllData == null || GameData.ItemDB == null) return;
            SyncProfile();
            if (profile == null) return;
            RememberSale();
            int tier = HeroicRewards.ActiveTier;
            if (Offers.Any(offer => !AuctionHouse.AllData.Contains(offer.Seller))) ClearStock();
            shownTier = tier;
            bool removed = false;
            if (stockTier < tier)
            {
                var sellers = AuctionHouse.AllData.Where(seller => seller != null && !seller.isPlayer
                    && seller.ItemsForSale != null && GameData.SimMngr?.FindSimplayerByName(seller.SellerName) != null)
                    .OrderBy(seller => seller.SellerName, StringComparer.Ordinal).ToArray();
                if (sellers.Length > 0)
                {
                    for (int level = stockTier + 1; level <= tier; level++)
                    {
                        int seed = unchecked(cycle * 7919 + level * 3571);
                        foreach (char character in profile) seed = unchecked(seed * 31 + character);
                        var random = new System.Random(seed);
                        foreach (var item in DungeonLoot.AuctionStock(level, random))
                            Offers.Add(new Offer(sellers[random.Next(sellers.Length)], item, level));
                    }
                    stockTier = tier;
                }
            }
            foreach (var offer in Offers)
            {
                var rows = offer.Seller.ItemsForSale;
                if (rows == null) continue;
                if (offer.Published && !rows.Contains(offer.Row))
                    removed |= Purchased.Add(offer.Row.itemID);
                if (offer.Tier > tier || Purchased.Contains(offer.Row.itemID))
                {
                    rows.Remove(offer.Row);
                    offer.Published = false;
                }
                else if (!rows.Contains(offer.Row) && !rows.Any(row => row.itemID == offer.Row.itemID && row.itemQual == 1))
                {
                    rows.Add(offer.Row);
                    offer.Published = true;
                }
            }
            if (removed) Flush();
        }

        private static void ExcludeTemporaryStock(ref AuctionHouseSave __0)
        {
            var seller = __0;
            if (seller?.ItemsForSale == null) return;
            var temporary = Offers.Where(offer => offer.Seller == seller).Select(offer => offer.Row).ToArray();
            if (temporary.Length == 0) return;
            __0 = new AuctionHouseSave(seller.SellerName)
            {
                SellerName = seller.SellerName, isPlayer = seller.isPlayer, PriceMod = seller.PriceMod,
                StoredGold = seller.StoredGold, ItemsForSale = seller.ItemsForSale.Where(row => !temporary.Contains(row)).ToList()
            };
        }

        private static bool BeforePurchase(AHItemSlot ___ActiveSlot)
        {
            var item = ___ActiveSlot?.MyItem;
            int tier = DungeonLoot.ItemTier(item);
            if (tier == 0) return true;
            if (tier > HeroicRewards.ActiveTier) return false;
            if (___ActiveSlot.SellerData == null) return false;
            string sellerName = ___ActiveSlot.SellerData.SimName;
            var seller = AuctionHouse.AllData?.FirstOrDefault(candidate => candidate.SellerName == sellerName);
            if (seller?.ItemsForSale?.Any(row => row.itemID == item.Id && row.itemQual == ___ActiveSlot.Qual) != true) return false;
            var offer = Offers.FirstOrDefault(candidate => candidate.Seller == seller
                && candidate.Row.itemID == item.Id && candidate.Row.itemQual == ___ActiveSlot.Qual);
            if (offer == null) return true;
            if (Purchased.Contains(offer.Row.itemID) || offer.Seller.ItemsForSale?.Contains(offer.Row) != true) return false;
            buying = offer;
            return true;
        }

        private static Exception AfterPurchase(Exception __exception)
        {
            if (__exception == null) RememberSale();
            buying = null;
            return __exception;
        }

        private static void RememberSale()
        {
            if (buying != null && buying.Seller.ItemsForSale?.Contains(buying.Row) == false && Purchased.Add(buying.Row.itemID))
                Flush();
        }

        private static void FilterTier() =>
            AuctionHouse.AllItems?.RemoveAll(row => DungeonLoot.ItemTier(row.MyItem) > HeroicRewards.ActiveTier);

        internal static float Premium(int tier) => tier <= 0 ? 1f : 1.20f + .05f * tier;
        private static AHItemData PremiumListing(AHItemData row)
        {
            row.Greed *= Premium(DungeonLoot.ItemTier(row.MyItem));
            return row;
        }

        private static IEnumerable<CodeInstruction> PriceListings(IEnumerable<CodeInstruction> instructions)
        {
            var constructor = AccessTools.Constructor(typeof(AHItemData), new[] { typeof(Item), typeof(SimPlayerTracking), typeof(float), typeof(int) });
            foreach (var instruction in instructions)
            {
                yield return instruction;
                if (instruction.opcode == OpCodes.Newobj && Equals(instruction.operand, constructor))
                    yield return new CodeInstruction(OpCodes.Call, AccessTools.DeclaredMethod(typeof(DungeonAuction), nameof(PremiumListing)));
            }
        }

        internal static int SuggestedPrice(int value, int economy)
        {
            if (value <= 0 || economy / 80 <= 1) return 0;
            return (int)Math.Min(int.MaxValue, Math.Min((long)value * 11 / 2, economy / 80 - 1L));
        }

        private static void SuggestListingPrice(TMP_InputField ___ListPrice, TextMeshProUGUI ___Error)
        {
            var item = GameData.SlotToBeListed?.MyItem;
            if (item == null || item.RequiredSlot == Item.SlotType.General || ___ListPrice == null || GameData.GEcMngr == null) return;
            int price = SuggestedPrice(item.ItemValue, GameData.GEcMngr.GetGEc());
            if (price <= 0) return;
            ___ListPrice.text = price.ToString(CultureInfo.InvariantCulture);
            if (___Error != null) ___Error.text = $"Suggested price · {price:N0} gold";
        }
    }
}
