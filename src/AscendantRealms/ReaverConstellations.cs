using System;
using Reward = AscendantRealms.AtlasPassives.Reward;

namespace AscendantRealms
{
    // The Reaver's Grand Atlas: the same 20-constellation board as every class, with four Reaver families.
    //  Family 0 (Void Spellblade)  · Family 1 (Shadow Assassin) · Family 7 (Bloodletter, two-handed) · Family 19 (Dread Warden)
    // Node 18 and node 19 of every constellation are its two keystone spells.
    internal static class ReaverConstellations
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

        // Indexed by constellation id. GrandAtlas.MotherOf picks the family.
        private static readonly Branch[] Branches =
        {
            /* 0  Void */    new Branch("Voidedge", "Void Edge", "Rift Cleave", AtlasStat.VoidDamage, AtlasStat.Intelligence, AtlasStat.MeleeDamage, AtlasStat.Health),
            /* 1  Shadow */  new Branch("Shadowstep", "Veilstep", "Severing Ambush", AtlasStat.MeleeDamage, AtlasStat.Dexterity, AtlasStat.VoidDamage, AtlasStat.Health),
            /* 2  Void */    new Branch("Hexblade", "Hexing Strike", "Unmaking", AtlasStat.VoidDamage, AtlasStat.Intelligence, AtlasStat.PeriodicDamage, AtlasStat.MagicResistance),
            /* 3  Void */    new Branch("Nullward", "Null Mantle", "Backlash", AtlasStat.Armor, AtlasStat.Endurance, AtlasStat.VoidDamage, AtlasStat.VoidResistance),
            /* 4  Dread */   new Branch("Terror", "Dread Howl", "Instill Terror", AtlasStat.Health, AtlasStat.Charisma, AtlasStat.Armor, AtlasStat.MagicResistance),
            /* 5  Shadow */  new Branch("Executioner", "Reaper’s Mark", "Final Cut", AtlasStat.MeleeDamage, AtlasStat.Strength, AtlasStat.VoidDamage, AtlasStat.Armor),
            /* 6  Void */    new Branch("Abyssal Weave", "Weave of Ruin", "Collapse", AtlasStat.PeriodicDamage, AtlasStat.Intelligence, AtlasStat.CastSpeed, AtlasStat.MagicResistance),
            /* 7  Blood */   new Branch("Bloodletter", "Gorge", "Crimson Tide", AtlasStat.MeleeDamage, AtlasStat.Strength, AtlasStat.Regeneration, AtlasStat.Health),
            /* 8  Dread */   new Branch("Soul Ward", "Soul Barrier", "Undying", AtlasStat.BuffPotency, AtlasStat.Endurance, AtlasStat.Armor, AtlasStat.Health),
            /* 9  Blood */   new Branch("Ravager", "Reaving Arc", "Grave Quake", AtlasStat.MeleeDamage, AtlasStat.Strength, AtlasStat.Armor, AtlasStat.Health),
            /* 10 Dread */   new Branch("Torment", "Mutual Torment", "Atonia", AtlasStat.VoidDamage, AtlasStat.Endurance, AtlasStat.PeriodicDamage, AtlasStat.Armor),
            /* 11 Void */    new Branch("Riftcaller", "Void Lance", "Event Horizon", AtlasStat.SpellCriticalChance, AtlasStat.Intelligence, AtlasStat.CastSpeed, AtlasStat.VoidResistance),
            /* 12 Shadow */  new Branch("Bladeshroud", "Twin Fangs", "Shroud", AtlasStat.MeleeDamage, AtlasStat.Agility, AtlasStat.Armor, AtlasStat.MagicResistance),
            /* 13 Blood */   new Branch("Soulforge", "Soul Brand", "Reaper’s Ascension", AtlasStat.VoidDamage, AtlasStat.Strength, AtlasStat.MeleeDamage, AtlasStat.VoidResistance),
            /* 14 Blood */   new Branch("Gravebreaker", "Gravebreaker", "Marrow Crush", AtlasStat.MeleeDamage, AtlasStat.Endurance, AtlasStat.Armor, AtlasStat.ElementalResistance),
            /* 15 Dread */   new Branch("Grim Vigil", "Dark Ritual", "Emit Vitae", AtlasStat.Health, AtlasStat.Wisdom, AtlasStat.Regeneration, AtlasStat.Mana),
            /* 16 Shadow */  new Branch("Venom Night", "Atrophy Blade", "Wither", AtlasStat.PoisonDamage, AtlasStat.Dexterity, AtlasStat.PeriodicDamage, AtlasStat.PoisonResistance),
            /* 17 Shadow */  new Branch("Phantom", "Shadow Echo", "Soul Rend", AtlasStat.VoidDamage, AtlasStat.Agility, AtlasStat.MeleeDamage, AtlasStat.VoidResistance),
            /* 18 Blood */   new Branch("Hungering Maw", "Devour", "Blood Pact", AtlasStat.VoidDamage, AtlasStat.Endurance, AtlasStat.Regeneration, AtlasStat.Health),
            /* 19 Dread */   new Branch("Dread Bulwark", "Call of Suffering", "Shared Doom", AtlasStat.Armor, AtlasStat.Endurance, AtlasStat.Health, AtlasStat.VoidResistance)
        };
        private static readonly Reward[,][] NodeRewards = BuildRewards();

        internal const int ManaEfficiencyNode = 5;
        internal const int ManaEfficiencyPerBranch = 5;

        internal static string Name(int branch) => Branches[branch].Name;
        internal static string KeystoneName(int branch, int node) => node == 18 ? Branches[branch].Left : Branches[branch].Right;

        internal static string FamilyName(int branch)
        {
            switch (GrandAtlas.MotherOf(branch))
            {
                case 0: return "Void Spellblade";
                case 1: return "Shadow Assassin";
                case 7: return "Bloodletter";
                default: return "Dread Warden";
            }
        }

        internal static int ColorIndex(int branch)
        {
            switch (GrandAtlas.MotherOf(branch))
            {
                case 0: return 8;   // violet
                case 1: return 10;  // deep purple
                case 7: return 13;  // crimson
                default: return 15; // dusk orchid
            }
        }

        internal static string NodeName(int branch, int node)
        {
            if (GrandAtlas.IsKeystone(node)) return KeystoneName(branch, node);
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

                int step = GrandAtlas.Step(node);
                AtlasStat power = spec.Power == AtlasStat.SpellCriticalChance ? AtlasStat.VoidDamage : spec.Power;
                AtlasStat[] pool = { power, spec.Attribute, spec.Defense, spec.Support };
                int index = (node + step + branch) % pool.Length;
                var resistance = spec.Defense >= AtlasStat.MagicResistance && spec.Defense <= AtlasStat.VoidResistance
                    ? spec.Defense : AtlasStat.VoidResistance;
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
                        node == GrandAtlas.HealthSecondary ? new Reward(resistance, 6) : new Reward(support, 10),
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
