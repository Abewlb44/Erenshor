using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace AscendantRealms
{
    // oath=1, a Paladin: Moonlit Oath with weapon hits on real enemies, at the lowest and the highest rank, and cast from the keyboard's way in.
    internal sealed partial class FusionGameplay
    {
        internal static IEnumerable<object> MoonlitOathSteps(Stats player, string home, Action<string> log, Action<bool, string> Check)
        {
            Champions.Paused = ZoneEvents.Paused = true;
            BossBoons.HoldForTest();
            yield return new WaitForSecondsRealtime(4f);
            var game = active;
            var me = player.Myself;
            const PaladinArt art = PaladinArt.MoonlitOath;
            Check(IsPaladin(player), "a Paladin");
            log("  " + game.PaladinDescription(art, 0, player));
            log("  " + game.PaladinDescription(art, 10, player));
            var foes = UnityEngine.Object.FindObjectsOfType<NPC>().Where(DungeonClear.Combatant).Select(npc => npc.GetComponent<Character>())
                .Where(one => one.Alive && !one.Invulnerable && one.MyStats.CurrentMaxHP > 0).OrderByDescending(one => one.MyStats.CurrentMaxHP).Take(4).ToArray();
            Check(foes.Length >= 3, $"{foes.Length} enemies");
            var foe = foes[0]; var second = foes[1]; var weak = foes[2];
            void Full(Character one) { if (one.Alive) one.MyStats.CurrentHP = one.MyStats.CurrentMaxHP; player.CurrentHP = player.CurrentMaxHP; }
            // What the oath adds to one landed weapon hit.
            int Swing(Character one, bool weapon = true)
            {
                int before = one.MyStats.CurrentHP, own = 0;
                bool was = game.weaponHit;
                int landed = game.moonlitOath.Landed;
                game.weaponHit = weapon;
                try { own = one.DamageMe(20, true, GameData.DamageType.Physical, me, false, false, 20); }
                finally { game.weaponHit = was; }
                return before - one.MyStats.CurrentHP - Math.Max(0, own);
            }
            IEnumerable<object> Hit(Character one, List<int> added)
            {
                for (int tries = 0; tries < 60; tries++)
                {
                    Full(one);
                    int extra = Swing(one);
                    yield return new WaitForSeconds(MoonlitOathPause + .05f);
                    if (extra > 0) { added.Add(extra); yield break; }
                }
            }
            // A keystone needs to see its enemy.
            void Beside(Character one)
            {
                me.transform.position = one.transform.position + 2.5f * Vector3.back + .15f * Vector3.up;
                me.transform.LookAt(new Vector3(one.transform.position.x, me.transform.position.y, one.transform.position.z));
                Physics.SyncTransforms();
            }
            foreach (int rank in new[] { 0, 10 })
            {
                Beside(foe);
                yield return null;
                int tier = PaladinTier(rank), power = game.PaladinRoleDamage(player, art, rank);
                game.conviction = default;
                Full(foe); Full(second);
                game.moonlitOath = default;
                for (int tries = 0; tries < 40 && game.moonlitOath.Power == 0; tries++) { game.ReleasePaladinRole(player, foe, art, rank, 60); Full(foe); yield return null; }
                Check(game.moonlitOath.Enemy == foe, $"rank {rank}: the strike swears the oath");
                Check(game.enemyDebuffs.ContainsKey((foe, EnemyDebuff.MoonlitOath)), "and marks the enemy");
                Check(Swing(foe, weapon: false) == 0 && game.moonlitOath.Landed == 0, "other damage does not spend it");
                Swing(second);
                Check(game.moonlitOath.Landed == 0 && game.moonlitOath.Enemy == foe, "nor a hit on another enemy");
                int moons = game.ConvictionOrbs.Moon;
                player.CurrentMana = 0;
                var added = new List<int>();
                for (int i = 0; i < 3; i++)
                {
                    if (i == 2) player.CurrentMana = 0;
                    foreach (var step in Hit(foe, added)) yield return step;
                }
                log($"  rank {rank}: power {power}, the three hits added {string.Join(", ", added)}");
                Check(added.Count == 3 && added[2] > added[0] && added[2] > added[1] || added.Count == 3 && added.Max() > power * .3f, "three hits carry moonlight, the third the most (or one was critical)");
                Check(game.moonlitOath.Power == 0 && !game.enemyDebuffs.ContainsKey((foe, EnemyDebuff.MoonlitOath)), "then the oath is fulfilled");
                Check(game.ConvictionOrbs.Moon == moons + 1, $"and builds a Moon orb ({moons} to {game.ConvictionOrbs.Moon})");
                Check(player.CurrentMana >= 7 == tier >= 4, $"mana back from tier 4 only ({player.CurrentMana})");
                Full(foe);
                Check(Swing(foe) <= 0, "a fourth hit adds nothing");
            }
            // The sworn enemy falls.
            foreach (int rank in new[] { 0, 10 })
            {
                var victim = rank == 0 ? weak : foes[Math.Min(3, foes.Length - 1)];
                game.SwearMoonlitOath(victim, 500, PaladinTier(rank), 60);
                for (int i = 0; i < 100 && victim.Alive; i++) { victim.MyStats.CurrentHP = 1; victim.DamageMe(100000, true, GameData.DamageType.Physical, me, false, false, 100000); yield return null; }
                Full(second);
                Beside(second);
                yield return null;
                var added = new List<int>();
                foreach (var step in rank == 0 ? Hit(second, added).Take(8) : Hit(second, added)) yield return step;
                Check(!victim.Alive && added.Count > 0 == rank >= 4, $"rank {rank}: the oath {(added.Count > 0 ? "passes" : "does not pass")} to the next enemy");
            }
            game.moonlitOath = default;
            // Cast the way a player does, beside the enemy.
            BoonLearnForTest();
            Full(foe);
            var at = foe.transform.position + 2.5f * Vector3.back;
            for (int tries = 0; tries < 6 && game.moonlitOath.Power == 0; tries++)
            {
                me.transform.position = foe.transform.position + Quaternion.Euler(0f, tries * 60f, 0f) * (2.5f * Vector3.back) + .15f * Vector3.up;
                me.transform.LookAt(new Vector3(foe.transform.position.x, me.transform.position.y, foe.transform.position.z));
                Physics.SyncTransforms();
                GameData.PlayerControl.CurrentTarget = foe;
                player.CurrentMana = player.GetCurrentMaxMana();
                BoonReadyForTest();
                if (!BoonCastForTest(PaladinKey(art))) log($"  try {tries}: not cast");
                for (float end = Time.time + 1f; Time.time < end;)
                {
                    Full(foe);
                    if (tries < 6 && game.moonlitOath.Power > 0) break;
                    yield return null;
                }
            }
            Check(game.moonlitOath.Enemy == foe, "a real cast swears it");
            ScreenCapture.CaptureScreenshot(Path.Combine(home, "ascendant-oath-sworn.png"));
            yield return new WaitForSeconds(.5f);
            for (int i = 0; i < 2; i++) foreach (var step in Hit(foe, new List<int>())) yield return step;
            Full(foe); Swing(foe);
            yield return new WaitForSeconds(.12f);
            ScreenCapture.CaptureScreenshot(Path.Combine(home, "ascendant-oath-third.png"));
            yield return new WaitForSeconds(1f);
        }
    }
}
