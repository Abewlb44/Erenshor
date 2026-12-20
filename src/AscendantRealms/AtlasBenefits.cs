using System.Collections.Generic;
using System.Linq;

namespace AscendantRealms
{
    internal static class AtlasBenefits
    {
        internal static List<AtlasTextSection> Describe(GrandAtlas atlas, WorldrootGameplay worldroot, FusionGameplay fusion)
        {
            var sections = new List<AtlasTextSection>();
            var player = GameData.PlayerStats;
            if (!atlas.IsClassTree) sections.Add(new AtlasTextSection("Bonus summon", atlas.BonusSummonUnlocked
                ? "Keep two summons active. Cast a vanilla summon first when pairing it with a keystone summon."
                : $"Complete every node in Wildheart, Beastlord and Grovebinder to gain a second summon slot. {atlas.CompletedPetBranches}/3 complete."));
            if (atlas.IsPaladin && SquiresDiscipline.Describe(player) is string[] squire)
                sections.Add(new AtlasTextSection(SquiresDiscipline.Name, squire));
            if (AdventurersGrit.Describe(player) is string[] grit)
                sections.Add(new AtlasTextSection(AdventurersGrit.Name, grit));
            long rebirths = FusionGameplay.CompletedRebirths(player);
            if (rebirths > 0)
            {
                float progress = RebirthBonuses.Progress(rebirths);
                float vital = .1f * progress;
                int hp = UnityEngine.Mathf.RoundToInt(RebirthBonuses.BaseHealth(player) * vital);
                int mana = UnityEngine.Mathf.RoundToInt(RebirthBonuses.BaseMana(player) * vital);
                int stamina = UnityEngine.Mathf.RoundToInt(RebirthBonuses.BaseStamina * vital);
                sections.Add(new AtlasTextSection($"Character rebirths · {rebirths:N0}",
                    $"Level-1 base bonuses · +{hp} HP · +{mana} mana · +{stamina} stamina",
                    $"+{3f * progress:0.##}% damage and healing · +{progress:0.##} pp crit chance",
                    $"Resistance {50f + 10f * progress:0.##} soft / {85f + 3f * progress:0.##}% hard",
                    $"Incoming damage {35f + 5f * progress:0.##}% soft / {45f + 5f * progress:0.##}% hard",
                    $"+{5f * progress:0.##}% character and spell XP · +{3d * rebirths:N0}% of base coin"));
            }
            if (worldroot != null && worldroot.HasActiveCharacter) AddPassiveSections(sections, atlas, worldroot);
            if (fusion != null && fusion.Available) AddSpellSections(sections, atlas, fusion);

            if (sections.Count == 0)
                sections.Add(new AtlasTextSection(null, atlas.Spent == 0
                    ? "Allocate a node to add its benefits here." : "No active Atlas bonuses."));
            return sections;
        }

        private static void AddPassiveSections(List<AtlasTextSection> sections, GrandAtlas atlas, WorldrootGameplay worldroot)
        {
            var combat = new List<string>();
            var attributes = new List<string>();
            var resistances = new List<string>();
            var schools = new List<string>();
            int mana = atlas.WorldrootMaxMana();
            int melee = atlas.WorldrootMeleeDamage();
            if (mana > 0) combat.Add($"+{mana} max mana");
            if (melee > 0) combat.Add($"+{melee} physical damage per melee hit");

            for (int i = 0; i < AtlasPassives.Count; i++)
            {
                var stat = (AtlasStat)i;
                int amount = stat == AtlasStat.PeriodicDamage ? atlas.SpellDamage(periodic: true) - atlas.SpellDamage(periodic: false)
                    : atlas.Passive(stat);
                if (amount <= 0) continue;
                var list = stat >= AtlasStat.Strength && stat <= AtlasStat.Charisma ? attributes
                    : AtlasPassives.IsResistance(stat) ? resistances : AtlasPassives.IsSpellSchool(stat) ? schools : combat;
                string text = AtlasPassives.Format(stat, amount);
                var (start, _) = AtlasPassives.SoftLimit(stat);
                if (start > 0) text += stat == AtlasStat.CastSpeed
                    ? $" · taper after {start:0}% shorter casts" : $" · taper above {start:0}% combined";
                list.Add(text);
            }

            AddGroup(sections, "Combat and recovery", combat);
            AddGroup(sections, "Spell damage by school", schools);
            AddGroup(sections, "Attributes", attributes);
            AddGroup(sections, "Resistances", resistances);
            var boons = new List<string>();
            string aura = worldroot.CurrentAuraBonus();
            if (aura != null) boons.Add(aura);
            if (!atlas.IsClassTree)
                foreach (var bonus in WorldrootTalent.ByNode)
                    if (atlas.Owned[GrandAtlas.WorldrootBranch, bonus.Key] && !string.IsNullOrEmpty(bonus.Value.SpellId))
                        boons.AddRange(AtlasTextSection.LinesOf(bonus.Value.Describe()));
            AddGroup(sections, "Aura and spell bonuses", boons);
        }

        private static void AddSpellSections(List<AtlasTextSection> sections, GrandAtlas atlas, FusionGameplay fusion)
        {
            if (atlas.IsPaladin)
            {
                var perks = new List<string>();
                foreach (var art in FusionGameplay.PaladinAvailableArts)
                {
                    if (fusion.OwnPaladinStar(art)) perks.Add(FusionGameplay.PaladinStarName(art));
                    if (fusion.OwnPaladinArt(art))
                        perks.Add($"{FusionGameplay.PaladinArtName(art)} · {AtlasRankPreview.RankLabels[fusion.PaladinRank(art)]}");
                }
                AddGroup(sections, "Paladin perks and keystones", perks);
                return;
            }
            if (atlas.IsReaver)
            {
                var keystones = FusionGameplay.ReaverAvailableArts.Where(fusion.OwnReaverArt)
                    .Select(art => $"{FusionGameplay.ReaverArtName(art)} · {FusionGameplay.ReaverRoleOf(art)}").ToList();
                AddGroup(sections, "Reaver keystones", keystones);
                return;
            }
            var unlocked = new List<string>();
            foreach (var item in FusionGameplay.AllKeystones())
                if (atlas.Owned[item.Branch, item.Node] && fusion.OwnAbility(item.Branch, item.Node))
                    unlocked.Add($"{GrandAtlas.Name(item.Branch, item.Node)} · {AtlasRankPreview.RankLabels[fusion.AbilityRank(item.Branch, item.Node)]}");
            AddGroup(sections, "Unlocked keystones", unlocked);

            foreach (var spell in fusion.LearnedSpells())
            {
                var route = SpellConstellations.For(spell);
                if (!atlas.Owned[route.Branch, route.Node]) continue;
                int rank = fusion.SpellRank(spell);
                if (rank == 0) continue;
                var effects = FusionGameplay.SpellTierSections(spell, rank);
                sections.Add(new AtlasTextSection($"{spell.SpellName} +{rank}", effects.SelectMany(section => section.Lines).ToArray()));
            }
        }

        private static void AddGroup(List<AtlasTextSection> sections, string label, List<string> lines)
        {
            if (lines.Count > 0) sections.Add(new AtlasTextSection(label, lines.ToArray()));
        }
    }
}
