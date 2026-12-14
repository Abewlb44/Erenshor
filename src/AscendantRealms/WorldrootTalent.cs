using System.Collections.Generic;

namespace AscendantRealms
{
    internal sealed class WorldrootTalent
    {
        // Keep these positions fixed within the existing branch and use the game's spell IDs.
        internal static readonly IReadOnlyDictionary<int, WorldrootTalent> ByNode = new Dictionary<int, WorldrootTalent>
        {
            [12] = new WorldrootTalent("Bark and Briar", maxMana: 2, meleeDamage: 1),
            [13] = new WorldrootTalent("Spring Reserve", maxMana: 2,
                spellId: "15096861", spellName: "Minor Healing", manaDiscount: 5),
            [14] = new WorldrootTalent("Stormfed Roots", spellId: "81868324", spellName: "Minor Lightning",
                manaDiscount: 5, spellDamage: 5),
            [16] = new WorldrootTalent("Ancient Conduit", maxMana: 2,
                spellId: "9265597", spellName: "Regrowth", manaDiscount: 5)
        };

        internal string Name { get; }
        internal int MaxMana { get; }
        internal int MeleeDamage { get; }
        internal string SpellId { get; }
        internal int ManaDiscount { get; }
        internal int SpellDamage { get; }
        private readonly string spellName;

        private WorldrootTalent(string name, int maxMana = 0, int meleeDamage = 0, string spellId = null,
            string spellName = null, int manaDiscount = 0, int spellDamage = 0)
        {
            Name = name;
            MaxMana = maxMana;
            MeleeDamage = meleeDamage;
            SpellId = spellId;
            this.spellName = spellName;
            ManaDiscount = manaDiscount;
            SpellDamage = spellDamage;
        }

        internal string Describe()
        {
            var effects = new List<string>();
            if (MaxMana > 0) effects.Add($"+{MaxMana} max mana.");
            if (MeleeDamage > 0) effects.Add($"+{MeleeDamage} physical damage per melee hit.");
            if (ManaDiscount > 0) effects.Add($"{spellName} costs {ManaDiscount}% less mana.");
            if (SpellDamage > 0) effects.Add($"{spellName} deals {SpellDamage}% more damage.");
            return string.Join("\n", effects);
        }
    }
}
