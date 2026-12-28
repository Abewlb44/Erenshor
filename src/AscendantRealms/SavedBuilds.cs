using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using AscendantRealms;
using HarmonyLib;
using UnityEngine;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        internal static (int Branch, int Node)[] AtlasNodes => active?.worldroot.CurrentAtlas?.OrderedAllocations.ToArray() ?? Array.Empty<(int, int)>();

        // The constellations as they were saved, as far as the points go. False when they could not be written down.
        internal static bool ReplaceAtlas((int Branch, int Node)[] nodes)
        {
            if (active == null) return false;
            if (AtlasNodes.SequenceEqual(nodes)) return true;
            bool changed = active.worldroot.ChangeAtlas(atlas =>
            {
                atlas.Reset();
                foreach (var (branch, node) in nodes)
                    if (branch >= 0 && branch < atlas.Owned.GetLength(0) && node >= 0 && node < atlas.Owned.GetLength(1)) atlas.RestoreNode(branch, node);
                return true;
            });
            if (!changed) return false;
            active.worldroot.Refresh();
            RefreshKeystoneBook();
            return true;
        }
    }

    // Saved builds: what is worn, the constellations and the hotbars, kept as a set and put on again at a well. Nothing is
    // copied: the set only remembers which pieces they were and takes them out of the bags.
    internal static class SavedBuilds
    {
        internal const int Count = 4;
        internal static readonly string[] Names = { "Bosses", "Groups", "Solo", "Party", "Raids", "Healing", "Defence", "Levelling", "Experiment" };

        internal sealed class Build
        {
            internal int Name;
            internal readonly List<(string Slot, string Item, int Quantity)> Gear = new List<(string, string, int)>();
            internal readonly List<(int Branch, int Node)> Nodes = new List<(int, int)>();
            internal readonly List<string> Keys = new List<string>();
            internal string Bars = "";
            internal int Pieces => Gear.Count(piece => piece.Item != "-");
            internal int Bound => Keys.Count(key => key != "-");
        }

        private static readonly Build[] builds = new Build[Count];
        private static string path;
        private static readonly AccessTools.FieldRef<ItemIcon, Item.SlotType> SlotOf = AccessTools.FieldRefAccess<ItemIcon, Item.SlotType>("ThisSlotType");
        internal static Build At(int index) { Load(); return builds[index]; }

        // --- What is worn -------------------------------------------------------------------------------------------------------

        private static List<(string Key, ItemIcon Slot)> Worn(Inventory inventory)
        {
            var list = new List<(string, ItemIcon)>();
            var seen = new Dictionary<int, int>();
            foreach (var slot in inventory.EquipmentSlots.Concat(new[] { inventory.CharmSlot, inventory.AuraSlot }).Where(slot => slot != null).Distinct())
            {
                int type = (int)SlotOf(slot);
                seen.TryGetValue(type, out int number);
                seen[type] = number + 1;
                list.Add((FormattableString.Invariant($"{type}.{number}"), slot));
            }
            return list;
        }

        private static bool Empty(ItemIcon slot, Inventory inventory) => slot.MyItem == null || slot.MyItem == inventory.Empty;
        private static bool TwoHanded(Item item) => item != null && item.ThisWeaponType.ToString().StartsWith("TwoHand", StringComparison.Ordinal);

        // Why nothing can be saved or put on now, or null.
        internal static string Blocked
        {
            get
            {
                var player = GameData.PlayerStats;
                if (player?.Myself == null || GameData.PlayerInv == null || FusionTestSession.StoragePath(player) == null) return "Your character is not ready.";
                if (GameData.InCombat || !player.Myself.Alive) return "Not while you are fighting.";
                if (GameData.MouseSlot?.dragging == true || GameData.ItemOnCursor != null) return "Put down the item on your cursor first.";
                return GameData.VendorWindowOpen || GameData.AuctionWindowOpen ? "Close the vendor or auction window first." : null;
            }
        }

        internal static string Store(int index)
        {
            if (Blocked is string why) return why;
            Load();
            if (path == null) return "Your builds could not be read, so nothing was changed.";
            var inventory = GameData.PlayerInv;
            var before = builds[index];
            var build = new Build { Name = before?.Name ?? index };
            foreach (var (key, slot) in Worn(inventory)) build.Gear.Add((key, Empty(slot, inventory) ? "-" : slot.MyItem.Id, slot.Quantity));
            build.Nodes.AddRange(FusionGameplay.AtlasNodes);
            build.Keys.AddRange(ExtraHotbars.OwnSlots.Select(ExtraHotbars.EntryOf));
            build.Bars = ExtraHotbars.Current;
            builds[index] = build;
            if (Save()) return $"Saved as {Names[build.Name]}.";
            builds[index] = before;
            return "The build could not be saved.";
        }

        internal static void Rename(int index, int step)
        {
            Load();
            if (builds[index] == null) return;
            builds[index].Name = (builds[index].Name + step + Names.Length) % Names.Length;
            Save();
        }

        // --- Putting it on ------------------------------------------------------------------------------------------------------

        internal static string Use(int index)
        {
            if (Blocked is string why) return why;
            Load();
            var build = builds[index];
            if (build == null) return "Nothing is saved here yet.";
            var player = GameData.PlayerStats;
            var inventory = GameData.PlayerInv;
            var worn = Worn(inventory);
            var bags = inventory.StoredSlots.Where(slot => slot != null && !slot.TrashSlot).ToArray();

            // Everything is worked out on paper first, so a build is put on whole or not at all.
            var paper = worn.Select(entry => entry.Slot).Concat(bags).Distinct().ToDictionary(slot => slot, slot => (Item: slot.MyItem, slot.Quantity));
            var done = new HashSet<ItemIcon>();
            var missing = new List<string>();
            bool Nothing(ItemIcon slot) => paper[slot].Item == null || paper[slot].Item == inventory.Empty;
            void Swap(ItemIcon first, ItemIcon second) { var held = paper[first]; paper[first] = paper[second]; paper[second] = held; }
            bool PutAway(ItemIcon slot)
            {
                var free = bags.FirstOrDefault(Nothing);
                if (free == null) return false;
                Swap(slot, free);
                return true;
            }
            var targets = build.Gear.Select(piece => (Piece: piece, Slot: worn.FirstOrDefault(entry => entry.Key == piece.Slot).Slot)).Where(target => target.Slot != null).ToArray();
            // What already sits in its place stays there: two equal rings do not trade places.
            foreach (var target in targets) if (!Nothing(target.Slot) && paper[target.Slot].Item.Id == target.Piece.Item && paper[target.Slot].Quantity == target.Piece.Quantity) done.Add(target.Slot);
            foreach (var (piece, slot) in targets)
            {
                if (piece.Item == "-" || done.Contains(slot)) continue;
                // The same piece, or the best of its kind when it was fused since.
                var source = paper.Where(entry => !done.Contains(entry.Key) && !Nothing(entry.Key) && entry.Value.Item.Id == piece.Item)
                    .OrderByDescending(entry => entry.Value.Quantity == piece.Quantity).ThenByDescending(entry => EquipmentFusion.CanFuse(entry.Value.Item) ? EquipmentFusion.RankOf(entry.Value.Quantity) : 0)
                    .ThenByDescending(entry => entry.Value.Quantity).ThenByDescending(entry => entry.Key == slot).Select(entry => entry.Key).FirstOrDefault();
                if (source == null || Rebirth.TooStrong(paper[source].Item, player.Level))
                {
                    missing.Add(source != null ? paper[source].Item.ItemName : GameData.ItemDB?.GetItemByID(piece.Item) is Item gone && gone != null && gone != inventory.Empty ? gone.ItemName : "a piece");
                    continue;
                }
                if (source != slot) Swap(source, slot);
                done.Add(slot);
            }
            foreach (var (piece, slot) in targets)
                if (piece.Item == "-" && !Nothing(slot) && !PutAway(slot)) return "Your bags are full: make room for the gear you take off.";
            // A piece that is missing leaves the old one in place, which may not go with a two-handed weapon.
            var main = worn.Where(entry => SlotOf(entry.Slot) == Item.SlotType.Primary).Select(entry => entry.Slot).FirstOrDefault();
            if (main != null && !Nothing(main) && TwoHanded(paper[main].Item))
                foreach (var hand in worn.Where(entry => SlotOf(entry.Slot) == Item.SlotType.Secondary).Select(entry => entry.Slot))
                    if (!Nothing(hand) && !PutAway(hand)) return "Your bags are full: make room for the gear you take off.";

            if (!FusionGameplay.ReplaceAtlas(build.Nodes.ToArray())) return "The constellations could not be changed, so nothing was.";
            int moved = 0;
            foreach (var entry in paper)
            {
                var slot = entry.Key;
                if (slot.MyItem == entry.Value.Item && slot.Quantity == entry.Value.Quantity) continue;
                slot.MyItem = entry.Value.Item ?? inventory.Empty;
                slot.Quantity = entry.Value.Quantity;
                slot.UpdateSlotImage();
                if (worn.Any(place => place.Slot == slot)) moved++;
            }
            EquipmentEnchantments.Invalidate();
            inventory.UpdatePlayerInventory();
            player.CalcStats();
            player.CurrentHP = Math.Min(player.CurrentHP, player.CurrentMaxHP);
            player.CurrentMana = Math.Min(player.CurrentMana, player.GetCurrentMaxMana());
            ExtraHotbars.Restore(build.Keys, build.Bars);
            int points = FusionGameplay.AtlasNodes.Length;
            return $"{Names[build.Name]}: {moved} pieces changed, {points} constellation nodes"
                + (points < build.Nodes.Count ? $" of {build.Nodes.Count} (not enough points)" : "") + "."
                + (missing.Count > 0 ? $" Not in your bags or not wearable yet: {string.Join(", ", missing.Distinct())}." : "");
        }

        // --- Kept for each character --------------------------------------------------------------------------------------------

        private static void Load()
        {
            string profile = GameData.PlayerStats == null ? null : FusionTestSession.StoragePath(GameData.PlayerStats), file = profile == null ? null : profile + ".builds-v1";
            if (file == path) return;
            Array.Clear(builds, 0, Count);
            path = null;
            if (file == null) return;
            try
            {
                if (File.Exists(file))
                {
                    Build build = null;
                    int Number(string text) => int.Parse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
                    foreach (string text in File.ReadAllLines(file))
                    {
                        int cut = text.IndexOf(' ');
                        if (cut < 0) continue;
                        string kind = text.Substring(0, cut), rest = text.Substring(cut + 1);
                        var parts = rest.Split('|');
                        if (kind == "build") builds[Mathf.Clamp(Number(parts[0]), 0, Count - 1)] = build = new Build { Name = Mathf.Clamp(Number(parts[1]), 0, Names.Length - 1) };
                        else if (build == null) continue;
                        else if (kind == "gear") build.Gear.Add((parts[0], parts[1], Number(parts[2])));
                        else if (kind == "node") build.Nodes.Add((Number(parts[0]), Number(parts[1])));
                        else if (kind == "key") build.Keys.Add(rest);
                        else if (kind == "bar") build.Bars += rest + "\n";
                    }
                }
                path = file;
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException || exception is FormatException || exception is IndexOutOfRangeException || exception is OverflowException)
            { Array.Clear(builds, 0, Count); Debug.LogWarning("[AscendantRealms] Saved builds. " + exception); }
        }

        private static bool Save()
        {
            if (path == null) return false;
            var lines = new List<string>();
            for (int i = 0; i < Count; i++)
            {
                var build = builds[i];
                if (build == null) continue;
                lines.Add(FormattableString.Invariant($"build {i}|{build.Name}"));
                lines.AddRange(build.Gear.Select(piece => FormattableString.Invariant($"gear {piece.Slot}|{piece.Item}|{piece.Quantity}")));
                lines.AddRange(build.Nodes.Select(node => FormattableString.Invariant($"node {node.Branch}|{node.Node}")));
                lines.AddRange(build.Keys.Select(key => "key " + key));
                lines.AddRange(build.Bars.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries).Select(bar => "bar " + bar));
            }
            try { SaveFile.Write(path, string.Join("\n", lines)); return true; }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException) { Debug.LogWarning("[AscendantRealms] Saved builds. " + exception); return false; }
        }

        internal static void ReloadForTest() { path = null; Load(); }
        internal static void ForgetForTest() { Load(); Array.Clear(builds, 0, Count); Save(); }
    }
}

public partial class AscendantRealmsPlugin
{
    private Rect buildsButton, buildsWindow;
    private bool buildsOpen;
    private int replaceBuild = -1;
    private string buildsMessage;

    private bool CloseBuilds()
    {
        if (!buildsOpen) return false;
        buildsOpen = false;
        buildsWindow = default;
        escapeClosedFrame = Time.frameCount;
        return true;
    }

    internal void OpenBuildsForTest(string message = null) { buildsOpen = true; replaceBuild = -1; buildsMessage = message; }

    private void DrawSavedBuilds()
    {
        if (buildsOpen && wellTravel.Nearby == null) CloseBuilds();
        if (!buildsOpen)
        {
            buildsButton = travelButton.width > 0 ? new Rect(Mathf.Max(4, travelButton.x - 156), travelButton.y, 150, 28) : default;
            if (buildsButton.width > 0 && GUI.Button(buildsButton, "Saved builds", theme.Tab))
            {
                OpenBuildsForTest();
                travelBind?.CloseBindWindow();
                travelButton = contractButton = buildsButton = default;
            }
            return;
        }
        const float row = 74f;
        float width = Mathf.Min(560, Screen.width - 20), height = Mathf.Min(122 + row * SavedBuilds.Count, Screen.height - 20);
        buildsWindow = new Rect((Screen.width - width) / 2, (Screen.height - height) / 2, width, height);
        skin.Panel(buildsWindow);
        GUI.BeginGroup(buildsWindow);
        try
        {
            Text(new Rect(15, 7, width - 65, 34), "Saved builds", heading, AtlasBoardSkin.Light);
            if (GUI.Button(new Rect(width - 43, 9, 29, 24), "×", theme.Tab)) { CloseBuilds(); return; }
            Text(new Rect(15, 41, width - 30, 22), "Keeps your worn gear, constellations and hotbars as a set.", detail, AtlasBoardSkin.Gold);
            for (int i = 0; i < SavedBuilds.Count; i++)
            {
                float y = 70 + i * row;
                var build = SavedBuilds.At(i);
                if (build == null)
                {
                    Text(new Rect(20, y + 12, 250, 26), $"Build {i + 1} · empty", detail, AtlasBoardSkin.Muted);
                    if (GUI.Button(new Rect(width - 142, y + 12, 122, 28), "Save here", theme.Action)) { buildsMessage = SavedBuilds.Store(i); replaceBuild = -1; }
                    continue;
                }
                if (GUI.Button(new Rect(18, y + 5, 26, 26), "‹", theme.Tab)) SavedBuilds.Rename(i, -1);
                Text(new Rect(52, y + 5, 130, 26), SavedBuilds.Names[build.Name], detail, AtlasBoardSkin.Light);
                if (GUI.Button(new Rect(186, y + 5, 26, 26), "›", theme.Tab)) SavedBuilds.Rename(i, 1);
                Text(new Rect(20, y + 34, width - 40, 22), $"{build.Pieces} pieces of gear · {build.Nodes.Count} constellation nodes · {build.Bound} hotbar slots", detail, AtlasBoardSkin.Muted);
                if (GUI.Button(new Rect(width - 272, y + 5, 122, 28), replaceBuild == i ? "Replace it?" : "Save here", theme.Tab))
                {
                    if (replaceBuild == i) { buildsMessage = SavedBuilds.Store(i); replaceBuild = -1; }
                    else { replaceBuild = i; buildsMessage = "Click again to replace this build with what you have on now."; }
                }
                if (GUI.Button(new Rect(width - 142, y + 5, 122, 28), "Use", theme.Action)) { buildsMessage = SavedBuilds.Use(i); replaceBuild = -1; }
            }
            Text(new Rect(15, height - 48, width - 30, 42), buildsMessage ?? "Pieces must be in your bags, not in the bank. The arrows change the name.", detail, AtlasBoardSkin.Muted);
        }
        finally { GUI.EndGroup(); }
    }
}
