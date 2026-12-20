using System;
using System.Linq;
using UnityEngine;

namespace AscendantRealms
{
    // Attuned boss gear: on top of its normal drops, every boss offers three pieces per Heroic Tier built for a
    // style of play (a weapon, an armor piece and a jewel, each with its own attunement). An attunement adds a
    // damage type or spell family bonus, so the piece suits the trees that use it: fire, frost, lightning,
    // arcane, magic, poison, void, blood, water, physical, pets, healing, buffs, damage over time, auras or guarding.
    internal static partial class DungeonLoot
    {
        // Saved in item IDs as the entry: 200 + piece * 16 + attunement. Never reorder or remove attunements.
        private const int AttunedEntry = 200, AttunedPieces = 3;
        internal const float AttunedDropChance = .5f;

        private sealed class Attunement
        {
            internal readonly string Suffix;
            internal readonly AtlasStat Primary, Secondary;
            internal readonly int[] Weapons;
            internal readonly EquipmentEnchantments.Primary Attribute;
            internal Attunement(string suffix, AtlasStat primary, AtlasStat secondary, int[] weapons, EquipmentEnchantments.Primary attribute)
            {
                Suffix = suffix; Primary = primary; Secondary = secondary; Weapons = weapons; Attribute = attribute;
            }
        }

        private static readonly Attunement[] Attunements =
        {
            new Attunement("of Embers", AtlasStat.FireDamage, AtlasStat.CastSpeed, new[] { 1, 5 }, EquipmentEnchantments.Primary.Intelligence),
            new Attunement("of Rime", AtlasStat.FrostDamage, AtlasStat.Mana, new[] { 5, 1 }, EquipmentEnchantments.Primary.Intelligence),
            new Attunement("of the Storm", AtlasStat.LightningDamage, AtlasStat.SpellCriticalChance, new[] { 1, 2 }, EquipmentEnchantments.Primary.Intelligence),
            new Attunement("of the Arcane", AtlasStat.ArcaneDamage, AtlasStat.ManaRegeneration, new[] { 5, 1 }, EquipmentEnchantments.Primary.Intelligence),
            new Attunement("of Sorcery", AtlasStat.MagicDamage, AtlasStat.SpellDamage, new[] { 1, 5 }, EquipmentEnchantments.Primary.Intelligence),
            new Attunement("of Venom", AtlasStat.PoisonDamage, AtlasStat.PeriodicDamage, new[] { DaggerBase, 2 }, EquipmentEnchantments.Primary.Dexterity),
            new Attunement("of the Void", AtlasStat.VoidDamage, AtlasStat.MeleeDamage, new[] { 0, TwoHandedBase }, EquipmentEnchantments.Primary.Strength),
            new Attunement("of Blood", AtlasStat.BloodDamage, AtlasStat.Regeneration, new[] { 3, TwoHandedBase }, EquipmentEnchantments.Primary.Strength),
            new Attunement("of Tides", AtlasStat.WaterDamage, AtlasStat.Healing, new[] { 5, ShieldBase }, EquipmentEnchantments.Primary.Wisdom),
            new Attunement("of the Blade", AtlasStat.MeleeDamage, AtlasStat.Recovery, new[] { 0, TwoHandedBase, 3, DaggerBase }, EquipmentEnchantments.Primary.Strength),
            new Attunement("of the Pack", AtlasStat.CompanionDamage, AtlasStat.CompanionGuard, new[] { 4, 5 }, EquipmentEnchantments.Primary.Charisma),
            new Attunement("of Mending", AtlasStat.Healing, AtlasStat.ManaEfficiency, new[] { 5, ShieldBase }, EquipmentEnchantments.Primary.Wisdom),
            new Attunement("of Blessings", AtlasStat.BuffPotency, AtlasStat.BuffDuration, new[] { ShieldBase, 5 }, EquipmentEnchantments.Primary.Wisdom),
            new Attunement("of Withering", AtlasStat.PeriodicDamage, AtlasStat.SpellDamage, new[] { 1, DaggerBase }, EquipmentEnchantments.Primary.Intelligence),
            new Attunement("of Radiance", AtlasStat.AuraPotency, AtlasStat.Healing, new[] { ShieldBase, 0 }, EquipmentEnchantments.Primary.Wisdom),
            new Attunement("of the Bulwark", AtlasStat.Guard, AtlasStat.Armor, new[] { ShieldBase, 0 }, EquipmentEnchantments.Primary.Endurance)
        };

        private static bool IsAttuned(int entry) => entry >= AttunedEntry && entry < AttunedEntry + AttunedPieces * 16;
        private static int AttunedPiece(int entry) => (entry - AttunedEntry) / 16;
        private static Attunement AttunementOf(int entry) => Attunements[(entry - AttunedEntry) % 16];

        // The three attuned pieces a boss offers at a tier: each a different attunement, spread over bosses and tiers.
        private static int[] AttunedEntries(DungeonTable table, int family, int tier)
        {
            int seed = Array.IndexOf(Tables, table) * 131 + family * 31 + tier * 17;
            return Enumerable.Range(0, AttunedPieces).Select(piece => AttunedEntry + piece * 16 + (seed + piece * 5) % 16).ToArray();
        }

        // Piece 0 is a weapon of the attunement's style, piece 1 armor, piece 2 jewelry.
        private static int AttunedGear(int family, int tier, int entry)
        {
            var attunement = AttunementOf(entry);
            int index = (entry - AttunedEntry) % 16;
            return AttunedPiece(entry) switch
            {
                0 => attunement.Weapons[(tier + family) % attunement.Weapons.Length],
                1 => Armor(tier + index + family),
                _ => JewelryBases[(tier + index) % JewelryBases.Length]
            };
        }

        private static int AttunedPrimary(int tier) => Mathf.RoundToInt(1.5f + .85f * tier);
        private static int AttunedSecondary(int tier) => Math.Max(1, AttunedPrimary(tier) / 2);

        private static string StatName(AtlasStat stat) => stat switch
        {
            AtlasStat.FireDamage => "fire damage",
            AtlasStat.FrostDamage => "frost damage",
            AtlasStat.LightningDamage => "lightning damage",
            AtlasStat.ArcaneDamage => "arcane damage",
            AtlasStat.MagicDamage => "magic damage",
            AtlasStat.PoisonDamage => "poison damage",
            AtlasStat.VoidDamage => "void damage",
            AtlasStat.BloodDamage => "blood damage",
            AtlasStat.WaterDamage => "water damage",
            AtlasStat.MeleeDamage => "physical damage",
            AtlasStat.CompanionDamage => "pet damage",
            AtlasStat.CompanionGuard => "pet damage reduction",
            AtlasStat.Healing => "healing",
            AtlasStat.BuffPotency => "buff strength",
            AtlasStat.BuffDuration => "buff duration",
            AtlasStat.PeriodicDamage => "damage over time",
            AtlasStat.SpellDamage => "spell damage",
            AtlasStat.SpellCriticalChance => "spell critical chance",
            AtlasStat.CastSpeed => "cast speed",
            AtlasStat.Mana => "mana",
            AtlasStat.ManaRegeneration => "mana regeneration",
            AtlasStat.ManaEfficiency => "mana cost reduction",
            AtlasStat.Regeneration => "health regeneration",
            AtlasStat.Recovery => "attack and cast recovery",
            AtlasStat.AuraPotency => "aura strength",
            AtlasStat.Guard => "damage reduction",
            AtlasStat.Armor => "armor",
            _ => stat.ToString()
        };

        private static string AttunedLore(int entry, int tier)
        {
            var attunement = AttunementOf(entry);
            return $"\nAttuned · +{AttunedPrimary(tier)}% {StatName(attunement.Primary)} · +{AttunedSecondary(tier)}% {StatName(attunement.Secondary)}";
        }

        private static void ApplyAttunement(Item item, int entry, int tier)
        {
            var attunement = AttunementOf(entry);
            int amount = 1 + tier;
            switch (attunement.Attribute)
            {
                case EquipmentEnchantments.Primary.Strength: item.Str += amount; break;
                case EquipmentEnchantments.Primary.Endurance: item.End += amount; break;
                case EquipmentEnchantments.Primary.Dexterity: item.Dex += amount; break;
                case EquipmentEnchantments.Primary.Intelligence: item.Int += amount; break;
                case EquipmentEnchantments.Primary.Wisdom: item.Wis += amount; break;
                case EquipmentEnchantments.Primary.Charisma: item.Cha += amount; break;
            }
            item.Lore += AttunedLore(entry, tier);
        }

        private static int attunedFrame = -1;
        private static readonly int[] AttunedTotals = new int[AtlasPassives.Count];

        // What the player's equipped attuned gear adds to an Atlas stat total.
        internal static int AttunedBonus(AtlasStat stat)
        {
            if (attunedFrame != Time.frameCount)
            {
                attunedFrame = Time.frameCount;
                Array.Clear(AttunedTotals, 0, AttunedTotals.Length);
                var slots = GameData.PlayerStats?.MyInv?.EquipmentSlots;
                if (slots != null)
                    foreach (var slot in slots)
                    {
                        var item = slot?.MyItem;
                        if (item?.Id == null || !Decode(EquipmentEnchantments.OriginalId(item), out _, out _, out int tier, out int entry, out _)
                            || !IsAttuned(entry)) continue;
                        var attunement = AttunementOf(entry);
                        AttunedTotals[(int)attunement.Primary] += AttunedPrimary(tier);
                        AttunedTotals[(int)attunement.Secondary] += AttunedSecondary(tier);
                    }
            }
            return AttunedTotals[(int)stat];
        }
    }
}
