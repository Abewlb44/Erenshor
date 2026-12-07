using System;
using System.Collections.Generic;
using System.Linq;

namespace AscendantRealms
{
    public sealed class Talent
    {
        public string Id { get; }
        public string Tree { get; }
        public string Name { get; }
        public string Effect { get; }
        public int MaxRank { get; }
        public string Requires { get; }
        public Talent(string id, string tree, string name, string effect, int maxRank, string requires = null)
        { Id=id; Tree=tree; Name=name; Effect=effect; MaxRank=maxRank; Requires=requires; }
    }

    public static class Constellations
    {
        public static IReadOnlyList<Talent> Talents { get; } = Array.AsReadOnly(new[] {
            new Talent("root.vigor","Worldroot","Ancient Vigor","+2% maximum health per rank",5),
            new Talent("root.heal","Worldroot","Living Waters","+3% healing per rank",5,"root.vigor"),
            new Talent("root.mana","Worldroot","Deep Roots","-2% spell mana cost per rank",5,"root.heal"),
            new Talent("storm.power","Stormcaller","Gathering Storm","+3% lightning damage per rank",5),
            new Talent("storm.crit","Stormcaller","Thunderhead","+1 percentage point spell critical chance per rank",5,"storm.power"),
            new Talent("storm.master","Stormcaller","Tempest","+3% direct spell damage per rank",5,"storm.crit"),
            new Talent("wild.health","Wildheart","Spirit Bond","+4% companion health per rank",5),
            new Talent("wild.power","Wildheart","Primal Fury","+3% companion damage per rank",5,"wild.health"),
            new Talent("wild.guard","Wildheart","Guardian Spirit","+2% companion damage reduction per rank",5,"wild.power"),
            new Talent("thorn.poison","Thornweaver","Venomous Roots","+3% poison damage per rank",5),
            new Talent("thorn.dot","Thornweaver","Lingering Blight","+3% damage over time per rank",5,"thorn.poison"),
            new Talent("thorn.guard","Thornweaver","Briar Armor","+2% personal damage reduction per rank",5,"thorn.dot")
        });
    }

    // Pure progression model. No game hooks or save mutations.
    public sealed class AscensionProgress
    {
        private readonly Dictionary<string,int> ranks = new Dictionary<string,int>();
        public int EarnedPoints { get; private set; }
        public int AvailablePoints => EarnedPoints - ranks.Values.Sum();
        public int Rank(string id) => ranks.TryGetValue(id,out var rank) ? rank : 0;
        public void GrantPoints(int amount)
        {
            if(amount < 0) throw new ArgumentOutOfRangeException(nameof(amount));
            EarnedPoints = checked(EarnedPoints + amount);
        }
        public bool TryAllocate(string id, out string reason)
        {
            var talent = Constellations.Talents.FirstOrDefault(t => t.Id == id);
            if(talent == null) { reason="Unknown talent"; return false; }
            if(AvailablePoints < 1) { reason="No available points"; return false; }
            if(Rank(id) >= talent.MaxRank) { reason="Maximum rank reached"; return false; }
            if(talent.Requires != null && Rank(talent.Requires) < 3)
            { reason="Requires three ranks in prerequisite"; return false; }
            ranks[id] = Rank(id)+1;
            reason="Allocated";
            return true;
        }
        public void Reset() => ranks.Clear();
    }
}
