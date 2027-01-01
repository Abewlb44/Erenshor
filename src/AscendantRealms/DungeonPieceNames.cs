using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;

namespace AscendantRealms
{
    // Names and icons of tiered pieces. No name carries a number, and pieces of the same kind in a dungeon tier each get a
    // picture of their own: a different vanilla (or painted) base icon, a different vanilla charm set into a corner, and
    // their own colour over the dungeon's.
    internal static partial class DungeonLoot
    {
        // For an enemy whose gear holds more than one piece of a kind.
        private static readonly string[] Epithets =
        {
            "of Dawn", "of Ruin", "of the Hunt", "of Thorns", "of Whispers", "of the Vigil", "of Cinders", "of the Deep",
            "of Valor", "of Sorrow", "of the Gale", "of Iron", "of Omens", "of the Wilds", "of Glory", "of Dusk",
            "of the Fallen", "of Silence", "of Fury", "of the Crown", "of Ashes", "of Mercy", "of the Lost", "of Triumph"
        };

        private static string PieceName(DungeonTable table, int family, int tier, int visualTier, int entry, int gear, Item template)
        {
            string design = table.Tiers[visualTier - 1], kind = GearName(table, gear, template), title = table.Families[family].Title;
            if (IsSignature(entry)) return $"{design} {SignatureOf(table, tier, SignatureClass(entry), SignatureTurn(entry)).Title} {kind}";
            string name = $"{design} {title} {kind}";
            if (IsPetGear(entry)) return name + " of " + PetProcName(PetProcOf(entry));
            if (IsAttuned(entry))
            {
                int grade = EmpowerGrade(entry, tier);
                // Glowmere's own Tier 7 design is called Radiant too.
                return (grade > 0 && design != GradeNames[grade] ? GradeNames[grade] + " " : "") + name + " " + AttunementOf(entry).Suffix;
            }
            int repeat = Enumerable.Range(0, entry).Count(previous => BaseIndex(table, family, visualTier, previous) == gear);
            if (repeat > 0)
                name += " " + Epithets[(Array.IndexOf(Tables, table) * 5 + visualTier * 7 + family * 11 + gear * 3 + repeat) % Epithets.Length];
            // The last tier's design made with this tier's strength.
            return visualTier == tier ? name : "Reforged " + name;
        }

        // For the live test: every name that says a word twice in a row.
        internal static (int Names, string[] Doubled) DoubledNamesForTest()
        {
            if (!LoadTemplates(GameData.ItemDB)) return (0, Array.Empty<string>());
            int names = 0;
            var doubled = new List<string>();
            foreach (var table in Tables)
                for (int tier = 1; tier <= table.Tiers.Length; tier++)
                    for (int family = 0; family < table.Families.Length; family++)
                    {
                        var entries = Enumerable.Range(0, Bases.Length).Concat(table.Families[family].Boss ? AttunedEntries(table, family, tier) : Enumerable.Empty<int>());
                        foreach (int entry in entries)
                        {
                            int gear = BaseIndex(table, family, tier, entry);
                            if (!(TemplateFor(gear) is Item template)) continue;
                            names++;
                            string name = PieceName(table, family, tier, tier, entry, gear, template);
                            var words = name.Split(' ');
                            if (Enumerable.Range(1, words.Length - 1).Any(i => words[i] == words[i - 1])) doubled.Add($"{table.Name} T{tier}: {name}");
                        }
                    }
            return (names, doubled.Distinct().ToArray());
        }

        // Vanilla has a few different items with one name: all but the first get an epithet.
        private static string PromotedName(DungeonTable table, Item template)
        {
            int same = currentDatabase.ItemDB.Where(item => item != null && item.ItemName == template.ItemName && !string.IsNullOrEmpty(item.Id)
                    && !GeneratedId(item.Id) && string.CompareOrdinal(item.Id, template.Id) < 0).Select(item => item.Id).Distinct().Count();
            return $"{table.Tiers[0]} {template.ItemName}" + (same == 0 ? "" : " " + Epithets[(same - 1) % Epithets.Length]);
        }

        // A piece's place among the pieces that could share its kind and tier.
        private static int IconRank(int family, int entry)
        {
            int group = entry < AttunedEntry ? Math.Min(entry, 99) : entry < SignatureEntry ? 100 + entry - AttunedEntry
                : entry < PetEntry ? 150 + entry - SignatureEntry : entry < SignatureMoreEntry ? 160 : 161 + entry - SignatureMoreEntry;
            return family + group * 15;
        }

        private static Color PieceColor(DungeonTable table, int visualTier, int rank)
        {
            // Golden-ratio steps keep neighbouring pieces far apart on the colour wheel.
            float hue = Mathf.Repeat(Array.IndexOf(Tables, table) * .381966f + visualTier * .137f + rank * .618034f, 1f);
            return Color.HSVToRGB(hue, rank % 3 == 0 ? .85f : rank % 3 == 1 ? .6f : .72f, rank % 2 == 0 ? .95f : .72f);
        }

        // Five shades of the set's own colours, so that two pieces of one kind still differ.
        private static (Color Dark, Color Light) SetShade(RaidSets.Info set, int rank)
        {
            int kind = (rank % 5 + 5) % 5;
            Color Turn(Color color, float hue, float strong, float bright)
            {
                Color.RGBToHSV(color, out float h, out float s, out float v);
                return Color.HSVToRGB(Mathf.Repeat(h + hue, 1f), Mathf.Clamp01(s * strong), Mathf.Clamp01(v * bright));
            }
            float turn = new[] { 0f, .045f, -.045f, .02f, 0f }[kind], strength = new[] { 1f, .75f, 1.1f, 1.2f, .35f }[kind], light = new[] { 1f, 1.2f, .8f, .55f, 1f }[kind];
            return (Turn(set.Dark, turn, strength, light), Turn(set.Light, turn, kind == 4 ? .6f : 1f + kind * .25f, kind == 3 ? .85f : 1f));
        }

        private static Sprite PieceIcon(DungeonTable table, int visualTier, int gear, Item template, KrakengardRelicProfile appearance, int powerTier)
        {
            int rank = IconRank(appearance.Family, appearance.Entry), place = TierSlot(table, visualTier);
            var pool = IconPool(gear, template);
            Sprite source = null;
            // Tiers with painted art show it on every third piece; the others use vanilla icons, so the painting stays special.
            int painted = table.PaintedStyles[visualTier - 1];
            // What is held looks like its picture, so that one is always of the model in the hand.
            if (Category(gear) == 0) source = HeldModelOf(table, visualTier, gear, template, rank).ItemIcon;
            else if (gear < 16 && (painted >= 0 && rank % 3 == 0 || pool.Length == 0)) source = KrakengardArt.Gear(appearance, powerTier, painted);
            if (source == null && pool.Length > 0) source = pool[(place + rank) % pool.Length];
            if (source == null) return null;
            var charmPool = Charms();
            var charm = charmPool.Length == 0 ? null : charmPool[(place * 5 + gear * 3 + rank * 7 + rank / charmPool.Length
                // A raid's attuned pieces would otherwise carry the charm of an ordinary one.
                + (table.Raid && rank >= 1500 ? 3 : 0)) % charmPool.Length];
            string key = $"{table.Prefix}{visualTier}_{gear}_{appearance.Family}_{appearance.Entry}_{(appearance.Boss ? 1 : 0)}_{powerTier}";
            // A raid's armor is a set, and looks like one.
            if (table.Raid && Array.IndexOf(SetSlots, template.RequiredSlot) >= 0 && RaidSets.Of(table.Scene) is RaidSets.Info set)
                return KrakengardArt.Fused(key, source, charm, DungeonColor(table, visualTier), PieceColor(table, visualTier, rank), rank % 4 >= 2, appearance, powerTier, SetShade(set, rank + visualTier));
            return KrakengardArt.Fused(key, source, charm, DungeonColor(table, visualTier), PieceColor(table, visualTier, rank), rank % 4 >= 2, appearance, powerTier);
        }

        private static int PromotedRank(Item template)
        {
            uint hash = 2166136261;
            foreach (char character in template.Id) hash = unchecked((hash ^ character) * 16777619);
            return (int)(hash % 9973);
        }

        // A vanilla item made into Tier 1 loot: its icon in a colour of its own, with a charm. What is held gets another model too.
        private static Sprite PromotedIcon(DungeonTable table, Item template)
        {
            if (template.ItemIcon == null) return null;
            int rank = PromotedRank(template);
            var model = HeldKind(template) ? HeldModelAt(template, 1, Array.IndexOf(Tables, table), rank) : template;
            var charmPool = Charms();
            var charm = charmPool.Length == 0 ? null : charmPool[(rank + Array.IndexOf(Tables, table)) % charmPool.Length];
            return KrakengardArt.Fused($"{table.Prefix}promoted_{template.Id}", model.ItemIcon, charm, DungeonColor(table, 1),
                PieceColor(table, 1, rank), rank % 4 >= 2, new KrakengardRelicProfile(0, 1, 0, 0, false), 1);
        }

        // items=1 in the live test: checks every name for numbers and repeats, compares the icons of every kind of gear in one
        // or two tiers of each dungeon pixel by pixel, and draws them.
        private const int AuditEntries = 14;

        internal static (int Numbered, int Repeated, int Alike) WriteItemAudit(string folder)
        {
            Directory.CreateDirectory(folder);
            Drop(Tables[0], 0, 1, 0);
            var report = new StringBuilder();
            int names = 0, numbered = 0, repeated = 0;
            var gearItems = GameData.ItemDB.ItemDB.Where(item => item != null && Gear(item)).GroupBy(item => item.Id).Select(group => group.First()).ToArray();
            IEnumerable<(int Family, int Entry, bool Previous)> Pieces(DungeonTable table, int tier)
            {
                for (int family = 0; family < table.Families.Length; family++)
                {
                    bool boss = table.Families[family].Boss;
                    for (int entry = 0; entry < AuditEntries; entry++)
                    {
                        yield return (family, entry, false);
                        if (!boss && tier > 1) yield return (family, entry, true);
                    }
                    if (!boss) continue;
                    foreach (int entry in AttunedEntries(table, family, tier)) yield return (family, entry, false);
                    yield return (family, PetEntryOf(table, family, tier), false);
                    if (family == SignatureFamily(table))
                        foreach (int entry in AllSignatureEntries) yield return (family, entry, false);
                }
            }
            foreach (var table in Tables)
            {
                var seen = new Dictionary<string, string>();
                void Name(string name, string where)
                {
                    names++;
                    if (name.Any(char.IsDigit)) { if (numbered++ < 40) report.AppendLine("NUMBER: " + name); }
                    if (seen.TryGetValue(name, out string other)) { if (repeated++ < 40) report.AppendLine($"REPEAT: {name} ({other} and {where})"); }
                    else seen[name] = where;
                }
                for (int tier = 1; tier <= 10; tier++)
                    foreach (var (family, entry, previous) in Pieces(table, tier))
                    {
                        int visual = previous ? tier - 1 : tier, gear = BaseIndex(table, family, visual, entry);
                        Name(PieceName(table, family, tier, visual, entry, gear, TemplateFor(gear)), $"T{tier} {family}/{entry}{(previous ? "p" : "")}");
                    }
                foreach (var item in gearItems) Name(PromotedName(table, item), "promoted " + item.Id);
                foreach (var item in AllLevelPieces(table.Scene)) Name(item.ItemName, "levelling " + item.Id);
            }
            report.Insert(0, $"NAMES: {names} checked, {numbered} with a number, {repeated} repeated within a dungeon\n");

            int icons = 0, alike = 0;
            var closest = new List<(float Difference, string Pair)>();
            foreach (var (index, tier) in Enumerable.Range(0, Tables.Length).Select(i => (i, 1 + i * 7 % 10)).Concat(new[] { (0, 8), (1, 6) }))
            {
                var table = Tables[index];
                var groups = new SortedDictionary<int, List<(string Name, Color32[] Pixels)>>();
                foreach (var (family, entry, previous) in Pieces(table, tier).Where(piece => piece.Entry < 4 || piece.Entry >= AttunedEntry))
                {
                    var item = Drop(table, family, tier, entry, previous);
                    if (item?.ItemIcon == null) { report.AppendLine($"NO ICON: {table.Name} T{tier} {family}/{entry}"); continue; }
                    int gear = BaseIndex(table, family, previous ? tier - 1 : tier, entry);
                    if (!groups.TryGetValue(gear, out var list)) groups[gear] = list = new List<(string, Color32[])>();
                    list.Add((item.ItemName, KrakengardArt.ReadSprite(item.ItemIcon)));
                    icons++;
                }
                foreach (var group in groups)
                    for (int a = 0; a < group.Value.Count; a++)
                    for (int b = a + 1; b < group.Value.Count; b++)
                    {
                        float difference = IconDifference(group.Value[a].Pixels, group.Value[b].Pixels);
                        if (difference < 12f) alike++;
                        closest.Add((difference, $"{group.Value[a].Name} / {group.Value[b].Name}"));
                    }
                const int columns = 24;
                var sheet = new Color32[columns * Cell * groups.Count * Cell];
                int row = groups.Count;
                foreach (var group in groups)
                {
                    row--;
                    for (int column = 0; column < Math.Min(columns, group.Value.Count); column++)
                        for (int y = 0; y < Cell; y++)
                            Array.Copy(group.Value[column].Pixels, y * Cell, sheet, (row * Cell + y) * columns * Cell + column * Cell, Cell);
                }
                for (int i = 0; i < sheet.Length; i++) sheet[i] = Color32.Lerp(new Color32(38, 38, 44, 255), new Color32(sheet[i].r, sheet[i].g, sheet[i].b, 255), sheet[i].a / 255f);
                Save(Path.Combine(folder, $"icons-{index}-T{tier}.png"), sheet, columns * Cell, groups.Count * Cell);
            }
            report.Insert(0, $"ICONS: {icons} drawn, {alike} pairs of one kind too alike\n");
            report.AppendLine("Closest pairs (average colour difference out of 255):");
            foreach (var (difference, pair) in closest.OrderBy(pair => pair.Difference).Take(12)) report.AppendLine($"  {difference:0.0} {pair}");
            File.WriteAllText(Path.Combine(folder, "audit.txt"), report.ToString());
            return (numbered, repeated, alike);
        }

        // Average colour difference over the pixels either icon covers.
        private static float IconDifference(Color32[] first, Color32[] second)
        {
            long sum = 0; int covered = 0;
            for (int i = 0; i < first.Length; i++)
            {
                if (first[i].a < 40 && second[i].a < 40) continue;
                covered++;
                sum += Math.Abs(first[i].r * first[i].a / 255 - second[i].r * second[i].a / 255) + Math.Abs(first[i].g * first[i].a / 255 - second[i].g * second[i].a / 255)
                    + Math.Abs(first[i].b * first[i].a / 255 - second[i].b * second[i].a / 255);
            }
            return covered == 0 ? 0f : sum / (3f * covered);
        }
    }
}