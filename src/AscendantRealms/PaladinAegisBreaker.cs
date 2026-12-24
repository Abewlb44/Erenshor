using System;
using UnityEngine;

namespace AscendantRealms
{
    // Aegis Breaker: the one-handed-and-shield single-target finisher, the counterpart of Judgment of Reckoning (two-handed).
    // It keeps Shelter of Soluna's enum slot so existing atlas points, ranks and scrolls carry over.
    // A shield smash (physical, scales with shield AC and Endurance) followed by a Holy blade strike. Like every
    // Finisher it spends your Sun and Moon orbs for more damage.
    internal sealed partial class FusionGameplay
    {
        private const PaladinArt AegisBreakerArt = PaladinArt.ShelterOfSoluna;
        private static bool IsAegisBreakerArt(PaladinArt art) => art == AegisBreakerArt;

        private const float AegisSmashShare = .55f;   // the rest of the budget is the Holy strike
        private const float AegisRange = 4.5f;

        private (int Smash, int Strike) AegisBreakerDamage(Stats player, int rank, int bonusPercent = 0)
        {
            const PaladinArt art = AegisBreakerArt;
            var (general, specific) = WorldrootGameplay.SpellDamageModifiers(player, PaladinSpell(art), periodic: false);
            float level = Mathf.Clamp(player.Level, 1, 35) / 35f;
            float budget = PaladinRolePower(art) * level;
            float mastery = MasteryBonus(MasteryPower(PaladinKey(art)), healing: false, periodic: false);
            float common = (1f + general / 100f) * (1f + specific / 100f) * (1f + RebirthBonuses.DamagePercent(player) / 100f)
                * (1f + bonusPercent / 100f) * PaladinPace(art);
            float shield = 2f * PaladinShieldArmor() + .6f * player.GetCurrentEnd();
            float smash = RankedDamage(budget * AegisSmashShare * 1.08f + .6f * mastery + shield + PhysicalSpellFlat(player, false), rank)
                * common * (1f + WorldrootGameplay.PhysicalDamagePercent(player) / 100f);
            float strike = RankedDamage(budget * (1f - AegisSmashShare) + .4f * mastery + 1.2f * (PaladinPrimary?.WeaponDmg ?? 0)
                + PaladinIntelligenceDamage(player, GameData.DamageType.Magic), rank) * common;
            return (Mathf.Max(1, Mathf.RoundToInt(smash)), Mathf.Max(1, Mathf.RoundToInt(strike)));
        }

        private static bool AegisBreakerTarget(Stats player, Character choice, out Character target)
        {
            target = choice;
            var caster = player.Myself;
            return CanOpenAgainst(target, caster) && Near(caster, target, AegisRange) && Visible(target);
        }

        private void ReleaseAegisBreaker(Stats player, Character target, int rank)
        {
            const PaladinArt art = AegisBreakerArt;
            var caster = player.Myself;
            int tier = PaladinTier(rank);
            string name = PaladinArtName(art);
            int spent = OrbsSpent(art);
            bool sundered = HasSunder(target), eclipse = FinisherCast(art)?.Eclipse == true;
            int bonus = tier >= 2 && sundered ? 10 : 0;
            if (tier >= 4 && target.MyStats.CurrentHP * 100L <= target.MyStats.CurrentMaxHP * 35L) bonus += 20;
            var amount = AegisBreakerDamage(player, rank, bonus);
            var resonance = BeginKeystoneResonance(player, PaladinKey(art), name);
            float critical = sundered ? .10f : 0f;

            int smash = ExpansionHit(player, target, art, amount.Smash, resonance, school: GameData.DamageType.Physical, bonusCritical: critical);
            if (smash <= 0) return;
            if (target.Alive) target.MyNPC?.ManageAggro(Pct(smash, 40), caster);
            if (!PaladinTargetSurvives(target)) return;
            if (tier >= 1) ArmorCrack(target, 6, 6f);
            Schedule(player, .2f, () =>
            {
                if (!caster.Alive || !OwnPaladinArt(art) || !PaladinTargetSurvives(target) || !HasPaladinWeaponFor(art)) return;
                KeystoneVisuals.PaladinTransfer(art, caster.transform, target.transform);
                ExpansionHit(player, target, art, amount.Strike, resonance, award: false, school: GameData.DamageType.Magic, bonusCritical: critical);
                if (!PaladinTargetSurvives(target)) return;
                if (tier >= 3 && spent >= 3)
                {
                    if (target.BossXp < 1f && !target.MyStats.Stunned) Stun(caster, target, 1.2f);
                    FortifyRank(caster, 0, 6f, 16, armorMasteryKey: PaladinKey(art));
                }
            });
            if (tier >= 5 && eclipse) GainConviction(caster, inCombat: true, CelestialMark.Moon, 2);
        }

        private string AegisBreakerDescription(int rank, Stats player)
        {
            var hit = AegisBreakerDamage(player, rank);
            return $"Requires a one-handed melee weapon and shield. Smash the target with your shield for {hit.Smash:N0} physical damage before armor "
                + $"(scales with shield AC and Endurance), then strike for {hit.Strike:N0} Holy damage before resistance."
                + "\nSundered enemies take +0.10× critical damage.";
        }

        private static string[] AegisBreakerMilestones() => new[]
        {
            "The smash reduces armor by 6% for 6s.",
            "Both hits deal 10% more to a Sundered enemy.",
            "Spending 3 or more orbs stuns a non-boss enemy for 1.2s and grants you +16 AC for 6s.",
            "The hits deal 20% more to enemies below 35% health.",
            "An Eclipse gives back two Moon orbs."
        };
    }
}
