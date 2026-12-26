using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace AscendantRealms
{
    // Weapons and shields in the hand. Every generated one takes the model and the picture of a vanilla item of its kind, and a
    // colour of its own. The model, the picture and the colour are chosen together, so a weapon looks like its icon.
    internal static partial class DungeonLoot
    {
        private static readonly Dictionary<string, Item[][]> HeldPools = new Dictionary<string, Item[][]>();
        private static readonly Dictionary<string, (Color Color, float Share)> HeldTints = new Dictionary<string, (Color, float)>();
        // Vanilla has only two true staves, so the others borrow a pole.
        private static readonly string[] Staves = { "Staff", "Pathfinder's Staff", "Stirrer", "LampStaff", "FlamingStaff", "GhostStaff" };

        private static bool HeldKind(Item item) => item != null && (item.WeaponDmg > 0 || item.Shield || item.Instrument);

        // Every model there is for this kind, the plainest first; each with all the vanilla items that wear it and have a picture.
        // The first of them is the one with the lowest id. "own" leaves out what is borrowed from other kinds.
        private static Item[][] HeldPool(Item like, bool own)
        {
            string key = $"{like.RequiredSlot}|{like.ThisWeaponType}|{like.IsBow}|{like.IsWand}|{like.Instrument}|{like.Shield}|{own}";
            if (HeldPools.TryGetValue(key, out var known)) return known;
            var all = currentDatabase.ItemDB.Where(item => item != null && !string.IsNullOrEmpty(item.Id) && !GeneratedId(item.Id) && !item.Stackable
                && !string.IsNullOrEmpty(item.EquipmentToActivate) && item.ItemIcon != null).ToArray();
            var pool = all.Where(item => SameKind(item, like)).GroupBy(item => item.EquipmentToActivate, StringComparer.Ordinal)
                .Select(group => group.OrderBy(item => item.Id, StringComparer.Ordinal).ToArray()).ToList();
            if (!own)
                foreach (int gear in Enumerable.Range(0, Bases.Length).Where(index => Category(index) == 0 && TemplateFor(index) is Item kind && SameKind(kind, like)))
                    foreach (string model in Themes.Values.SelectMany(theme => theme.Weapons.TryGetValue(gear, out var steps) ? steps : Array.Empty<string>())
                        .Concat(gear == 3 ? Chainblades : gear == 5 ? Staves : Array.Empty<string>()).Distinct())
                    {
                        if (pool.Any(group => group[0].EquipmentToActivate == model)) continue;
                        var wearers = all.Where(item => item.EquipmentToActivate == model).OrderBy(item => item.Id, StringComparer.Ordinal).ToArray();
                        if (wearers.Length > 0) pool.Add(wearers);
                    }
            return HeldPools[key] = pool.OrderBy(group => group[0].ItemLevel).ThenBy(group => group[0].Id, StringComparer.Ordinal).ToArray();
        }

        // The vanilla item whose model and picture a piece without tiers takes. Itself for whatever is not held. The grandest
        // third is left to the high tiers.
        private static Item HeldModel(Item template, int place, int piece)
        {
            if (!HeldKind(template)) return template;
            var pool = HeldPool(template, true);
            var models = pool.Take(Math.Max(Math.Min(6, pool.Length), pool.Length * 2 / 3)).Where(group => group[0].EquipmentToActivate != template.EquipmentToActivate).ToArray();
            return models.Length == 0 ? template : models[(place * 5 + piece) % models.Length][0];
        }

        // The same for a piece with a tier: half of the models, or twelve, are open to each tier, the grandest to the highest.
        private static Item HeldModelAt(Item like, int tier, int place, int rank)
        {
            var pool = HeldPool(like, false);
            if (pool.Length == 0) return like;
            int span = Math.Min(pool.Length, Math.Max(12, pool.Length / 2));
            int turn = place * 3 + tier + rank + rank / 15;
            var wearers = pool[(pool.Length - span) * (Mathf.Clamp(tier, 1, 10) - 1) / 9 + turn % span];
            return wearers[turn / span % wearers.Length];
        }

        // A dungeon's own tiered piece. Every fourth one has the shape that was picked for its dungeon.
        private static Item HeldModelOf(DungeonTable table, int visualTier, int gear, Item template, int rank) =>
            rank % 4 == 0 && ThemeOf(table) is Theme theme && theme.Weapons.TryGetValue(gear, out var steps) && ModelOwner(steps[(visualTier - 1) / 2]) is Item picked && picked.ItemIcon != null
                ? picked : HeldModelAt(template, visualTier, Array.IndexOf(Tables, table), rank);

        private static void SetHeldTint(string id, Color light, Color piece, float ofPiece, float share) => HeldTints[id] = (Color.Lerp(light, piece, ofPiece), share);

        private static void SetHeldTint(string id, DungeonTable table, int visualTier, int entry, int rank) => SetHeldTint(id,
            IsAttuned(entry) ? GlowColors[(entry - AttunedEntry) % 16] : ThemeOf(table)?.Energy ?? DungeonColor(table, visualTier),
            PieceColor(table, visualTier, rank), IsAttuned(entry) ? .5f : .75f, .42f + .02f * visualTier);

        // The light a held piece is tinted in, and how much of it. Null for everything that is not from this mod.
        internal static (Color Color, float Share)? TintOf(Item item)
        {
            if (item?.Id == null || !HeldKind(item)) return null;
            string id = EquipmentEnchantments.OriginalId(item);
            if (HeldTints.TryGetValue(id, out var tint)) return tint;
            // Made anew, an item gets its colour with its model.
            return GeneratedId(id) && GameData.ItemDB.GetItemByID(id) != null && HeldTints.TryGetValue(id, out tint) ? tint : ((Color, float)?)null;
        }
    }
}
