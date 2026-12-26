using System;
using UnityEngine;

namespace AscendantRealms
{
    internal static class RebirthBonuses
    {
        internal const float WeaponCriticalCap = 90f;
        internal const float DirectSpellCriticalCap = 75f;
        internal const float DotCriticalCap = 90f;
        internal const float HealCriticalCap = 75f;
        internal const float ExceptionalHealCap = 20f;
        internal static double WeightedRebirths(long rebirths) =>
            Math.Max(0, Math.Min(rebirths, 20))
            + Math.Max(0, Math.Min(rebirths, 100) - 20) * .66d
            + Math.Max(0, rebirths - 100) * .33d;

        internal static float Progress(long rebirths) => (float)(1d - Math.Pow(2d, -WeightedRebirths(rebirths) / 8d));
        internal static float Progress(Stats player) => Progress(FusionGameplay.CompletedRebirths(player));
        internal static Stats OwnerStats(Character actor)
        {
            var player = GameData.PlayerStats;
            return actor != null && player != null && (actor == player.Myself || actor.Master == player.Myself) ? player : null;
        }
        internal static int Attribute(Stats player) => Mathf.RoundToInt(10f * Progress(player));
        internal static float DamagePercent(Stats player) => 3f * Progress(player) + EquipmentEnchantments.Bonus(player, EquipmentEnchantments.Kind.Empowered);
        internal static float CriticalChance(Stats player) =>
            Progress(player) + DungeonGearBonuses.Bonus(player, DungeonGearBonuses.Kind.CriticalChance);
        internal static float CriticalDamagePercent(Stats player) =>
            3f * Progress(player) + DungeonGearBonuses.Bonus(player, DungeonGearBonuses.Kind.CriticalDamage);
        internal static float SpellCriticalChance(Stats player) => CriticalChance(player) + WorldrootGameplay.SpellCriticalChance(player);
        internal static float WeaponCriticalDamageBonus(Stats player) =>
            EquipmentEnchantments.Bonus(player, EquipmentEnchantments.Kind.Vicious);
        internal static float MeleeCriticalMultiplier(Stats player) =>
            1.5f * (1f + CriticalDamagePercent(player) / 100f) * (1f + WeaponCriticalDamageBonus(player) / 100f);

        internal static float CriticalMultiplier(float multiplier, Stats caster, Stats rebirthOwner = null) => multiplier > 1f
            ? multiplier * (1f + CriticalDamagePercent(rebirthOwner ?? caster) / 100f)
                * (1f + (WeaponCriticalDamageBonus(caster) + EquipmentEnchantments.Bonus(caster, EquipmentEnchantments.Kind.SpellFerocity)) / 100f)
            : multiplier;
        internal static bool RollExtraSpellCritical(Stats player)
        {
            float chance = SpellCriticalChance(player);
            return chance > 0f && UnityEngine.Random.value * 100f < chance;
        }
        internal static float DirectNativeCriticalThreshold(float threshold, Stats player)
        {
            float extra = Mathf.Min(DirectSpellCriticalCap, SpellCriticalChance(player)) / 100f;
            float ceiling = Mathf.Floor(2000f * (DirectSpellCriticalCap / 100f - extra) / (1f - extra));
            return Mathf.Min(threshold, ceiling);
        }
        internal static float HealingPercent(Stats player) => 3f * Progress(player);
        internal static float XpMultiplier(Stats player) => 1f + .05f * Progress(player) + Rebirth.ExperienceBonus
            + EquipmentEnchantments.Bonus(player, EquipmentEnchantments.Kind.Learned) / 100f;
        internal static float VitalPercent(Stats player) => 10f * Progress(player);
        internal static float RegenPercent(Stats player) => 5f * Progress(player);
        internal static float MovePercent(Stats player) => 3f * Progress(player);
        internal static float RangePercent(Stats player) => 3f * Progress(player);
        internal static float ArmorPenetration(Stats player) => 2f * Progress(player) + EquipmentEnchantments.Bonus(player, EquipmentEnchantments.Kind.Piercing);
        internal static float SpellPenetration(Stats player) => 2f * Progress(player) + EquipmentEnchantments.Bonus(player, EquipmentEnchantments.Kind.Unravelling);

        internal static int BaseHealth(Stats stats) => stats.BaseHP + 5
            + 2 * stats.BaseEnd * Mathf.Clamp(stats.CharacterClass.EndBenefit, 1, 40) / 100;
        internal static int BaseMana(Stats stats)
        {
            int intelligence = Mathf.Clamp(stats.CharacterClass.IntBenefit, 1, 40);
            return stats.BaseMana + intelligence + Mathf.Clamp(stats.CharacterClass.WisBenefit, 1, 40)
                + Mathf.RoundToInt(stats.BaseInt * intelligence / 3f);
        }
        internal const int BaseStamina = 100;

        internal static float WithHardCap(float total, float soft, float hard)
        {
            if (total <= soft) return total;
            float midpoint = (hard - soft) * .5f;
            float gain = (total - soft) * .25f;
            if (gain > midpoint) gain = midpoint + (gain - midpoint) * .4f;
            return Mathf.Min(hard, soft + gain);
        }

        // Normalize the exponential tail so the ceiling is reachable at four times the effective headroom.
        internal static float RaisedCurve(float raw, float start, float limit, float maximumSoft, float maximumHard, float progress)
        {
            if (progress <= 0f) return AtlasPassives.Taper(raw, start, limit - start);
            float soft = Mathf.Lerp(start, maximumSoft, progress);
            float hard = Mathf.Lerp(limit, maximumHard, progress);
            if (raw <= soft) return raw;
            float width = hard - soft;
            float excess = (raw - soft) / width;
            if (excess >= 4f) return hard;
            // This decay solves decay = 1 - exp(-4 * decay), keeping the marginal gain at 1 at the cap.
            const double decay = .9801725987;
            float gain = (float)(width * (1d - Math.Exp(-decay * excess)) / decay);
            return soft + Mathf.Min(raw - soft, gain);
        }

        // Every point is worth a little less than the last, from the first one: 20 points stop 16%, 40 stop 27%, 80 stop 40%
        // and 160 stop 53%. No amount reaches the limit.
        internal const float ResistanceLimit = 80f, ResistanceHalfway = 80f;
        internal static float ResistanceCap(float progress) => ResistanceLimit + 3f * progress;
        internal static float Resistance(float raw, float progress) => raw <= 0f ? raw : ResistanceCap(progress) * raw / (raw + ResistanceHalfway);
        internal static float Avoidance(float raw, float progress) => RaisedCurve(raw, 30f, 55f, 32f, 60f, progress);
        internal static float Haste(float raw, float progress) => raw <= 45f ? raw : RaisedCurve(raw, 45f, 75f, 50f, 80f, progress);
        internal static float SharedGuard(float raw, float progress) => RaisedCurve(raw, 35f, 45f, 40f, 50f, progress);

        internal static float LifeSteal(float total, float progress) => progress <= 0f ? total : WithHardCap(total + progress, 10f, 20f);
        internal static float HealthOnHit(float total, float progress) => progress <= 0f ? total : WithHardCap(total + progress, 7f, 14f);
        internal static float ManaOnHit(float total, float progress) => progress <= 0f ? total : WithHardCap(total + .5f * progress, 3f, 6f);
        internal static float ExceptionalHeal(float total, float progress) => progress <= 0f
            ? Mathf.Min(total, ExceptionalHealCap) : WithHardCap(total, 10f, ExceptionalHealCap);
        internal static float ExtraStrike(float total, float progress) => progress <= 0f ? total : WithHardCap(total + progress, 35f, 65f);
        internal static float DualWield(float total, float progress) => progress <= 0f ? total : WithHardCap(total + progress, 90f, 100f);
        internal static float ProcChance(float total, float progress) => progress <= 0f || total <= 0f ? total
            : WithHardCap(total + progress, 20f, 40f);
        internal static float Reflection(float total, float progress) => progress <= 0f ? total : WithHardCap(total, 10f, 25f);

    }
}
