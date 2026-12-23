using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace AscendantRealms
{
    internal static partial class EquipmentEnchantments
    {
        internal enum Primary { None, Strength, Endurance, Dexterity, Agility, Intelligence, Wisdom, Charisma }

        private static readonly Primary[] PrimaryPool = ((Primary[])Enum.GetValues(typeof(Primary))).Skip(1).ToArray();
        private static readonly int[] PrimaryByTier = { 0, 2, 4, 6, 10, 15, 21, 28, 37, 48, 60 };
        private static readonly int[] SpellPowerByTier = { 0, 2, 4, 6, 12, 18, 21, 24, 27, 31, 36 };
        private static readonly Dictionary<string, int> SpellPower = new Dictionary<string, int>(StringComparer.Ordinal);
        private static Class tertiaryClass;
        private static Spell[] tertiaryPool = Array.Empty<Spell>();

        internal static int PrimaryAmount(int tier) => PrimaryByTier[tier];
        internal static int TertiaryAmount(int tier) => SpellPowerByTier[tier];

        private static void ApplyPrimary(Item item, Primary primary, int tier, int hands)
        {
            int amount = PrimaryAmount(tier) * hands;
            switch (primary)
            {
                case Primary.Strength: item.Str += amount; break;
                case Primary.Endurance: item.End += amount; break;
                case Primary.Dexterity: item.Dex += amount; break;
                case Primary.Agility: item.Agi += amount; break;
                case Primary.Intelligence: item.Int += amount; break;
                case Primary.Wisdom: item.Wis += amount; break;
                case Primary.Charisma: item.Cha += amount; break;
            }
        }

        private static int PrimaryValue(Item item, Primary primary)
        {
            switch (primary)
            {
                case Primary.Strength: return item.Str;
                case Primary.Endurance: return item.End;
                case Primary.Dexterity: return item.Dex;
                case Primary.Agility: return item.Agi;
                case Primary.Intelligence: return item.Int;
                case Primary.Wisdom: return item.Wis;
                case Primary.Charisma: return item.Cha;
                default: return 0;
            }
        }

        internal static string DescribePrimary(Primary primary, int tier, bool includeSlot = true, int hands = 1) =>
            (includeSlot ? "Primary · " : "") + (primary == Primary.None ? "Unrolled" : $"+{PrimaryAmount(tier) * hands} base {primary}");

        internal static string DescribeItemPrimary(Item item, int quality, Primary primary, int tier)
        {
            if (primary == Primary.None) return "Unrolled";
            var (basis, bonus) = PrimaryItemValues(item, quality, primary, tier);
            return $"{primary} {BracketedStat(basis, bonus)}";
        }

        internal static (int Base, int Bonus) PrimaryItemValues(Item item, int quality, Primary primary, int tier)
        {
            int current = PrimaryValue(item, primary);
            int basis = item.CalcStat(current - PrimaryAmount(tier) * Hands(item), quality);
            return (basis, item.CalcStat(current, quality) - basis);
        }

        internal static string DescribeTertiary(string spellId, int tier, bool includeSlot = true, int rank = 0, int hands = 1)
        {
            string prefix = includeSlot ? "Tertiary · " : "";
            if (string.IsNullOrEmpty(spellId)) return prefix + "Unrolled";
            string name = FusionGameplay.SpellNameFromId(spellId);
            return $"{prefix}+{TertiaryAmount(tier) * hands * EquipmentFusion.Power(rank):0.#}% {name} damage";
        }

        internal static string EnchantedNameSuffix(Kind kind, int tier) => $" [{Name(kind)} {Roman(tier)}]";

        internal static string AffixLore(Kind kind, int tier, Primary primary, string spellId, int hands = 1) =>
            AtlasTextSection.Rich(new[] { new AtlasTextSection("Enchantments", DescribePrimary(primary, tier, hands: hands),
                "Secondary · " + Description(kind, tier, hands: hands), DescribeTertiary(spellId, tier, hands: hands)) });

        private static Primary RollPrimary(Primary current)
        {
            var choices = PrimaryPool.Where(candidate => candidate != current).ToArray();
            return choices[UnityEngine.Random.Range(0, choices.Length)];
        }

        internal static string[] TertiaryOptions(string current)
        {
            var player = GameData.PlayerStats;
            if (!FusionTestSession.IsActive(player)) return Array.Empty<string>();
            if (tertiaryClass != player.CharacterClass || tertiaryPool.Length == 0)
            {
                tertiaryClass = player.CharacterClass;
                tertiaryPool = FusionGameplay.EnchantableSpells().Where(spell => ValidSpellId(spell.Id))
                    .GroupBy(FusionGameplay.SpellKey, StringComparer.Ordinal).Select(group => group.First()).ToArray();
            }
            string currentKey = string.IsNullOrEmpty(current) ? null
                : FusionGameplay.SpellKey(GameData.SpellDatabase?.GetSpellByID(current));
            return tertiaryPool.Where(spell => spell.Id != current && (currentKey == null || FusionGameplay.SpellKey(spell) != currentKey))
                .Select(spell => spell.Id).ToArray();
        }

        private static string RollSpell(string current)
        {
            string[] choices = TertiaryOptions(current);
            return choices.Length == 0 ? current : choices[UnityEngine.Random.Range(0, choices.Length)];
        }

        internal static float SpellDamage(Stats stats, string spellId) => !string.IsNullOrEmpty(spellId)
            && RefreshBonuses(stats) && SpellPower.TryGetValue(spellId, out int percent) ? percent : 0f;

        internal static string[] EnchantedSpells(Stats stats) => RefreshBonuses(stats) ? SpellPower.Keys.ToArray() : Array.Empty<string>();

        private static bool ValidSpellId(string id) => !string.IsNullOrEmpty(id) && id.Length <= 48 && id.All(ch =>
            ch >= '0' && ch <= '9' || ch >= 'a' && ch <= 'z' || ch >= 'A' && ch <= 'Z' || ch == '_');
    }
}
