using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEngine;

namespace AscendantRealms
{
    internal static class TravelZones
    {
        internal enum Category { World, Dungeon, Raid }

        internal sealed class Area
        {
            internal readonly string Scene, Name;
            internal readonly Category Kind;
            internal readonly int MinLevel, MaxLevel;
            internal readonly Vector3 Entrance;
            internal readonly float Heading;
            internal readonly bool Sun;

            internal Area(string[] fields)
            {
                Scene = fields[0];
                Name = fields[1];
                Kind = (Category)Enum.Parse(typeof(Category), fields[2]);
                MinLevel = int.Parse(fields[3], CultureInfo.InvariantCulture);
                MaxLevel = int.Parse(fields[4], CultureInfo.InvariantCulture);
                Entrance = new Vector3(Number(fields[5]), Number(fields[6]), Number(fields[7]));
                Heading = Number(fields[8]);
                Sun = fields[9] == "1";
            }

            internal string Levels => MinLevel == 0 ? "No combat mobs" : MinLevel == MaxLevel
                ? $"Mob level {MinLevel}" : $"Mob levels {MinLevel}–{MaxLevel}";
        }

        private static readonly Lazy<Dictionary<string, Area>> Catalog = new Lazy<Dictionary<string, Area>>(Load);
        internal static IEnumerable<Area> All => Catalog.Value.Values;
        internal static Area Find(string scene) => scene != null && Catalog.Value.TryGetValue(scene, out var area) ? area : null;

        private static float Number(string value) => float.Parse(value, CultureInfo.InvariantCulture);

        private static Dictionary<string, Area> Load()
        {
            var result = new Dictionary<string, Area>(StringComparer.Ordinal);
            try
            {
                using (var stream = typeof(TravelZones).Assembly.GetManifestResourceStream("AscendantRealms.TravelZones.txt"))
                using (var reader = new StreamReader(stream))
                {
                    for (string line; (line = reader.ReadLine()) != null;)
                    {
                        if (string.IsNullOrWhiteSpace(line) || line.StartsWith("#", StringComparison.Ordinal)) continue;
                        var fields = line.Split(new[] { '|' });
                        var area = new Area(fields);
                        if (area.MinLevel < 0 || area.MaxLevel < area.MinLevel)
                            throw new InvalidDataException("Invalid mob range for " + area.Scene);
                        result.Add(area.Scene, area);
                    }
                }
            }
            catch (Exception ex) when (ex is IOException || ex is FormatException || ex is ArgumentException
                || ex is IndexOutOfRangeException || ex is OverflowException)
            {
                Debug.LogError("[AscendantRealms] Could not read the zone travel catalog. " + ex);
            }
            return result;
        }
    }
}
