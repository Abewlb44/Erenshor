using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace AscendantRealms
{
    // Opening one corpse brings the loot of every corpse around you into the same window. It shows eight items at a time, as
    // always; taking one brings up the next, and Loot All takes everything. What you leave behind stays on the corpse you opened.
    internal static class CombinedLoot
    {
        internal const float Radius = 14f;
        private static readonly AccessTools.FieldRef<LootWindow, LootTable> Source = AccessTools.FieldRefAccess<LootWindow, LootTable>("parent");
        private static readonly AccessTools.FieldRef<Character, CorpseData> Corpse = AccessTools.FieldRefAccess<Character, CorpseData>("savedCorpse");
        private static readonly AccessTools.FieldRef<Character, GameObject> Alert = AccessTools.FieldRefAccess<Character, GameObject>("lootAlert");
        private static readonly List<(Item Item, int Quality)> Waiting = new List<(Item, int)>();
        private static LootTable main;
        private static int corpses;
        internal static int WaitingItems => Waiting.Count;
        internal static int Corpses => corpses;

        internal static void Install(Harmony harmony)
        {
            HarmonyMethod Own(string name) => new HarmonyMethod(typeof(CombinedLoot), name);
            harmony.Patch(AccessTools.DeclaredMethod(typeof(LootTable), nameof(LootTable.LoadLootTable)), prefix: Own(nameof(Gather)), postfix: Own(nameof(Label)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(LootWindow), nameof(LootWindow.LootAll)), prefix: Own(nameof(TakeWaiting)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(LootWindow), nameof(LootWindow.CloseWindow)), prefix: Own(nameof(BeforeClose)), postfix: Own(nameof(AfterClose)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(LootWindow), "Update"), postfix: Own(nameof(Refill)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(LootWindow), nameof(LootWindow.UpdateLootTitles)), postfix: Own(nameof(ColorTitles)));
        }

        // Each name in the colour of its rarity, with its fusion rank.
        private static void ColorTitles(LootWindow __instance)
        {
            if (!FusionTestSession.IsActive(GameData.PlayerStats)) return;
            for (int i = 0; i < Math.Min(__instance.LootSlots.Count, __instance.LootTitles.Count); i++)
            {
                var slot = __instance.LootSlots[i];
                if (slot == null || !Real(slot.MyItem) || __instance.LootTitles[i] == null) continue;
                OneLine(__instance, __instance.LootTitles[i]);
                int rarity = FusionGameplay.LootBeamRarity(Source(__instance), slot.MyItem, slot.Quantity);
                if (rarity > 0) __instance.LootTitles[i].color = RareLootBeam.ColorFor(rarity);
                int rank = EquipmentFusion.CanFuse(slot.MyItem) ? EquipmentFusion.RankOf(slot.Quantity) : 0;
                if (rank > 0) __instance.LootTitles[i].text = $"{slot.MyItem.ItemName} +{rank}";
            }
        }

        // Long names would wrap over the next one: they get the whole width up to the tick boxes, and smaller letters if that is not enough.
        private static void OneLine(LootWindow window, TMPro.TMP_Text title)
        {
            if (!title.enableWordWrapping || window.WindowParent == null) return;
            var corners = new Vector3[4];
            ((RectTransform)window.WindowParent.transform).GetWorldCorners(corners);
            float right = title.rectTransform.InverseTransformPoint(corners[2]).x, most = title.fontSize;
            title.margin = new Vector4(title.margin.x, title.margin.y, Mathf.Min(title.margin.z, title.rectTransform.rect.xMax - right + 44f), title.margin.w);
            title.enableWordWrapping = false;
            title.overflowMode = TMPro.TextOverflowModes.Ellipsis;
            title.fontSizeMax = most;
            title.fontSizeMin = most * .6f;
            title.enableAutoSizing = true;
        }

        private static bool Real(Item item) => item != null && item != GameData.PlayerInv.Empty;

        // Everything a corpse still holds, with the quality each item has or will have.
        private static List<(Item Item, int Quality)> Contents(LootTable loot)
        {
            var found = new List<(Item, int)>();
            for (int i = 0; loot.ActualDrops != null && i < loot.ActualDrops.Count; i++)
                if (Real(loot.ActualDrops[i])) found.Add((loot.ActualDrops[i], LootQuality.Of(loot, i)));
            return found;
        }

        private static void Put(LootTable loot, List<(Item Item, int Quality)> items)
        {
            loot.ActualDrops = items.Select(one => one.Item).ToList();
            loot.ActualDropsQual = items.Select(one => one.Quality).ToList();
            loot.qualUps.Clear();
        }

        private static bool Lootable(LootTable loot, out Character body)
        {
            body = loot != null ? loot.GetComponent<Character>() : null;
            return body != null && !body.Alive && !loot.FromChest() && FusionGameplay.OrdinaryEnemy(body) && loot.qualUps != null;
        }

        private static void Gather(LootTable __instance)
        {
            var window = GameData.LootWindow;
            if (window == null || GameData.PlayerInv == null) return;
            // Puts what was showing back on its own corpse first.
            window.CloseWindow();
            main = null;
            corpses = 0;
            if (!FusionTestSession.IsActive(GameData.PlayerStats) || CoopInvites.Running || !Lootable(__instance, out _)) return;
            try
            {
                var here = GameData.PlayerControl.transform.position;
                var items = Contents(__instance);
                corpses = 1;
                foreach (var other in UnityEngine.Object.FindObjectsOfType<LootTable>()
                    .Where(loot => loot != __instance && Vector3.Distance(loot.transform.position, here) <= Radius)
                    .OrderBy(loot => Vector3.Distance(loot.transform.position, here)).ToArray())
                {
                    if (!Lootable(other, out var body)) continue;
                    var held = Contents(other);
                    if (held.Count == 0 && other.MyGold <= 0) continue;
                    corpses++;
                    items.AddRange(held);
                    __instance.MyGold += other.MyGold;
                    other.MyGold = 0;
                    Put(other, new List<(Item, int)>());
                    Corpse(body)?.ModifyLoot(new List<Item>());
                    if (Alert(body) != null) UnityEngine.Object.Destroy(Alert(body));
                    body.MyNPC.ExpediteRot();
                }
                // The best finds come first.
                items = items.Select((one, i) => (one, i)).OrderByDescending(one => FusionGameplay.GlowRarity(__instance, one.one.Item, one.one.Quality)).ThenByDescending(one => FusionGameplay.LootBeamRarity(__instance, one.one.Item, one.one.Quality))
                    .ThenBy(one => one.i).Select(one => one.one).ToList();
                int shown = Math.Min(8, window.LootSlots.Count);
                Waiting.Clear();
                Waiting.AddRange(items.Skip(shown));
                Put(__instance, items.Take(shown).ToList());
                main = __instance;
                if (corpses > 1) FusionGameplay.RefreshLootBeam(__instance, items);
            }
            catch (Exception exception) { Debug.LogWarning("[AscendantRealms] Combined loot: " + exception); }
        }

        private static void Label(LootTable __instance)
        {
            if (main != __instance || corpses < 2) return;
            GameData.LootWindow.LootSource.text = $"Loot from {corpses} enemies" + (Waiting.Count > 0 ? $"  (+{Waiting.Count} more)" : "");
        }

        private static bool Showing(LootWindow window) => main != null && window.WindowParent.activeSelf && Source(window) == main;

        private static void Refill(LootWindow __instance)
        {
            if (Waiting.Count == 0 || !Showing(__instance)) return;
            // An item on the cursor may still go back to the slot it came from.
            if (GameData.ItemOnCursor != null && Real(GameData.ItemOnCursor.MyItem)) return;
            FillEmptySlots(__instance);
        }

        private static void FillEmptySlots(LootWindow window)
        {
            bool filled = false;
            for (int i = 0; i < Math.Min(8, window.LootSlots.Count) && Waiting.Count > 0; i++)
            {
                var slot = window.LootSlots[i];
                if (Real(slot.MyItem)) continue;
                (slot.MyItem, slot.Quantity) = Waiting[0];
                Waiting.RemoveAt(0);
                slot.UpdateSlotImage();
                filled = true;
            }
            if (!filled) return;
            window.UpdateLootTitles();
            Label(main);
        }

        // Loot All: the items still waiting first, then the game takes those in the window and closes it.
        private static void TakeWaiting(LootWindow __instance)
        {
            if (Waiting.Count == 0 || !Showing(__instance)) return;
            var left = new List<(Item, int)>();
            foreach (var (item, quality) in Waiting)
            {
                bool gear = item.RequiredSlot != Item.SlotType.General;
                if (!(gear ? GameData.PlayerInv.AddItemToInv(item, quality) : GameData.PlayerInv.AddItemToInv(item))) { left.Add((item, quality)); continue; }
                int rarity = FusionGameplay.LootBeamRarity(main, item, quality);
                int rank = gear ? Math.Max(0, EquipmentFusion.RankOf(quality)) : 0;
                UpdateSocialLog.LogAdd($"Looted Item: <color=#{(rarity > 0 ? RareLootBeam.HexFor(rarity) : "FFEB04")}>{item.ItemName}{(rank > 0 ? " +" + rank : "")}</color>", "yellow");
                __instance.LootSlots[0].InformGroupOfLoot(item);
            }
            Waiting.Clear();
            Waiting.AddRange(left);
        }

        // For breaking gear down in the window: the ordinary pieces that are not shown yet.
        internal static (Item Item, int Quality)[] OrdinaryWaiting() => main == null ? new (Item, int)[0] : Waiting.Where(one => Salvage.CanBreak(one.Item) && Salvage.Ordinary(one.Item, one.Quality)).ToArray();

        internal static (Item Item, int Quality)[] TakeOrdinary()
        {
            var taken = OrdinaryWaiting();
            if (taken.Length > 0) Waiting.RemoveAll(one => Salvage.CanBreak(one.Item) && Salvage.Ordinary(one.Item, one.Quality));
            return taken;
        }

        internal static void Changed(LootWindow window)
        {
            if (Showing(window)) { FillEmptySlots(window); Label(main); }
            window.UpdateLootTitles();
        }

        private static void BeforeClose(LootWindow __instance, out List<(Item Item, int Quality)> __state)
        {
            __state = null;
            if (!Showing(__instance)) return;
            if (Waiting.Count > 0) FillEmptySlots(__instance);
            __state = __instance.LootSlots.Where(slot => Real(slot.MyItem)).Select(slot => (slot.MyItem, slot.Quantity)).Concat(Waiting).ToList();
        }

        // The game keeps the items but not their order, quality or anything past the window; put all of that back.
        private static void AfterClose(List<(Item Item, int Quality)> __state)
        {
            if (__state == null || main == null) return;
            var loot = main;
            main = null;
            Waiting.Clear();
            if (__state.Count == 0) return;
            Put(loot, __state);
            var body = loot.GetComponent<Character>();
            if (body != null) Corpse(body)?.ModifyLoot(loot.ActualDrops.ToList());
        }
    }
}
