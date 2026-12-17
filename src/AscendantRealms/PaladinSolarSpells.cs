using System;
using UnityEngine;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private const string SolunasTouchSpellId = "27767124";
        private const string SolunasTouchSkillId = "38827190";
        private const string GlareOfSolunaSpellId = "11174852";
        private const string SolarWindsSpellId = "4810582";
        private const int SolarWindsDurationBonus = 20;

        private static bool IsSolunasTouch(Spell spell) => spell?.Id == SolunasTouchSpellId;
        private static bool IsGlareOfSoluna(Spell spell) => spell?.Id == GlareOfSolunaSpellId;
        private static bool IsSolarWinds(Spell spell) => spell?.Id == SolarWindsSpellId;

        private static bool IsSolunasTouchPassive(Character caster, Spell spell, bool usesMana, bool isProc, bool resonating) =>
            caster == GameData.PlayerStats?.Myself && IsPaladin(caster?.MyStats) && !usesMana && isProc && !resonating
            && IsSolunasTouch(spell) && caster.MySkills?.KnownSkills?.Exists(skill => skill?.Id == SolunasTouchSkillId) == true;

        private static int GlareDamage(Spell spell, Stats caster, int rank, float mastery)
        {
            float basis = 12 + 2 * Mathf.Clamp(caster.Level, 1, 35)
                + .35f * PaladinIntelligenceDamage(caster, GameData.DamageType.Magic);
            float flat = MasteryBonus(mastery, healing: false, periodic: false);
            int scaled = Mathf.RoundToInt(ScaleNativeSpellDamage(basis, flat, rank, caster, spell, periodic: false));
            return Scale(scaled, RebirthBonuses.DamagePercent(caster));
        }

        private void ObserveNativeSolarDebuff(ResolveFrame frame, Stats recipient, StatusEffect status,
            (StatusEffect Effect, float Remaining) before)
        {
            var enemy = recipient.Myself;
            if (!frame.IsPlayerCast || !frame.UsesMana || frame.ItemProc || frame.EquipmentSource.HasValue
                || frame.Spell.Type != Spell.SpellType.StatusEffect || status.Duration <= 0f || status.Owner != frame.Caster
                || !PaladinPrototypeActive || !IsCombatNpc(enemy) || Friendly(enemy, frame.Caster)) return;

            CreditNativePaladinAspect(frame, enemy, NativePaladinAspect(frame.Spell.SpellName));
            if (IsSolarWinds(frame.Spell) && (!ReferenceEquals(status, before.Effect) || status.Duration > before.Remaining))
                status.Duration += Mathf.RoundToInt(status.Duration * SolarWindsDurationBonus / 100f);
            if (!IsGlareOfSoluna(frame.Spell) || frame.PaladinGlareResolved) return;
            frame.PaladinGlareResolved = true;
            var source = frame.Caster;
            string name = frame.Spell.SpellName;
            string key = MasteryKey(frame.Spell);
            int amount = GlareDamage(frame.Spell, source.MyStats, CastingRank(frame.Spell, source.MyStats), frame.MasteryPower);
            int dealt = Hit(source, enemy, amount, canOpen: true, type: GameData.DamageType.Magic,
                spellName: name, masteryScaled: false, spellSource: frame.Spell);
            if (dealt <= 0) return;
            RecordSpellDamage(key, enemy, dealt, periodic: false);
            frame.MasteryEvents++;
        }
    }
}
