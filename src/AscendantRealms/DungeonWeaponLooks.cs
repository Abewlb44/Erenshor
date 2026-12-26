using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace AscendantRealms
{
    // Weapons and shields in the hand. Levelling gear and secret relics are made from an ordinary item of their area, but take
    // the model and the picture of another of the same kind, and every weapon of a dungeon is tinted in the dungeon's light.
    internal static partial class DungeonLoot
    {
        private static readonly Dictionary<int, Item[]> HeldModels = new Dictionary<int, Item[]>();

        // Without the grandest third, which is left to the high tiers.
        private static Item[] HeldModelsOf(int gear, Item template)
        {
            if (HeldModels.TryGetValue(gear, out var known)) return known;
            var all = Donors(gear, template).Where(item => item.ItemIcon != null).OrderBy(item => item.ItemLevel).ThenBy(item => item.Id, StringComparer.Ordinal).ToArray();
            return HeldModels[gear] = all.Take(Math.Max(Math.Min(6, all.Length), all.Length * 2 / 3)).ToArray();
        }

        // The vanilla item whose model and picture this piece takes. Itself for whatever is not held.
        private static Item HeldModel(Item template, int gear, int place, int piece)
        {
            if (Category(gear) != 0 || TemplateFor(gear) is not Item kind || !SameKind(template, kind)) return template;
            var models = HeldModelsOf(gear, kind).Where(item => item.EquipmentToActivate != template.EquipmentToActivate).ToArray();
            return models.Length == 0 ? template : models[(place * 5 + piece) % models.Length];
        }

        // The light a held piece is tinted in, and how much of it. Null for everything that is not from this mod.
        internal static (Color Color, float Share)? TintOf(Item item)
        {
            if (item?.Id == null || item.WeaponDmg <= 0 && !item.Shield) return null;
            string id = EquipmentEnchantments.OriginalId(item);
            if (Decode(id, out var table, out _, out int tier, out int entry, out _))
                return (IsAttuned(entry) ? GlowColors[(entry - AttunedEntry) % 16] : ThemeOf(table)?.Energy ?? DungeonColor(table, Math.Max(1, tier)), .3f + .03f * tier);
            if (DecodeLevel(id, out table, out _, out _)) return (ThemeOf(table)?.Energy ?? DungeonColor(table, 1), .35f);
            if (DecodeSecret(id, out string scene, out tier, out _)) return (Color.HSVToRGB(Mathf.Repeat(SecretPlace(scene) * .381966f, 1f), .75f, .95f), .5f);
            if (DecodeArea(id, out scene, out tier, out _, out _)) return (Color.HSVToRGB(Mathf.Repeat((DungeonContracts.StableHash(scene) & 255) / 256f, 1f), .6f, .95f), .25f + .03f * tier);
            return null;
        }
    }
}
