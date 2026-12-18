using UnityEngine;

namespace AscendantRealms
{
    // Paladin support: strongest at level 1, fading linearly until level 25, then holding at a permanent floor.
    internal static class SquiresDiscipline
    {
        internal const string Name = "Squire's Discipline";
        internal const int FadeLevel = 25;
        private const float MaxAttackRoll = 20f, FloorAttackRoll = 8f;
        private const float MaxMeleeDamagePercent = 130f, FloorMeleeDamagePercent = 37.5f;
        private const float MaxManaRegenerationPercent = 100f, FloorManaRegenerationPercent = 25f;

        private static bool Applies(Stats stats) => stats != null && stats == GameData.PlayerStats
            && FusionGameplay.IsPaladin(stats) && FusionTestSession.IsActive(stats);

        // 1 at level 1, 0 from level 25 on.
        private static float Fade(Stats stats) => Mathf.Clamp01((FadeLevel - stats.Level) / (float)(FadeLevel - 1));

        private static float Value(Stats stats, float max, float floor) =>
            !Applies(stats) ? 0f : Mathf.Max(floor, max * Fade(stats));

        internal static int AttackRoll(Stats stats) => Mathf.RoundToInt(Value(stats, MaxAttackRoll, FloorAttackRoll));
        internal static float MeleeDamagePercent(Stats stats) => Value(stats, MaxMeleeDamagePercent, FloorMeleeDamagePercent);
        internal static float ManaRegenerationPercent(Stats stats) => Value(stats, MaxManaRegenerationPercent, FloorManaRegenerationPercent);

        internal static string[] Describe(Stats stats)
        {
            if (!Applies(stats)) return null;
            return new[]
            {
                $"+{AttackRoll(stats)} attack roll · +{MeleeDamagePercent(stats):0.#}% auto-attack damage · +{ManaRegenerationPercent(stats):0.#}% mana regeneration",
                $"Stronger at low levels. From level {FadeLevel}: +{FloorAttackRoll:0} attack roll, +{FloorMeleeDamagePercent:0.#}% auto-attack damage, +{FloorManaRegenerationPercent:0}% mana regeneration."
            };
        }
    }

    // Every other class: a starting auto-attack bonus that fades out by level 20, so early fights go faster.
    internal static class AdventurersGrit
    {
        internal const string Name = "Adventurer's Grit";
        internal const int FadeLevel = 20;
        private const float MaxMeleeDamagePercent = 100f;

        private static bool Applies(Stats stats) => stats != null && stats == GameData.PlayerStats
            && !FusionGameplay.IsPaladin(stats) && FusionTestSession.IsActive(stats);

        internal static float MeleeDamagePercent(Stats stats) => !Applies(stats) ? 0f
            : MaxMeleeDamagePercent * Mathf.Clamp01((FadeLevel - stats.Level) / (float)(FadeLevel - 1));

        internal static string[] Describe(Stats stats) => !Applies(stats) || stats.Level >= FadeLevel ? null : new[]
        {
            $"+{MeleeDamagePercent(stats):0.#}% auto-attack damage",
            $"Starts at +{MaxMeleeDamagePercent:0}% at level 1 and fades out by level {FadeLevel}."
        };
    }
}
