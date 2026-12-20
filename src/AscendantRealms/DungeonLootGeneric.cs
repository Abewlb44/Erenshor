using System;
using System.Collections.Generic;
using System.Linq;

namespace AscendantRealms
{
    // Tiered loot for every dungeon without a hand-made table. The game does not list a dungeon's enemies
    // ahead of time, so each enemy joins one of 15 loot groups by its name (7 for bosses, 8 for other enemies),
    // always the same one. Stats follow the dungeon's level on the curve set by the three hand-made dungeons.
    internal static partial class DungeonLoot
    {
        private const int GroupBosses = 7, GroupCount = 15;

        // Saved item IDs carry the prefix and the group number: never change or reorder these.
        private static IEnumerable<DungeonTable> CreateGenericTables()
        {
            var titles = new[]
            {
                "Warlord's", "Tyrant's", "Sovereign's", "Champion's", "Warden's", "Overlord's", "Matriarch's",
                "Sentinel", "Raider's", "Cultist", "Lurker", "Prowler", "Acolyte", "Marauder", "Watcher"
            };
            var dungeons = new (string Scene, string Code, string Name, int Min, int Max, string[] Tiers)[]
            {
                ("Underspine", "usp", "Underspine Hollow", 8, 15, new[] { "Hollowborn", "Spinecrawl", "Deepburrow", "Chitinward", "Gloomvein", "Spineshard", "Broodfather", "Hollowcrown", "Venomheart", "Underspine Sovereign" }),
                ("Undercity", "ucl", "Lost Cellar", 11, 20, new[] { "Cellarborn", "Dustlamp", "Cobweb", "Rotbarrel", "Lostkey", "Vaultdark", "Mildew Court", "Forgotten", "Deepcellar", "Cellar King's" }),
                ("Elderstone", "esm", "The Elderstone Mines", 13, 21, new[] { "Pickaxe", "Oreblood", "Lampgrit", "Shaftward", "Elderiron", "Veinbreaker", "Deepdelve", "Stoneheart", "Elderstone", "Mountainking" }),
                ("RipperPortal", "rpp", "Ripper's Portal", 17, 38, new[] { "Rift", "Ripclaw", "Tearborn", "Voidtorn", "Gashwrought", "Riftguard", "Ripper's", "Wound", "Torn Sky", "Ripper King's" }),
                ("Rockshade", "rsh", "Rockshade Hold", 18, 28, new[] { "Shadestone", "Holdguard", "Cragborn", "Duskrock", "Bastion", "Gloomcrag", "Shadowkeep", "Ironcliff", "Rockshade Lord's", "Unbroken Hold" }),
                ("BloomingSepulcher", "bls", "Blooming Sepulcher", 19, 39, new[] { "Petal", "Thornbloom", "Gravebloom", "Rootbound", "Blossomshroud", "Verdant", "Sepulchral", "Everbloom", "Bloomwarden", "Garden of Rest" }),
                ("VitheosEnd", "vre", "Vitheo's Rest", 21, 39, new[] { "Pilgrim", "Restful", "Gravewind", "Saintly", "Vitheon", "Mournstone", "Hallowed", "Last Rite", "Vitheo's Chosen", "Eternal Rest" }),
                ("ShiveringTomb2", "sh2", "Shivering Island Tomb Depths", 21, 26, new[] { "Deepfrost", "Glacial", "Frostmarrow", "Rimeshroud", "Coldcore", "Blackice", "Frostgrave", "Abyssal Rime", "Deepwinter", "Shivering Throne" }),
                ("ShiveringTomb", "sht", "Shivering Island Tomb", 22, 22, new[] { "Frostwake", "Shiverbone", "Rimecrypt", "Hoarfrost", "Coldvigil", "Icebound", "Palechill", "Winterwake", "Frozen Crown", "Eternal Shiver" }),
                ("Glowmere", "glw", "Glowmere Grotto", 23, 29, new[] { "Glowcap", "Lumen", "Mirelight", "Sporeglass", "Gleamshell", "Moonpool", "Radiant", "Glowmere", "Starwater", "Everglow" }),
                ("FernallaPortal", "fnp", "Fernalla's Portal", 5, 45, new[] { "Wildgate", "Fernborn", "Grovegate", "Thicket", "Fernallan", "Wildheart", "Portalwood", "Verdant Gate", "Fernalla's Chosen", "Eternal Grove" }),
                ("Abyssal", "abl", "Abyssal Lake", 27, 32, new[] { "Lakeborn", "Murkwater", "Deepcurrent", "Blackwater", "Drowned", "Fathom", "Abyssal", "Undertow", "Lakebed Lord's", "Bottomless" }),
                ("PrielPlateau", "prc", "Prielian Cascade", 28, 39, new[] { "Cascade", "Mistfall", "Prielian", "Highwater", "Spraystone", "Rainbow", "Torrent", "Skyfall", "Cascade Lord's", "Eternal Falls" }),
                ("Braxonia", "brx", "Fallen Braxonia", 29, 38, new[] { "Fallen", "Ruinguard", "Ashbanner", "Braxian", "Brokencrown", "Emberwall", "Legion", "Warforged", "Brax's Chosen", "Undying Empire" }),
                ("Jaws", "jaw", "Jaws of Sivakaya", 34, 40, new[] { "Toothed", "Gnasher", "Maw", "Sivakayan Fang", "Bitebound", "Hungering", "Devourer", "Jawbreaker", "Maw of Sivakaya", "Endless Hunger" }),
                ("StowawayPortal", "ssa", "Secluded Sanctuary", 39, 41, new[] { "Sanctuary", "Hidden", "Secluded", "Quietward", "Sheltered", "Hallowgate", "Serene", "Sanctified", "Refuge", "Inner Sanctum" }),
                ("DuskenPortal", "dkp", "Duskenlight Portal", 45, 45, new[] { "Duskgate", "Twilight", "Gloaming", "Duskborn", "Evenfall", "Shadowgate", "Nightfall", "Starless", "Dusk Lord's", "Endless Dusk" })
            };
            foreach (var dungeon in dungeons)
            {
                float middle = (dungeon.Min + dungeon.Max) / 2f;
                yield return new DungeonTable
                {
                    Scene = dungeon.Scene,
                    Prefix = "ar_g_" + dungeon.Code + "_",
                    Name = dungeon.Name,
                    Generic = true,
                    Tiers = dungeon.Tiers,
                    // Island Tomb (level 5) .68, Bonepits (6.5) .78 and Krakengard (12) 1.0 lie on this line.
                    BudgetScale = .45f + .046f * middle,
                    // Wide-range dungeons follow the middle of their range, like their stats.
                    BaseItemLevel = Math.Max(dungeon.Min + 2, (int)Math.Round(middle) - 4),
                    PaintedStyles = Enumerable.Repeat(-1, 10).ToArray(),
                    PreferredGear = PreferredBaseIndex,
                    Families = Enumerable.Range(0, GroupCount).Select(group => new Family(
                        group < GroupBosses ? $"the bosses of {dungeon.Name}" : $"the enemies of {dungeon.Name}",
                        titles[group], group < GroupBosses)).ToArray()
                };
            }
        }

        private static readonly string[] GenericMakers =
        {
            "Warlord's Seal", "Tyrant's Brand", "Crowned Mark", "Victor's Stamp", "Warden's Seal", "Overlord's Sigil", "Matron's Mark",
            "Sentry Rune", "Raider's Notch", "Cult Sigil", "Shadow Stitch", "Hunter's Mark", "Novice Rune", "Plunder Brand", "Watch Rune"
        };

        internal static bool GenericScene(string scene) => Array.Exists(Tables, table => table.Generic && table.Scene == scene);

        // The loot group an enemy belongs to, from its name alone, so it is the same in every session and for every player.
        private static int GroupOf(bool boss, string name)
        {
            uint hash = 2166136261;
            foreach (char character in name ?? "") hash = unchecked((hash ^ character) * 16777619);
            return boss ? (int)(hash % GroupBosses) : GroupBosses + (int)(hash % (GroupCount - GroupBosses));
        }

        private static int GenericFamily(DungeonTable table, NPC npc) =>
            DungeonClear.Combatant(npc) ? GroupOf(DungeonClear.Boss(npc, table.Scene), DungeonClear.BossName(npc)) : -1;
    }
}
