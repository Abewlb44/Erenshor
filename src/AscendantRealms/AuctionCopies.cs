using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace AscendantRealms
{
    // Lists several copies of one item in one go, all at the price typed for the first. Only copies at the same fusion rank count.
    internal static class AuctionCopies
    {
        private static int wanted = 1;
        private static GUIStyle label;

        internal static int Wanted { get => wanted; set => wanted = Mathf.Clamp(value, 1, Math.Max(1, 1 + Others(GameData.SlotToBeListed).Count)); }

        internal static void Install(Harmony harmony)
        {
            HarmonyMethod Hook(string name) => new HarmonyMethod(typeof(AuctionCopies), name);
            harmony.Patch(AccessTools.DeclaredMethod(typeof(AuctionHouseUI), "OpenListItem"), postfix: Hook(nameof(Opened)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(AuctionHouseUI), "CommitItem"), prefix: Hook(nameof(Before)), finalizer: Hook(nameof(Done)));
            // The game shows the new listing just before it saves: the other copies join it there, so that one save holds them all.
            harmony.Patch(AccessTools.DeclaredMethod(typeof(AuctionHouseUI), "UpdatePlayerSlots"), prefix: Hook(nameof(Add)));
        }

        private static void Opened() => wanted = 1;

        // The other copies in the bags. What is worn, on a hotkey or under the mouse stays.
        internal static List<ItemIcon> Others(ItemIcon first)
        {
            var inventory = GameData.PlayerInv;
            var item = first != null ? first.MyItem : null;
            if (inventory == null || item == null || item == inventory.Empty || item.RequiredSlot == Item.SlotType.General) return new List<ItemIcon>();
            var bound = InventoryBags.BoundSlots();
            return inventory.StoredSlots.Where(slot => slot != null && slot != first && !slot.TrashSlot && !slot.VendorSlot && slot != GameData.ItemOnCursor && slot.assignedHotkey == null
                && !bound.Contains(slot) && !inventory.EquipmentSlots.Contains(slot) && slot.MyItem != null && slot.MyItem.Id == item.Id && slot.Quantity == first.Quantity).Distinct().ToList();
        }

        private sealed class Listing { internal Item Item; internal int Quality, Price, Count; internal ItemIcon[] More; }

        private static Listing pending;

        private static Exception Done(Exception __exception) { pending = null; return __exception; }

        private static void Before(AuctionHouseUI __instance)
        {
            pending = null;
            var slot = GameData.SlotToBeListed;
            if (wanted <= 1 || slot?.MyItem == null || __instance.CurrentSellerData?.ItemsForSale == null || !int.TryParse(__instance.ListPrice.text, out int price)) return;
            pending = new Listing { Item = slot.MyItem, Quality = slot.Quantity, Price = price, Count = __instance.CurrentSellerData.ItemsForSale.Count, More = Others(slot).Take(wanted - 1).ToArray() };
        }

        private static void Add(AuctionHouseUI __instance)
        {
            // Only once the game has taken the first one.
            var listing = pending;
            var seller = __instance.CurrentSellerData;
            if (listing == null || seller?.ItemsForSale == null || seller.ItemsForSale.Count != listing.Count + 1) return;
            pending = null;
            wanted = 1;
            int listed = 0;
            foreach (var slot in listing.More)
            {
                if (slot == null || slot.MyItem?.Id != listing.Item.Id || slot.Quantity != listing.Quality) continue;
                seller.ItemsForSale.Add(new AHItemSaveData(listing.Item.Id, listing.Quality, listing.Price));
                slot.MyItem = GameData.PlayerInv.Empty;
                slot.Quantity = 1;
                slot.UpdateSlotImage();
                listed++;
            }
            if (listed > 0) UpdateSocialLog.LogAdd($"{listed} more listed at the same price.", "green");
        }

        internal static Rect Bar()
        {
            var window = GameData.AHUI != null ? GameData.AHUI.ListWindow : null;
            if (window == null || !window.activeInHierarchy || Others(GameData.SlotToBeListed).Count == 0) return Rect.zero;
            var box = ExtraHotbars.ScreenRect((RectTransform)window.transform);
            const float width = 300f, height = 30f;
            // Below the whole window: its keypad reaches almost down to the buttons.
            float low = box.yMax;
            if (GameData.AHUI.PlayerListings != null)
                foreach (var button in GameData.AHUI.PlayerListings.GetComponentsInChildren<UnityEngine.UI.Button>()) low = Mathf.Max(low, ExtraHotbars.ScreenRect((RectTransform)button.transform).yMax);
            return new Rect(Mathf.Clamp(box.center.x - width / 2f, 0f, Screen.width - width), Mathf.Clamp(low + 12f, 0f, Screen.height - height), width, height);
        }

        internal static bool Covers(Vector2 position) => Bar().Contains(new Vector2(position.x, Screen.height - position.y));

        internal static void Draw(AtlasBoardSkin skin, AtlasUiTheme theme)
        {
            var bar = Bar();
            if (bar.width <= 0f) return;
            label ??= new GUIStyle(theme.Status) { alignment = TextAnchor.MiddleCenter, wordWrap = false };
            skin.Panel(bar);
            int most = 1 + Others(GameData.SlotToBeListed).Count;
            wanted = Mathf.Clamp(wanted, 1, most);
            bool enabled = GUI.enabled;
            GUI.enabled = enabled && wanted > 1;
            if (GUI.Button(new Rect(bar.x + 4f, bar.y + 4f, 34f, bar.height - 8f), "-", theme.Tab)) wanted--;
            GUI.enabled = enabled && wanted < most;
            if (GUI.Button(new Rect(bar.xMax - 92f, bar.y + 4f, 34f, bar.height - 8f), "+", theme.Tab)) wanted++;
            if (GUI.Button(new Rect(bar.xMax - 54f, bar.y + 4f, 50f, bar.height - 8f), "All", theme.Tab)) wanted = most;
            GUI.enabled = enabled;
            GUI.Label(new Rect(bar.x + 40f, bar.y, bar.width - 134f, bar.height), $"List {wanted} of {most}", label);
        }
    }
}
