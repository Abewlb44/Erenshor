using System.Linq;
using UnityEngine;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private const float ChaliceJudgmentRadius = 12f;
        private static int ChaliceJudgmentPercent(int rank) => rank >= 8 ? 14 : rank >= 2 ? 12 : 10;
        private static int WellspringJudgmentTargets(int rank) => rank >= 8 ? 4 : 3;
        private static float WellspringJudgmentRadius(int rank) => rank >= 4 ? 6f : 5f;

        private void ReleaseWellspringJudgment(Character caster, Character target, int rank)
        {
            const PaladinArt art = PaladinArt.SealOfTheWellspring;
            var player = caster.MyStats;
            var point = target.transform.position;
            float radius = WellspringJudgmentRadius(rank);
            int damage = ExpansionDamage(player, art, rank);
            var others = EnemiesNear(caster, point, radius).Where(enemy => enemy != target)
                .Take(WellspringJudgmentTargets(rank) - 1).ToArray();
            bool restored = RestoreWellspring(caster, 2 * WellspringMana(player, rank), JudgmentName(art));
            KeystoneVisuals.PaladinPulse(art, point, radius, sound: true);
            bool landed = PaladinTargetSurvives(target) && ExpansionHit(player, target, art, damage, award: false) > 0;
            foreach (var enemy in others)
                landed |= ExpansionHit(player, enemy, art, Pct(damage, 65), award: false) > 0;
            if (landed && !restored) AddMasteryExperience(caster, PaladinKey(art));
        }

        private int ChaliceJudgmentHeal(Stats player, Stats ally, int rank) =>
            SpellHealingValue(Pct(ally.CurrentMaxHP, ChaliceJudgmentPercent(rank)),
                MasteryPower(PaladinKey(PaladinArt.HallowedChalice)), rank, player, periodic: false);

        private void ReleaseChaliceJudgment(Character caster, int rank)
        {
            const PaladinArt art = PaladinArt.HallowedChalice;
            var allies = Allies(caster).Distinct().Where(ally => ally != null && ally.Alive && Friendly(ally, caster)
                && Near(caster, ally, ChaliceJudgmentRadius)).OrderBy(HealthFraction).ToArray();
            KeystoneVisuals.SealInscription(caster.transform, chalice: true, released: true);
            bool helped = false;
            foreach (var ally in allies)
                helped |= ExpansionHeal(ally, art, ChaliceJudgmentHeal(caster.MyStats, ally.MyStats, rank));
            if (rank >= 6 && allies.Length > 0)
                helped |= Ward(allies[0], Pct(allies[0].MyStats.CurrentMaxHP, 2 + PaladinTier(rank) / 2), 5f,
                    spellName: PaladinArtName(art));
            if (helped) AddMasteryExperience(caster, PaladinKey(art));
        }
    }
}
