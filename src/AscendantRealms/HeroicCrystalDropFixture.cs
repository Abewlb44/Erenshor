#if KRAKENGARD_FIXTURE
using System;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace AscendantRealms
{
    internal static partial class KrakengardFixture
    {
        private delegate bool CrystalRoll(int worldTier, NPC npc, Character character, float multiplier, out bool attempted);

        private static void VerifyHeroicCrystalDrops(HeroicProgression progression, NPC[] enemies, Action<int> setTier, Action<string> log)
        {
            var roller = progression.Provider.Assembly.GetType("ErenshorHeroicdifficulty.Config.HeroicCurrencyRoller", true);
            var roll = (CrystalRoll)Delegate.CreateDelegate(typeof(CrystalRoll), AccessTools.DeclaredMethod(roller, "RollForCrystals"));
            var hasClear = AccessTools.DeclaredMethod(roller, "HasTrialTierBeenBeaten");
            var zoneCheck = AccessTools.DeclaredMethod(roller, "IsCurrentZoneEligibleForCrystal");
            var cleared = AccessTools.DeclaredField(progression.Provider, "HighestTrialTierBeaten");
            var consume = AccessTools.DeclaredMethod(progression.Provider, "ConsumeHeroicInventoryItem");
            var npc = enemies.First(candidate => candidate && candidate.NPCName == "Molorai Militia Warrior"
                && candidate.GetComponent<Character>() is Character character && character.Alive);
            var enemy = npc.GetComponent<Character>();
            var ids = HeroicSlots.Crystals;
            var quantities = ids.ToDictionary(id => id, HeroicSlots.Quantity);
            var originalClear = cleared.GetValue(null);
            int originalMobLevel = enemy.MyStats.Level, originalTier = progression.Difficulty;
            var random = UnityEngine.Random.state;
            bool failed = false;

            void CheckRoll(int tier, int mobLevel, int highestClear, bool eligible)
            {
                setTier(tier);
                cleared.SetValue(null, highestClear);
                enemy.MyStats.Level = mobLevel;
                bool granted = false;
                bool sawAttempt = false;
                int countBefore = ids.Sum(HeroicSlots.Quantity);
                for (int attempt = 0; attempt < (eligible ? 1024 : 1) && !granted; attempt++)
                {
                    granted = roll(HeroicRewards.ActiveTier, npc, enemy, 1f / 3f, out bool attempted);
                    sawAttempt |= attempted;
                }
                int added = ids.Sum(HeroicSlots.Quantity) - countBefore;
                if (granted != eligible || sawAttempt != eligible || eligible && added <= 0 || !eligible && added != 0)
                {
                    failed = true;
                    log($"FAIL Tier {HeroicRewards.ActiveTier}, level {enemy.MyStats.Level}, clear {cleared.GetValue(null)}: "
                        + $"attempted {sawAttempt}, granted {granted}, inventory {added}, expected eligible {eligible}, "
                        + $"Normal clear check {hasClear.Invoke(null, new object[] { 0 })}, "
                        + $"Heroic clear check {hasClear.Invoke(null, new object[] { 1 })}, zone {zoneCheck.Invoke(null, null)}.");
                    return;
                }
                log($"PASS Tier {tier} · enemy Lv{mobLevel} · trial clear {highestClear} · {(eligible ? $"awarded {added} crystal(s) to inventory" : "no crystal roll")}.");
            }

            try
            {
                UnityEngine.Random.InitState(65724);
                CheckRoll(0, originalMobLevel, 0, false);
                CheckRoll(0, 32, 0, false);
                CheckRoll(0, 33, 0, true);
                CheckRoll(1, originalMobLevel, 0, false);
                CheckRoll(1, originalMobLevel, 1, true);
                CheckRoll(10, originalMobLevel, 0, false);
                CheckRoll(10, originalMobLevel, 1, true);
                if (failed) throw new InvalidOperationException("The native crystal drop matrix failed.");
            }
            finally
            {
                UnityEngine.Random.state = random;
                enemy.MyStats.Level = originalMobLevel;
                cleared.SetValue(null, originalClear);
                foreach (string id in ids)
                {
                    int added = HeroicSlots.Quantity(id) - quantities[id];
                    if (added > 0) consume.Invoke(null, new object[] { id, added, true });
                }
                setTier(originalTier);
            }
        }
    }
}
#endif
