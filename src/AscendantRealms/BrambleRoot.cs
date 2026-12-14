using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private readonly Dictionary<Stats, (float Until, float BrambleReady)> keystoneRoots =
            new Dictionary<Stats, (float, float)>();

        internal static float BrambleRootSeconds(int rank) => rank >= 10 ? 1.4f : rank >= 6 ? 1.15f : .9f;

        private static float BrambleArrowstormRootSeconds(int rank) => rank >= 10 ? 1.4f : rank >= 2 ? 1.15f : .9f;

        private bool TryBrambleRoot(Character caster, Character target, int rank, Color tint, float? rootDuration = null)
        {
            float duration = rootDuration ?? BrambleRootSeconds(rank);
            if (!TryKeystoneRoot(caster, target, duration, EnemyDebuff.Root, brambleRecovery: 8f)) return false;
            KeystoneVisuals.GraspingBramble(target.transform, tint, duration);
            PlayKeystoneAccent(Technique.Bramble, target.transform.position, gain: .54f);
            return true;
        }

        private bool TryKeystoneRoot(Character caster, Character target, float duration, EnemyDebuff marker, float brambleRecovery = 0f)
        {
            if (!Engaged(target, caster) || !Visible(target)) return false;
            var stats = target.MyStats;
            float now = Time.time;
            keystoneRoots.TryGetValue(stats, out var current);
            if (stats.Unstunnable || stats.Rooted || stats.Stunned
                || (brambleRecovery > 0f && current.BrambleReady > now)) return false;
            stats.Rooted = true;
            keystoneRoots[stats] = (now + duration, Mathf.Max(current.BrambleReady, now + brambleRecovery));
            MarkEnemyDebuff(target, marker, duration);
            return true;
        }

        private void MaintainKeystoneRoots()
        {
            if (keystoneRoots.Count == 0) return;
            float now = Time.time;
            foreach (var entry in keystoneRoots.ToArray())
            {
                var target = entry.Key;
                var root = entry.Value;
                if (target == null || target.Myself == null || !target.Myself.Alive)
                {
                    keystoneRoots.Remove(target);
                    continue;
                }
                if (root.BrambleReady <= now && root.Until <= now) keystoneRoots.Remove(target);
                else if (root.Until > 0f && root.Until <= now) keystoneRoots[target] = (0f, root.BrambleReady);
                if (root.Until > 0f && root.Until <= now) recalculateStatusEffects(target);
            }
        }

        private void ClearKeystoneRoots()
        {
            var activeRoots = keystoneRoots.Where(pair => pair.Value.Until > 0f).Select(pair => pair.Key).ToArray();
            keystoneRoots.Clear();
            foreach (var target in activeRoots)
                if (target != null && target.Myself != null && target.Myself.Alive)
                    recalculateStatusEffects(target);
        }
    }
}
