using System;
using System.Collections.Generic;
using System.Linq;

namespace AscendantRealms
{
    internal static class SpellLineProgression
    {
        // These native lines represent repeated upgrades to the same effect. Broad lines
        // such as Healing and Direct_Damage instead use the explicitly related spells below.
        private static readonly HashSet<string> UpgradeLines = new HashSet<string>(StringComparer.Ordinal)
        {
            "Arc_Element_DOT", "Arc_Other_Debuff", "Arc_Poison_DOT", "Attack_Speed_Debuff",
            "Bard_AC_Debuff", "Bard_Armor", "Bard_Channeling_Buff", "Bard_DOT", "Bard_Haste",
            "Bard_ManaRegen", "Bard_Resist_Debuff", "Bard_Sleep", "Bard_Stat_Buff", "Bard_Weapon_Buff",
            "Charm", "Dru_Element_DOT", "Dru_Poison_DOT", "Dru_Void_DOT", "Duel_Other_Debuff",
            "Duel_Void_DOT", "Duelist_Armor_Pen", "Global_Magic_Debuff", "Reav_Fear", "Reav_Movespeed",
            "Reav_Suffering", "Reav_VoidDOT", "Shield", "Sleep", "Stormcaller_Magic_DOT",
            "Stormcaller_Move_Debuff", "Stun"
        };

        private static readonly string[][] NamedLines =
        {
            new[] { "15096861", "22661712", "29107089", "12078592", "48636496", "31103868", "32664608", "7363328" }, // single-target heals
            new[] { "10384062", "1008170", "70564542" }, // group heals
            new[] { "ar_minor_regeneration", "9265597", "61800508", "49860096" }, // single-target regeneration
            new[] { "81868324", "70424464|55369075", "24045294" }, // area lightning
            new[] { "49478191", "9592596", "29935488", "66845678" }, // Blast of Thorns
            new[] { "5998729", "10488989", "4847296" }, // lifetaps
            new[] { "67599726", "19869075" }, // Moon Bolt
            new[] { "29013304", "30304566" }, // Celestial Pull
            new[] { "7180815", "2588378", "13143840", "33916388", "1133865|52306890" }, // Stormcaller single-target magic
            new[] { "34664684", "6047104", "81596368", "17310485" }, // Brax
            new[] { "13758096", "4343577", "1572320" }, // Arcanist ice nukes
            new[] { "1992694", "8726963", "9936477", "9297708" }, // Reaver void nukes
            new[] { "54184180", "32156862", "19059884", "6048821" }, // Reaver mutual damage
            new[] { "51193140", "8349960", "2411208" }, // Reaver life for mana
            new[] { "1370645", "19255664" }, // Bard attack debuffs
            new[] { "24210560", "2671363" }, // Bard Dissonance
            new[] { "481344", "33843824" }, // Bard Harmony
            new[] { "10177749", "2347264", "63129814", "3103395", "39318142" }, // Bard sonic
            new[] { "35300070", "15277178", "51073984", "57220360" }, // Bard pitch
            new[] { "62028095", "2616792", "145935", "11519235", "39601813", "6381568" } // Bard single-target heal
        };

        private static readonly int[] Growth = { 0, 16, 27, 35, 41, 46, 49, 51 };
        private static readonly Dictionary<string, int> Steps = new Dictionary<string, int>(StringComparer.Ordinal);
        private static Spell[] indexed;

        internal static int Step(Spell spell)
        {
            if (spell == null || spell.WornEffect || spell.UsedBy == null || spell.UsedBy.Count == 0) return 0;
            string key = FusionGameplay.SpellKey(spell);
            if (key == null) return 0;
            var spells = SpellConstellations.Catalog();
            if (!ReferenceEquals(indexed, spells)) Index(spells);
            return Steps.TryGetValue(key, out int step) ? step : 0;
        }

        private static void Index(Spell[] spells)
        {
            indexed = spells;
            Steps.Clear();
            var learned = spells.Where(spell => spell.RequiredLevel > 0 && spell.UsedBy != null && spell.UsedBy.Count > 0).ToArray();
            foreach (var line in learned.Where(spell => UpgradeLines.Contains(spell.Line.ToString()))
                .GroupBy(spell => (spell.Line, spell.Type, spell.GroupEffect)))
            {
                foreach (var spell in line)
                    Steps[FusionGameplay.SpellKey(spell)] = line.Where(earlier => earlier.RequiredLevel < spell.RequiredLevel
                        && earlier.UsedBy.Intersect(spell.UsedBy).Any()).Select(earlier => earlier.RequiredLevel).Distinct().Count();
            }

            var byKey = learned.ToDictionary(FusionGameplay.SpellKey);
            foreach (var line in NamedLines)
            {
                var previous = new List<Spell[]>();
                foreach (string alternatives in line)
                {
                    var entries = alternatives.Split('|').Select(id => byKey.TryGetValue("spell_" + id, out var spell) ? spell : null)
                        .Where(spell => spell != null).Distinct().ToArray();
                    foreach (var spell in entries)
                        Steps[FusionGameplay.SpellKey(spell)] = previous.Count(group => group.Any(earlier =>
                            earlier.RequiredLevel < spell.RequiredLevel && earlier.UsedBy.Intersect(spell.UsedBy).Any()));
                    previous.Add(entries);
                }
            }
        }

        private static int GrowthAt(int step) => Growth[Math.Min(step, Growth.Length - 1)];

        internal static float DamagePercent(Spell spell, int rank) =>
            FusionGameplay.DamagePercent(rank) + GrowthAt(Step(spell)) * rank / 10f;

        internal static int HealingPercent(Spell spell, int rank) =>
            FusionLedger.HealingPercent(rank) + (GrowthAt(Step(spell)) * rank + 15) / 30;

        internal static int BuffPotency(Spell spell, int rank) => (GrowthAt(Step(spell)) * rank + 10) / 20;

        internal static int PerkPower(Spell spell, int rank) => (GrowthAt(Step(spell)) * (rank / 2) + 10) / 20;

        internal static int PerkStrength(Spell spell) => Math.Min(3, Step(spell));
    }
}
