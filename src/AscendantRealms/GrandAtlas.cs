using System;
using System.Collections.Generic;
using System.Linq;
namespace AscendantRealms {
 public sealed class GrandAtlas {
 public static readonly string[] Specs={"Worldroot","Stormcaller","Wildheart","Thornweaver","Moonwarden","Sunfire","Ironbark","Spiritwalker","Starweaver","Beastlord","Eclipse","Eternal Grove","Frostveil","Bloodthorn","Earthshaper","Dreamwalker","Celestial Phoenix","Astral Serpent","Grovebinder","Cosmic Sovereign"};
 static readonly string[] Keys={"Totem of the Ancient|Living Spring","Eye of the Storm|Thunder Crown","Alpha Strike|Pack Bond","Endless Blight|Venom Crown","Lunar Cycle|Silver Tide","Solar Ascendance|Flame Crown","Living Fortress|Ancient Shell","Beyond the Veil|Spirit Return","Astral Convergence|Starlight","Primal Avatar|Pack Sovereign","Total Eclipse|Dark Horizon","Seed of Eternity|Evergreen","Eternal Winter|Frozen Crown","Crimson Harvest|Blood Pact","Mountain Heart|Stone Dominion","Dream Prison|Lucid Mind","Rebirth|Phoenix Flame","Twin Venom|Serpent Crown","Briarward Sentinel|Stormbloom Sprite","Celestial Dominion|Cosmic Balance"};
 public const int NodeCount = 32;
 public const int KeystoneStep = 10;
 public const int BranchCost = NodeCount;
 public const int MaxEarnedLevel = 35;
 private const int PointsPerCharacterLevel = 2;
 // Erenshor's level-34 requirement is 10 × level × (level + level) × 2.
 internal const int XpPerPoint = 46_240;
 internal const int MaxAtlasXp = (Cap - (MaxEarnedLevel - 1) * PointsPerCharacterLevel) * XpPerPoint;
 internal const int FirstLink = 25;
 internal const int HealthSecondary = 28;
 internal const int ManaSecondary = 29;
 internal const int HealingSecondary = 30;
 internal const int Bridge = 31;
 internal const int BridgeNear = 14;
 internal const int BridgeFar = HealingSecondary;
 private const int PrimaryBudget = 96;
 private const int SecondaryBudget = 64;
 private const int TertiaryBudget = 64;
 private const int FourthBudget = 32;
 public const int Cap = PrimaryBudget + SecondaryBudget + TertiaryBudget + FourthBudget;
 private static readonly int[] FamilyBudgets = { PrimaryBudget, SecondaryBudget, TertiaryBudget, FourthBudget };
 private static readonly int[] Parents =
 {
     -1, 0, 0, 1, 2, 4, 5, 3, 7, 8, 9, 6, 8, 6, 10, 11, 21, 24, 21, 24, 14, 20, 15, 22, 23,
     4, 10, 22, 25, 26, 27, BridgeNear
 };
 internal const int LowerNear = Bridge;
 internal const int LowerFar = 4;
 private static readonly int[] BridgePath = { BridgeNear, 1, 3, 2, BridgeFar };
 internal static int BridgePosition(int node) => Array.IndexOf(BridgePath, node);
 internal static int BridgeSegments => BridgePath.Length - 1;
 internal static readonly (int First, int Second)[] Connections =
     Enumerable.Range(1, NodeCount - 1)
         .Where(node => BridgePosition(node) <= 0 || node == BridgeFar)
         .Select(node => (First: node is LowerNear or LowerFar ? 0 : node == 7 ? LowerNear
             : node == FirstLink ? 5 : Parents[node], Second: node))
         .Concat(BridgePath.Zip(BridgePath.Skip(1), (first, second) => (First: first, Second: second))).ToArray();
 private static readonly int[][] Neighbors = Enumerable.Range(0, NodeCount)
     .Select(node => Connections.Where(edge => edge.First == node || edge.Second == node)
         .Select(edge => edge.First == node ? edge.Second : edge.First).ToArray()).ToArray();
 private static readonly int[] Mothers =
 {
     0, 1, 0, 0, 19, 1, 0, 7, 19, 7, 19, 0, 1, 7, 7, 19, 1, 1, 7, 19
 };
 private static readonly string[] Prefixes =
 {
     "Initiate", "Attunement", "Resonance", "Affinity", "Focus", "Ward", "Insight", "Essence", "Flow",
     "Resolve", "Harmony", "Echo", "Greater", "Empowered", "Masterful", "Deep", "Exalted", "Radiant"
 };
 private static readonly string[] PathNames =
 {
     "Enduring Vessel", "Deep Wellspring", "Vital Spark", "Astral Reserve", "Final Resolve"
 };
 private static readonly string[] SpurNames =
 {
     "Vital Link", "Reservoir Link", "Mending Link", "Rooted Vigor", "Deep Reservoir", "Mending Light"
 };
 private readonly List<int> familyOrder = new List<int>(FamilyBudgets.Length);
 private readonly List<(int Branch, int Node)> allocations = new List<(int Branch, int Node)>();
 private readonly int[] passiveTotals = new int[AtlasPassives.Count];
 public GrandAtlas() : this(false) { }
 internal GrandAtlas(bool paladin, bool reaver = false) => (IsPaladin, IsReaver) = (paladin, reaver && !paladin);
 internal bool IsPaladin { get; }
 internal bool IsReaver { get; }
 // Paladin and Reaver have their own class trees; every other class uses the Druid layout.
 internal bool IsClassTree => IsPaladin || IsReaver;
 internal string BranchName(int branch) => IsPaladin ? PaladinConstellations.Name(branch)
     : IsReaver ? ReaverConstellations.Name(branch) : Specs[branch];
 internal string NodeName(int branch, int node) => IsPaladin ? PaladinConstellations.NodeName(branch, node)
     : IsReaver ? ReaverConstellations.NodeName(branch, node) : Name(branch, node);
 internal AtlasPassives.Reward[] NodeRewards(int branch, int node) => IsPaladin ? PaladinConstellations.Rewards(branch, node)
     : IsReaver ? ReaverConstellations.Rewards(branch, node) : AtlasPassives.For(branch, node);
 internal int ColorIndex(int branch) => IsPaladin ? PaladinConstellations.ColorIndex(branch)
     : IsReaver ? ReaverConstellations.ColorIndex(branch) : branch;
 public readonly bool[,] Owned = new bool[Specs.Length, NodeCount];
 public int Earned { get; private set; }
 internal IEnumerable<(int Branch, int Node)> Allocations => allocations;
 internal IEnumerable<(int Branch, int Node)> OrderedAllocations => familyOrder.SelectMany(mother =>
     allocations.Where(item => MotherOf(item.Branch) == mother));
 internal static int PointsAtLevel(int level) =>
     (Math.Max(1, Math.Min(MaxEarnedLevel, level)) - 1) * PointsPerCharacterLevel;
 internal static int PointsWithExperience(int level, int atlasXp) => PointsAtLevel(level)
     + (level >= MaxEarnedLevel ? Math.Max(0, Math.Min(MaxAtlasXp, atlasXp)) / XpPerPoint : 0);
 internal void SetBudget(int earned) => Earned = Math.Max(0, Math.Min(Cap, earned));

 public int Spent => allocations.Count;

 public static bool IsKeystone(int node) => node == 18 || node == 19;
 public static bool IsSecondary(int node) => node == 12 || node == 13 || node == 16 || node == 17 || IsExtraSecondary(node);
 internal static bool IsExtraSecondary(int node) => node >= HealthSecondary && node <= HealingSecondary;
 internal static bool IsLink(int node) => node >= FirstLink && node < HealthSecondary;
 public static bool IsPathStat(int node) => node >= 20 && node < FirstLink;
 public static int Cost(int node) => 1;
 internal static int NodeTier(int node) => IsKeystone(node) ? 2 : (node >= 12 && node < 18) || IsExtraSecondary(node) ? 1 : 0;
 public static int Parent(int node) => Parents[node];
 internal static int MotherOf(int branch) => Mothers[branch];
 internal static int FamilyCapacity(int order) => order >= 0 && order < FamilyBudgets.Length ? FamilyBudgets[order] : 0;
 internal int FamilyAt(int order) => order < familyOrder.Count ? familyOrder[order] : -1;

 internal int FamilySpent(int mother) => allocations.Count(item => Mothers[item.Branch] == mother);

 internal int FamilyBudget(int mother)
 {
     int index = familyOrder.IndexOf(mother);
     return FamilyCapacity(index >= 0 ? index : familyOrder.Count);
 }

 internal int FamilyPointsLeft(int mother) => FamilyBudget(mother) - FamilySpent(mother);

 internal bool CanAffordPath(int branch, int cost) =>
     cost > 0 && cost <= Earned - Spent && cost <= FamilyPointsLeft(MotherOf(branch));

 public bool Ready(int branch, int node)
 {
     if (node == 0) return Owned[branch, 0] || FamilyPointsLeft(MotherOf(branch)) > 0;
     if (Owned[branch, node]) return true;
     var reachable = ConnectedOwned(branch);
     return Neighbors[node].Any(neighbor => reachable[neighbor]);
 }

 internal bool CanBuy(int branch, int node) =>
     !Owned[branch, node] && Ready(branch, node) && CanAffordPath(branch, Cost(node));

 internal int[] PurchasePath(int branch, int node)
 {
     if (Owned[branch, node]) return Array.Empty<int>();
     var costs = Enumerable.Repeat(int.MaxValue, NodeCount).ToArray();
     var visited = new bool[NodeCount];
     var previous = Enumerable.Repeat(-1, NodeCount).ToArray();
     costs[0] = Owned[branch, 0] ? 0 : Cost(0);
     while (!visited[node])
     {
         int nearest = -1;
         for (int candidate = 0; candidate < NodeCount; candidate++)
             if (!visited[candidate] && costs[candidate] < (nearest < 0 ? int.MaxValue : costs[nearest]))
                 nearest = candidate;
         if (nearest < 0) return Array.Empty<int>();
         visited[nearest] = true;
         foreach (int neighbor in Neighbors[nearest])
         {
             int nextCost = costs[nearest] + (Owned[branch, neighbor] ? 0 : Cost(neighbor));
             if (nextCost >= costs[neighbor]) continue;
             costs[neighbor] = nextCost;
             previous[neighbor] = nearest;
         }
     }
     var path = new Stack<int>();
     for (int step = node; step >= 0; step = previous[step])
         if (!Owned[branch, step]) path.Push(step);
     return path.ToArray();
 }

 internal bool BuyPath(int branch, int node)
 {
     var path = PurchasePath(branch, node);
     if (!CanAffordPath(branch, path.Length)) return false;
     foreach (int missing in path)
         if (!Buy(branch, missing)) throw new InvalidOperationException("The selected Atlas path could not be allocated.");
     return true;
 }

 public bool Buy(int branch, int node)
 {
     if (!CanBuy(branch, node)) return false;
     AddAllocation(branch, node);
     return true;
 }

 internal bool RestoreNode(int branch, int node)
 {
     // Keep paid nodes when a saved layout used different connections.
     if (Owned[branch, node] || node != 0 && !Owned[branch, 0] || !CanAffordPath(branch, Cost(node))) return false;
     AddAllocation(branch, node);
     return true;
 }

 private void AddAllocation(int branch, int node)
 {
     int mother = MotherOf(branch);
     if (node == 0 && !familyOrder.Contains(mother)) familyOrder.Add(mother);
     Owned[branch, node] = true;
     allocations.Add((branch, node));
     AdjustPassive(branch, node, 1);
 }

 public bool Refund(int branch, int node)
 {
     if (!CanRefund(branch, node)) return false;
     Owned[branch, node] = false;
     allocations.Remove((branch, node));
     AdjustPassive(branch, node, -1);
     int mother = MotherOf(branch);
     if (node == 0 && FamilySpent(mother) == 0) familyOrder.Remove(mother);
     return true;
 }

 internal bool CanRefund(int branch, int node)
 {
     if (!Owned[branch, node] || node == 0 && Count(branch) > 1) return false;
     var before = ConnectedOwned(branch);
     var after = ConnectedOwned(branch, node);
     return !Enumerable.Range(0, NodeCount).Any(other => other != node && before[other] && !after[other]);
 }

 private bool[] ConnectedOwned(int branch, int excluded = -1)
 {
     var found = new bool[NodeCount];
     if (excluded == 0 || !Owned[branch, 0]) return found;
     var pending = new Queue<int>();
     pending.Enqueue(0);
     found[0] = true;
     while (pending.Count != 0)
         foreach (int neighbor in Neighbors[pending.Dequeue()])
         {
             if (neighbor == excluded || found[neighbor] || !Owned[branch, neighbor]) continue;
             found[neighbor] = true;
             pending.Enqueue(neighbor);
         }
     return found;
 }

 public void Reset()
 {
     Array.Clear(Owned, 0, Owned.Length);
     Array.Clear(passiveTotals, 0, passiveTotals.Length);
     familyOrder.Clear();
     allocations.Clear();
 }

 public int Count(int branch) => Enumerable.Range(0, NodeCount).Count(node => Owned[branch, node]);
 private static readonly int[] PetBranches = { 2, 9, 18 };
 internal int CompletedPetBranches => IsClassTree ? 0 : PetBranches.Count(branch => Count(branch) == NodeCount);
 internal bool BonusSummonUnlocked => CompletedPetBranches == PetBranches.Length;

 internal static int Step(int node)
 {
     if (node == LowerNear) return Step(LowerFar);
     if (IsSecondary(node)) node = Parent(node);
     if (IsLink(node)) node = Parent(node);
     int step = 1;
     while (node != 0)
     {
         node = Parent(node);
         step++;
     }
     return step;
 }

 internal static int Lane(int node)
 {
     while (node > 2) node = Parent(node);
     return node == 1 ? -1 : node == 2 ? 1 : 0;
 }

 public static string Name(int branch, int node)
 {
     if (FusionGameplay.IsDruidAscensionPrimary(branch, node)) return FusionGameplay.DruidAscensionName(branch);
     switch ((branch, node))
     {
         case (1, 18): return "Thunderhead";
         case (3, 19): return "Bramble Arrowstorm";
         case (4, 19): return "Moonwell Geyser";
         case (8, 19): return "Starlight Arrow";
         case (11, 19): return "Canopy Volley";
         case (12, 19): return "Glacial Geyser";
         case (14, 19): return "Stonebreak Geyser";
     }
     if (node == Bridge) return "Crossing of " + AtlasPassives.Name(AtlasPassives.For(branch, node)[0].Stat);
     if (node == FirstLink) return "Ward of " + AtlasPassives.Name(AtlasPassives.For(branch, node)[0].Stat);
     if (node >= FirstLink) return SpurNames[node - FirstLink];
     if (IsPathStat(node)) return PathNames[node - 20];
     var preview = AtlasRankPreview.Find(branch, node);
     if (preview != null) return preview.Name;
     if (IsKeystone(node)) return Keys[branch].Split('|')[node - 18];
     if (branch == WorldrootBranch && WorldrootTalent.ByNode.TryGetValue(node, out var mixed)) return mixed.Name;
     string theme = AtlasPassives.Name(AtlasPassives.For(branch, node)[0].Stat);
     return Prefixes[node] + " of " + theme;
 }
 internal const int WorldrootBranch = 0;
 internal int WorldrootMaxMana() => IsClassTree ? 0 : WorldrootTalent.ByNode.Sum(node => Owned[WorldrootBranch, node.Key] ? node.Value.MaxMana : 0);
 internal int WorldrootMeleeDamage() => IsClassTree ? 0 : WorldrootTalent.ByNode.Sum(node => Owned[WorldrootBranch, node.Key] ? node.Value.MeleeDamage : 0);

 // Plus what the player's attuned dungeon gear adds.
 internal int RawPassive(AtlasStat stat) => passiveTotals[(int)stat] + DungeonLoot.AttunedBonus(stat);
 internal int Passive(AtlasStat stat) => AtlasPassives.Effective(stat, RawPassive(stat));
 internal int RawSpellDamage(bool periodic) => RawPassive(AtlasStat.SpellDamage)
     + (periodic ? RawPassive(AtlasStat.PeriodicDamage) : 0);
 internal int SpellDamage(bool periodic) => AtlasPassives.Effective(AtlasStat.SpellDamage,
     RawSpellDamage(periodic));

 private void AdjustPassive(int branch, int node, int sign)
 {
     foreach (var reward in NodeRewards(branch, node))
         passiveTotals[(int)reward.Stat] += sign * reward.Amount;
 }
 internal int WorldrootSpellModifier(string spellId, bool manaCost)
 {
     if (IsClassTree || string.IsNullOrEmpty(spellId)) return 0;
     int percent = 0;
     foreach (var node in WorldrootTalent.ByNode)
         if (Owned[WorldrootBranch, node.Key] && node.Value.SpellId == spellId)
             percent += manaCost ? node.Value.ManaDiscount : node.Value.SpellDamage;
     return percent;
 }

 public static string Effect(int branch, int node)
 {
     string bonuses = string.Join("\n", AtlasPassives.For(branch, node).Select(reward => reward.ToString()));
     if (branch == WorldrootBranch && WorldrootTalent.ByNode.TryGetValue(node, out var mixed))
         bonuses += "\n" + mixed.Describe();
     return bonuses;
 }
 }
}
