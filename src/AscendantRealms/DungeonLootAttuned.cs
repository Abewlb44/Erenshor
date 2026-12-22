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

        // Weapon kinds each style can drop (gear base numbers).
        private static readonly int[] Caster = { 1, 5, 4, ShieldBase }, Melee = { 0, 3, TwoHandedBase, DaggerBase, ShieldBase },
            Ranged = { 2, DaggerBase, 1, 3 }, Healer = { 5, ShieldBase, 1, 4 }, Pets = { 4, 5, 2, 1 }, Guardian = { ShieldBase, 0, 3, TwoHandedBase };

        private static readonly Attunement[] Attunements =
        {
            new Attunement("of Embers", AtlasStat.FireDamage, AtlasStat.CastSpeed, Caster, EquipmentEnchantments.Primary.Intelligence),
            new Attunement("of Rime", AtlasStat.FrostDamage, AtlasStat.Mana, Caster, EquipmentEnchantments.Primary.Intelligence),
            new Attunement("of the Storm", AtlasStat.LightningDamage, AtlasStat.SpellCriticalChance, Ranged, EquipmentEnchantments.Primary.Intelligence),
            new Attunement("of the Arcane", AtlasStat.ArcaneDamage, AtlasStat.ManaRegeneration, Caster, EquipmentEnchantments.Primary.Intelligence),
            new Attunement("of Sorcery", AtlasStat.MagicDamage, AtlasStat.SpellDamage, Caster, EquipmentEnchantments.Primary.Intelligence),
            new Attunement("of Venom", AtlasStat.PoisonDamage, AtlasStat.PeriodicDamage, Ranged, EquipmentEnchantments.Primary.Dexterity),
            new Attunement("of the Void", AtlasStat.VoidDamage, AtlasStat.MeleeDamage, Melee, EquipmentEnchantments.Primary.Strength),
            new Attunement("of Blood", AtlasStat.BloodDamage, AtlasStat.Regeneration, Melee, EquipmentEnchantments.Primary.Strength),
            new Attunement("of Tides", AtlasStat.WaterDamage, AtlasStat.Healing, Healer, EquipmentEnchantments.Primary.Wisdom),
            new Attunement("of the Blade", AtlasStat.MeleeDamage, AtlasStat.Recovery, Melee, EquipmentEnchantments.Primary.Strength),
            new Attunement("of the Pack", AtlasStat.CompanionDamage, AtlasStat.CompanionGuard, Pets, EquipmentEnchantments.Primary.Charisma),
            new Attunement("of Mending", AtlasStat.Healing, AtlasStat.ManaEfficiency, Healer, EquipmentEnchantments.Primary.Wisdom),
            new Attunement("of Blessings", AtlasStat.BuffPotency, AtlasStat.BuffDuration, Healer, EquipmentEnchantments.Primary.Wisdom),
            new Attunement("of Withering", AtlasStat.PeriodicDamage, AtlasStat.SpellDamage, Ranged, EquipmentEnchantments.Primary.Intelligence),
            new Attunement("of Radiance", AtlasStat.AuraPotency, AtlasStat.Healing, Guardian, EquipmentEnchantments.Primary.Wisdom),
            new Attunement("of the Bulwark", AtlasStat.Guard, AtlasStat.Armor, Guardian, EquipmentEnchantments.Primary.Endurance)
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

        // Each tier's pieces are new items, not the last tier's scaled up: piece 0 is a weapon from its attunement's
        // style, piece 1 armor and piece 2 jewelry or armor, each picked at random (fixed per boss and tier) and never
        // the same kind as that piece at the tier before.
        private static int AttunedGear(DungeonTable table, int family, int tier, int entry)
        {
            int piece = AttunedPiece(entry);
            var pool = piece switch
            {
                0 => AttunementOf(entry).Weapons,
                1 => ArmorBases,
                _ => JewelryBases.Concat(new[] { GlovesBase, ShoulderBase, 6 }).ToArray()
            };
            int Pick(int atTier) => pool[(int)(Mix(Array.IndexOf(Tables, table), family, atTier, piece) % (uint)pool.Length)];
            int gear = Pick(tier);
            if (tier > 1 && pool.Length > 1 && gear == Pick(tier - 1)) gear = pool[(Array.IndexOf(pool, gear) + 1) % pool.Length];
            // The jewel slot never repeats the armor piece's kind (both can roll cloaks, gloves or helms).
            if (piece == 2)
            {
                int armor = AttunedGear(table, family, tier, AttunedEntries(table, family, tier)[1]);
                while (gear == armor) gear = pool[(Array.IndexOf(pool, gear) + 1) % pool.Length];
            }
            return gear;
        }

        private static uint Mix(int a, int b, int c, int d)
        {
            uint hash = 2166136261;
            foreach (int part in new[] { a, b, c, d }) hash = unchecked((hash ^ (uint)part) * 16777619 ^ (hash >> 13));
            return hash;
        }

        // Classes whose trees use each attunement, in attunement order.
        private static readonly string[][] AttunedClassNames =
        {
            new[] { "Arcanist", "Paladin", "Stormcaller" },          // Embers
            new[] { "Arcanist", "Stormcaller" },                     // Rime
            new[] { "Arcanist", "Stormcaller", "Druid" },            // Storm
            new[] { "Arcanist", "Bard" },                            // Arcane
            new[] { "Arcanist", "Paladin", "Bard", "Druid" },        // Sorcery
            new[] { "Druid", "Windblade", "Reaver" },                // Venom
            new[] { "Reaver", "Windblade" },                         // Void
            new[] { "Reaver", "Windblade" },                         // Blood
            new[] { "Druid", "Stormcaller" },                        // Tides
            new[] { "Paladin", "Windblade", "Reaver" },              // Blade
            new[] { "Druid", "Bard" },                               // Pack
            new[] { "Druid", "Paladin", "Bard" },                    // Mending
            new[] { "Paladin", "Bard", "Druid", "Reaver" },          // Blessings
            new[] { "Druid", "Arcanist", "Reaver" },                 // Withering
            new[] { "Paladin", "Bard" },                             // Radiance
            new[] { "Paladin", "Reaver", "Windblade" }               // Bulwark
        };

        private static System.Collections.Generic.List<Class> AttunedClasses(int entry, System.Collections.Generic.IEnumerable<Class> allClasses)
        {
            var names = AttunedClassNames[(entry - AttunedEntry) % 16];
            return allClasses.Where(kind => kind != null && names.Contains(kind.DisplayName)).ToList();
        }

        private static int AttunedPrimary(int tier) => Mathf.RoundToInt(1.5f + .85f * tier);
        private static int AttunedSecondary(int tier) => Math.Max(1, AttunedPrimary(tier) / 2);

        // Empowered weapons: attuned weapons from Tier 4 glow while held and carry stronger attunement bonuses.
        // Grade 1 Gleaming (Tiers 4-6, +25%), 2 Radiant (Tiers 7-9, +50%, motes), 3 Exalted (Tier 10, double).
        private static readonly string[] GradeNames = { "", "Gleaming", "Radiant", "Exalted" };
        private static readonly float[] GradePower = { 1f, 1.25f, 1.5f, 2f };

        private static int EmpowerGrade(int entry, int tier) =>
            !IsAttuned(entry) || AttunedPiece(entry) != 0 ? 0 : tier >= 10 ? 3 : tier >= 7 ? 2 : tier >= 4 ? 1 : 0;

        private static int PrimaryAmount(int entry, int tier) => Mathf.RoundToInt(AttunedPrimary(tier) * GradePower[EmpowerGrade(entry, tier)]);
        private static int SecondaryAmount(int entry, int tier) => Mathf.RoundToInt(AttunedSecondary(tier) * GradePower[EmpowerGrade(entry, tier)]);

        // Glow colour per attunement, in attunement order; every damage type has its own.
        private static readonly Color[] GlowColors =
        {
            new Color(1f, .42f, .1f),    // Embers: fire
            new Color(.55f, .88f, 1f),   // Rime: frost
            new Color(.98f, .95f, .4f),  // Storm: lightning
            new Color(.78f, .35f, 1f),   // Arcane
            new Color(.3f, .48f, 1f),    // Sorcery: magic
            new Color(.45f, 1f, .2f),    // Venom: poison
            new Color(.42f, .08f, .72f), // Void
            new Color(.9f, .04f, .1f),   // Blood
            new Color(.08f, .72f, .86f), // Tides: water
            new Color(.9f, .92f, 1f),    // Blade: physical
            new Color(.9f, .66f, .28f),  // Pack: pets
            new Color(.45f, 1f, .72f),   // Mending: healing
            new Color(1f, .82f, .35f),   // Blessings: buffs
            new Color(.58f, .62f, .16f), // Withering: damage over time
            new Color(1f, .98f, .78f),   // Radiance: auras
            new Color(.5f, .64f, .86f)   // Bulwark: guarding
        };

        private static readonly string[] GlowNames =
            { "ember", "frost", "lightning", "arcane", "sapphire", "venom", "void", "blood", "tidal", "steel", "amber", "verdant", "golden", "blight", "radiant", "slate" };

        // The glow an equipped item shows, if it is an Empowered weapon.
        internal static (Color Color, int Grade)? GlowOf(Item item)
        {
            if (item?.Id == null || !Decode(EquipmentEnchantments.OriginalId(item), out _, out _, out int tier, out int entry, out _)) return null;
            int grade = EmpowerGrade(entry, tier);
            return grade == 0 ? ((Color, int)?)null : (GlowColors[(entry - AttunedEntry) % 16], grade);
        }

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
            int grade = EmpowerGrade(entry, tier);
            string lore = $"\nAttuned · +{PrimaryAmount(entry, tier)}% {StatName(attunement.Primary)} · +{SecondaryAmount(entry, tier)}% {StatName(attunement.Secondary)}";
            if (grade > 0)
                lore += $"\n{GradeNames[grade]} · glows {GlowNames[(entry - AttunedEntry) % 16]} when held · attunement +{Mathf.RoundToInt((GradePower[grade] - 1f) * 100f)}%";
            return lore;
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
        private static readonly float[] AttunedTotals = new float[AtlasPassives.Count];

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
                        AttunedTotals[(int)attunement.Primary] += PrimaryAmount(entry, tier) * SlotPower(slot);
                        AttunedTotals[(int)attunement.Secondary] += SecondaryAmount(entry, tier) * SlotPower(slot);
                    }
            }
            return Mathf.RoundToInt(AttunedTotals[(int)stat] + AffixAtlasBonus(stat));
        }
    }
}
