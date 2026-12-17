using System;
using UnityEngine;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private static bool HasWellspringWeapon() =>
            PaladinPrimary?.ThisWeaponType is Item.WeaponType.OneHandMelee or Item.WeaponType.TwoHandMelee;

        private static int WellspringMana(Stats player, int rank, bool marked = false)
        {
            int percent = 2 + (rank >= 2 ? 1 : 0) + (rank >= 10 ? 1 : 0) + (marked && rank >= 4 ? 1 : 0);
            int cap = 9 + 2 * player.Level + 4 * PaladinTier(rank) + (rank >= 8 ? 12 : 0);
            return Math.Min(Pct(player.GetCurrentMaxMana(), percent), cap);
        }

        private static int WellspringJudgmentHits(int rank) => rank >= 6 ? 3 : 2;

        private bool RestoreWellspring(Character caster, int mana, string name)
        {
            if (RestoreMana(caster.MyStats, mana, name) <= 0) return false;
            AddMasteryExperience(caster, PaladinKey(PaladinArt.SealOfTheWellspring));
            return true;
        }

        private void TryWellspringOnHit(Character caster, Character enemy)
        {
            var seal = paladinSeal;
            RestoreWellspring(caster, WellspringMana(caster.MyStats, seal.Rank, HasPaladinMark(enemy)), PaladinArtName(seal.Art));
        }

        private void CreditWeaponSealStrike(Character caster, Character enemy, int damage)
        {
            if (paladinSeal.Art is PaladinArt.SealOfTheWellspring or PaladinArt.HallowedChalice)
                TriggerPaladinSeal(caster, enemy, damage);
            if (paladinJudgment.Art == PaladinArt.SealOfTheWellspring)
                TriggerPaladinJudgment(caster, enemy, damage, melee: true);
        }

        private string WellspringDescription(int rank, Stats player) =>
            $"For {PaladinSealDuration(rank):0.#}s, each landed melee strike restores {WellspringMana(player, rank):N0} mana. Only one seal can be active."
            + (rank >= 4 ? $" A marked enemy can restore up to {WellspringMana(player, rank, marked: true):N0} mana." : "")
            + $"\nJudgment consumes the seal, restores {2 * WellspringMana(player, rank):N0} mana, and bursts for {ExpansionDamage(player, PaladinArt.SealOfTheWellspring, rank):N0} magic damage to the target before resistance. Up to {WellspringJudgmentTargets(rank) - 1} other enemies within {WellspringJudgmentRadius(rank):0}m take 65% damage. The primary target is marked for 8s. Your next {WellspringJudgmentHits(rank)} landed melee strikes against it restore {WellspringMana(player, rank):N0} mana, at most once every 1.5s.";

        private static string[] WellspringMilestones() => new[]
        {
            "Increase mana on hit from 2% to 3% of your maximum, subject to the per-hit cap.",
            "Landed hits against Sunlit or Moonlit targets restore up to 1% more of your maximum mana. Judgment’s blast radius grows to 6m.",
            "Judgment of the Wellspring refunds mana on a third landed strike.",
            "Increase the per-hit mana cap by 12 and reach a fourth enemy with Judgment.",
            "Increase mana on hit to 4% of your maximum, subject to the per-hit cap."
        };
    }
}
