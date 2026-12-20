using System;
using System.Collections.Generic;
using System.Linq;

namespace AscendantRealms
{
    internal enum SpellNature { Direct, Periodic, Heal, Regenerate, GroupHeal, Companion, Utility }

    internal static class SpellConstellations
    {
        // Spell-level bands follow the cost from a fresh constellation root. Node IDs reflect the layout history.
        internal static readonly int[] SecondaryNodes = new[] { 12, 13, 16, 17, 28, 29, 30 }
            .OrderBy(PathCostFromRoot).ToArray();
        private static readonly Dictionary<Spell, Route> Routes = new Dictionary<Spell, Route>();
        private static SpellDB database;
        private static int databaseCount = -1;
        private static Spell[] catalog = Array.Empty<Spell>();
        private static Spell[] spellEntries = Array.Empty<Spell>();
        private static readonly Dictionary<Class, Spell[]> ClassCatalogs = new Dictionary<Class, Spell[]>();
        private static Dictionary<Spell, Spell[]> effectParents = new Dictionary<Spell, Spell[]>();
        private static Dictionary<string, Spell> canonical = new Dictionary<string, Spell>(StringComparer.Ordinal);

        private static int PathCostFromRoot(int node)
        {
            int cost = 0;
            for (; node >= 0; node = GrandAtlas.Parent(node)) cost += GrandAtlas.Cost(node);
            return cost;
        }

        internal readonly struct Route
        {
            internal readonly int Branch;
            internal readonly int Node;
            internal readonly SpellNature Nature;
            internal readonly int Step;

            internal Route(int branch, int step, SpellNature nature, int? node = null)
            {
                Branch = branch;
                Node = node ?? SecondaryNodes[step];
                Nature = nature;
                Step = step;
            }
        }

        internal static Route For(Spell spell)
        {
            if (Routes.TryGetValue(spell, out var route)) return route;
            if (spell.Id == "5279617" || spell.Id == "1776360")
            {
                bool invoke = spell.Id == "5279617";
                route = new Route(invoke ? 1 : 12, 1, SpellNature.Utility, invoke ? 14 : 17);
                spell.SpellDesc = invoke
                    ? "Invoke a storm. Works indoors and outdoors. Rain appears in zones that support weather."
                    : "Dispel the storm. Works indoors and outdoors.";
                Routes[spell] = route;
                return route;
            }
            var applied = spell.StatusEffectToApply;
            bool healing = spell.Type == Spell.SpellType.Heal || spell.Line == Spell.SpellLine.Healing
                || spell.TargetHealing > 0 || spell.CasterHealing > 0 || applied != null && applied.TargetHealing > 0;
            bool damaging = FusionGameplay.IsDamageSpell(spell);
            bool periodic = spell.SpellDurationInTicks > 0
                || applied != null && applied.SpellDurationInTicks > 0;
            bool area = spell.GroupEffect || spell.Type == Spell.SpellType.AE || spell.Type == Spell.SpellType.PBAE;
            string line = spell.Line.ToString();
            string text = $"{spell.SpellName} {line} {spell.SpellDesc}";
            route = Classify(spell.RequiredLevel, spell.MyDamageType.ToString(), text,
                healing, damaging, periodic, area, spell.PetToSummon != null || spell.CharmTarget,
                spell.Lifetap, spell.RootTarget || spell.TauntSpell, spell.FearTarget || spell.StunTarget || spell.CrowdControlSpell,
                spell.Mana > 0 || spell.PercentManaRestoration > 0, spell.MovementSpeed > 0 || spell.GrantInvisibility,
                spell.AC > 0 || spell.ShieldingAmt > 0 || spell.DamageShield > 0);
            Routes[spell] = route;
            return route;
        }

        internal static Route Classify(int level, string damageType, string flavor, bool healing, bool damaging,
            bool periodic, bool area, bool companion, bool lifetap, bool physicalControl, bool otherControl,
            bool mana, bool travel, bool armor)
        {
            string words = (flavor ?? "").ToLowerInvariant();
            string element = (damageType ?? "").ToLowerInvariant();
            SpellNature nature = SpellNature.Utility;
            int branch;
            if (companion || Has(words, "your companion", "your pet", "pet buff", "pets heal"))
            {
                nature = SpellNature.Companion;
                branch = armor || healing ? 18 : damaging || Has(words, "attack", "feral", "frenzy") ? 9 : 2;
            }
            else if (healing && !damaging && !lifetap)
            {
                nature = area ? SpellNature.GroupHeal : periodic ? SpellNature.Regenerate : SpellNature.Heal;
                branch = area ? 16 : periodic ? 11 : 0;
            }
            else if (lifetap || Has(words, "lifetap", "lifesteal", "blood drain"))
            {
                nature = periodic ? SpellNature.Periodic : SpellNature.Direct;
                branch = 13;
            }
            else if (damaging)
            {
                nature = periodic ? SpellNature.Periodic : SpellNature.Direct;
                if (element == "poison" || Has(words, "poison", "venom", "toxin")) branch = periodic ? 3 : 17;
                else if (Has(words, "frost", "ice", "cold", "chill", "frozen", "freeze")) branch = 12;
                else if (Has(words, "lightning", "thunder", "storm", "shock", "volt")) branch = 1;
                else if (Has(words, "fire", "flame", "inferno", "ember", "burn", "blaze", "scorch")) branch = 5;
                else if (element == "void" || Has(words, "void", "shadow", "darkness")) branch = 10;
                else if (element == "physical" || Has(words, "bleed", "wound")) branch = periodic ? 13 : 14;
                else if (area) branch = 19;
                else branch = 8;
            }
            else if (mana) branch = 4;
            else if (travel || Has(words, "teleport", "recall", "invisibility", "movement speed")) branch = 7;
            else if (physicalControl) branch = 14;
            else if (otherControl || Has(words, "sleep", "fear", "stun", "mesmer", "silence", "slow")) branch = 15;
            else if (armor) branch = 6;
            else if (area) branch = 19;
            else if (element == "void") branch = 10;
            else if (element == "poison") branch = 17;
            else branch = 8;
            int step = Math.Min(SecondaryNodes.Length - 1, Math.Max(0, level - 1) / 5);
            return new Route(branch, step, nature);
        }

        private static bool Has(string text, params string[] tags)
        {
            foreach (string tag in tags)
            {
                int start = 0;
                while ((start = text.IndexOf(tag, start, StringComparison.Ordinal)) >= 0)
                {
                    if (start == 0 || !char.IsLetter(text[start - 1])) return true;
                    start += tag.Length;
                }
            }
            return false;
        }

        internal static Spell[] Catalog()
        {
            var current = GameData.SpellDatabase;
            if (current == null || current.SpellDatabase == null) return Array.Empty<Spell>();
            int count = current.SpellDatabase.Length;
            if (database == current && databaseCount == count) return catalog;
            database = current;
            databaseCount = count;
            Routes.Clear();
            ClassCatalogs.Clear();
            spellEntries = current.SpellDatabase.Concat(new[] { FusionGameplay.RestoredMinorRegeneration() }).Where(spell => spell != null && !spell.WornEffect && !string.IsNullOrEmpty(spell.Id)
                && !string.IsNullOrEmpty(spell.SpellName)).ToArray();
            catalog = DistinctCatalog(spellEntries);
            canonical = catalog.ToDictionary(FusionGameplay.SpellKey, StringComparer.Ordinal);
            effectParents = catalog.Where(spell => spell.StatusEffectToApply != null && spell.StatusEffectToApply != spell)
                .GroupBy(spell => spell.StatusEffectToApply).ToDictionary(group => group.Key, group => group.ToArray());
            return catalog;
        }

        private static Spell[] DistinctCatalog(IEnumerable<Spell> spells) => spells.GroupBy(FusionGameplay.SpellKey)
            .Select(group => group.FirstOrDefault(spell => "spell_" + spell.Id == group.Key) ?? group.First())
            .OrderBy(spell => spell.RequiredLevel).ThenBy(spell => spell.SpellName).ToArray();

        internal static bool IsForClass(Spell spell, Class characterClass) =>
            spell != null && characterClass != null && spell.UsedBy != null && spell.UsedBy.Contains(characterClass);

        internal static Spell[] CatalogForClass(Class characterClass)
        {
            if (characterClass == null || Catalog().Length == 0) return Array.Empty<Spell>();
            if (!ClassCatalogs.TryGetValue(characterClass, out var spells))
                ClassCatalogs[characterClass] = spells = DistinctCatalog(spellEntries.Where(spell => IsForClass(spell, characterClass)));
            return spells;
        }

        internal static IEnumerable<Spell> SpellsForNode(Class characterClass, int branch, int node) =>
            CatalogForClass(characterClass).Where(spell =>
            {
                var route = For(spell);
                return route.Branch == branch && route.Node == node;
            });

        internal static Spell FromKey(string key)
        {
            Catalog();
            return canonical.TryGetValue(key, out var spell) ? spell : null;
        }

        internal static Spell ForEffect(Spell effect, FusionLedger ledger)
        {
            if (effect == null) return null;
            Catalog();
            string key = FusionGameplay.SpellKey(effect);
            if (key != null && canonical.TryGetValue(key, out var linked) && linked != effect) return linked;
            if (!effectParents.TryGetValue(effect, out var parents)) return effect;
            foreach (var parent in parents)
                if (ledger.Rank(FusionGameplay.SpellKey(parent)) > 0) return parent;
            return effect;
        }
    }
}
