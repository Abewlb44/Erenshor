using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace AscendantRealms
{
    // The game lets a character list 18 items and shows them in as many slots. Here there is no limit: the slots show one page of
    // the listings at a time. The saved list itself is never cut, only what is shown of it.
    internal static class AuctionPages
    {
        private const int GameLimit = 18;
        private static int page;
        private static AuctionHouseUI window;
        private static GUIStyle label;

        internal static int Page => page;
        internal static int PageSize => window?.Slots == null ? GameLimit : Math.Max(1, Math.Min(GameLimit, window.Slots.Count));
        internal static int PagesFor(int count, int size) => Math.Max(1, (count + size - 1) / size);
        private static int Listed => window?.CurrentSellerData?.ItemsForSale?.Count ?? 0;
        internal static int Pages => PagesFor(Listed, PageSize);

        internal static void Install(Harmony harmony)
        {
            HarmonyMethod Hook(string name) => new HarmonyMethod(typeof(AuctionPages), name);
            harmony.Patch(AccessTools.DeclaredMethod(typeof(AuctionHouseUI), "UpdatePlayerSlots"), prefix: Hook(nameof(Remember)), transpiler: Hook(nameof(ShowPage)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(AuctionHouseUI), "DisplayPlayerSlots"), prefix: Hook(nameof(Remember)), transpiler: Hook(nameof(ShowPage)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(AuctionHouseUI), "CommitItem"), prefix: Hook(nameof(BeforeListing)), postfix: Hook(nameof(AfterListing)), transpiler: Hook(nameof(NoLimit)));
        }

        private static void Remember(AuctionHouseUI __instance) => window = __instance;

        // What the slots are filled from: the listings of this page.
        private static List<AHItemSaveData> OnPage(AuctionHouseSave seller)
        {
            var all = seller.ItemsForSale;
            int size = PageSize;
            page = Mathf.Clamp(page, 0, PagesFor(all.Count, size) - 1);
            return all.Count <= size ? all : all.Skip(page * size).Take(size).ToList();
        }

        private static IEnumerable<CodeInstruction> ShowPage(IEnumerable<CodeInstruction> instructions)
        {
            var listings = AccessTools.Field(typeof(AuctionHouseSave), nameof(AuctionHouseSave.ItemsForSale));
            int found = 0;
            foreach (var instruction in instructions)
            {
                if (instruction.LoadsField(listings))
                {
                    found++;
                    instruction.opcode = OpCodes.Call;
                    instruction.operand = AccessTools.DeclaredMethod(typeof(AuctionPages), nameof(OnPage));
                }
                yield return instruction;
            }
            if (found != 1) throw new InvalidOperationException("The auction listings shown could not be located.");
        }

        private static IEnumerable<CodeInstruction> NoLimit(IEnumerable<CodeInstruction> instructions)
        {
            int found = 0;
            foreach (var instruction in instructions)
            {
                if (instruction.LoadsConstant(GameLimit))
                {
                    found++;
                    instruction.opcode = OpCodes.Ldc_I4;
                    instruction.operand = int.MaxValue;
                }
                yield return instruction;
            }
            if (found != 1) throw new InvalidOperationException("The auction listing limit could not be located.");
        }

        private static void BeforeListing(AuctionHouseUI __instance, out int __state)
        {
            window = __instance;
            __state = Listed;
        }

        // Show the page the new listing is on.
        private static void AfterListing(int __state)
        {
            if (Listed > __state && page != Pages - 1) Turn(Pages - 1);
        }

        internal static void Turn(int to)
        {
            if (window == null) return;
            // Otherwise the item chosen on this page would become whatever the next page has in that slot.
            if (GameData.SlotActiveForAuction != null && window.Slots.Contains(GameData.SlotActiveForAuction))
            {
                GameData.DeactivateSlotForAuction();
                GameData.SlotActiveForAuction = null;
            }
            page = Mathf.Clamp(to, 0, Pages - 1);
            AccessTools.DeclaredMethod(typeof(AuctionHouseUI), "UpdatePlayerSlots").Invoke(window, null);
        }

        internal static Rect Bar()
        {
            if (window == null || window.PlayerListings == null || !window.PlayerListings.activeInHierarchy || Listed <= PageSize) return Rect.zero;
            var slots = window.Slots.Where(slot => slot != null).Select(slot => ExtraHotbars.ScreenRect((RectTransform)slot.transform)).ToArray();
            if (slots.Length == 0) return Rect.zero;
            // Under the prices, left of the game's own buttons. The gap follows the size of the window.
            float low = slots.Max(slot => slot.yMax), gap = slots[0].height * .6f;
            const float width = 280f, height = 26f;
            return new Rect(Mathf.Clamp(slots.Min(slot => slot.xMin), 0f, Screen.width - width), Mathf.Min(low + gap, Screen.height - height), width, height);
        }

        internal static bool Covers(Vector2 position) => Bar().Contains(new Vector2(position.x, Screen.height - position.y));

        internal static void Draw(AtlasBoardSkin skin, AtlasUiTheme theme)
        {
            var bar = Bar();
            if (bar.width <= 0f) return;
            label ??= new GUIStyle(theme.Status) { alignment = TextAnchor.MiddleCenter, wordWrap = false };
            skin.Panel(bar);
            int pages = Pages;
            bool enabled = GUI.enabled;
            GUI.enabled = enabled && page > 0;
            if (GUI.Button(new Rect(bar.x + 3f, bar.y + 3f, 36f, bar.height - 6f), "<", theme.Tab)) Turn(page - 1);
            GUI.enabled = enabled && page < pages - 1;
            if (GUI.Button(new Rect(bar.xMax - 39f, bar.y + 3f, 36f, bar.height - 6f), ">", theme.Tab)) Turn(page + 1);
            GUI.enabled = enabled;
            GUI.Label(new Rect(bar.x + 42f, bar.y, bar.width - 84f, bar.height), $"Page {page + 1} of {pages} · {Listed} items", label);
        }
    }
}
