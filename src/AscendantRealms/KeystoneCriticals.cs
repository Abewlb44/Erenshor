using UnityEngine;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private const string ArcaneProficiencySkillId = "8312964";
        private const string CriticalDotsAscensionId = "19108265";
        private const float CriticalTickMultiplier = 1.5f;

        private static float RollKeystoneDamageCritical(Character caster, bool periodic)
        {
            var skills = caster?.MySkills;
            if (skills == null || caster.MyStats == null) return 1f;
            if (periodic)
                return RollRebirthDotCrit(skills, caster.MyStats)
                    ? RebirthBonuses.CriticalMultiplier(CriticalTickMultiplier, caster.MyStats) : 1f;

            var stats = caster.MyStats;
            float threshold = NativeDirectCriticalThreshold(stats);
            bool nativeCritical = threshold > 0f && Random.Range(0, 2000) < threshold;
            return nativeCritical || RebirthBonuses.RollExtraSpellCritical(stats)
                ? RebirthBonuses.CriticalMultiplier(Random.Range(1.1f, 1.3f), stats) : 1f;
        }

        internal static float NativeDirectCriticalThreshold(Stats stats)
        {
            var proficiency = GameData.SkillDatabase?.GetSkillByID(ArcaneProficiencySkillId);
            return proficiency != null && stats.Myself?.MySkills?.KnownSkills?.Contains(proficiency) == true
                ? RebirthBonuses.DirectNativeCriticalThreshold(stats.GetCurrentInt() * (stats.IntScaleMod / 100f), stats) : 0f;
        }

        private static bool RollRebirthDotCrit(UseSkill skills, Stats caster)
        {
            float chance = 33 * Mathf.Clamp(skills.GetAscensionRank(CriticalDotsAscensionId), 0, 3)
                + RebirthBonuses.SpellCriticalChance(caster);
            return chance > 0 && Random.value * 100f < Mathf.Min(RebirthBonuses.DotCriticalCap, chance);
        }
    }
}
