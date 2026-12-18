using System;

namespace AscendantRealms
{
    internal static partial class DungeonLoot
    {
        internal const string IslandTombScene = "Tutorial";
        internal static Item DropTomb(int family, int tier, int entry) => Drop(Tables[1], family, tier, entry);
        private static DungeonTable CreateIslandTomb() => new DungeonTable
        {
            Scene = IslandTombScene,
            Prefix = TombPrefix,
            Name = "Island Tomb",
            BudgetScale = .68f,
            BaseItemLevel = 4,
            Tiers = new[]
            {
                "Vigil", "Cinderwake", "Gravesong", "Wakesilver", "Pale Wick",
                "Ossuary", "Veilbound", "Cryptwarden", "Last Lantern", "Undying Vigil"
            },
            GearNames = new[]
            {
                "Burial Blade", "Ash Wand", "Gravewood Bow", "Censer Chain", "Dirge Lute", "Wick Staff",
                "Burial Hood", "Vigil Coat", "Gravestriders", "Bone Armguards", "Crypt Greaves",
                "Bell Bracer", "Candle Signet", "Spirit Locket", "Burial Mantle", "Gravekeeper Belt",
                "Barrow Shield", "Gravecleaver", "Wick Dirk", "Shroud Gloves", "Pall Pauldrons/Pall Cloak"
            },
            // Vigil art at Tier 1, Ossuary art at Tier 6.
            PaintedStyles = new[] { 4, -1, -1, -1, -1, 5, -1, -1, -1, -1 },
            // These indices are saved on generated items.
            Families = new[]
            {
                new Family("Woe", "Woe's", true),
                new Family("Mourning", "Mourner's", true),
                new Family("Failed Cremation", "Ashkeeper's", true),
                new Family("Ghost of Wyland Sercher", "Wyland's", true),
                new Family("A Brittle Skeleton", "Bonewatch"),
                new Family("A Restless Spirit", "Wanderer's"),
                new Family("A Sorrowful Spirit", "Sorrow's"),
                new Family("An Enraged Spirit", "Fury's"),
                new Family("Rotting Mummy", "Cryptbound"),
                new Family("Daggerlegs", "Silkshroud")
            },
            PreferredGear = PreferredTombGear
        };

        private static int PreferredTombGear(int family, int tier, int entry)
        {
            if (entry == 0)
                return family switch
                {
                    0 => tier % 2 == 1 ? 0 : 3,
                    1 => 1,
                    2 => tier % 2 == 1 ? 8 : 9,
                    3 => new[] { 13, 5, 12, 4, 14, 1, 13, 5, 11, 12 }[tier - 1],
                    4 => ShieldBase,
                    5 => 2,
                    6 => 5,
                    7 => 4,
                    8 => TwoHandedBase,
                    _ => DaggerBase
                };
            if (family == 2 && entry == 1) return tier % 2 == 1 ? 9 : 8;
            return PreferredBaseIndex(family + 2, tier, entry);
        }

        internal static bool ProtectedProgressionDrop(Item item)
        {
            if (item?.ItemName == null) return false;
            return item.ItemName is "Broken Key Blade" or "Broken Key Bow" or "Ghostly Key" or "Idol of Sivakaya"
                or "Mold: A Ghostly Key" or "Torn Note" or "Eye of Plaxitheris" or "Aetheria" or "Coal" or "Chunk of Iron Ore";
        }
    }
}
