using System;
using System.Collections.Generic;
using System.IO;

namespace AscendantRealms
{
    internal sealed class AtlasRankPreview
    {
        internal static readonly string[] RankLabels = { "Base", "+1", "+2", "+3", "+4", "+5", "+6", "+7", "+8", "+9", "+10" };
        private static readonly Dictionary<(int Branch, int Node), AtlasRankPreview> entries = Load();

        internal string Name { get; }
        internal string Spell { get; }
        internal string SpellId { get; }
        internal bool IsAbility => Spell.Length == 0;
        private readonly string[] effects;

        private AtlasRankPreview(string name, string spell, string spellId, string[] effects)
        {
            Name = name;
            Spell = spell;
            SpellId = spellId;
            this.effects = effects;
        }

        internal string Effect(int rank) => effects[Math.Min(rank, effects.Length - 1)];

        internal static AtlasRankPreview Find(int branch, int node)
        {
            entries.TryGetValue((branch, node), out var preview);
            return preview;
        }

        private static Dictionary<(int, int), AtlasRankPreview> Load()
        {
            var result = new Dictionary<(int, int), AtlasRankPreview>();
            using (var stream = typeof(AtlasRankPreview).Assembly.GetManifestResourceStream("AscendantRealms.AtlasRankPreviews.txt"))
            using (var reader = new StreamReader(stream))
            {
                string line;
                int branch = -1;
                while ((line = reader.ReadLine()) != null)
                {
                    if (line.Length == 0) continue;
                    if (line.StartsWith("# ", StringComparison.Ordinal))
                    {
                        branch = Array.IndexOf(GrandAtlas.Specs, line.Substring(2));
                        if (branch < 0) throw new InvalidDataException("Unknown Atlas constellation: " + line);
                        continue;
                    }
                    var fields = line.Split('|');
                    if (branch < 0 || fields.Length != 10 || !int.TryParse(fields[0], out int node)
                        || node < 12 || node > 19 || (fields[2].Length == 0) != (node >= 18)
                        || (fields[3].Length == 0) != (node >= 18) || (node < 18 && !int.TryParse(fields[3], out _)))
                        throw new InvalidDataException("Invalid Atlas rank preview: " + line);
                    var effects = new string[6];
                    Array.Copy(fields, 4, effects, 0, effects.Length);
                    result.Add((branch, node), new AtlasRankPreview(fields[1], fields[2], fields[3], effects));
                }
            }
            return result;
        }
    }
}
