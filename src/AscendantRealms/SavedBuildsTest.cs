using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace AscendantRealms
{
    // builds=1: saves two builds, changes between them and looks whether anything is lost, doubled or left behind.
    internal static class SavedBuildsTest
    {
        private static WaitForSecondsRealtime Wait(float seconds) => new WaitForSecondsRealtime(seconds);

        internal static IEnumerable<object> Steps(string scene, Stats player, string home, Action<string> log, Action<bool, string> Check)
        {
            Champions.Paused = ZoneEvents.Paused = true;
            player.Myself.Invulnerable = true;
            var inventory = GameData.PlayerInv;
            yield return Wait(4f);
            SavedBuilds.ForgetForTest();
            var places = inventory.EquipmentSlots.Concat(new[] { inventory.CharmSlot, inventory.AuraSlot }).Where(slot => slot != null).Distinct().ToArray();
            var bags = inventory.StoredSlots.Where(slot => slot != null && !slot.TrashSlot).ToArray();
            bool Empty(ItemIcon slot) => slot.MyItem == null || slot.MyItem == inventory.Empty;
            string One(ItemIcon slot) => Empty(slot) ? "-" : slot.MyItem.Id + "x" + slot.Quantity;
            string Worn() => string.Join(",", places.Select(One));
            string All() => string.Join(",", places.Concat(inventory.StoredSlots.Where(slot => slot != null && !slot.TrashSlot)).Select(One).Where(text => text != "-").OrderBy(text => text, StringComparer.Ordinal));
            string Nodes() => string.Join(",", FusionGameplay.AtlasNodes.Select(node => node.Branch + ":" + node.Node));
            string Keys() => string.Join(",", ExtraHotbars.OwnSlots.Select(ExtraHotbars.EntryOf));

            // The first build: some constellations, whatever the character wears and has on its hotbars.
            var atlas = FusionGameplay.AtlasNodes;
            var many = new List<(int, int)>(atlas);
            if (many.Count < 3) for (int node = 0; node < 6; node++) many.Add((0, node));
            FusionGameplay.ReplaceAtlas(many.Distinct().ToArray());
            // An extra hotbar with one of its own abilities.
            string bars = ExtraHotbars.Current, spell = ExtraHotbars.OwnSlots.Select(ExtraHotbars.EntryOf).FirstOrDefault(key => key.StartsWith("S|") || key.StartsWith("K|"));
            ExtraHotbars.Restore(Keys().Split(',').ToList(), $"bar|300|300|0\nslot|{spell}\n" + string.Concat(Enumerable.Repeat("slot|-\n", 9)));
            yield return Wait(1f);
            Check(ExtraHotbars.Current.StartsWith("bar|") && ExtraHotbars.Current.Contains("slot|" + spell), $"an extra hotbar holds {spell}");
            var one = (Worn: Worn(), Nodes: Nodes(), Keys: Keys(), Bars: ExtraHotbars.Current, Health: 0);
            player.CalcStats();
            one.Health = player.CurrentMaxHP;
            string everything = All();
            log($"  first: {places.Count(slot => !Empty(slot))} pieces, {FusionGameplay.AtlasNodes.Length} nodes, {ExtraHotbars.OwnSlots.Count()} hotbar slots, {one.Keys.Split(',').Count(key => key != "-")} used, {one.Bars.Count(letter => letter == 'b' )} bar letters, {one.Health} health");
            log("  " + SavedBuilds.Store(0));
            Check(SavedBuilds.At(0)?.Pieces == places.Count(slot => !Empty(slot)) && SavedBuilds.At(0).Pieces > 0, $"the first build is saved with {SavedBuilds.At(0)?.Pieces} pieces");

            // The second: three pieces fewer, other constellations, two hotbar slots changed.
            var taken = places.Where(slot => !Empty(slot)).Take(3).ToArray();
            foreach (var slot in taken)
            {
                var free = bags.First(Empty);
                free.MyItem = slot.MyItem; free.Quantity = slot.Quantity; free.UpdateSlotImage();
                slot.MyItem = inventory.Empty; slot.Quantity = 1; slot.UpdateSlotImage();
            }
            inventory.UpdatePlayerInventory();
            player.CalcStats();
            FusionGameplay.ReplaceAtlas(new[] { (0, 0) });
            var own = ExtraHotbars.OwnSlots.ToArray();
            var used = own.Where(slot => ExtraHotbars.EntryOf(slot) != "-").Take(2).ToArray();
            foreach (var slot in used) slot.ClearMe();
            ExtraHotbars.Restore(Keys().Split(',').ToList(), "");
            Check(ExtraHotbars.Current == "", "the second build has no extra hotbar");
            yield return Wait(1f);
            var two = (Worn: Worn(), Nodes: Nodes(), Keys: Keys(), Health: player.CurrentMaxHP);
            log("  " + SavedBuilds.Store(1));
            Check(two.Worn != one.Worn && two.Nodes != one.Nodes && (used.Length == 0 || two.Keys != one.Keys), $"the second build is another one ({two.Health} health)");
            SavedBuilds.ReloadForTest();
            Check(SavedBuilds.At(0)?.Nodes.Count == one.Nodes.Split(',').Length && SavedBuilds.At(1) != null && SavedBuilds.At(2) == null, "both are read back from the file");

            for (int round = 1; round <= 3; round++)
            {
                log("  " + SavedBuilds.Use(0));
                yield return Wait(.6f);
                Check(Worn() == one.Worn, $"round {round}: the first build is worn again");
                Check(Nodes() == one.Nodes, "with its constellations");
                Check(Keys() == one.Keys && ExtraHotbars.Current == one.Bars, "and its hotbars");
                Check(player.CurrentMaxHP == one.Health, $"and its health ({player.CurrentMaxHP} of {one.Health})");
                Check(All() == everything, "nothing lost or doubled");
                log("  " + SavedBuilds.Use(1));
                yield return Wait(.6f);
                Check(Worn() == two.Worn && Nodes() == two.Nodes && Keys() == two.Keys && player.CurrentMaxHP == two.Health, $"round {round}: the second one too");
                Check(All() == everything, "nothing lost or doubled");
            }

            // No room for what is taken off.
            SavedBuilds.Use(0);
            var filler = places.First(slot => !Empty(slot)).MyItem;
            var filled = inventory.StoredSlots.Where(slot => slot != null && !slot.TrashSlot && Empty(slot)).ToArray();
            foreach (var slot in filled) { slot.MyItem = filler; slot.Quantity = 1; }
            string full = SavedBuilds.Use(1);
            Check(full.Contains("full") && Worn() == one.Worn && Nodes() == one.Nodes, $"with full bags nothing changes ({full})");
            foreach (var slot in filled) { slot.MyItem = inventory.Empty; slot.Quantity = 1; }

            // A piece that is gone.
            SavedBuilds.Use(1);
            var lost = bags.First(slot => slot.MyItem == null ? false : One(slot) == one.Worn.Split(',').First(text => text != "-"));
            var kept = (lost.MyItem, lost.Quantity);
            lost.MyItem = inventory.Empty; lost.Quantity = 1;
            string gone = SavedBuilds.Use(0);
            Check(gone.Contains(kept.MyItem.ItemName), $"a missing piece is named ({gone})");
            Check(places.Count(slot => !Empty(slot)) >= SavedBuilds.At(0).Pieces - 1, "and the others are worn");
            lost = inventory.StoredSlots.First(slot => slot != null && !slot.TrashSlot && Empty(slot));
            lost.MyItem = kept.MyItem; lost.Quantity = kept.Quantity;
            SavedBuilds.Use(0);
            Check(Worn() == one.Worn && All() == everything, "back in the bags, it is worn again");

            bool fighting = GameData.InCombat;
            GameData.InCombat = true;
            string busy = SavedBuilds.Use(1);
            GameData.InCombat = fighting;
            Check(busy.Contains("fighting") && Worn() == one.Worn, $"not in a fight ({busy})");

            // The window at a well.
            SavedBuilds.Rename(1, 0);
            var well = GameObject.FindGameObjectsWithTag("Bind").FirstOrDefault();
            if (well != null)
            {
                player.transform.position = well.transform.position + 1.8f * well.transform.forward + .3f * Vector3.up;
                Physics.SyncTransforms();
                yield return Wait(1.5f);
                var plugin = UnityEngine.Object.FindObjectOfType<AscendantRealmsPlugin>();
                plugin.OpenBuildsForTest(SavedBuilds.Use(0));
                yield return Wait(.7f);
                ScreenCapture.CaptureScreenshot(Path.Combine(home, "ascendant-builds.png"));
                yield return Wait(1f);
            }
            SavedBuilds.ForgetForTest();
            FusionGameplay.ReplaceAtlas(atlas);
            ExtraHotbars.Restore(Keys().Split(',').ToList(), bars);
        }
    }
}
