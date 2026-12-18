using UnityEngine;

namespace AscendantRealms
{
    // Early-level Paladin support: full strength at level 1, fading linearly to nothing at level 25.
    internal static class SquiresDiscipline
    {
        internal const string Name = "Squire's Discipline";
        internal const int FadeLevel = 25;
        private const int MaxAttackRoll = 10;
        private const float MaxMeleeDamagePercent = 50f;
        private const float MaxManaRegenerationPercent = 100f;

        internal static float Strength(Stats stats)
        {
            if (stats == null || stats != GameData.PlayerStats || !FusionGameplay.IsPaladin(stats)
                || !FusionTestSession.IsActive(stats)) return 0f;
            return Mathf.Clamp01((FadeLevel - stats.Level) / (float)(FadeLevel - 1));
        }

        internal static int AttackRoll(Stats stats) => Mathf.RoundToInt(MaxAttackRoll * Strength(stats));
        internal static float MeleeDamagePercent(Stats stats) => MaxMeleeDamagePercent * Strength(stats);
        internal static float ManaRegenerationPercent(Stats stats) => MaxManaRegenerationPercent * Strength(stats);

        internal static string[] Describe(Stats stats)
        {
            if (Strength(stats) <= 0f) return null;
            return new[]
            {
                $"+{AttackRoll(stats)} attack roll · +{MeleeDamagePercent(stats):0.#}% auto-attack damage · +{ManaRegenerationPercent(stats):0.#}% mana regeneration",
                $"Fades with each level and ends at level {FadeLevel}."
            };
        }
    }
}
