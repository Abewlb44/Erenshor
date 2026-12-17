using System;
using UnityEngine;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        internal static int DurationRankPerk(int rank) => rank >= 10 ? 30 : rank >= 7 ? 20 : rank >= 4 ? 10 : 0;
        internal static int BuffDurationBonus(int rank) => rank >= 9 ? 3 : rank >= 6 ? 2 : rank >= 3 ? 1 : 0;
        internal static int ExtraDamagePulses(int rank) => rank >= 9 ? 2 : rank >= 5 ? 1 : 0;
        private static int ExtraRecoveryPulses(int rank) => rank >= 10 ? 2 : rank >= 6 ? 1 : 0;

        private static bool IsDurationPerkEffect(Spell effect) =>
            effect != null && effect.SpellDurationInTicks > 0 && !effect.WornEffect
            && !effect.RootTarget && !effect.StunTarget && !effect.FearTarget && !effect.CharmTarget
            && !effect.CrowdControlSpell && !effect.BreakOnDamage && !effect.GrantInvisibility && effect.PetToSummon == null;

        internal static float RankedStatusDuration(float duration, int rank) =>
            duration > 1f && !float.IsInfinity(duration) && !float.IsNaN(duration)
                ? duration + Mathf.RoundToInt(duration * DurationRankPerk(rank) / 100f) : duration;

        private static void RememberStatusBeforeCast(Stats __instance, Spell __0, Character __3,
            out (StatusEffect Effect, float Remaining) __state)
        {
            __state = default;
            var game = active;
            var frame = game?.resolver;
            if (frame == null || frame.Caster != __3 || !IsDurationPerkEffect(__0) || __instance.StatusEffects == null) return;
            bool ranked = HasSpellTierNode(frame.Spell) && game.ledger.Rank(SpellKey(frame.Spell)) >= 4;
            if (!ranked && !CanExtendNativeBuff(__instance, __0, __3) && !(PaladinPrototypeActive && IsSolarWinds(frame.Spell))) return;
            foreach (var status in __instance.StatusEffects)
                if (status != null && status.Effect == __0 && status.Owner == __3)
                {
                    __state = (status, status.Duration);
                    return;
                }
        }

        private static void ApplyDurationRankPerk(ResolveFrame frame, Stats target, Spell spell, StatusEffect effect,
            (StatusEffect Effect, float Remaining) before, int rank)
        {
            if (DurationRankPerk(rank) == 0 || !IsDurationPerkEffect(spell) || effect.Owner != frame.Caster
                || (ReferenceEquals(effect, before.Effect) && effect.Duration <= before.Remaining)) return;
            bool damageOverTime = spell.TargetDamage > 0 && !Friendly(target.Myself, frame.Caster);
            bool beneficial = spell.TargetDamage <= 0 && Friendly(target.Myself, frame.Caster);
            if (damageOverTime || beneficial) effect.Duration = RankedStatusDuration(effect.Duration, rank);
        }

        private static string DescribeNativeDurationPerk(Spell spell, int rank)
        {
            int benefit = DurationRankPerk(rank);
            if (benefit <= 0 || (!IsDurationPerkEffect(spell) && !IsDurationPerkEffect(spell.StatusEffectToApply)))
                return "";
            return $" Eligible timed effects last +{benefit}% longer, rounded to whole ticks.";
        }

        private static int TailPulseDamage(int damage, int pulse, int fullPulses) =>
            pulse <= fullPulses ? damage : Pct(damage, 70);

        private static string DescribePulseTail(int rank, int baseDamage)
        {
            int extra = ExtraDamagePulses(rank);
            return extra == 0 ? "" : $" At this rank, {extra} additional {(extra == 1 ? "pulse deals" : "pulses deal")} {Pct(baseDamage, 70)} damage each.";
        }
    }
}
