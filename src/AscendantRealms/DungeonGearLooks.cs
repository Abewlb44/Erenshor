using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace AscendantRealms
{
    // Every dungeon tier gets its own icon and its own look when worn, built from vanilla parts:
    // icon: a vanilla icon of the same kind, recoloured to the dungeon, with a vanilla charm set into its corner;
    // worn: the model of one vanilla item of the same kind, the shoulder, elbow and knee trims of another,
    // and colours from the dungeon's own palette shifted by tier.
    internal static partial class DungeonLoot
    {
        private static readonly Dictionary<int, Item[]> LookDonors = new Dictionary<int, Item[]>();
        private static Sprite[] charms;

        // Slot number of a dungeon tier: different for every tier of every dungeon.
        private static int TierSlot(DungeonTable table, int visualTier) => Array.IndexOf(Tables, table) * 10 + (visualTier - 1);

        // Attuned pieces pick their model and icon from further along, so they never share a look with that tier's normal drops.
        private static int LookSlot(DungeonTable table, int visualTier, int entry) => TierSlot(table, visualTier)
            + (IsAttuned(entry) ? 200 * (1 + AttunedPiece(entry)) + (entry - AttunedEntry) % 16 * 7 : 0);

        // Spread the dungeons around the colour wheel (golden angle), each tier a step lighter and richer.
        private static Color DungeonColor(DungeonTable table, int visualTier)
        {
            float hue = Mathf.Repeat(Array.IndexOf(Tables, table) * .381966f + .07f, 1f);
            hue = Mathf.Repeat(hue + (visualTier - 1) * .012f, 1f);
            return Color.HSVToRGB(hue, .52f + .03f * visualTier, .55f + .035f * visualTier);
        }

        private static Sprite[] Charms() => charms ??= currentDatabase.ItemDB
            .Where(item => item != null && item.ItemIcon != null && !string.IsNullOrEmpty(item.Id) && !GeneratedId(item.Id)
                && (item.RequiredSlot == Item.SlotType.Ring || item.RequiredSlot == Item.SlotType.Neck
                    || item.RequiredSlot == Item.SlotType.Charm))
            .OrderBy(item => item.Id, StringComparer.Ordinal).Select(item => item.ItemIcon).Distinct().ToArray();

        private static Sprite UniqueIcon(DungeonTable table, int visualTier, int gear, Item template, KrakengardRelicProfile appearance, int powerTier)
        {
            var pool = IconPool(gear, template);
            if (pool.Length == 0) return null;
            var charmPool = Charms();
            int slot = LookSlot(table, visualTier, appearance.Entry);
            // Walk the base icons first, then move to the next charm, so a base and charm pair never repeats.
            var source = pool[slot % pool.Length];
            var charm = charmPool.Length == 0 ? null : charmPool[(slot / pool.Length * 7 + gear * 3 + slot) % charmPool.Length];
            string key = $"{table.Prefix}{visualTier}_{gear}_{appearance.Family}_{appearance.Entry}_{(appearance.Boss ? 1 : 0)}_{powerTier}";
            return KrakengardArt.Fused(key, source, charm, DungeonColor(table, visualTier), appearance, powerTier);
        }

        // Vanilla items whose worn model can stand in for this gear kind.
        private static Item[] Donors(int gear, Item template)
        {
            if (LookDonors.TryGetValue(gear, out var donors)) return donors;
            return LookDonors[gear] = currentDatabase.ItemDB
                .Where(item => item != null && !string.IsNullOrEmpty(item.Id) && !GeneratedId(item.Id) && !item.Stackable
                    && !string.IsNullOrEmpty(item.EquipmentToActivate) && SameKind(item, template))
                .GroupBy(item => item.EquipmentToActivate, StringComparer.Ordinal).Select(group => group.OrderBy(item => item.Id, StringComparer.Ordinal).First())
                .OrderBy(item => item.Id, StringComparer.Ordinal).ToArray();
        }

        private static readonly System.Collections.Generic.Dictionary<string, Item[]> TrimDonorCache = new System.Collections.Generic.Dictionary<string, Item[]>();

        private static Item[] TrimDonors(Item template)
        {
            string key = template.RequiredSlot.ToString();
            if (TrimDonorCache.TryGetValue(key, out var donors)) return donors;
            return TrimDonorCache[key] = currentDatabase.ItemDB
                .Where(item => item != null && !string.IsNullOrEmpty(item.Id) && !GeneratedId(item.Id) && item.RequiredSlot == template.RequiredSlot
                    && !(string.IsNullOrEmpty(item.ShoulderTrimL) && string.IsNullOrEmpty(item.ElbowTrimL) && string.IsNullOrEmpty(item.KneeTrimL)))
                .GroupBy(item => item.ShoulderTrimL + "|" + item.ElbowTrimL + "|" + item.KneeTrimL, StringComparer.Ordinal)
                .Select(group => group.OrderBy(item => item.Id, StringComparer.Ordinal).First())
                .OrderBy(item => item.Id, StringComparer.Ordinal).ToArray();
        }

        private static void ApplyLook(Item item, DungeonTable table, int visualTier, int gear, Item template, int entry)
        {
            int slot = LookSlot(table, visualTier, entry);
            var donors = Donors(gear, template);
            if (donors.Length > 0)
            {
                var model = donors[slot % donors.Length];
                // Trims from a vanilla item of the same slot that has them, so the same model still reads differently between tiers.
                var trimPool = TrimDonors(template);
                var trims = trimPool.Length == 0 ? template : trimPool[(slot * 3 + 1 + slot / trimPool.Length) % trimPool.Length];
                item.EquipmentToActivate = model.EquipmentToActivate;
                item.HideHairWhenEquipped = model.HideHairWhenEquipped;
                item.HideHeadWhenEquipped = model.HideHeadWhenEquipped;
                item.ShoulderTrimL = trims.ShoulderTrimL;
                item.ShoulderTrimR = trims.ShoulderTrimR;
                item.ElbowTrimL = trims.ElbowTrimL;
                item.ElbowTrimR = trims.ElbowTrimR;
                item.KneeTrimL = trims.KneeTrimL;
                item.KneeTrimR = trims.KneeTrimR;
            }
            var color = DungeonColor(table, visualTier);
            Color.RGBToHSV(color, out float hue, out float saturation, out float value);
            var accent = Color.HSVToRGB(Mathf.Repeat(hue + .5f, 1f), saturation * .8f, Mathf.Min(1f, value + .1f));
            item.ItemPrimaryColor = color;
            item.ItemSecondaryColor = Color.Lerp(accent, Color.white, .15f);
            item.ItemLeatherPrimary = Color.Lerp(color, new Color(.28f, .2f, .14f), .55f);
            item.ItemLeatherSecondary = Color.Lerp(accent, new Color(.25f, .18f, .12f), .6f);
            item.ItemMetalPrimary = Color.Lerp(item.ItemMetalPrimary, color, .55f);
            item.ItemMetalSecondary = Color.Lerp(item.ItemMetalSecondary, accent, .35f);
            item.ItemMetalDark = Color.Lerp(color, Color.black, .6f);
        }
    }
}
