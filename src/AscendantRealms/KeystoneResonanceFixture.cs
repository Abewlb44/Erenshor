#if KRAKENGARD_FIXTURE
using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        internal static void ReleaseResonanceFixture(Stats player, int branch, int node, Character target,
            int mana = 0, bool paladin = false)
        {
            if (paladin) active.ReleasePaladinArt(player, target, PaladinArt.Syzygy, 0, mana);
            else active.ReleaseKeystone(player, branch, node, 0, mana, target, player.Myself, null);
        }

        internal static (long Damage, (int Level, int Into, int Needed) Progress) ResonanceFixtureTotals(int branch, int node, bool paladin = false)
        {
            string key = paladin ? PaladinKey(PaladinArt.Syzygy) : AbilityKey(branch, node);
            string name = paladin ? PaladinArtName(PaladinArt.Syzygy) : GrandAtlas.Name(branch, node);
            long damage = active.Meter.Rows(false).Where(row => row.Name == name).Sum(row => row.Total);
            return (damage, active.currentMastery.Progress(key));
        }
    }

    internal static partial class KrakengardFixture
    {
        private static IEnumerable<object> VerifyResonance(Stats player, NPC[] enemies, Action<string> log)
        {
            void Check(bool success, string message)
            {
                if (!success) throw new InvalidOperationException(message);
                log("PASS " + message);
            }

            Check(FusionGameplay.KeystoneResonanceChance(-1) == 0f && FusionGameplay.KeystoneResonanceChance(0) == 0f
                && Mathf.Approximately(FusionGameplay.KeystoneResonanceChance(20), .10f)
                && Mathf.Approximately(FusionGameplay.KeystoneResonanceChance(100), .15f), "Half chance and 15% cap.");
            var res = AccessTools.FieldRefAccess<Stats, int>("CurrentRes");
            int beforeRes = res(player), beforeMana = player.CurrentMana;
            int beforeLevel = player.Level;
            var caster = player.Myself;
            bool beforeImmune = caster.Invulnerable;
            var rolls = new List<(Character Target, int Damage)>();
            var echoes = new List<(Character Target, int Damage)>();
            var targets = enemies.Where(npc => npc && npc.NPCName == "A Brittle Skeleton")
                .Select(npc => npc.GetComponent<Character>()).Where(enemy => enemy && enemy.Alive && enemy.isActiveAndEnabled)
                .OrderBy(enemy => Vector3.Distance(enemy.transform.position, caster.transform.position)).Take(4).ToArray();
            if (targets.Length < 4) throw new InvalidOperationException("The live test needs four Bonepits skeletons.");
            var startingHealth = targets.Select(target => target.MyStats.CurrentHP).ToArray();
            var startingMax = targets.Select(target => target.MyStats.CurrentMaxHP).ToArray();
            var startingImmunity = targets.Select(target => target.Invulnerable).ToArray();

            void Stand(Character target)
            {
                if (!PartyStand(caster, target.transform.position, target, 4f))
                    throw new InvalidOperationException("Could not stand in range and line of sight.");
                target.MyStats.CurrentHP = target.MyStats.CurrentMaxHP = 100000;
                GameData.PlayerControl.CurrentTarget = target;
                rolls.Clear();
                echoes.Clear();
            }

            bool SingleEcho() => rolls.Count == 1 && echoes.Count == 1
                && rolls[0].Target == echoes[0].Target && echoes[0].Damage == rolls[0].Damage / 2;
            try
            {
                caster.Invulnerable = true;
                player.Level = 35;
                res(player) = 30;
                FusionGameplay.ResonanceRollObserved = (_, target, damage) => rolls.Add((target, damage));
                FusionGameplay.ResonanceEchoObserved = (_, target, damage) => echoes.Add((target, damage));
                FusionGameplay.ResonanceHitDiagnostic = log;
                FusionGameplay.FixtureResonanceRoll = () => .149f;
                var arrow = targets[0];
                Stand(arrow);
                // Allow legitimate resist rolls without mistaking them for an echo failure.
                for (int attempt = 0; attempt < 8 && rolls.Count == 0; attempt++)
                {
                    if (!PartyStand(caster, arrow.transform.position, arrow, 4f)) continue;
                    arrow.MyNPC.ForceAggroOn(caster);
                    FusionGameplay.ReleaseResonanceFixture(player, 8, 19, arrow, mana: 17);
                }
                // Capture the original impact before the delayed echo.
                float until = Time.realtimeSinceStartup + 4f;
                while (rolls.Count == 0 && Time.realtimeSinceStartup < until) yield return null;
                var original = FusionGameplay.ResonanceFixtureTotals(8, 19);
                int mana = player.CurrentMana;
                int hp = caster.MyStats.CurrentHP;
                yield return new WaitForSecondsRealtime(.35f);
                var echoed = FusionGameplay.ResonanceFixtureTotals(8, 19);
                log($"Starlight diagnostic · caster/target levels {player.Level}/{arrow.MyStats.Level}, resist {arrow.MyStats.GetCurrentMR()}, invulnerable {arrow.Invulnerable}, RES {player.GetCurrentRes()} · rolls [{string.Join(",", rolls.Select(hit => hit.Damage))}] · echoes [{string.Join(",", echoes.Select(hit => hit.Damage))}] · meter {original.Damage}→{echoed.Damage} · mastery {original.Progress}→{echoed.Progress} · mana {mana}→{player.CurrentMana} · HP {hp}→{caster.MyStats.CurrentHP} · target HP {arrow.MyStats.CurrentHP}");
                Check(SingleEcho() && echoed.Damage - original.Damage == echoes[0].Damage
                    && echoed.Progress == original.Progress && player.CurrentMana == mana && caster.MyStats.CurrentHP == hp,
                    "Starlight Arrow echoed half its landed hit on the same enemy, credited the meter once and added no mastery XP, mana or healing.");

                Stand(arrow);
                FusionGameplay.FixtureResonanceRoll = () => .151f;
                FusionGameplay.ReleaseResonanceFixture(player, 8, 19, arrow);
                yield return new WaitForSecondsRealtime(1.6f);
                Check(rolls.Count == 1 && echoes.Count == 0, "A roll just above the cap produced no echo.");

                var blocked = targets[1];
                Stand(blocked);
                blocked.Invulnerable = true;
                FusionGameplay.FixtureResonanceRoll = () => 0f;
                FusionGameplay.ReleaseResonanceFixture(player, 8, 19, blocked);
                yield return new WaitForSecondsRealtime(1.5f);
                Check(rolls.Count == 0 && echoes.Count == 0 && blocked.MyStats.CurrentHP == 100000, "An immune target never spent a damage roll.");
                blocked.Invulnerable = false;

                var solar = targets[2];
                Stand(solar);
                var firstSolar = FusionGameplay.ResonanceFixtureTotals(5, 18);
                FusionGameplay.ReleaseResonanceFixture(player, 5, 18, solar);
                yield return new WaitForSecondsRealtime(5.8f);
                var lastSolar = FusionGameplay.ResonanceFixtureTotals(5, 18);
                Check(SingleEcho() && lastSolar.Damage - firstSolar.Damage > rolls[0].Damage + echoes[0].Damage,
                    "Solar Ascendance carried its single roll across repeated scheduled damage pulses.");

                var paladin = targets[3];
                Stand(paladin);
                FusionGameplay.ReleaseResonanceFixture(player, 0, 0, paladin, paladin: true);
                yield return new WaitForSecondsRealtime(.35f);
                Check(SingleEcho(), "Syzygy used the same single-target half-damage echo.");

                Stand(paladin);
                res(player) = 0;
                FusionGameplay.ReleaseResonanceFixture(player, 0, 0, paladin, paladin: true);
                yield return new WaitForSecondsRealtime(.35f);
                Check(rolls.Count == 0 && echoes.Count == 0 && paladin.MyStats.CurrentHP < 100000,
                    "Zero Resonance did not roll or change the original damage path.");
            }
            finally
            {
                res(player) = beforeRes;
                player.Level = beforeLevel;
                player.CurrentMana = beforeMana;
                caster.Invulnerable = beforeImmune;
                FusionGameplay.FixtureResonanceRoll = null;
                FusionGameplay.ResonanceRollObserved = null;
                FusionGameplay.ResonanceEchoObserved = null;
                FusionGameplay.ResonanceHitDiagnostic = null;
                for (int i = 0; i < targets.Length; i++)
                {
                    if (!targets[i]) continue;
                    targets[i].Invulnerable = startingImmunity[i];
                    targets[i].MyStats.CurrentMaxHP = startingMax[i];
                    if (targets[i].Alive) targets[i].MyStats.CurrentHP = startingHealth[i];
                }
            }
        }
    }
}
#endif
