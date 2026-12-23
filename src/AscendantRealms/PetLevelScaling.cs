using UnityEngine;

namespace AscendantRealms
{
    // Pets fall behind from mid-game on, so the player's own pets (native summons, charmed pets and the Grove's
    // summons) gain strength with the owner's level: nothing up to level 10, then rising to +80% damage, +70%
    // health and +40% armor at level 35. Early game is unchanged.
    internal sealed partial class FusionGameplay
    {
        private const int PetGrowthStart = 10, PetGrowthFull = 35;
        internal const float PetLevelDamagePercent = 80f, PetLevelHealthPercent = 70f, PetLevelArmorPercent = 40f;

        internal static float PetLevelPower(int ownerLevel)
        {
            float t = Mathf.Clamp01((ownerLevel - PetGrowthStart) / (float)(PetGrowthFull - PetGrowthStart));
            return t * t * (3f - 2f * t);
        }

        internal static float PetLevelDamage(Stats owner) =>
            owner == null ? 0f : PetLevelDamagePercent * PetLevelPower(owner.Level);

        private static void ApplyPetLevelGrowth(Stats pet, ref int armor)
        {
            var owner = GameData.PlayerStats;
            if (pet == null || owner == null || pet == owner || pet.Myself == null || pet.Myself.Master != owner.Myself) return;
            float power = PetLevelPower(owner.Level);
            float gear = DungeonLoot.PetBonus(DungeonLoot.PetStat.Health);
            if (power <= 0f && gear <= 0f) return;
            pet.CurrentMaxHP = Mathf.RoundToInt(pet.CurrentMaxHP * (1f + (PetLevelHealthPercent * power + gear) / 100f));
            armor = Mathf.RoundToInt(armor * (1f + PetLevelArmorPercent * power / 100f));
        }
    }
}
