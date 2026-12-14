namespace AscendantRealms
{
    internal static partial class DungeonLoot
    {
        internal const string BonepitsScene = "Bonepits";
        internal const string BonepitsPrefix = "ar_bpt_";
        internal static Item DropBonepits(int family, int tier, int entry) => Drop(Tables[2], family, tier, entry);

        private static DungeonTable CreateBonepits() => new DungeonTable
        {
            Scene = BonepitsScene,
            Prefix = BonepitsPrefix,
            Name = "The Bonepits",
            BaseItemLevel = 7,
            BudgetScale = .78f,
            Tiers = new[]
            {
                "Delver", "Marrowbound", "Graveiron", "Fossilguard", "Embervein",
                "Bloodquartz", "Cryptforged", "Ashen Court", "Sivakayan", "Undying Sovereign"
            },
            GearNames = new[]
            {
                "Jawblade", "Amber Scepter", "Ribwood Bow", "Vertebra Lash", "Rattlebone Lute", "Crypt Lantern",
                "Gravedigger's Helm", "Ribplate Coat", "Delving Boots", "Fang Vambraces", "Ossuary Greaves",
                "Marrow Cuff", "Amber Seal", "Fossil Pendant", "Undying Mantle", "Jawlock Belt"
            },
            // Family positions are permanent because saved item IDs include the index.
            Families = new[]
            {
                new Family("Zashlyn Bloodbane", "Bloodbane's", true),
                new Family("An Apparition of Sivakaya", "Sivakaya's", true),
                new Family("A Brittle Skeleton", "Dustwatch"),
                new Family("A Sturdy Skeleton", "Ironrib"),
                new Family("A Skeleton Soldier", "Rotwood"),
                new Family("A Skeleton Captain", "Ossuary Guard"),
                new Family("Neophyte Necromancer", "Bonecaller"),
                new Family("A Lesser Avatar of Sivakaya", "Ashbound")
            },
            PreferredGear = PreferredBonepitsGear
        };

        private static int PreferredBonepitsGear(int family, int tier, int entry)
        {
            if (family < 2)
            {
                int armor = 6 + (tier + family * 3 - 1) % 6;
                int jewelry = 12 + (tier + family - 1) % 4;
                return entry switch
                {
                    0 => family == 0 ? (tier - 1) % 6 : (tier + 2) % 6,
                    1 => armor,
                    2 => jewelry,
                    _ => PreferredBaseIndex(family + 2, tier, entry)
                };
            }
            if (entry == 0) return family switch
            {
                2 => 0,
                3 => 3,
                4 => 2,
                5 => 4,
                6 => 1,
                _ => 5
            };
            return PreferredBaseIndex(family + 2, tier, entry);
        }

        internal static bool ProtectedBonepitsDrop(Item item) => item?.ItemName is
            "Sivakayan Horn" or "Necromancer's Ritual Book" or "Idol of Sivakaya" or "Skeleton Eye" or "Old Song Book";
    }
}
