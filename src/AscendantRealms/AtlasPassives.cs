using System;

namespace AscendantRealms
{
    internal enum AtlasStat
    {
        Health, Mana, Healing, Regeneration, SpellDamage, PeriodicDamage, MeleeDamage,
        Armor, ManaEfficiency, CastSpeed, Recovery, Guard, CompanionDamage, CompanionGuard,
        Strength, Endurance, Dexterity, Agility, Intelligence, Wisdom, Charisma, ManaRegeneration,
        MagicResistance, ElementalResistance, PoisonResistance, VoidResistance, AuraPotency, BuffPotency, BuffDuration,
        LightningDamage, PoisonDamage, FireDamage, FrostDamage, ArcaneDamage, MagicDamage, VoidDamage, BloodDamage, WaterDamage,
        SpellCriticalChance
    }

    internal static class AtlasPassives
    {
        private static readonly AtlasStat[,] Themes =
        {
            { AtlasStat.Health, AtlasStat.Healing, AtlasStat.Regeneration },
            { AtlasStat.LightningDamage, AtlasStat.CastSpeed, AtlasStat.Recovery },
            { AtlasStat.Endurance, AtlasStat.CompanionDamage, AtlasStat.Healing },
            { AtlasStat.PeriodicDamage, AtlasStat.PoisonDamage, AtlasStat.ManaEfficiency },
            { AtlasStat.Mana, AtlasStat.ManaEfficiency, AtlasStat.ManaRegeneration },
            { AtlasStat.FireDamage, AtlasStat.CastSpeed, AtlasStat.Mana },
            { AtlasStat.Armor, AtlasStat.Endurance, AtlasStat.Health },
            { AtlasStat.BuffDuration, AtlasStat.BuffPotency, AtlasStat.Regeneration },
            { AtlasStat.ArcaneDamage, AtlasStat.ManaEfficiency, AtlasStat.CastSpeed },
            { AtlasStat.CompanionDamage, AtlasStat.Armor, AtlasStat.MeleeDamage },
            { AtlasStat.MeleeDamage, AtlasStat.VoidDamage, AtlasStat.VoidResistance },
            { AtlasStat.Regeneration, AtlasStat.Healing, AtlasStat.Health },
            { AtlasStat.FrostDamage, AtlasStat.Armor, AtlasStat.Recovery },
            { AtlasStat.PeriodicDamage, AtlasStat.Healing, AtlasStat.Health },
            { AtlasStat.Armor, AtlasStat.Endurance, AtlasStat.MeleeDamage },
            { AtlasStat.CastSpeed, AtlasStat.ManaEfficiency, AtlasStat.MagicResistance },
            { AtlasStat.FireDamage, AtlasStat.Healing, AtlasStat.Regeneration },
            { AtlasStat.PeriodicDamage, AtlasStat.PoisonDamage, AtlasStat.Recovery },
            { AtlasStat.Armor, AtlasStat.CompanionDamage, AtlasStat.ManaRegeneration },
            { AtlasStat.MagicDamage, AtlasStat.ManaRegeneration, AtlasStat.CompanionDamage }
        };

        private static readonly string[] Names =
        {
            "maximum health", "maximum mana", "spell healing", "health regeneration", "spell damage",
            "damage over time", "physical damage", "armor", "mana cost", "cast speed",
            "shared cooldown", "incoming damage", "companion damage", "companion damage taken",
            "strength", "endurance", "dexterity", "agility", "intelligence", "wisdom", "charisma", "mana regeneration",
            "magic resistance", "elemental resistance", "poison resistance", "void resistance", "potency for any equipped aura",
            "buff potency", "buff duration", "lightning spell damage", "poison spell damage", "fire spell damage",
            "frost spell damage", "arcane spell damage", "magic spell damage", "void spell damage", "blood spell damage",
            "water spell damage", "spell critical chance"
        };
        private static readonly AtlasStat[,] Attributes =
        {
            { AtlasStat.Wisdom, AtlasStat.Endurance, AtlasStat.Charisma },
            { AtlasStat.Intelligence, AtlasStat.Dexterity, AtlasStat.Wisdom },
            { AtlasStat.Charisma, AtlasStat.Wisdom, AtlasStat.Agility },
            { AtlasStat.Wisdom, AtlasStat.Intelligence, AtlasStat.Dexterity },
            { AtlasStat.Wisdom, AtlasStat.Intelligence, AtlasStat.Charisma },
            { AtlasStat.Intelligence, AtlasStat.Wisdom, AtlasStat.Endurance },
            { AtlasStat.Endurance, AtlasStat.Strength, AtlasStat.Agility },
            { AtlasStat.Wisdom, AtlasStat.Agility, AtlasStat.Charisma },
            { AtlasStat.Intelligence, AtlasStat.Wisdom, AtlasStat.Dexterity },
            { AtlasStat.Charisma, AtlasStat.Dexterity, AtlasStat.Strength },
            { AtlasStat.Dexterity, AtlasStat.Intelligence, AtlasStat.Agility },
            { AtlasStat.Wisdom, AtlasStat.Endurance, AtlasStat.Agility },
            { AtlasStat.Intelligence, AtlasStat.Endurance, AtlasStat.Wisdom },
            { AtlasStat.Endurance, AtlasStat.Wisdom, AtlasStat.Dexterity },
            { AtlasStat.Strength, AtlasStat.Endurance, AtlasStat.Dexterity },
            { AtlasStat.Intelligence, AtlasStat.Charisma, AtlasStat.Agility },
            { AtlasStat.Wisdom, AtlasStat.Intelligence, AtlasStat.Endurance },
            { AtlasStat.Intelligence, AtlasStat.Dexterity, AtlasStat.Charisma },
            { AtlasStat.Endurance, AtlasStat.Charisma, AtlasStat.Strength },
            { AtlasStat.Charisma, AtlasStat.Intelligence, AtlasStat.Wisdom }
        };
        private static readonly AtlasStat[,] Resistances =
        {
            { AtlasStat.PoisonResistance, AtlasStat.MagicResistance },
            { AtlasStat.ElementalResistance, AtlasStat.ElementalResistance },
            { AtlasStat.PoisonResistance, AtlasStat.ElementalResistance },
            { AtlasStat.PoisonResistance, AtlasStat.PoisonResistance },
            { AtlasStat.MagicResistance, AtlasStat.VoidResistance },
            { AtlasStat.ElementalResistance, AtlasStat.ElementalResistance },
            { AtlasStat.ElementalResistance, AtlasStat.PoisonResistance },
            { AtlasStat.VoidResistance, AtlasStat.MagicResistance },
            { AtlasStat.MagicResistance, AtlasStat.MagicResistance },
            { AtlasStat.PoisonResistance, AtlasStat.ElementalResistance },
            { AtlasStat.VoidResistance, AtlasStat.VoidResistance },
            { AtlasStat.PoisonResistance, AtlasStat.MagicResistance },
            { AtlasStat.ElementalResistance, AtlasStat.ElementalResistance },
            { AtlasStat.PoisonResistance, AtlasStat.VoidResistance },
            { AtlasStat.ElementalResistance, AtlasStat.PoisonResistance },
            { AtlasStat.MagicResistance, AtlasStat.VoidResistance },
            { AtlasStat.ElementalResistance, AtlasStat.VoidResistance },
            { AtlasStat.PoisonResistance, AtlasStat.VoidResistance },
            { AtlasStat.ElementalResistance, AtlasStat.PoisonResistance },
            { AtlasStat.VoidResistance, AtlasStat.MagicResistance }
        };
        private static readonly Reward[,][] Rewards = BuildRewards();

        internal static int Count => Names.Length;
        internal static string Name(AtlasStat stat) => Names[(int)stat];
        internal static Reward[] For(int branch, int node) => Rewards[branch, node];
        internal static bool IsSpellSchool(AtlasStat stat) => stat >= AtlasStat.LightningDamage && stat <= AtlasStat.WaterDamage;

        internal static int Effective(AtlasStat stat, int amount)
        {
            // Combine sources before applying the curve used by the corresponding game action.
            if (SoftLimit(stat).Start != 0f) return amount;
            return (int)Math.Round(Diminish(stat, amount), MidpointRounding.AwayFromZero);
        }

        internal static (float Start, float Limit) SoftLimit(AtlasStat stat)
        {
            switch (stat)
            {
                case AtlasStat.Guard:
                case AtlasStat.CompanionGuard: return (35f, 45f);
                case AtlasStat.ManaRegeneration: return (40f, 75f);
                case AtlasStat.CastSpeed: return (25f, 55f);
                case AtlasStat.Recovery: return (30f, 60f);
                case AtlasStat.ManaEfficiency: return (35f, 60f);
                case AtlasStat.BuffPotency:
                case AtlasStat.BuffDuration: return (25f, 45f);
                default: return default;
            }
        }

        internal static float Diminish(AtlasStat stat, float total)
        {
            if (IsSpellSchool(stat)) return total;
            switch (stat)
            {
                case AtlasStat.Health:
                case AtlasStat.Mana:
                case AtlasStat.Healing:
                case AtlasStat.Armor:
                case AtlasStat.MeleeDamage:
                case AtlasStat.SpellDamage:
                case AtlasStat.PeriodicDamage:
                case AtlasStat.SpellCriticalChance:
                case AtlasStat.CompanionDamage: return total;
            }
            var (start, limit) = SoftLimit(stat);
            if (start == 0f)
            {
                if (IsResistance(stat)) return total;
                return Taper(total, IsAttribute(stat) ? 20f : 18f, 40f);
            }
            return Taper(total, start, limit - start);
        }

        // Full value through the threshold, then exponentially smaller marginal gains.
        internal static float Taper(float total, float start, float headroom) => total <= start
            ? Math.Max(0f, total)
            : start + (float)(headroom * (1d - Math.Exp(-(total - start) / headroom)));

        internal static float EffectiveDamageReduction(float total) => Diminish(AtlasStat.Guard, total);

        private static Reward[,][] BuildRewards()
        {
            const int wildheart = 2;
            const int ironbark = 6;
            const int earthshaper = 14;
            const int grovebinder = 18;
            var result = new Reward[GrandAtlas.Specs.Length, GrandAtlas.NodeCount][];
            for (int branch = 0; branch < GrandAtlas.Specs.Length; branch++)
            for (int node = 0; node < GrandAtlas.NodeCount; node++)
            {
                int theme = node % 3;
                if (node == GrandAtlas.Bridge)
                    result[branch, node] = new[] { new Reward(Attributes[branch, 0], 5) };
                else if (node == GrandAtlas.FirstLink)
                    result[branch, node] = new[] { new Reward(Resistances[branch, 0], 3) };
                else if (GrandAtlas.IsKeystone(node))
                {
                    result[branch, node] = new[]
                    {
                        new Reward(branch == grovebinder && node == 18 ? AtlasStat.CompanionGuard : Themes[branch, 0], 15),
                        new Reward(branch == earthshaper && node == 18 ? AtlasStat.Guard : Themes[branch, 1], 15),
                        new Reward(Themes[branch, 2], 15),
                        new Reward(Attributes[branch, node == 18 ? 0 : 1], 15),
                        new Reward(Attributes[branch, node == 18 ? 1 : 2], 15)
                    };
                }
                else if (GrandAtlas.IsSecondary(node))
                {
                    result[branch, node] = new[]
                    {
                        new Reward(PrimaryReward(branch, node, Themes[branch, theme]), 10),
                        node == GrandAtlas.HealthSecondary ? new Reward(Resistances[branch, 1], 6)
                            : node == GrandAtlas.ManaSecondary && SupportsAuras(branch) ? new Reward(AtlasStat.AuraPotency, 8)
                            : new Reward(Themes[branch, (theme + 1) % 3], 10),
                        new Reward(Attributes[branch, (node + 1) % 3], 10)
                    };
                }
                else if (GrandAtlas.NodeTier(node) == 1)
                    result[branch, node] = new[] { new Reward(Themes[branch, theme], 10) };
                else
                {
                    var stat = node % 5 == 1 || GrandAtlas.IsLink(node) ? Attributes[branch, (theme + 2) % 3]
                        : node % 5 == 3 ? Attributes[branch, (theme + 1) % 3] : Themes[branch, theme];
                    result[branch, node] = new[] { new Reward(stat, 5) };
                }
            }
            ReplaceReward(4, 13, AtlasStat.ManaEfficiency, AtlasStat.BuffPotency);
            ReplaceReward(8, 2, AtlasStat.CastSpeed, AtlasStat.BuffPotency);
            ReplaceReward(15, 12, AtlasStat.CastSpeed, AtlasStat.BuffDuration);
            ReplaceReward(1, 9, AtlasStat.LightningDamage, AtlasStat.SpellDamage);
            ReplaceReward(5, 12, AtlasStat.FireDamage, AtlasStat.SpellDamage);
            ReplaceReward(8, 0, AtlasStat.ArcaneDamage, AtlasStat.SpellDamage);
            ReplaceReward(10, 4, AtlasStat.VoidDamage, AtlasStat.SpellDamage);
            ReplaceReward(19, 12, AtlasStat.MagicDamage, AtlasStat.SpellDamage);
            ReplaceReward(13, 9, AtlasStat.PeriodicDamage, AtlasStat.BloodDamage);
            ReplaceReward(13, 12, AtlasStat.PeriodicDamage, AtlasStat.BloodDamage);
            ReplaceReward(13, 18, AtlasStat.PeriodicDamage, AtlasStat.BloodDamage);
            foreach (int node in new[] { 7, 10, 12, 16, 19, 22 })
                ReplaceReward(3, node, AtlasStat.PoisonDamage, AtlasStat.MeleeDamage);
            foreach (int node in new[] { 4, 10, 16, 19 })
                ReplaceReward(4, node, AtlasStat.ManaEfficiency, AtlasStat.WaterDamage);
            ReplaceReward(1, 5, AtlasStat.Recovery, AtlasStat.SpellCriticalChance, 2);
            ReplaceReward(3, 5, AtlasStat.ManaEfficiency, AtlasStat.SpellCriticalChance, 2);
            ReplaceReward(8, 4, AtlasStat.ManaEfficiency, AtlasStat.SpellCriticalChance, 2);
            return result;

            void ReplaceReward(int branch, int node, AtlasStat old, AtlasStat replacement, int? amount = null)
            {
                var rewards = result[branch, node];
                int index = Array.FindIndex(rewards, reward => reward.Stat == old);
                if (index >= 0) rewards[index] = new Reward(replacement, amount ?? rewards[index].Amount);
            }

            AtlasStat PrimaryReward(int branch, int node, AtlasStat regular)
            {
                if (branch == ironbark && node == 13) return AtlasStat.Guard;
                if (branch == wildheart && node == 12) return AtlasStat.CompanionGuard;
                return regular;
            }
        }

        internal static string Format(AtlasStat stat, int amount)
        {
            bool reduction = stat == AtlasStat.ManaEfficiency || stat == AtlasStat.Recovery
                || stat == AtlasStat.Guard || stat == AtlasStat.CompanionGuard;
            return $"{(reduction ? "−" : "+")}{amount}{(IsAttribute(stat) || IsResistance(stat) ? "" : "%")} {Name(stat)}";
        }

        internal static bool IsResistance(AtlasStat stat) => stat >= AtlasStat.MagicResistance && stat <= AtlasStat.VoidResistance;
        private static bool SupportsAuras(int branch) => branch == 0 || branch == 4 || branch == 7
            || branch == 8 || branch == 11 || branch == 19;
        private static bool IsAttribute(AtlasStat stat) => stat >= AtlasStat.Strength && stat <= AtlasStat.Charisma;

        internal readonly struct Reward
        {
            internal readonly AtlasStat Stat;
            internal readonly int Amount;

            internal Reward(AtlasStat stat, int amount)
            {
                Stat = stat;
                Amount = amount;
            }

            public override string ToString() => Format(Stat, Amount);
        }
    }
}
