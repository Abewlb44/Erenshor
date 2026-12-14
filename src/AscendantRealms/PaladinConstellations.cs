using System;
using System.Linq;
using Art = AscendantRealms.FusionGameplay.PaladinArt;
using Reward = AscendantRealms.AtlasPassives.Reward;

namespace AscendantRealms
{
    internal static class PaladinConstellations
    {
        private sealed class Branch
        {
            internal readonly string Name, Left, Right;
            internal readonly AtlasStat Power, Attribute, Support, Defense;

            internal Branch(string name, string left, string right, AtlasStat power, AtlasStat attribute, AtlasStat support, AtlasStat defense)
            {
                (Name, Left, Right) = (name, left, right);
                (Power, Attribute, Support, Defense) = (power, attribute, support, defense);
            }
        }

        private static readonly Branch[] Branches =
        {
            new Branch("Bastion of Soluna", "Last Rampart", "Bulwark Unbroken", AtlasStat.Armor, AtlasStat.Endurance, AtlasStat.BuffPotency, AtlasStat.Health),
            new Branch("Oathblade", "Soluna’s Verdict", "Blade of Conviction", AtlasStat.MeleeDamage, AtlasStat.Strength, AtlasStat.Recovery, AtlasStat.Health),
            new Branch("Shieldbearer", "Iron Vigil", "Guardian’s Resolve", AtlasStat.Armor, AtlasStat.Strength, AtlasStat.BuffDuration, AtlasStat.Endurance),
            new Branch("Vanguard", "Stand the Line", "March of the Resolute", AtlasStat.Health, AtlasStat.Endurance, AtlasStat.Regeneration, AtlasStat.Armor),
            new Branch("Moon Sentinel", "Moonlit Reach", "Patient Orbit", AtlasStat.MagicDamage, AtlasStat.Intelligence, AtlasStat.ManaEfficiency, AtlasStat.MagicResistance),
            new Branch("Templar", "Weight of Judgment", "Vow of Steel", AtlasStat.MeleeDamage, AtlasStat.Dexterity, AtlasStat.Armor, AtlasStat.Endurance),
            new Branch("Faithguard", "Faith’s Aegis", "Shelter of Soluna", AtlasStat.BuffPotency, AtlasStat.Endurance, AtlasStat.AuraPotency, AtlasStat.MagicResistance),
            new Branch("Solunarian Covenant", "Dawnseal", "Keep the Candle", AtlasStat.Healing, AtlasStat.Wisdom, AtlasStat.BuffDuration, AtlasStat.Health),
            new Branch("Eclipse Watch", "Eclipse Focus", "Silver Sanctuary", AtlasStat.SpellCriticalChance, AtlasStat.Intelligence, AtlasStat.CastSpeed, AtlasStat.VoidResistance),
            new Branch("Merciful Hand", "Measured Mercy", "Restoring Vow", AtlasStat.Healing, AtlasStat.Wisdom, AtlasStat.Regeneration, AtlasStat.PoisonResistance),
            new Branch("Sun Herald", "Consecration", "Solar Reserve", AtlasStat.FireDamage, AtlasStat.Charisma, AtlasStat.ManaRegeneration, AtlasStat.ElementalResistance),
            new Branch("Wardkeeper", "Enduring Ward", "Circle of Stone", AtlasStat.BuffDuration, AtlasStat.Endurance, AtlasStat.BuffPotency, AtlasStat.Armor),
            new Branch("Inquisitor", "Unyielding Sentence", "Piercing Light", AtlasStat.MeleeDamage, AtlasStat.Strength, AtlasStat.MagicDamage, AtlasStat.VoidResistance),
            new Branch("Dawnkeeper", "Dawn’s Blessing", "Light for the Wounded", AtlasStat.Healing, AtlasStat.Charisma, AtlasStat.AuraPotency, AtlasStat.ElementalResistance),
            new Branch("Sanctuary", "Grace Under Pressure", "Shared Sanctuary", AtlasStat.Health, AtlasStat.Wisdom, AtlasStat.BuffPotency, AtlasStat.MagicResistance),
            new Branch("Astral Litany", "Order of the Stars", "Mind of the Firmament", AtlasStat.Mana, AtlasStat.Intelligence, AtlasStat.SpellDamage, AtlasStat.BuffDuration),
            new Branch("Sunforged", "Hammer of Daybreak", "Radiant Arsenal", AtlasStat.MeleeDamage, AtlasStat.Strength, AtlasStat.FireDamage, AtlasStat.ElementalResistance),
            new Branch("Oathsworn", "Seal of the Dawn", "Unbroken Promise", AtlasStat.Armor, AtlasStat.Dexterity, AtlasStat.MeleeDamage, AtlasStat.Health),
            new Branch("Chalice Keeper", "Hallowed Chalice", "Everlasting Light", AtlasStat.ManaRegeneration, AtlasStat.Wisdom, AtlasStat.Healing, AtlasStat.Mana),
            new Branch("Twin Lights", "Syzygy", "Balanced Orbit", AtlasStat.MagicDamage, AtlasStat.Intelligence, AtlasStat.ManaEfficiency, AtlasStat.Mana)
        };
        private static readonly int[] ArtBranches = { 0, 1, 19, 7, 2, 3, 4, 5, 6, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18 };
        private static readonly Reward[,][] NodeRewards = BuildRewards();

        internal const int StarterNode = 0;
        internal const int ArtNode = 18;
        internal static int ArtBranch(Art art) => ArtBranches[(int)art];
        internal static bool HasStarter(Art art) => art <= Art.Dawnseal;
        internal static bool TryArt(int branch, out Art art)
        {
            int index = Array.IndexOf(ArtBranches, branch);
            art = (Art)index;
            return index >= 0;
        }

        internal static string Name(int branch) => Branches[branch].Name;
        internal static int ColorIndex(int branch)
        {
            switch (GrandAtlas.MotherOf(branch))
            {
                case 0: return 12;
                case 1: return 16;
                case 7: return 18;
                default: return 19;
            }
        }

        internal static string NodeName(int branch, int node)
        {
            var definition = Branches[branch];
            if (node == StarterNode && TryArt(branch, out var art) && HasStarter(art)) return FusionGameplay.PaladinStarName(art);
            if (node == 18) return definition.Left;
            if (node == 19) return definition.Right;
            string stat = AtlasPassives.Name(Rewards(branch, node)[0].Stat);
            if (GrandAtlas.BridgePosition(node) > 0) return "Crossing of " + stat;
            if (GrandAtlas.IsSecondary(node)) return "Greater " + stat;
            return "Training in " + stat;
        }

        internal static Reward[] Rewards(int branch, int node) => NodeRewards[branch, node];

        private static Reward[,][] BuildRewards()
        {
            var result = new Reward[Branches.Length, GrandAtlas.NodeCount][];
            for (int branch = 0; branch < Branches.Length; branch++)
            for (int node = 0; node < GrandAtlas.NodeCount; node++)
            {
                var spec = Branches[branch];
                if (GrandAtlas.IsKeystone(node))
                {
                    if (node == ArtNode && TryArt(branch, out _))
                        result[branch, node] = Array.Empty<Reward>();
                    else
                        result[branch, node] = node == 18
                            ? new[] { MakeReward(spec.Power, 8), MakeReward(spec.Attribute, 10), MakeReward(spec.Support, 5) }
                            : new[] { MakeReward(spec.Defense, 8), MakeReward(spec.Support, 8), MakeReward(spec.Attribute, 5) };
                    continue;
                }
                if (node == StarterNode && TryArt(branch, out var art) && HasStarter(art))
                {
                    result[branch, node] = Array.Empty<Reward>();
                    continue;
                }

                int step = GrandAtlas.Step(node);
                AtlasStat[] pool = { spec.Power, spec.Attribute, spec.Defense, spec.Support };
                int index = (node + step + branch) % pool.Length;
                result[branch, node] = GrandAtlas.NodeTier(node) == 1
                    ? new[] { MakeReward(pool[index], 5), MakeReward(pool[(index + 2) % pool.Length], 3) }
                    : new[] { MakeReward(pool[index], 2) };
            }
            return result;
        }

        private static Reward MakeReward(AtlasStat stat, int amount) =>
            new Reward(stat, stat == AtlasStat.SpellCriticalChance ? Math.Max(1, amount / 3) : amount);
    }
}
