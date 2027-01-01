using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace AscendantRealms
{
    // Gear in the loot window can be ticked and broken down on the spot, without carrying it first. Off in co-op, where what a window
    // shows also belongs to the others.
    internal static class LootBreakdown
    {
        private static readonly Dictionary<int, (Item Item, int Quality)> Ticked = new Dictionary<int, (Item, int)>();
        // The ordinary pieces that did not fit in the window are ticked along with those that did.
        private static bool waiting;
        private static GUIStyle label;

        private static LootWindow Window => GameData.LootWindow is LootWindow window && window != null && window.WindowParent != null && window.WindowParent.activeInHierarchy
            && GameData.PlayerInv != null && !CoopInvites.Running && FusionTestSession.IsActive(GameData.PlayerStats) ? window : null;

        private static bool Can(ItemIcon slot) => slot != null && slot.isActiveAndEnabled && slot != GameData.ItemOnCursor && slot.MyItem != GameData.PlayerInv.Empty && Salvage.CanBreak(slot.MyItem);
        private static (int Index, ItemIcon Slot)[] Pieces(LootWindow window) => window.LootSlots.Select((slot, i) => (i, slot)).Where(one => Can(one.slot)).ToArray();
        private static bool IsTicked(int index, ItemIcon slot) => Ticked.TryGetValue(index, out var one) && one.Item == slot.MyItem && one.Quality == slot.Quantity;
        private static (Item Item, int Quality)[] More() => waiting ? CombinedLoot.OrdinaryWaiting() : new (Item, int)[0];

        internal static int TickedCount => Window is LootWindow window ? Pieces(window).Count(one => IsTicked(one.Index, one.Slot)) + More().Length : 0;

        internal static void Tick(int index)
        {
            if (!(Window is LootWindow window) || index >= window.LootSlots.Count || !Can(window.LootSlots[index])) return;
            var slot = window.LootSlots[index];
            if (IsTicked(index, slot)) Ticked.Remove(index); else Ticked[index] = (slot.MyItem, slot.Quantity);
        }

        // All ordinary pieces, or none when they all are already.
        internal static void TickOrdinary()
        {
            if (!(Window is LootWindow window)) return;
            var ordinary = Pieces(window).Where(one => Salvage.Ordinary(one.Slot)).ToArray();
            bool all = ordinary.All(one => IsTicked(one.Index, one.Slot)) && (waiting || CombinedLoot.OrdinaryWaiting().Length == 0);
            foreach (var (index, slot) in ordinary)
                if (all) Ticked.Remove(index); else Ticked[index] = (slot.MyItem, slot.Quantity);
            waiting = !all;
        }

        internal static bool BreakTicked(out string message)
        {
            message = "Nothing is ticked.";
            if (!(Window is LootWindow window)) return false;
            var slots = Pieces(window).Where(one => IsTicked(one.Index, one.Slot)).Select(one => one.Slot).ToArray();
            var pieces = slots.Select(slot => (Item: slot.MyItem, Quality: slot.Quantity)).Concat(waiting ? CombinedLoot.TakeOrdinary() : new (Item, int)[0]).ToArray();
            Ticked.Clear();
            waiting = false;
            if (pieces.Length == 0) return false;
            foreach (var slot in slots) { slot.MyItem = GameData.PlayerInv.Empty; slot.Quantity = 1; slot.UpdateSlotImage(); }
            message = Salvage.Turn(GameData.PlayerInv, pieces);
            UpdateSocialLog.LogAdd(message, "yellow");
            CombinedLoot.Changed(window);
            if (window.LootSlots.All(slot => slot == null || slot.MyItem == null || slot.MyItem == GameData.PlayerInv.Empty)) window.CloseWindow();
            return true;
        }

        private static Rect Box(LootWindow window) => ExtraHotbars.ScreenRect((RectTransform)window.WindowParent.transform);

        private static Rect TickRect(Rect box, ItemIcon slot)
        {
            var icon = ExtraHotbars.ScreenRect((RectTransform)slot.transform);
            return new Rect(box.xMax - 36f, icon.center.y - 10f, 20f, 20f);
        }

        internal static Rect Bar()
        {
            if (!(Window is LootWindow window) || Pieces(window).Length == 0 && CombinedLoot.OrdinaryWaiting().Length == 0) return Rect.zero;
            var box = Box(window);
            return new Rect(box.x, Mathf.Min(box.yMax + 4f, Screen.height - 62f), Mathf.Max(box.width, 380f), 62f);
        }

        internal static bool Covers(Vector2 position)
        {
            var bar = Bar();
            if (bar.width <= 0f) return false;
            var mouse = new Vector2(position.x, Screen.height - position.y);
            var box = Box(Window);
            return bar.Contains(mouse) || Pieces(Window).Any(one => TickRect(box, one.Slot).Contains(mouse));
        }

        internal static void Draw(AtlasBoardSkin skin, AtlasUiTheme theme)
        {
            var bar = Bar();
            if (bar.width <= 0f) { Ticked.Clear(); waiting = false; return; }
            var window = Window;
            var box = Box(window);
            var pieces = Pieces(window);
            foreach (var (index, slot) in pieces)
                if (TickBox(TickRect(box, slot), IsTicked(index, slot), theme)) Tick(index);
            label ??= new GUIStyle(theme.Status) { alignment = TextAnchor.MiddleCenter, wordWrap = false };
            skin.Panel(bar);
            var chosen = pieces.Where(one => IsTicked(one.Index, one.Slot)).Select(one => (Item: one.Slot.MyItem, Quality: one.Slot.Quantity)).Concat(More()).ToArray();
            int ordinary = pieces.Count(one => Salvage.Ordinary(one.Slot)) + CombinedLoot.OrdinaryWaiting().Length;
            GUI.Label(new Rect(bar.x + 6f, bar.y + 4f, bar.width - 12f, 22f), chosen.Length == 0 ? "Tick gear to turn it into shards" : Salvage.Text(Salvage.ByKind(chosen)), label);
            bool enabled = GUI.enabled;
            float half = (bar.width - 18f) / 2f;
            GUI.enabled = enabled && ordinary > 0;
            if (GUI.Button(new Rect(bar.x + 6f, bar.y + 30f, half, 26f), $"Tick ordinary ({ordinary})", theme.Tab)) TickOrdinary();
            GUI.enabled = enabled && chosen.Length > 0;
            if (GUI.Button(new Rect(bar.x + 12f + half, bar.y + 30f, half, 26f), $"Break down ({chosen.Length})", theme.Action)) BreakTicked(out _);
            GUI.enabled = enabled;
        }

        // A box with a gold centre while it is ticked. True when it was clicked.
        internal static bool TickBox(Rect rect, bool on, AtlasUiTheme theme)
        {
            bool clicked = GUI.Button(rect, GUIContent.none, GUIStyle.none);
            if (Event.current.type == EventType.Repaint)
            {
                AtlasBoardSkin.Fill(rect, AtlasBoardSkin.Bronze);
                AtlasBoardSkin.Fill(new Rect(rect.x + 1f, rect.y + 1f, rect.width - 2f, rect.height - 2f), AtlasBoardSkin.Ink);
                if (on) AtlasBoardSkin.Fill(new Rect(rect.x + 5f, rect.y + 5f, rect.width - 10f, rect.height - 10f), new Color(1f, .78f, .3f));
            }
            return clicked;
        }
    }
}
