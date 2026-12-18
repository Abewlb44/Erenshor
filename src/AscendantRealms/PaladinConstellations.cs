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
            new Branch("Bastion of Soluna", "Last Rampart", "Crescent Riposte", AtlasStat.Armor, AtlasStat.Endurance, AtlasStat.BuffPotency, AtlasStat.Health),
            new Branch("Oathblade", "Judgment of Reckoning", "Vow of Steel", AtlasStat.MeleeDamage, AtlasStat.Strength, AtlasStat.MagicDamage, AtlasStat.Health),
            new Branch("Shieldbearer", "Judgment of the Bulwark", "Intercession", AtlasStat.Armor, AtlasStat.Endurance, AtlasStat.MagicDamage, AtlasStat.Health),
            new Branch("Vanguard", "Slash and Bash", "March of the Resolute", AtlasStat.Health, AtlasStat.Endurance, AtlasStat.Regeneration, AtlasStat.Armor),
            new Branch("Moon Sentinel", "Moonlit Reach", "Patient Orbit", AtlasStat.MagicDamage, AtlasStat.Intelligence, AtlasStat.ManaEfficiency, AtlasStat.MagicResistance),
            new Branch("Templar", "Weight of Judgment", "Moonfall Cleave", AtlasStat.MeleeDamage, AtlasStat.Dexterity, AtlasStat.Armor, AtlasStat.Endurance),
            new Branch("Faithguard", "Dawnseal", "Shelter of Soluna", AtlasStat.BuffPotency, AtlasStat.Endurance, AtlasStat.AuraPotency, AtlasStat.MagicResistance),
            new Branch("Solunarian Covenant", "Judgment of the Twin Lights", "Sunspire", AtlasStat.MagicDamage, AtlasStat.Intelligence, AtlasStat.CastSpeed, AtlasStat.MagicResistance),
            new Branch("Eclipse Watch", "Eclipse Focus", "Silver Sanctuary", AtlasStat.SpellCriticalChance, AtlasStat.Intelligence, AtlasStat.CastSpeed, AtlasStat.VoidResistance),
            new Branch("Merciful Hand", "Judgment of Mercy", "Absolution", AtlasStat.Healing, AtlasStat.Wisdom, AtlasStat.MagicDamage, AtlasStat.PoisonResistance),
            new Branch("Sun Herald", "Consecration", "Solar Reserve", AtlasStat.FireDamage, AtlasStat.Charisma, AtlasStat.ManaRegeneration, AtlasStat.ElementalResistance),
            new Branch("Wardkeeper", "Enduring Ward", "Circle of Stone", AtlasStat.BuffDuration, AtlasStat.Endurance, AtlasStat.BuffPotency, AtlasStat.Armor),
            new Branch("Inquisitor", "Unyielding Sentence", "Piercing Light", AtlasStat.MeleeDamage, AtlasStat.Strength, AtlasStat.MagicDamage, AtlasStat.VoidResistance),
            new Branch("Dawnkeeper", "Dawn’s Blessing", "Light for the Wounded", AtlasStat.Healing, AtlasStat.Charisma, AtlasStat.AuraPotency, AtlasStat.ElementalResistance),
            new Branch("Sanctuary", "Grace Under Pressure", "Shared Sanctuary", AtlasStat.Health, AtlasStat.Wisdom, AtlasStat.BuffPotency, AtlasStat.MagicResistance),
            new Branch("Astral Litany", "Order of the Stars", "Mind of the Firmament", AtlasStat.Mana, AtlasStat.Intelligence, AtlasStat.SpellDamage, AtlasStat.BuffDuration),
            new Branch("Sunforged", "Hammer of Daybreak", "Radiant Arsenal", AtlasStat.MeleeDamage, AtlasStat.Strength, AtlasStat.FireDamage, AtlasStat.ElementalResistance),
            new Branch("Oathsworn", "Seal of the Dawn", "Seal of the Wellspring", AtlasStat.Armor, AtlasStat.Dexterity, AtlasStat.MeleeDamage, AtlasStat.Health),
            new Branch("Chalice Keeper", "Hallowed Chalice", "Everlasting Light", AtlasStat.ManaRegeneration, AtlasStat.Wisdom, AtlasStat.Healing, AtlasStat.Mana),
            new Branch("Twin Lights", "Syzygy", "Balanced Orbit", AtlasStat.MagicDamage, AtlasStat.Intelligence, AtlasStat.ManaEfficiency, AtlasStat.Mana)
        };
        private static readonly int[] ArtBranches = { 0, 1, 19, 6, 2, 3, 4, 5, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18 };
        private static int CapstoneBranch(int branch) => branch == 1 ? 5 : branch == 5 ? 1 : branch;
        private static readonly Reward[,][] NodeRewards = BuildRewards();

        internal const int StarterNode = 0;
        internal const int ArtNode = 18;
        // Two steps from the root on the path to each branch's second keystone.
        internal const int ManaEfficiencyNode = 5;
        internal const int ManaEfficiencyPerBranch = 5;
        internal static int ArtBranch(Art art) => FusionGameplay.IsPaladinCapstone(art)
            ? CapstoneBranch((int)art - (int)Art.CrescentRiposte) : ArtBranches[(int)art];
        internal static int ArtNodeOf(Art art) => FusionGameplay.IsPaladinCapstone(art) ? 19 : ArtNode;
        internal static bool HasStarter(Art art) => art <= Art.Dawnseal;
        internal static bool TryArt(int branch, out Art art)
        {
            int index = Array.IndexOf(ArtBranches, branch);
            art = (Art)index;
            return index >= 0;
        }
        internal static bool TryArt(int branch, int node, out Art art)
        {
            if (node == 19 && (uint)branch < (uint)Branches.Length)
            {
                art = Art.CrescentRiposte + CapstoneBranch(branch);
                return true;
            }
            if (node == ArtNode) return TryArt(branch, out art);
            art = default;
            return false;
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
            if (node == ManaEfficiencyNode) return "Training in Mana Economy";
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
                    result[branch, node] = Array.Empty<Reward>();
                    continue;
                }
                if (node == StarterNode && TryArt(branch, out var art) && HasStarter(art))
                {
                    result[branch, node] = Array.Empty<Reward>();
                    continue;
                }

                int step = GrandAtlas.Step(node);
                AtlasStat power = spec.Power == AtlasStat.SpellCriticalChance ? AtlasStat.MagicDamage : spec.Power;
                AtlasStat[] pool = { power, spec.Attribute, spec.Defense, spec.Support };
                int index = (node + step + branch) % pool.Length;
                var resistance = spec.Defense >= AtlasStat.MagicResistance && spec.Defense <= AtlasStat.VoidResistance
                    ? spec.Defense : AtlasStat.MagicResistance;
                if (node == ManaEfficiencyNode)
                    result[branch, node] = new[] { new Reward(AtlasStat.ManaEfficiency, ManaEfficiencyPerBranch) };
                else if (node == GrandAtlas.Bridge)
                    result[branch, node] = new[] { new Reward(spec.Attribute, 5) };
                else if (node == GrandAtlas.FirstLink)
                    result[branch, node] = new[] { new Reward(resistance, 3) };
                else if (spec.Power == AtlasStat.SpellCriticalChance && (node == 4 || node == 9))
                    result[branch, node] = new[] { new Reward(AtlasStat.SpellCriticalChance, 2) };
                else if (GrandAtlas.IsSecondary(node))
                {
                    var support = pool[(index + 1) % pool.Length];
                    if (support == spec.Attribute) support = pool[(index + 2) % pool.Length];
                    var primary = pool[index] == spec.Attribute ? power : pool[index];
                    result[branch, node] = new[]
                    {
                        new Reward(primary, 10),
                        node == GrandAtlas.HealthSecondary ? new Reward(resistance, 6)
                            : support == AtlasStat.AuraPotency ? new Reward(support, 8) : new Reward(support, 10),
                        new Reward(spec.Attribute, 10)
                    };
                }
                else
                    result[branch, node] = new[] { new Reward(pool[index], GrandAtlas.NodeTier(node) == 1 ? 10 : 5) };
            }
            return result;
        }

    }
}
