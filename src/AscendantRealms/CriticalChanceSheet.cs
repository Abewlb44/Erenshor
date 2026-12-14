using System;
using UnityEngine;

namespace AscendantRealms
{
    internal static class CriticalChanceSheet
    {
        internal static float DirectSpell(Stats stats)
        {
            float threshold = FusionGameplay.NativeDirectCriticalThreshold(stats);
            float native = Mathf.Clamp(Mathf.Ceil(threshold) / 20f, 0f, 100f);
            float extra = Mathf.Clamp(RebirthBonuses.SpellCriticalChance(stats), 0f, 100f);
            return AfterIndependentRoll(AfterIndependentRoll(native, extra), HeroicCombatCaps.DirectSpellCriticalBonus(stats.Myself));
        }

        internal static float Melee(Stats stats)
        {
            if (stats?.Myself?.MyStats == null) return 0f;
            int scale = stats.DexScaleMod;
            int attempts = Math.Max(0, Mathf.FloorToInt(stats.Myself.MyStats.GetCurrentDex() * (scale / 100f)) + 1);
            int bound = stats.CharacterClass == null ? 100 : 100 - scale;
            float probability = bound > 0 ? Mathf.Clamp01(stats.Level / (float)bound) : stats.Level > 0 ? 1f : 0f;
            float extraAttempt = stats.CharacterClass == GameData.ClassDB.Duelist ? probability
                : stats.CharacterClass == GameData.ClassDB.Stormcaller ? probability * .4f : 0f;
            float bonus = WorldrootGameplay.MeleeCriticalBonus(stats);
            float cap = FusionTestSession.IsActive(stats) ? RebirthBonuses.WeaponCriticalCap : 100f;
            float chance = ExpectedMelee(attempts, probability, extraAttempt, bonus, cap);
            return AfterIndependentRoll(chance, HeroicCombatCaps.MeleeCriticalBonus(stats.Myself));
        }

        // The native roll counts successful Dexterity checks, with each success worth one point of crit chance.
        internal static float ExpectedMelee(int attempts, float probability, float extraAttempt, float bonus, float cap)
        {
            int limit = Math.Max(0, Mathf.CeilToInt(Mathf.Min(90f, cap - bonus)));
            int maxSuccesses = attempts * (extraAttempt > 0 ? 2 : 1);
            if (maxSuccesses <= 90 && maxSuccesses + bonus <= cap || probability <= 0f)
                return Mathf.Clamp(bonus + attempts * (probability + extraAttempt), 0f, cap);
            var distribution = new double[limit + 1];
            distribution[0] = 1d;
            for (int i = 0; i < attempts; i++)
            {
                AddCheck(probability);
                if (extraAttempt > 0f) AddCheck(extraAttempt);
            }
            double result = 0d;
            for (int wins = 0; wins <= limit; wins++)
                result += distribution[wins] * Mathf.Clamp(wins + bonus, 0f, cap);
            return (float)result;

            void AddCheck(float rate)
            {
                if (limit == 0) return;
                distribution[limit] += rate * distribution[limit - 1];
                for (int i = limit - 1; i > 0; i--)
                    distribution[i] = (1d - rate) * distribution[i] + rate * distribution[i - 1];
                distribution[0] *= 1d - rate;
            }
        }

        private static float AfterIndependentRoll(float chance, float extra) =>
            chance + (100f - chance) * Mathf.Clamp01(extra / 100f);
    }
}
