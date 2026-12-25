using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;

namespace AscendantRealms
{
    // tooltips=1 in the live test: every line of an item's text shows, and the hotbar's spell text closes when the mouse leaves.
    internal static class TooltipTest
    {
        private static readonly Vector3[] Corners = new Vector3[4];

        private static bool OnScreen(RectTransform rect)
        {
            rect.GetWorldCorners(Corners);
            return Corners[0].x >= -2f && Corners[0].y >= -2f && Corners[2].x <= Screen.width + 2f && Corners[2].y <= Screen.height + 2f;
        }

        // Null when all of it shows, otherwise what is wrong.
        private static string Hidden(GameObject panel, bool place, ref float smallest)
        {
            Canvas.ForceUpdateCanvases();
            var body = panel.GetComponentsInChildren<TMP_Text>().FirstOrDefault(label => label.name == "Item description text");
            if (body == null) return "no text";
            var view = (RectTransform)body.transform.parent;
            body.ForceMeshUpdate();
            smallest = Mathf.Min(smallest, body.fontSize);
            float needed = body.textBounds.size.y;
            if (needed > view.rect.height + 1f || body.isTextOverflowing) return $"{needed:0} of text in {view.rect.height:0}";
            if (place && (!OnScreen((RectTransform)panel.transform) || !OnScreen(view))) return "past the screen's edge";
            return null;
        }

        internal static IEnumerable<object> Steps(string scene, int tier, Stats player, string home, Action<string> log, Action<bool, string> Check)
        {
            Champions.Paused = ZoneEvents.Paused = true;
            var window = GameData.ItemInfoWindow;
            var panel = (GameObject)AccessTools.Field(typeof(ItemInfoWindow), "ParentWindow").GetValue(window);
            var bags = player.MyInv;
            var kinds = (EquipmentEnchantments.Kind[])Enum.GetValues(typeof(EquipmentEnchantments.Kind));
            var pieces = new[] { 1, 5, 10 }.SelectMany(DungeonLoot.SamplePieces).Concat(DungeonLoot.AllLevelPieces(scene))
                .Concat(Enumerable.Range(0, RaidSets.Bosses.Length).SelectMany(mark => new[] { 1, 7, 10 }.SelectMany(at => new[] { Item.SlotType.Chest, Item.SlotType.Back, Item.SlotType.Head }.Select(slot => RaidVault.Offer(RaidSets.Bosses[mark].Scene, slot, at, player, mark, mark)))))
                .Concat(RaidSets.All.Select(set => DungeonLoot.RaidRelic(set.Scene, 10))).Where(item => item != null).ToArray();
            var weapons = pieces.Where(item => item.WeaponDmg > 0).ToArray();
            var natives = GameData.ItemDB.ItemDB.Where(item => item != null && item.WeaponDmg > 0 && !DungeonLoot.IsDungeonGear(item)).ToArray();
            int turn = 0;
            // Not every weapon can have every enchantment: the next one that exists.
            Item Enchanted(Item item)
            {
                if (!EquipmentEnchantments.Eligible(item)) return null;
                for (int i = 0; i < kinds.Length; i++)
                {
                    var made = GameData.ItemDB.GetItemByID(EquipmentEnchantments.AffixId(item.Id, kinds[turn++ % kinds.Length], 1 + turn % 10, EquipmentEnchantments.Primary.Strength + turn % 7, ""));
                    if (made != null && EquipmentEnchantments.ReadAffixes(made.Id, out _, out _, out _, out _, out _)) return made;
                }
                return null;
            }
            var sets = new (string Name, Item[] Items)[]
            {
                ("tiered weapons", weapons),
                ("enchanted tiered weapons", weapons.Select(Enchanted).Where(item => item != null).ToArray()),
                ("other tiered pieces", pieces.Where(item => item.WeaponDmg <= 0).Where((_, i) => i % 3 == 0).ToArray()),
                ("the game's own weapons, enchanted", natives.Select(Enchanted).Where(item => item != null).ToArray())
            };
            foreach (var (name, items) in sets)
            {
                int bad = 0;
                float smallest = 100f, tallest = 0f, overlap = float.NegativeInfinity;
                string worst = "";
                Item largest = null;
                for (int i = 0; i < items.Length; i++)
                {
                    window.CloseItemWindow();
                    window.DisplayItem(items[i], new Vector2(Screen.width * (i % 2 == 0 ? .3f : .8f), Screen.height * (i % 3 == 0 ? .15f : .85f)), EquipmentFusion.StandardQuality(i % 2 == 0 ? 0 : 10), bags);
                    string wrong = Hidden(panel, true, ref smallest);
                    if (wrong != null) { bad++; if (worst.Length == 0) worst = $" {items[i].ItemName}: {wrong}"; }
                    overlap = Mathf.Max(overlap, FusionGameplay.StatOverlapForTest(window));
                    float height = ((RectTransform)panel.transform).rect.height;
                    if (height > tallest) { tallest = height; largest = items[i]; }
                    if (i % 15 == 14) yield return null;
                }
                Check(items.Length > 5 && bad == 0, $"{name}: all the text of {items.Length - bad} of {items.Length} shows (smallest letters {smallest:0.0}, tallest box {tallest:0}){worst}");
                Check(overlap < 0f, $"{name}: no value runs into the next column ({overlap:0.0})");
                window.CloseItemWindow();
                yield return null;
                if (largest == null) continue;
                window.DisplayItem(largest, new Vector2(Screen.width * .4f, Screen.height * .6f), EquipmentFusion.StandardQuality(10), bags);
                yield return new WaitForSecondsRealtime(.3f);
                ((RectTransform)panel.transform).GetWorldCorners(Corners);
                Check(HoverText.Over(new Rect((Corners[0].x + Corners[2].x) / 2f, Screen.height - (Corners[0].y + Corners[2].y) / 2f, 10f, 10f)) && !HoverText.Over(new Rect(Corners[2].x + 30f, Screen.height - Corners[2].y, 10f, 10f)), "panels in the text's place step aside, others stay");
                ScreenCapture.CaptureScreenshot(Path.Combine(home, $"ascendant-itemtext-{Array.FindIndex(sets, set => set.Name == name)}.png"));
                yield return new WaitForSecondsRealtime(.4f);
                window.CloseItemWindow();
                yield return null;
            }

            // --- The worn item beside it ---
            var compare = (CompareEquipment)AccessTools.Field(typeof(ItemInfoWindow), "Compare1Script").GetValue(window);
            var canvas = (RectTransform)AccessTools.Field(typeof(ItemInfoWindow), "RootCanvasRect").GetValue(window);
            int cut = 0, tall = 0;
            float least = 100f;
            string first = "";
            var worn = sets[1].Items;
            window.DisplayItem(worn[0], new Vector2(Screen.width * .4f, Screen.height * .6f), 1, bags);
            for (int i = 0; i < worn.Length; i++)
            {
                compare.gameObject.SetActive(true);
                compare.DisplayItem(worn[i], EquipmentFusion.StandardQuality(10), worn[0], 1);
                string wrong = Hidden(compare.gameObject, false, ref least);
                if (wrong != null) { cut++; if (first.Length == 0) first = $" {worn[i].ItemName}: {wrong}"; }
                if (((RectTransform)compare.transform).rect.height > canvas.rect.height / 2f) tall++;
                if (i % 15 == 14) yield return null;
            }
            compare.gameObject.SetActive(false);
            window.CloseItemWindow();
            Check(cut == 0 && tall == 0, $"worn items to compare with: {cut} of {worn.Length} cut off, {tall} taller than half the screen (smallest letters {least:0.0}){first}");

            // --- The spell text of the hotbars ---
            var box = GameData.Misc.SpellTT.transform;
            var text = GameData.Misc.SpellDesc;
            bool Gone() => box.position.x < -500f;
            var spells = GameData.SpellDatabase.SpellDatabase.Where(one => one != null && !one.WornEffect && SpellConstellations.IsForClass(one, player.CharacterClass)).ToArray();
            int stuck = 0, shown = 0, grown = 0;
            float usual = ((RectTransform)box).rect.height;
            foreach (var spell in spells)
            {
                var leave = FusionGameplay.ShowHotbarTextForTest(player, spell.Id);
                if (!Gone()) shown++;
                if (((RectTransform)box).rect.height > usual + 1f) grown++;
                leave();
                if (!Gone()) stuck++;
            }
            Check(shown == spells.Length && grown > 0 && stuck == 0, $"{shown} of {spells.Length} spell texts open, {grown} in a larger box, and {stuck} stay after the mouse leaves");
            Check(Mathf.Abs(((RectTransform)box).rect.height - usual) < 1f, "the box has its own size again");

            // The mouse is elsewhere and the game never said that it left.
            var longest = spells.OrderByDescending(one => (one.SpellDesc ?? "").Length).First();
            var restore = FusionGameplay.ShowHotbarTextForTest(player, longest.Id, new PointerEventData(EventSystem.current));
            bool opened = !Gone(), followed = FusionGameplay.HoverTrackedForTest;
            yield return new WaitForSecondsRealtime(.4f);
            Check(opened && followed && Gone(), "text closes by itself when the game misses the mouse leaving");
            restore();
        }
    }
}
