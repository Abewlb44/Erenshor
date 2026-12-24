using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace AscendantRealms
{
    // The enchantments added so that every damage type, stat and buff the game and the mod have can be enchanted: what each
    // one is worth, where it fits, and the stat it feeds. Constellation, pet and block stats go where dungeon affixes go.
    internal static partial class EquipmentEnchantments
    {
        internal enum Category { Weapon, Spells, Speed, Defence, Vitals, Pets, Utility }

        private sealed class Extra
        {
            internal Kind Kind;
            internal string Effect, Note;
            internal float Weight;
            internal bool Flat;
            internal Item.SlotType[] Pieces;
            // Also on weapons (main hand, off hand, either).
            internal bool Weapons;
            internal AtlasStat? Atlas;
            internal DungeonLoot.PetStat? Pet;
        }

        private static readonly Extra[] Extras = BuildExtras();

        private static Extra[] BuildExtras()
        {
            const Item.SlotType head = Item.SlotType.Head, neck = Item.SlotType.Neck, chest = Item.SlotType.Chest, shoulder = Item.SlotType.Shoulder, arm = Item.SlotType.Arm,
                bracer = Item.SlotType.Bracer, ring = Item.SlotType.Ring, hand = Item.SlotType.Hand, foot = Item.SlotType.Foot, leg = Item.SlotType.Leg, back = Item.SlotType.Back, waist = Item.SlotType.Waist;
            Extra School(Kind kind, AtlasStat stat, string name) => new Extra { Kind = kind, Effect = name + " spell damage", Weight = 1.25f, Weapons = true, Atlas = stat,
                Pieces = new[] { head, neck, ring }, Note = $"Applies to {name} spells and their damage over time. Adds to general spell damage." };
            Extra Make(Kind kind, float weight, string effect, string note, params Item.SlotType[] pieces) =>
                new Extra { Kind = kind, Weight = weight, Effect = effect, Note = note, Pieces = pieces };
            Extra Atlas(Extra extra, AtlasStat stat) { extra.Atlas = stat; return extra; }
            Extra Pet(Extra extra, DungeonLoot.PetStat stat) { extra.Pet = stat; extra.Weapons = true; return extra; }
            Extra OnWeapons(Extra extra) { extra.Weapons = true; return extra; }
            Extra Points(Extra extra) { extra.Flat = true; return extra; }
            return new[]
            {
                School(Kind.Stormbound, AtlasStat.LightningDamage, "lightning"),
                School(Kind.Blazing, AtlasStat.FireDamage, "fire"),
                School(Kind.Frostbound, AtlasStat.FrostDamage, "frost"),
                School(Kind.Tidal, AtlasStat.WaterDamage, "water"),
                School(Kind.Venomous, AtlasStat.PoisonDamage, "poison"),
                School(Kind.Astral, AtlasStat.ArcaneDamage, "arcane"),
                School(Kind.Eldritch, AtlasStat.MagicDamage, "magic"),
                School(Kind.Abyssal, AtlasStat.VoidDamage, "void"),
                School(Kind.Sanguine, AtlasStat.BloodDamage, "blood"),
                OnWeapons(Make(Kind.Primal, 1.1f, "elemental damage", "Applies to every elemental spell: fire, frost, lightning, water and the rest.", head, neck, ring)),
                OnWeapons(Make(Kind.Empowered, .6f, "all damage", "Applies to everything you and your pets do. Listed values are before diminishing returns.", ring)),
                OnWeapons(Make(Kind.Focused, 1f, "wand and staff bolt damage", "Applies to basic attacks that fire a bolt.", hand, ring)),
                OnWeapons(Make(Kind.Piercing, .3f, "armor penetration", "Ignores part of the target's armor. Listed values are before diminishing returns.", hand, bracer)),
                Points(Make(Kind.Unravelling, .25f, "resistance ignored by your spells", "Listed values are before diminishing returns.", head, neck, ring)),
                OnWeapons(Make(Kind.Flurry, .4f, "chance of a double attack", "Needs the double attack skill. Listed values are before diminishing returns.", hand)),
                OnWeapons(Make(Kind.Fateful, .8f, "of their own chance added to weapon and buff procs", "A 10% proc with +50% triggers 15% of the time.", ring, bracer)),
                Atlas(Make(Kind.Brisk, .4f, "faster shared cooldown", "Shortens the pause after attacks and casts. Listed values are before diminishing returns.", bracer, foot), AtlasStat.Recovery),
                Atlas(Make(Kind.Ironclad, .5f, "armor", "Raises your whole AC.", chest, leg, shoulder, back), AtlasStat.Armor),
                OnWeapons(Make(Kind.Bulwark, .25f, "block chance", "A blocked physical hit does half its damage. At most 35% in all.", chest, arm)),
                Make(Kind.Elusive, .25f, "dodge chance", "Listed values are before diminishing returns.", foot, leg, back),
                Points(Make(Kind.Thorned, .6f, "damage returned to melee attackers", "", chest, shoulder, back)),
                Points(Make(Kind.Prismatic, .16f, "to all four resistances", "", ring, neck, back)),
                Atlas(Make(Kind.Renewing, 1f, "health regeneration", "Listed values are before diminishing returns.", chest, leg, waist, ring), AtlasStat.Regeneration),
                OnWeapons(Make(Kind.Merciful, .3f, "healing critical chance", "Applies to direct heals.", neck, ring)),
                Atlas(OnWeapons(Make(Kind.Thrifty, .4f, "lower mana costs", "Listed values are before diminishing returns.", head, neck, arm)), AtlasStat.ManaEfficiency),
                Atlas(Make(Kind.Packguard, .4f, "less damage taken by your pets", "Listed values are before diminishing returns.", chest, shoulder, leg), AtlasStat.CompanionGuard),
                Pet(Make(Kind.Hearty, .9f, "pet health", "", chest, waist, leg), DungeonLoot.PetStat.Health),
                Pet(Make(Kind.Feral, .5f, "pet attack and cast speed", "Listed values are before diminishing returns.", hand, bracer, foot), DungeonLoot.PetStat.Haste),
                Pet(Make(Kind.Savage, .35f, "pet critical chance", "Listed values are before diminishing returns.", hand, ring), DungeonLoot.PetStat.Critical),
                Pet(Make(Kind.Rending, 1f, "pet critical damage", "", hand, ring), DungeonLoot.PetStat.CriticalDamage),
                Pet(Make(Kind.Leeching, .15f, "of the damage pets deal heals them", "Listed values are before diminishing returns.", neck, waist), DungeonLoot.PetStat.Leech),
                Atlas(Make(Kind.Auric, .4f, "strength of your equipped aura", "Listed values are before diminishing returns.", neck, back, shoulder), AtlasStat.AuraPotency),
                Make(Kind.Learned, .3f, "character and spell experience", "Listed values are before diminishing returns.", head, ring, waist),
                Make(Kind.Enduring, .6f, "maximum stamina", "", leg, foot, waist),
                OnWeapons(Make(Kind.Defiant, 1.5f, "threat from your damage", "Enemies turn to you, and stay on you, more readily.", arm, hand))
            };
        }

        private static readonly Dictionary<Kind, Extra> ExtraByKind = Extras.ToDictionary(extra => extra.Kind);
        private static Extra ExtraOf(Kind kind) => ExtraByKind.TryGetValue(kind, out var extra) ? extra : null;

        private static string EffectOf(Kind kind) => ExtraOf(kind)?.Effect ?? Effects[(int)kind];

        internal static bool IsFlat(Kind kind) => ExtraOf(kind)?.Flat ?? (kind >= Kind.Spellward && kind <= Kind.Voidward
            || kind == Kind.Siphoning || kind == Kind.Restoring || kind >= Kind.Vitality && kind <= Kind.Assault);

        private static bool Fits(Extra extra, Item item)
        {
            var piece = item.RequiredSlot;
            if (piece == Item.SlotType.Primary || piece == Item.SlotType.Secondary || piece == Item.SlotType.PrimaryOrSecondary)
                return extra.Kind == Kind.Bulwark ? item.Shield : extra.Kind == Kind.Focused ? item.IsWand || item.ThisWeaponType == Item.WeaponType.TwoHandStaff
                    : extra.Weapons && !(item.Shield && (extra.Kind == Kind.Piercing || extra.Kind == Kind.Flurry));
            return extra.Pieces.Contains(piece);
        }

        // What equipped enchantments add to a constellation, pet or block stat.
        internal static float AtlasBonus(AtlasStat stat) => Fed(extra => extra.Atlas == stat);
        internal static float PetBonus(DungeonLoot.PetStat stat) => Fed(extra => extra.Pet == stat);

        internal static bool HasAtlas(AtlasStat stat) => Extras.Any(extra => extra.Atlas == stat);
        internal static bool HasPet(DungeonLoot.PetStat stat) => Extras.Any(extra => extra.Pet == stat);

        private static float Fed(Func<Extra, bool> feeds)
        {
            foreach (var extra in Extras) if (feeds(extra)) return RawBonus(GameData.PlayerStats, extra.Kind);
            return 0f;
        }

        internal static Category CategoryOf(Kind kind)
        {
            switch (kind)
            {
                case Kind.Forceful: case Kind.Striking: case Kind.Assault: case Kind.Piercing: case Kind.Holy: case Kind.Vampiric:
                case Kind.Siphoning: case Kind.Restoring: case Kind.Hamstring: case Kind.Empowered: case Kind.Focused: return Category.Weapon;
                case Kind.Arcane: case Kind.Withering: case Kind.Stormbound: case Kind.Blazing: case Kind.Frostbound: case Kind.Tidal: case Kind.Primal:
                case Kind.Venomous: case Kind.Astral: case Kind.Eldritch: case Kind.Abyssal: case Kind.Sanguine: return Category.Spells;
                case Kind.Quickstrike: case Kind.Swiftcast: case Kind.Haste: case Kind.Brisk: case Kind.Flurry: case Kind.Fateful:
                case Kind.Precise: case Kind.Vicious: case Kind.SpellPrecision: case Kind.SpellFerocity: return Category.Speed;
                case Kind.Guardian: case Kind.Plated: case Kind.Ironclad: case Kind.Bulwark: case Kind.Elusive: case Kind.Thorned: case Kind.Steadfast: case Kind.Defiant:
                case Kind.Spellward: case Kind.Elementward: case Kind.Antivenom: case Kind.Voidward: case Kind.Prismatic: return Category.Defence;
                case Kind.Fortified: case Kind.Vitality: case Kind.Renewing: case Kind.Rejuvenating: case Kind.Merciful:
                case Kind.Mindful: case Kind.Reservoir: case Kind.Spiritual: case Kind.Thrifty: return Category.Vitals;
                case Kind.Beastmaster: case Kind.Packguard: case Kind.Hearty: case Kind.Feral: case Kind.Savage: case Kind.Rending: case Kind.Leeching: return Category.Pets;
                default: return Category.Utility;
            }
        }

        internal static string CategoryName(Category category) => category switch
        {
            Category.Weapon => "Attacks",
            Category.Speed => "Speed",
            _ => category.ToString()
        };
    }
}
