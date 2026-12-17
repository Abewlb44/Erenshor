#if PALADIN_FIXTURE
using System;
using System.Collections.Generic;
using UnityEngine;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private IEnumerable<object> VerifyTotemHealing(Stats player, Action<bool, string> check)
        {
            var caster = player.Myself;
            var previousSource = keystoneRankSource;
            check(TotemPulseHealing(1000, 0) == 40 && TotemPulseHealing(2000, 0) == 80,
                "Base pulses restore 4% of each recipient’s maximum HP.");
            check(TotemPulseHealing(1000, 4) == 50 && TotemPulseHealing(1000, 6) == 58
                && TotemPulseHealing(1000, 8) == 68 && TotemPulseHealing(1000, 10, final: true) == 102,
                "Fusion ranks scale the max-HP component, and the final +10 pulse reaches 10.2%.");
            currentMastery.AwardPrecise(TotemMasteryKey, int.MaxValue);
            check(LinearSpellMastery(TotemMasteryKey) == (50, 0f)
                && TotemHealValue(102, player) == WorldrootGameplay.ScaleSpellHealing(102, 50f, player, 0),
                "Level 50 contributes 50 flat HP to a final pulse before healing modifiers.");
            check(currentMastery.RebirthSkill(TotemMasteryKey, useScroll: false)
                && LinearSpellMastery(TotemMasteryKey) == (0, 25f),
                "Rebirth banks 25 flat HP per pulse and starts a fresh mastery run.");
            var previousHP = (player.CurrentHP, player.CurrentMaxHP, caster.Invulnerable);
            try
            {
                caster.Invulnerable = true;
                player.CurrentMaxHP = 2000;
                player.CurrentHP = 200;
                int expected = TotemHealValue(TotemPulseHealing(2000, 10), player);
                string preview = KeystoneSupportValues(0, 18, 10, player);
                check(preview.Contains($"{expected:N0} HP/sec"), "The live tooltip uses the same amount as the cast.");
                recentSpellHealing.Remove(TotemMasteryKey);
                keystoneRankSource = (0, 18, 10);
                try { CastAncientTotem(player, caster, 10); }
                finally { keystoneRankSource = previousSource; }
                float deadline = Time.realtimeSinceStartup + 3f;
                while (!recentSpellHealing.ContainsKey(TotemMasteryKey) && Time.realtimeSinceStartup < deadline)
                    yield return null;
                check(recentSpellHealing.TryGetValue(TotemMasteryKey, out var heal) && heal.Tick >= expected,
                    $"The scheduled Totem pulse restored {heal.Tick} HP and used its periodic-heal attribution.");
                check(currentMastery.ExperienceToNextLevel(TotemMasteryKey, 1) <
                    SpellMasteryBook.ExperiencePrecision * SpellMasteryBook.ProgressAt(SpellMasteryBook.ProgressAt(0).Next).Next,
                    "A successful in-world healing pulse earned mastery XP.");

                ClearAncientTotems();
                barriers.Remove(caster);
                player.CurrentHP = player.CurrentMaxHP;
                check(!RestoreTotemPulse(caster, 100, rank: 5) && CurrentTotemWard(caster) == 0,
                    "Rank +5 cannot bank excess healing.");
                keystoneRankSource = (0, 18, 6);
                try { CastAncientTotem(player, caster, 6); }
                finally { keystoneRankSource = previousSource; }
                int immediateWard = CurrentTotemWard(caster);
                float pulseDeadline = Time.realtimeSinceStartup + 3f;
                while (CurrentTotemWard(caster) <= immediateWard && Time.realtimeSinceStartup < pulseDeadline)
                    yield return null;
                check(player.CurrentHP == player.CurrentMaxHP && CurrentTotemWard(caster) > immediateWard,
                    "A scheduled +6 pulse turned full-health overhealing into extra ward HP.");
                ClearAncientTotems();
                int priorWard = CurrentTotemWard(caster);
                RestoreTotemPulse(caster, 100, rank: 6);
                check(CurrentTotemWard(caster) > priorWard, "Two pulses accumulate in the same Totem ward.");
                RestoreTotemPulse(caster, 4 * player.CurrentMaxHP, rank: 6);
                check(CurrentTotemWard(caster) == player.CurrentMaxHP && player.CurrentHP == player.CurrentMaxHP,
                    "The combined Totem ward and health cannot exceed twice max HP.");
                check(UseBarrier(player, caster, 250) == 0 && CurrentTotemWard(caster) == player.CurrentMaxHP - 250,
                    "Incoming damage consumes the overheal ward through normal absorption.");
            }
            finally
            {
                ClearAncientTotems();
                barriers.Remove(caster);
                (player.CurrentHP, player.CurrentMaxHP, caster.Invulnerable) = previousHP;
            }
        }
    }
}
#endif
