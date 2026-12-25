using System;
using System.Collections.Generic;
using System.Linq;

namespace AscendantRealms
{
    // What an area pays: gear from its own and the surrounding dungeons, three stats its scrolls are for, and one thing it pays
    // more of than others. The contract boards, the seal shops and the zone journals all go by it.
    internal static class AreaRewards
    {
        internal enum Extra { Gold, Essence, Materials, Seals, Experience, Scrolls }

        // Which zones lead into each other, as in the game.
        private static readonly string[] Roads =
        {
            "Tutorial Stowaway", "Stowaway ShiveringStep StowawayPortal SaltedStrand", "ShiveringStep ShiveringTomb ShiveringTomb2", "Bonepits Willowwatch",
            "Vitheo Krakengard Brake", "Brake Azure FernallaField", "FernallaField BloomingSepulcher FernallaPortal Rottenfoot Underspine Willowwatch",
            "Underspine Willowwatch", "SaltedStrand Azure Braxonian Elderstone", "Elderstone Rottenfoot", "Azure Undercity VitheosEnd SummerEvent Reliquary",
            "Rottenfoot Silkengrass", "Braxonian Blight Braxonia Silkengrass Duskenlight", "Silkengrass Abyssal Loomingwood Ripper Windwashed",
            "Loomingwood Malaroth Ripper Soluna", "Duskenlight DuskenPortal Jaws Windwashed", "Windwashed Malaroth PrielPlateau Rockshade",
            "Blight AzynthiClear", "AzynthiClear Azynthi", "Azynthi Jaws", "Malaroth Glowmere Soluna", "Soluna Glowmere", "Ripper Abyssal RipperPortal", "VitheosEnd BloomingSepulcher"
        };
        private static readonly Dictionary<string, HashSet<string>> links = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        private static readonly Dictionary<string, string[]> around = new Dictionary<string, string[]>(StringComparer.Ordinal);
        internal const float ExtraShare = 1.75f;

        static AreaRewards()
        {
            void Link(string from, string to)
            {
                if (!links.TryGetValue(from, out var known)) links[from] = known = new HashSet<string>(StringComparer.Ordinal);
                known.Add(to);
            }
            foreach (var road in Roads.Select(entry => entry.Split(' ')))
                foreach (string to in road.Skip(1)) { Link(road[0], to); Link(to, road[0]); }
        }

        internal static IEnumerable<string> Neighbours(string scene) => scene != null && links.TryGetValue(scene, out var known) ? known : Enumerable.Empty<string>();

        // The dungeons with gear of their own in and around an area, nearest first: next door, and one zone further while there
        // are fewer than three. The search goes on until there are two.
        internal static string[] Around(string scene)
        {
            if (scene == null) return Array.Empty<string>();
            if (around.TryGetValue(scene, out var known)) return known;
            var seen = new HashSet<string>(StringComparer.Ordinal) { scene };
            var ring = new List<string> { scene };
            var found = new List<string>();
            for (int step = 0; ring.Count > 0 && (step < 2 || step == 2 && found.Count < 3 || found.Count < 2); step++)
            {
                found.AddRange(ring.Where(name => DungeonLoot.HasTable(name) && (name == scene || !DungeonClear.IsRaid(name))).OrderBy(name => TravelZones.Find(name)?.MinLevel ?? 0));
                ring = ring.SelectMany(Neighbours).Where(seen.Add).ToList();
            }
            return around[scene] = found.ToArray();
        }

        // Those a character of this level can fight in; the dungeon nearest the level when there are none.
        internal static string[] Paying(string scene, int level)
        {
            var fit = Around(scene).Where(name => (TravelZones.Find(name)?.MinLevel ?? 0) <= level + 3).ToArray();
            return fit.Length > 0 ? fit : new[] { DungeonContracts.BestDungeon(level) }.Where(name => name != null).ToArray();
        }

        // One of them. A dungeon's own gear comes three times in five.
        internal static string From(string scene, long seed, int level)
        {
            var paying = Paying(scene, level);
            if (paying.Length == 0) return null;
            long roll = Math.Abs(seed);
            if (paying.Length == 1 || paying[0] == scene && roll % 5 < 3) return paying[0];
            int first = paying[0] == scene ? 1 : 0;
            return paying[first + (int)(roll / 5 % (paying.Length - first))];
        }

        private static readonly Dictionary<string, int> places = TravelZones.All.Select((area, index) => (area.Scene, index)).ToDictionary(entry => entry.Scene, entry => entry.index, StringComparer.Ordinal);
        internal static int Place(string scene) => scene != null && places.TryGetValue(scene, out int place) ? place : 0;

        internal static Extra ExtraOf(string scene) => (Extra)(Place(scene) % 6);

        internal static float Share(string scene, Extra extra) => scene != null && ExtraOf(scene) == extra ? ExtraShare : 1f;

        internal static string ExtraName(string scene) => ExtraOf(scene) switch
        {
            Extra.Gold => "gold",
            Extra.Essence => "essence",
            Extra.Materials => "enchanting materials",
            Extra.Seals => "seals",
            Extra.Experience => "experience",
            _ => "stat scrolls"
        };

        private static readonly Dictionary<string, int[]> stats = new Dictionary<string, int[]>(StringComparer.Ordinal);

        // The three stats an area's scrolls are for.
        internal static int[] Stats(string scene)
        {
            if (stats.TryGetValue(scene ?? "", out var known)) return known;
            var random = new System.Random(DungeonContracts.StableHash("scrolls " + scene));
            return stats[scene ?? ""] = Enumerable.Range(0, FusionGameplay.StatScrollStats).OrderBy(_ => random.Next()).Take(3).OrderBy(stat => stat).ToArray();
        }

        internal static string List(IEnumerable<string> names)
        {
            var all = names.ToArray();
            return all.Length < 2 ? string.Concat(all) : string.Join(", ", all.Take(all.Length - 1)) + " and " + all.Last();
        }

        internal static string StatNames(string scene) => List(Stats(scene).Select(FusionGameplay.StatScrollStatName));
        internal static string DungeonNames(string scene, int level) => List(Paying(scene, level).Select(DungeonContracts.ZoneName));
    }
}
