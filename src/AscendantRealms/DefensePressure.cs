using UnityEngine;

namespace AscendantRealms
{
    // Stronger enemies make your defences count for less, so resistances and armor cannot be overcapped late game.
    //   Resistance: divided by 1 + 2% per attacker level above 10 + 10% per Heroic difficulty tier, before the resist soft cap.
    //               Example: 95 resistance is the cap against a level 10 mob on normal, but counts as 63 against a level 35 one.
    //   Armor:      divided by 1 + 10% per Heroic difficulty tier when it mitigates a hit. Higher-level mobs already
    //               cut armor's value in the base game, because their attack power rises.
    // Only your character and your companions are affected, the same characters the resist and armor soft caps apply to.
    internal static class DefensePressure
    {
        internal const int ReferenceLevel = 10;
        private const float ResistPerLevel = .02f, ResistPerTier = .10f, ArmorPerTier = .10f;
        internal const int MaxTier = 10;

        internal static float Resist(int attackerLevel, int tier) =>
            1f + ResistPerLevel * Mathf.Max(0, attackerLevel - ReferenceLevel) + ResistPerTier * Mathf.Clamp(tier, 0, MaxTier);

        internal static float Armor(int tier) => 1f + ArmorPerTier * Mathf.Clamp(tier, 0, MaxTier);

        // Resistance after pressure; negative resistance (a weakness) is left alone.
        internal static float PressuredResistance(float total, int attackerLevel, int tier) =>
            total > 0f ? total / Resist(attackerLevel, tier) : total;

        // The resist percentage the character sheet shows against an attacker of the given level.
        internal static float EffectiveResistPercent(float total, int attackerLevel, int tier, float rebirthProgress) =>
            RebirthBonuses.Resistance(PressuredResistance(total, attackerLevel, tier), rebirthProgress);
    }
}
