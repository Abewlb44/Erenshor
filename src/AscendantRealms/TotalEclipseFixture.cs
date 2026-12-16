#if KRAKENGARD_FIXTURE
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.AI;

namespace AscendantRealms
{
    internal static partial class KrakengardFixture
    {
        private static IEnumerable<object> CheckTotalEclipse(Stats player, Action<string> log)
        {
            var caster = player.Myself;
            Vector3 position = caster.transform.position;
            var enemy = UnityEngine.Object.FindObjectsOfType<NPC>().Select(npc => npc.GetComponent<Character>())
                .Where(candidate => FusionGameplay.EclipseFixtureEnemy(caster, candidate))
                .OrderBy(candidate => (candidate.transform.position - position).sqrMagnitude)
                .First();
            bool invulnerable = caster.Invulnerable;
            Vector3 enemyPosition = enemy.transform.position;
            var agent = enemy.GetComponent<NavMeshAgent>();
            bool agentEnabled = agent != null && agent.enabled;
            bool npcEnabled = enemy.MyNPC.enabled;
            try
            {
                if (agentEnabled) agent.enabled = false;
                enemy.MyNPC.enabled = false;
                enemy.transform.position = position + 2f * caster.transform.forward;
                Physics.SyncTransforms();
                foreach (var step in FusionGameplay.VerifyTotalEclipse(player, enemy, log)) yield return step;
            }
            finally
            {
                enemy.transform.position = enemyPosition;
                if (agentEnabled) agent.enabled = true;
                enemy.MyNPC.enabled = npcEnabled;
                Physics.SyncTransforms();
                caster.Invulnerable = invulnerable;
                GameData.PlayerControl.CurrentTarget = null;
                GameData.Autoattacking = false;
            }
        }
    }

    internal sealed partial class FusionGameplay
    {
        internal static bool EclipseFixtureEnemy(Character caster, Character enemy) =>
            CanOpenAgainst(enemy, caster) && enemy.MyStats.CurrentHP > 3000;

        internal static IEnumerable<object> VerifyTotalEclipse(Stats player, Character enemy, Action<string> log)
        {
            void Check(bool success, string message)
            {
                if (!success) throw new InvalidOperationException(message);
                log("PASS " + message);
            }

            var game = active ?? throw new InvalidOperationException("Fusion gameplay is unavailable.");
            var caster = player.Myself;
            caster.Invulnerable = false;
            int previousHealth = player.CurrentHP;
            bool previousAlive = caster.Alive;
            caster.Alive = true;
            player.CurrentHP = player.CurrentMaxHP;
            GameData.PlayerControl.CurrentTarget = enemy;
            GameData.Autoattacking = false;
            int previousEnemyHealth = enemy.MyStats.CurrentHP;
            bool enemyInvulnerable = enemy.Invulnerable;
            enemy.Invulnerable = false;
            var previousAggro = enemy.MyNPC.CurrentAggroTarget;
            enemy.MyNPC.CurrentAggroTarget = caster;
            int threshold = (int)Math.Ceiling(player.CurrentMaxHP * .30d);
            var hits = new List<string>();
            try
            {
                ResonanceHitDiagnostic = hits.Add;
                for (int rank = 0; rank <= 10; rank++)
                {
                    game.OpenEclipse(player, caster, rank);
                    Check(game.eclipse.Threshold == threshold && game.eclipse.CounterCap == EclipseCounterCap(rank),
                        $"+{rank} uses a {threshold} damage threshold and the existing {EclipseCounterCap(rank)} base cap.");
                    int amount = (threshold - 1) / 2;
                    int remainder = threshold - 1 - amount;
                    Check(game.InterceptEclipse(player, caster, enemy, amount) == amount - Pct(amount, 35)
                        && game.InterceptEclipse(player, caster, enemy, remainder) == remainder - Pct(remainder, 35)
                        && game.eclipse.IncomingDamage == threshold - 1 && game.InEclipse(caster),
                        $"+{rank} absorbs both hits and waits one point below threshold.");
                    if (rank != 0 && rank != 10) continue;

                    Vector3 center = game.eclipse.Center;
                    Check(EnemiesNear(caster, center, EclipseRadius).Contains(enemy),
                        $"Prepared {enemy.MyStats.MyName} as a valid counter target (distance {Vector3.Distance(center, enemy.transform.position):0.##}, visible {Visible(enemy)}, reach {KeystoneEffectReach(caster)}, allowed {CanOpenAgainst(enemy, caster)}).");
                    game.InterceptEclipse(player, caster, enemy, 1);
                    Check(!game.InEclipse(caster) && game.InterceptEclipse(player, caster, enemy, amount) == amount,
                        $"+{rank} ends at the exact threshold and cannot counter twice.");
                    yield return new WaitForSecondsRealtime(.8f);
                    int expected = Scale(Math.Min(threshold * EclipseCounterMultiplier, EclipseCounterCap(rank)),
                        WorldrootGameplay.SpellSchoolDamage(player, AtlasStat.VoidDamage));
                    expected = Scale(expected, RankCountercastBonus(player));
                    log($"Counter diagnostic: {string.Join(" | ", hits)}; ledger {game.GetLedger(player) != null}; caster alive {caster.Alive}; targets {EnemiesNear(caster, center, EclipseRadius).Count()}");
                    var inputs = hits.Where(line => line.StartsWith("Hit input "))
                        .Select(line => int.Parse(line.Substring("Hit input ".Length).Split(',')[0])).ToArray();
                    Check(inputs.Length > 0 && Math.Abs(inputs.Sum() - expected) <= inputs.Length - 1
                        && hits.Any(line => line.StartsWith("Native hit ") && !line.StartsWith("Native hit 0,")),
                        $"+{rank} counter landed on {enemy.MyStats.MyName} with expected pre-mitigation damage {expected}.");
                    hits.Clear();
                    enemy.MyStats.CurrentHP = previousEnemyHealth;
                }

                game.OpenEclipse(player, caster, 0);
                game.eclipse.End = Time.time - 1;
                Check(game.InterceptEclipse(player, caster, enemy, threshold) == threshold && hits.Count == 0,
                    "An expired field neither absorbs nor counters.");
                player.CurrentHP = player.CurrentMaxHP;
                int baseline = player.CurrentHP;
                int rawHit = Math.Max(10, threshold / 5);
                caster.DamageMe(rawHit, true, GameData.DamageType.Physical, enemy, false, false, 0);
                baseline -= player.CurrentHP;
                game.OpenEclipse(player, caster, 10);
                game.barriers.Remove(caster);
                player.CurrentHP = player.CurrentMaxHP;
                int before = player.CurrentHP;
                caster.DamageMe(rawHit, true, GameData.DamageType.Physical, enemy, false, false, 0);
                long beforeAbsorption = game.eclipse.IncomingDamage;
                Check(game.InEclipse(caster) && beforeAbsorption > 0 && before - player.CurrentHP < baseline,
                    $"A Dire Wolf damage event counted {beforeAbsorption} toward the threshold and removed {before - player.CurrentHP} HP with the field, versus {baseline} without it.");
                for (int i = 0; i < 10 && game.InEclipse(caster); i++)
                    caster.DamageMe(rawHit, true, GameData.DamageType.Physical, enemy, false, false, 0);
                yield return new WaitForSecondsRealtime(.8f);
                Check(!game.InEclipse(caster) && hits.Count(line => line.StartsWith("Hit input ")) == 1
                    && enemy.MyStats.CurrentHP < previousEnemyHealth,
                    "Repeated native Dire Wolf hits triggered exactly one damaging counter.");
            }
            finally
            {
                ResonanceHitDiagnostic = null;
                game.ClearEclipse();
                game.barriers.Remove(caster);
                player.CurrentHP = previousHealth;
                caster.Alive = previousAlive;
                if (enemy.Alive) enemy.MyStats.CurrentHP = previousEnemyHealth;
                enemy.Invulnerable = enemyInvulnerable;
                enemy.MyNPC.CurrentAggroTarget = previousAggro;
            }
        }
    }
}
#endif
