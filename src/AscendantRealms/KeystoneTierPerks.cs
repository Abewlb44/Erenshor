using System.Linq;
using UnityEngine;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private static bool IsAncientShell(int branch, int node) => branch == 6 && node == 19;
        private static int AncientShellCastingArmor() => DefensiveRankArmor(9, 30);
        private static int AncientShellArmorDuration(int rank) => rank >= 4 ? 15 : 12;
        private static int AncientShellBreakArmor(int rank) => rank >= 8 ? DefensiveRankArmor(16, 40) : DefensiveRankArmor(12, 34);

        private void ScheduleShellBreak(Stats player, Character recipient, int rank)
        {
            Schedule(player, 0f, () =>
            {
                if (!Friendly(recipient, player.Myself) || !OwnAbility(6, 19)) return;
                FortifyRank(recipient, 0, 12f, AncientShellBreakArmor(rank), AbilityKey(6, 19));
                if (rank >= 8) GrantRankResists(recipient, 6, 6, 0, 12f);
                if (rank >= 10) rankCountercast[recipient.MyStats] = (Time.time + ExtendBuff(10f), StrengthenBuff(6));
            });
        }

        private (int Branch, int Node, int Rank)? keystoneRankSource;
        private bool applyingKeystoneTier;

        private static TierStyle KeystoneTierStyle(int branch, int node)
        {
            var role = EndStars[branch, node - 18];
            var technique = KeystoneTechniques[branch, node - 18];
            var companion = KeystoneCompanionStyle(branch, node);
            if (companion == CompanionStyle.Alpha || companion == CompanionStyle.Sovereign || companion == CompanionStyle.Avatar)
                return TierStyle.Strike;
            var fire = KeystoneFireStyle(branch, node);
            if (fire != FireStyle.None || KeystoneImpactStyle(branch, node) == ImpactStyle.Phoenix)
                return TierStyle.Cinder;
            var wound = KeystoneWoundStyle(branch, node);
            if (wound == WoundStyle.Pact) return TierStyle.Ward;
            if (wound != WoundStyle.None) return TierStyle.Affliction;
            if (branch == 17) return TierStyle.Venom;
            if (branch == 12) return TierStyle.Frost;
            if (IsTotalEclipse(branch, node)) return TierStyle.Void;
            if (IsStarlightArrow(branch, node)) return TierStyle.Chain;
            if (IsVeil(branch, node)) return TierStyle.Ward;
            if (IsLivingFortress(branch, node) || IsMountainHeart(branch, node)
                || IsAncientTotem(branch, node) || IsSeedRescue(branch, node) || IsAncientShell(branch, node))
                return TierStyle.Ward;
            switch (role)
            {
                case Ability.Summon:
                case Ability.Companion: return TierStyle.Companion;
                case Ability.Spring: return TierStyle.Renewal;
                case Ability.Recovery: return TierStyle.Mend;
                case Ability.Mana: return TierStyle.Focus;
                case Ability.Control: return KeystoneControlStyle(branch, node) == ControlStyle.Prison
                        ? TierStyle.Control : TierStyle.Area;
                case Ability.Siphon: return TierStyle.Siphon;
                case Ability.Shelter:
                case Ability.Ward: return TierStyle.Ward;
            }
            switch (technique)
            {
                case Technique.Arc:
                case Technique.Spear:
                case Technique.Arrow: return TierStyle.Chain;
                case Technique.Cloud:
                case Technique.Geyser:
                case Technique.Comet:
                case Technique.Quake:
                case Technique.Bramble:
                case Technique.Volley:
                case Technique.Hail:
                case Technique.Spores: return TierStyle.Area;
                default: return TierStyle.Strike;
            }
        }

        private void ObserveKeystoneRankHit(Character source, Character enemy, int dealt)
        {
            if (applyingKeystoneTier || !keystoneRankSource.HasValue || dealt <= 0) return;
            var origin = keystoneRankSource.Value;
            if (KeystoneControlStyle(origin.Branch, origin.Node) == ControlStyle.Bramble) return;
            if (!OwnAbility(origin.Branch, origin.Node)) return;
            var player = GameData.PlayerStats;
            if (player == null || !player.Myself.Alive || (source != player.Myself && source.Master != player.Myself)) return;

            var style = KeystoneTierStyle(origin.Branch, origin.Node);
            var spell = KeystoneSpell(origin.Branch, origin.Node);
            if (KeystoneControlStyle(origin.Branch, origin.Node) != ControlStyle.Winter)
                ObserveElementalRankHit(player, enemy, spell, origin.Branch, dealt, origin.Rank >= 10);
            if (!Engaged(enemy, player.Myself) || IsMoonwellGeyser(origin.Branch, origin.Node)
                || KeystoneImpactStyle(origin.Branch, origin.Node) == ImpactStyle.Convergence) return;
            if (!OffensiveTier(style) || TierGrade(origin.Rank) == 0 || Time.time < nextOffensiveTier) return;
            var effect = new SpellEvent(spell, player.Myself, enemy.MyStats, dealt, false);
            ApplyKeystoneRankEffect(player, effect, style, origin.Rank, dealt);
        }

        private void ApplyKeystoneCastRank(Stats player, int branch, int node, int rank, Character ally, Character enemy, Character pet)
        {
            if (IsAncientShell(branch, node) || IsAncientTotem(branch, node) || IsMountainHeart(branch, node)
                || IsLivingFortress(branch, node) || IsSeedRescue(branch, node)
                || KeystoneHealingStyle(branch, node) != HealingStyle.None) return;
            var style = KeystoneTierStyle(branch, node);
            if (TierGrade(rank) == 0 || !OwnAbility(branch, node) || OffensiveTier(style) || Time.time < nextSupportTier
                || EndStars[branch, node - 18] == Ability.Summon) return;
            var caster = player.Myself;
            var target = style == TierStyle.Control ? enemy : style == TierStyle.Companion ? pet : ally ?? caster;
            if (target == null || target.MyStats == null
                || (style == TierStyle.Control ? !Engaged(target, caster) : !Friendly(target, caster))) return;
            var spell = KeystoneSpell(branch, node);
            int reference = Pct(target.MyStats.CurrentMaxHP, 6);
            var effect = new SpellEvent(spell, caster, target.MyStats, reference, true);
            int perkRank = ManaSupportStyle(branch, node) == ManaSupport.Lucid
                ? rank switch { 4 or 5 => 2, 10 => 8, _ => rank } : rank;
            ApplyKeystoneRankEffect(player, effect, style, perkRank, reference);
        }

        private void ApplyKeystoneRankEffect(Stats player, SpellEvent effect, TierStyle style, int rank, int amount)
        {
            int grade = TierGrade(rank);
            int power = TierPower(rank, linked: false);
            bool offense = OffensiveTier(style);
            int cap = 6 + player.Level;
            if (offense && Decode(effect.Spell.Id, KeystonePrefix, out int branch, out int node))
                cap = UnityEngine.Mathf.RoundToInt(cap * KeystoneDamageScale(branch, node));
            int payload = System.Math.Min(cap, Pct(amount, power));
            var previous = keystoneRankSource;
            keystoneRankSource = null;
            applyingKeystoneTier = true;
            try
            {
                bool basic = TriggerTierEffect(player, effect, style, grade, power, payload, rank);
                bool extra = ApplyRankMilestones(player, effect, style, rank, payload);
                if (style == TierStyle.Affliction && grade == 3)
                {
                    var target = effect.Target.Myself;
                    MarkTierExposure(target, 5);
                    if (rank == 10 && effect.Target.CurrentHP * 2 < effect.Target.CurrentMaxHP)
                        TierDamage(player.Myself, target, Pct(payload, 25), effect.Spell, "affliction surge");
                }
                if (!basic && !extra) return;
                if (offense) nextOffensiveTier = Time.time + OffensiveTierCooldown;
                else nextSupportTier = Time.time + SupportTierCooldown;
            }
            finally
            {
                applyingKeystoneTier = false;
                keystoneRankSource = previous;
            }
        }

        private static AtlasTextSection KeystoneMilestones(int branch, int node, int rank)
        {
            bool nodeOwned = active?.OwnAbility(branch, node) == true;
            if (KeystoneControlStyle(branch, node) == ControlStyle.Bramble)
                return KeystoneMilestoneRows(new[]
                {
                    $"The first volley roots for {BrambleArrowstormRootSeconds(2):0.##}s.",
                    $"Fire {BrambleVolleys(4)} volleys.",
                    $"Damaging volleys reduce poison resistance by up to {BrambleResistanceLoss} points for {BrambleResistanceSeconds:0}s.",
                    $"Fire {BrambleVolleys(8)} volleys.",
                    $"The first volley roots for {BrambleArrowstormRootSeconds(10):0.##}s and adds more venom damage to rooted enemies."
                }, rank, nodeOwned);
            if (EndStars[branch, node - 18] == Ability.Summon)
                return SummonMilestones(rank, guardian: node == 18, nodeOwned: nodeOwned);
            var healing = KeystoneHealingStyle(branch, node);
            if (healing != HealingStyle.None) return KeystoneMilestoneRows(KeystoneHealingMilestones(healing), rank, nodeOwned);
            if (IsAncientTotem(branch, node))
                return KeystoneMilestoneRows(new[]
                {
                    "The stream can heal a second ally, including your companion.",
                    "Spawn a second totem. It extends coverage and adds 25% of base pulse healing.",
                    "Each pulse gains another 20% of base healing. Excess healing becomes a ward capped at the ally’s max HP.",
                    "Spawn a third totem. It extends coverage and adds another 25% of base pulse healing.",
                    "The final pulse heals for 50% more of the max-HP component."
                }, rank, nodeOwned);
            if (IsLivingFortress(branch, node))
                return new AtlasTextSection("Fusion ranks",
                    $"+5 · Field lasts {FortressDuration(5)}s with {FortressGuard(5)} guard, +{FortressDodge(5)} dodge, and +{FortressResistance(5)} to all resistances before buff modifiers.",
                    $"+8 · Field lasts {FortressDuration(8)}s with {FortressGuard(8)} guard, +{FortressDodge(8)} dodge, and +{FortressResistance(8)} to all resistances before buff modifiers. Shockwaves can hit {FortressTargets(8)} enemies.");
            if (IsSeedRescue(branch, node))
                return KeystoneMilestoneRows(new[]
                {
                    $"The rescue radius expands to {SeedRadius(2):0}m.",
                    "A second seed blooms shortly after the first.",
                    $"A full rescue heal rises to {SeedHealPercent(6)}% of the ally's maximum health before modifiers.",
                    "A third seed blooms after the second.",
                    $"A full rescue heal rises to {SeedHealPercent(10)}% of the ally's maximum health before modifiers."
                }, rank, nodeOwned);
            if (IsTotalEclipse(branch, node))
                return KeystoneMilestoneRows(new[]
                {
                    $"The base shared counter cap reaches {EclipseCounterCap(2):N0} before Void spell damage.",
                    "Individual recharge is reduced by 20%.",
                    $"The base shared counter cap reaches {EclipseCounterCap(6):N0} before Void spell damage.",
                    "The field lasts 6 seconds.",
                    $"The base shared counter cap reaches {EclipseCounterCap(10):N0} before Void spell damage."
                }, rank, nodeOwned);
            if (IsMountainHeart(branch, node))
                return KeystoneMilestoneRows(new[]
                {
                    $"Initial immunity lasts {MountainImmunity(2):0.##}s.",
                    $"Reflect {MountainReflectionRate():0.#%} of incoming direct damage plus flat mastery and physical scaling.",
                    $"Blocking a physical hit reduces the attacker's armor by {MountainCrack}% for {MountainCrackDuration}s. The protection window rises to {MountainWindow(6)}s.",
                    $"Initial immunity lasts {MountainImmunity(8):0.##}s and you can block a fourth hit.",
                    $"Block {MountainBlock(10)}% per charge and reflect {MountainFracturedReflection}% more against an enemy with reduced armor. The protection window rises to {MountainWindow(10)}s."
                }, rank, nodeOwned);
            if (IsStonebreak(branch, node))
                return KeystoneMilestoneRows(new[]
                {
                    $"Reduce armor by {StonebreakCrack(2)}% for {StonebreakDuration(2)}s.",
                    $"Deal {StonebreakFracturedBonus(4)}% extra damage against enemies with reduced armor.",
                    $"Extend the armor breach to {StonebreakDuration(6)}s.",
                    $"Reduce armor by {StonebreakCrack(8)}% and deal {StonebreakFracturedBonus(8)}% extra damage to already weakened armor.",
                    $"Landing a hit grants +{StrengthenBuff(StonebreakMomentumBonus)}% physical damage for {ExtendBuff(StonebreakMomentumDuration):0.#}s."
                }, rank, nodeOwned);
            if (IsAncientShell(branch, node))
                return KeystoneMilestoneRows(new[] { "Also wards one nearby ally for 4% of their maximum HP before modifiers.",
                    $"The casting AC bonus lasts {AncientShellArmorDuration(4)}s.", $"When the shell breaks, it grants +{ArmorBuffPreview(AncientShellBreakArmor(6), AbilityKey(6, 19))} AC for 12s.",
                    $"On break, the bonus is +{ArmorBuffPreview(AncientShellBreakArmor(8), AbilityKey(6, 19))} AC and +6 magic and elemental resistance for 12s.",
                    "Breaking the shell also grants +6% direct spell damage for 10s." }, rank, nodeOwned);
            if (KeystoneControlStyle(branch, node) == ControlStyle.Winter)
                return KeystoneMilestoneRows(new[] { $"Freeze lasts {WinterFreeze(2):0.##}s.", $"The shatter deals {WinterShatter(4)}% of spell damage.",
                    $"Freeze lasts {WinterFreeze(6):0.##}s.", $"The shatter deals {WinterShatter(8)}% of spell damage.",
                    $"Freeze lasts {WinterFreeze(10):0.##}s and the shatter deals {WinterShatter(10)}% of spell damage." }, rank, nodeOwned);
            if (IsMoonwellGeyser(branch, node))
            {
                var rewards = new[]
                {
                    $"The pool restores {MoonwellManaPercent(2)}% of maximum mana.",
                    "The eruption can hit a second enemy.",
                    $"The pool lasts {MoonwellPoolDuration(6)}s and restores {MoonwellManaPercent(6)}% of maximum mana to up to {MoonwellAllyClaims(6)} allies.",
                    "The eruption can hit a third enemy.",
                    $"The pool restores {MoonwellManaPercent(10)}% of maximum mana. Enemies hit lose {MoonwellArmorCrack}% armor for {MoonwellArmorCrackDuration:0}s."
                };
                for (int i = 0; i < rewards.Length; i++)
                    rewards[i] = $"The eruption gains {MoonwellMilestoneImpactPower} percentage points of damage scaling. " + rewards[i];
                return KeystoneMilestoneRows(rewards, rank, nodeOwned);
            }
            if (KeystoneImpactStyle(branch, node) == ImpactStyle.Convergence)
                return KeystoneMilestoneRows(ConvergenceMilestones(), rank, nodeOwned);
            var style = KeystoneTierStyle(branch, node);
            if (IsVeil(branch, node))
            {
                var milestones = SupportMilestoneText(style, active?.KeystoneSpell(branch, node));
                foreach (int tier in new[] { 2, 4, 6, 8, 10 })
                {
                    string improvement = tier is 4 or 8 ? $"The Veil lasts {VeilDuration(tier):0}s."
                        : $"The Veil grants +{VeilSpeed(tier)}% movement, +{VeilGuard(tier)} guard, and +{VeilDodge(tier)} dodge.";
                    milestones[tier / 2 - 1] = improvement + " " + milestones[tier / 2 - 1];
                }
                return KeystoneMilestoneRows(milestones, rank, nodeOwned);
            }
            if (style == TierStyle.Affliction)
            {
                var kind = GetAfflictionKind(GrandAtlas.Name(branch, node), KeystoneElement(branch, node), branch);
                var (six, ten) = AdditionalMilestones(style, kind);
                var descriptions = new[]
                {
                    "A damaging hit can echo, flavored by the affliction.",
                    "The echo gains a larger share of the triggering damage.",
                    six,
                    "A damaging hit also exposes the enemy to 5% more damage on the next hit.",
                    "A target below half health takes a small affliction surge. " + (kind == AfflictionKind.Contagion ? "" : ten)
                };
                return new AtlasTextSection("Rank milestones", descriptions.Select((description, index) =>
                {
                    int milestone = 2 * (index + 1);
                    return $"+{milestone} {(!nodeOwned || rank < milestone ? "(locked) " : "")}{description}";
                }).ToArray());
            }
            if (KeystoneWoundStyle(branch, node) == WoundStyle.Pact)
            {
                var milestones = SupportMilestoneText(style, active?.KeystoneSpell(branch, node));
                milestones[2] = $"Self-cast spell lifesteal rises to {PactSpellLifesteal(6)}%.";
                milestones[4] = $"Self-cast spell lifesteal rises to {PactSpellLifesteal(10)}%.";
                return KeystoneMilestoneRows(milestones, rank, nodeOwned);
            }
            var section = MilestoneSection(style, default, rank, nodeOwned, spell: active?.KeystoneSpell(branch, node));
            if (KeystoneControlStyle(branch, node) == ControlStyle.Prison)
                section.Lines[DreamBondRank / 2 - 1] = $"+{DreamBondRank} {(!nodeOwned || rank < DreamBondRank ? "(locked) " : "")}{DreamBondDescription}";
            if (ManaSupportStyle(branch, node) == ManaSupport.Lucid)
                foreach (int tier in new[] { 4, 10 })
                    section.Lines[tier / 2 - 1] = $"+{tier} {(!nodeOwned || rank < tier ? "(locked) " : "")}{LucidEchoMilestone(tier)}";
            return section;
        }

        private static AtlasTextSection KeystoneMilestoneRows(string[] descriptions, int rank, bool nodeOwned) =>
            new AtlasTextSection("Rank milestones", descriptions.Select((description, index) =>
            {
                int milestone = 2 * (index + 1);
                return $"+{milestone} {(!nodeOwned || rank < milestone ? "(locked) " : "")}{description}";
            }).ToArray());
    }
}
