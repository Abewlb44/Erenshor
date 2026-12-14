using System;
using System.Collections.Generic;
using UnityEngine;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private const string PackBondMasteryKey = "ability_2_19";

        private static bool IsDefensiveEffect(Spell spell) => spell != null && !spell.WornEffect
            && spell.SpellDurationInTicks > 0 && spell.TargetDamage <= 0
            && (spell.ShieldingAmt > 0 || WorldrootGameplay.IsTimedStatBuff(spell)
                && (spell.AC > 0 || spell.MR > 0 || spell.ER > 0 || spell.PR > 0 || spell.VR > 0 || spell.DamageShield > 0));

        private static bool IsDefensiveSpell(Spell spell) => spell != null
            && (IsPaladinWard(spell) || IsDefensiveEffect(spell) || IsDefensiveEffect(AttachedEffect(spell)));

        private static bool IsDefensiveKeystone(int branch, int node)
        {
            if (IsLivingFortress(branch, node)) return false;
            return EndStars[branch, node - 18] == Ability.Ward || EndStars[branch, node - 18] == Ability.Shelter
                || IsAncientTotem(branch, node) || IsSeedRescue(branch, node) || IsVeil(branch, node) || IsTotalEclipse(branch, node)
                || IsMountainHeart(branch, node) || KeystoneHealingStyle(branch, node) == HealingStyle.Rebirth
                || KeystoneCompanionStyle(branch, node) == CompanionStyle.Bond || KeystoneWoundStyle(branch, node) == WoundStyle.Pact;
        }


        private string ActiveDefensiveKeystoneKey() => keystoneRankSource is (int branch, int node, int _)
            && IsDefensiveKeystone(branch, node) ? AbilityKey(branch, node) : null;

        private static bool GainsMasteryWard(string key) => key != null && key != PackBondMasteryKey
            && key != AbilityKey(6, 19) && key != BloodPactKey && key != VeilMasteryKey;

        private int DefensiveMasteryShield(string key) => !GainsMasteryWard(key) || currentMastery == null ? 0
            : currentMastery.DefensiveRunShield(key) + Mathf.RoundToInt(currentMastery.DefensiveBankedShield(key));

        private (int Current, float Permanent) PackBondHealingMastery() => LinearSpellMastery(PackBondMasteryKey);

        private (int Current, float Permanent) LinearSpellMastery(string key) => currentMastery == null ? (0, 0f)
            : (currentMastery.DefensiveRunShield(key) / 5, currentMastery.DefensiveBankedShield(key) / 5f);

        private void GrantDefensiveMasteryWard(Character target, string key, float duration)
        {
            int amount = DefensiveMasteryShield(key);
            if (amount > 0 && duration > 0f) Ward(target, amount, duration, scaleBuff: false, defenseKey: key);
        }

        private void CreditDefensiveHit(Stats player, Character recipient, Character source, bool physical)
        {
            var caster = player.Myself;
            if (recipient.Invulnerable || !IsCombatNpc(source) || !Friendly(recipient, caster)) return;
            HashSet<string> credited = null;
            void Credit(string key)
            {
                if (key != null && (credited ??= new HashSet<string>()).Add(key)) AddMasteryExperience(caster, key);
            }

            float now = Time.time;
            if (barriers.TryGetValue(recipient, out var ward) && ward.Expires > now && ward.Amount > 0)
                Credit(ward.DefenseKey);
            if (bondRecovery.Pet == recipient && bondRecovery.End > now && CurrentCompanion(recipient, caster))
                Credit(PackBondMasteryKey);
            if (physical && rankArmor.TryGetValue(recipient.MyStats, out var armor) && armor.End > now)
                Credit(armor.DefenseKey);
            if ((physical || MountainImmune(recipient)) && mountainCover.Ally == recipient && mountainCover.Ends > now)
                Credit(AbilityKey(14, 18));
            if (recipient == veilAlly && HasBoon(recipient, Boon.Veil)) Credit(VeilMasteryKey);
            if (HasBoon(recipient, Boon.SpiritReturn)) Credit(SpiritReturnMasteryKey);
            if (InEclipse(recipient)) Credit(AbilityKey(10, 18));

            var effects = recipient.MyStats.StatusEffects;
            if (effects == null) return;
            foreach (var effect in effects)
            {
                if (effect == null || effect.Owner != caster || effect.Duration <= 0f || !IsDefensiveEffect(effect.Effect)) continue;
                var spell = periodicCastSources.TryGetValue(effect, out var sourceSpell) ? sourceSpell : effect.Effect;
                Credit(MasteryKey(spell));
            }
        }
    }
}
