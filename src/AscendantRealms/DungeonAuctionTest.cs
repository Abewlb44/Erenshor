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
                // The game saves every time, and Windows may still hold the last file.
                yield return new WaitForSecondsRealtime(.08f);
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

        // Several copies at once, what a fused piece sells for, and sorting the bags beside an open window.
        private static IEnumerable<object> CopySteps(AuctionHouseUI ui, Stats player, string home, Action<string> log, Action<bool, string> Check)
        {
            var bags = player.MyInv;
            var mine = ui.CurrentSellerData;
            var before = mine.ItemsForSale.ToList();
            mine.ItemsForSale.Clear();
            var free = bags.StoredSlots.Where(slot => slot != null && !slot.TrashSlot && !slot.VendorSlot && slot.assignedHotkey == null && !bags.EquipmentSlots.Contains(slot)).ToArray();
            var kept = free.Select(slot => (slot.MyItem, slot.Quantity)).ToArray();
            void Put(ItemIcon slot, Item item, int quality) { slot.MyItem = item; slot.Quantity = quality; slot.UpdateSlotImage(); }
            void Empty() { foreach (var slot in free) Put(slot, bags.Empty, 1); }
            int Held(Item item) => free.Count(slot => slot.MyItem == item);
            var goods = GameData.ItemDB.ItemDB.Where(item => DungeonLoot.VanillaGear(item) && EquipmentFusion.CanFuse(item) && item.ItemValue > 500 && item.ItemLevel > 0 && !item.NoTradeNoDestroy).Take(8).ToArray();
            var piece = goods[0];
            // A save file that Windows still holds is waited for.
            string held = Path.Combine(home, "steady-save-test.txt"), fresh = held + ".tmp";
            File.WriteAllText(held, "old"); File.WriteAllText(fresh, "new");
            var hold = new FileStream(held, FileMode.Open, FileAccess.Read, FileShare.None);
            var letGo = new System.Threading.Thread(() => { System.Threading.Thread.Sleep(150); hold.Dispose(); });
            letGo.Start();
            bool refused = false;
            try { File.Replace(fresh, held, null); } catch (IOException) { refused = true; }
            SteadySave.Replace(fresh, held, null);
            letGo.Join();
            Check(refused && File.ReadAllText(held) == "new" && !File.Exists(fresh), "a save file that is held for a moment is still replaced");
            File.Delete(held);
            bool reported = false;
            try { SteadySave.Replace(fresh, held, null); } catch (IOException) { reported = true; }
            Check(reported, "a save that really fails is still reported");
            int plus3 = EquipmentFusion.StandardQuality(3);
            Empty();
            for (int i = 0; i < 5; i++) Put(free[i * 2], piece, 1);
            Put(free[1], piece, plus3); Put(free[3], goods[1], 1);
            GameData.ActivateSlotForAuction(free[0]);
            yield return new WaitForSecondsRealtime(.5f);
            int plainPrice = int.Parse(ui.ListPrice.text);
            Check(ui.ListWindow.activeInHierarchy && AuctionCopies.Bar().width > 0f && AuctionCopies.Others(free[0]).Count == 4, $"the copies show at {AuctionCopies.Bar()}, 1 of {1 + AuctionCopies.Others(free[0]).Count}");
            AuctionCopies.Wanted = 99;
            Check(AuctionCopies.Wanted == 5, "no more than are in the bags");
            AuctionCopies.Wanted = 4;
            yield return new WaitForSecondsRealtime(.3f);
            ScreenCapture.CaptureScreenshot(Path.Combine(home, "ascendant-auction-copies.png"));
            yield return new WaitForSecondsRealtime(1f);
            ui.ListPrice.text = "not a number";
            ui.CommitItem();
            Check(mine.ItemsForSale.Count == 0 && Held(piece) == 6, "a wrong price lists nothing");
            ui.ListPrice.text = "1234";
            ui.CommitItem();
            Check(mine.ItemsForSale.Count == 4 && mine.ItemsForSale.All(row => row.itemID == piece.Id && row.itemQual == 1 && row.itemPrice == 1234) && Held(piece) == 2 && free[1].Quantity == plus3, $"{mine.ItemsForSale.Count} listed at once, one and the +3 stay");
            string file = Path.Combine(Application.persistentDataPath, "ESSaveData", mine.SellerName + "-PAHD");
            Check(System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(file), "\"itemPrice\"\\s*:\\s*1234").Count == 4, "all four are saved");
            GameData.ActivateSlotForAuction(free.First(slot => slot.MyItem == piece && slot.Quantity == 1));
            yield return null;
            Check(AuctionCopies.Wanted == 1 && AuctionCopies.Bar().width == 0f, "a single one needs no choice");
            ui.CommitItem();
            Check(mine.ItemsForSale.Count == 5, "and is listed as ever");
            foreach (var slot in ui.Slots.Take(1)) { GameData.ActivateSlotForAuction(slot); ui.DelistItem(); }
            Check(mine.ItemsForSale.Count == 4 && Held(piece) == 2, "one can be taken back");

            // --- Fused pieces sell for more ---
            int economy = GameData.GEcMngr.GetGEc();
            var asked = new List<int>();
            foreach (int rank in new[] { 0, 1, 3, 5, 10 })
            {
                Put(free[1], piece, EquipmentFusion.StandardQuality(rank));
                GameData.ActivateSlotForAuction(free[1]);
                asked.Add(int.Parse(ui.ListPrice.text));
            }
            log($"  {piece.ItemName}, value {piece.ItemValue:N0}: suggested +0 +1 +3 +5 +10: {string.Join(", ", asked.Select(one => one.ToString("N0")))}; nobody pays more than {economy / 80:N0} now");
            Check(asked[0] == plainPrice && Enumerable.Range(1, 4).All(i => asked[i] > asked[i - 1] || asked[i] == economy / 80 - 1), "every fusion level asks more");
            ui.CloseListItem();
            var sale = AccessTools.DeclaredMethod(typeof(AuctionHouse), "PlayerSale");
            long stored = mine.StoredGold;
            bool Sells(int quality, int price)
            {
                mine.ItemsForSale.Clear();
                mine.ItemsForSale.Add(new AHItemSaveData(piece.Id, quality, price));
                var gold = mine.StoredGold;
                sale.Invoke(null, new object[] { mine.SellerName });
                bool sold = mine.ItemsForSale.Count == 0;
                if (sold && mine.StoredGold != gold + price) log("  the gold of the sale is wrong");
                mine.StoredGold = gold;
                return sold;
            }
            if (!AuctionHouse.PlayerData.Contains(mine)) log("  the seller shown is not in the list other players buy from");
            int fused = asked[2];
            Check(Sells(1, plainPrice) && Sells(plus3, fused), $"others buy it at {plainPrice:N0}, and a +3 at {fused:N0}");
            Check(!Sells(1, piece.ItemValue * 6) && !Sells(plus3, (int)(piece.ItemValue * 6 * 3.4f)), "but not for more than it is worth");
            if (fused < economy / 80 - 1) Check(!Sells(1, fused), "nobody pays the price of a +3 for a plain one");

            // --- Sorting beside an open window ---
            var sort = UnityEngine.Object.FindObjectsOfType<UnityEngine.UI.Button>(true).First(button => button.name == "Sort All");
            string Order() => string.Join(",", free.Where(slot => slot.MyItem != bags.Empty).Select(slot => slot.MyItem.ItemName));
            bool OnTop()
            {
                var at = ExtraHotbars.ScreenRect((RectTransform)sort.transform).center;
                var hits = new List<UnityEngine.EventSystems.RaycastResult>();
                UnityEngine.EventSystems.EventSystem.current.RaycastAll(new UnityEngine.EventSystems.PointerEventData(UnityEngine.EventSystems.EventSystem.current) { position = new Vector2(at.x, Screen.height - at.y) }, hits);
                if (hits.Count > 0) log($"  over Sort All: {hits[0].gameObject.name}");
                return sort.gameObject.activeInHierarchy && hits.Count > 0 && hits[0].gameObject.transform.IsChildOf(sort.transform);
            }
            void Mix() { Empty(); for (int i = 0; i < goods.Length; i++) Put(free[i * 2 + 1], goods.OrderByDescending(item => item.ItemName, StringComparer.OrdinalIgnoreCase).ElementAt(i), 1); }
            string sorted = string.Join(",", goods.Select(item => item.ItemName).OrderBy(name => name, StringComparer.OrdinalIgnoreCase));
            Mix();
            bags.ForceOpenInv();
            GameData.ActivateSlotForAuction(free[1]);
            yield return new WaitForSecondsRealtime(.3f);
            ScreenCapture.CaptureScreenshot(Path.Combine(home, "ascendant-auction-sort.png"));
            yield return new WaitForSecondsRealtime(1f);
            var chooser = AuctionCopies.Bar();
            Check(chooser.width == 0f, "no chooser for a single copy");
            Check(GameData.AuctionWindowOpen && OnTop(), "Sort All can be clicked beside the auction");
            sort.onClick.Invoke();
            Check(Order() == sorted && GameData.SlotToBeListed == null && !ui.ListWindow.activeSelf, "the bags are sorted with the auction open, and nothing is left chosen");
            int rows = mine.ItemsForSale.Count;
            ui.CommitItem();
            Check(mine.ItemsForSale.Count == rows && free.Count(slot => slot.MyItem != bags.Empty) == goods.Length, "so nothing else can be listed by mistake");
            ui.CloseWindow();
            yield return new WaitForSecondsRealtime(.5f);
            var trader = UnityEngine.Object.FindObjectsOfType<VendorInventory>().FirstOrDefault(one => one.ItemsForSale != null && one.ItemsForSale.Count > 0);
            if (trader == null) log("  no vendor here");
            else
            {
                Mix();
                // The window closes again when its vendor is far away.
                var body = player.GetComponent<CharacterController>();
                if (body != null) body.enabled = false;
                player.transform.position = trader.transform.position + trader.transform.forward * 1.5f;
                if (body != null) body.enabled = true;
                yield return new WaitForSecondsRealtime(.5f);
                GameData.VendorWindow.LoadWindow(trader.ItemsForSale, trader);
                yield return new WaitForSecondsRealtime(.6f);
                GameData.ActivateSlotForVendor(free[1]);
                Check(GameData.VendorWindowOpen && GameData.SlotActiveForVendor == free[1] && OnTop(), $"Sort All can be clicked while selling to {trader.name}");
                sort.onClick.Invoke();
                Check(Order() == sorted && GameData.SlotActiveForVendor == null, "the bags are sorted with the vendor open, and nothing is left chosen");
                int had = bags.Gold;
                AccessTools.DeclaredMethod(typeof(VendorWindow), "Transaction").Invoke(GameData.VendorWindow, null);
                Check(bags.Gold == had && free.Count(slot => slot.MyItem != bags.Empty) == goods.Length, "the sell button then sells nothing");
                var sell = free.First(slot => slot.MyItem != bags.Empty);
                var sold1 = sell.MyItem;
                GameData.ActivateSlotForVendor(sell);
                yield return null;
                Check(GameData.VendorWindow.WindowParent.activeInHierarchy, "the vendor window stays open");
                ScreenCapture.CaptureScreenshot(Path.Combine(home, "ascendant-vendor-sort.png"));
                yield return new WaitForSecondsRealtime(1f);
                AccessTools.DeclaredMethod(typeof(VendorWindow), "Transaction").Invoke(GameData.VendorWindow, null);
                Check(bags.Gold > had && sell.MyItem != sold1, $"and selling {sold1.ItemName} still works");
                bags.Gold = had;
                GameData.VendorWindow.CloseWindow();
            }
            for (int i = 0; i < free.Length; i++) Put(free[i], kept[i].MyItem, kept[i].Quantity);
            mine.ItemsForSale.Clear();
            mine.ItemsForSale.AddRange(before);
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
            foreach (var step in CopySteps(ui, player, home, log, Check)) yield return step;
            Purchased.Clear(); Flush();
            if (HeroicRewards.SelectedTier != first) heroic.ChangeTier(player, first);
        }
    }
}
