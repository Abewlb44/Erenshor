using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AscendantRealms
{
    // Champions, warlords, captains and a nemesis have one big attack that is announced: a circle on the ground and a banner.
    // Interrupted or dodged, it leaves them open and your next hits are stronger. Ignored, it hurts. Bosses have moves of their own.
    internal static class WindUps
    {
        internal const float First = 5f, Every = 14f, Lasts = 2.5f, OpenFor = 6f, OpenBonus = 1.4f, BreakShare = .2f, AtYou = 4.5f, AroundIt = 7f;
        internal const int OpenHits = 3;
        internal enum End { None, Interrupted, Dodged, Hit }

        private sealed class Swing { internal Character From; internal Vector3 At; internal float Radius, Lands, Shown; internal int Health; internal string Name; }
        private static readonly string[] Close = { "Crushing Blow", "Skullsplitter", "Earthbreaker" }, Wide = { "Reaping Sweep", "Furious Whirl", "Shattering Stomp" };
        private static readonly Dictionary<Character, float> Next = new Dictionary<Character, float>();
        private static Swing now;
        private static Character open;
        private static float openUntil, tickAt, notBefore;
        private static int openHits, scene;
        internal static bool Paused;
        internal static End Last { get; private set; }
        internal static bool Busy => now != null;
        internal static Character From => now?.From;
        internal static (Vector3 At, float Radius) Place => now == null ? default : (now.At, now.Radius);
        internal static int HitsLeft => open != null && Time.time < openUntil ? openHits : 0;

        // Percent of the player's full health.
        internal static int Pain(int tier) => Math.Min(28, 18 + tier);

        internal static void Tick()
        {
            var player = GameData.PlayerStats;
            var me = player?.Myself;
            var active = SceneManager.GetActiveScene();
            if (scene != active.handle) { scene = active.handle; now = null; open = null; Next.Clear(); }
            if (me == null || GameData.Zoning || GameData.InCharSelect || !me.Alive) { now = null; return; }
            if (now != null) { Swinging(player, me); return; }
            if (Paused || DangerSpells.Busy || Time.time < tickAt) return;
            tickAt = Time.time + .25f;
            if (DungeonClear.IsRaid(active.name) || !Champions.Owner) return;
            foreach (var gone in Next.Keys.Where(one => one == null || !one.Alive || one.MyNPC == null || one.MyNPC.CurrentAggroTarget == null).ToArray()) Next.Remove(gone);
            foreach (var one in Champions.Elites)
            {
                if (one.MyNPC == null || one.MyStats == null || !(one.MyNPC.CurrentAggroTarget is Character target) || target != me && target.Master != me) continue;
                if (!Next.TryGetValue(one, out float at)) { Next[one] = Time.time + First; continue; }
                if (Time.time < at || Time.time < notBefore || one.MyStats.Stunned || one.MyStats.Feared || Vector3.Distance(one.transform.position, me.transform.position) > 12f) continue;
                Begin(one, me);
                return;
            }
        }

        internal static void Begin(Character one, Character me)
        {
            bool wide = UnityEngine.Random.value < .5f;
            var names = wide ? Wide : Close;
            now = new Swing
            {
                From = one, At = wide ? one.transform.position : me.transform.position, Radius = wide ? AroundIt : AtYou, Lands = Time.time + Lasts,
                Health = one.MyStats.CurrentHP, Name = names[UnityEngine.Random.Range(0, names.Length)]
            };
            Next[one] = Time.time + Every;
            Last = End.None;
            one.MyStats.Rooted = true;
            KeystoneVisuals.BossWarning(TierBossMechanics.Shape.Circle, one, one.MyNPC.NPCName, now.Name, now.At, now.Radius, 0f, Lasts, null);
            TierBossMechanics.Announce($"{now.Name}! Interrupt it or step out", new Color(1f, .6f, .25f));
        }

        private static void Swinging(Stats player, Character me)
        {
            var one = now.From;
            if (one == null || !one.Alive || one.MyStats == null) { now = null; return; }
            // The game clears this whenever it counts the effects on an enemy.
            one.MyStats.Rooted = true;
            // Above grass, which hides what lies on the ground.
            if (Time.time >= now.Shown) { now.Shown = Time.time + .4f; KeystoneVisuals.Ring(now.At + .5f * Vector3.up, now.Radius, new Color(1f, .4f, .15f)); }
            if (one.MyStats.Stunned || one.MyStats.Feared || now.Health - one.MyStats.CurrentHP >= one.MyStats.CurrentMaxHP * BreakShare) { Finish(End.Interrupted); return; }
            if (Time.time < now.Lands) return;
            bool inside = Vector3.ProjectOnPlane(me.transform.position - now.At, Vector3.up).magnitude <= now.Radius && Mathf.Abs(me.transform.position.y - now.At.y) < 6f;
            KeystoneVisuals.BossLanded(TierBossMechanics.Shape.Circle, one.MyNPC.NPCName, now.Name, now.At, now.Radius, 0f);
            if (!inside) { Finish(End.Dodged); return; }
            string name = now.Name;
            Finish(End.Hit);
            int damage = TierBossMechanics.Blow(player, Pain(HeroicRewards.ActiveTier), one);
            UpdateSocialLog.LogAdd($"{name} hits you for {damage:N0}. Step out of the circle, stun the enemy or deal 20% of its health to stop it.", "red");
        }

        private static void Finish(End how)
        {
            var one = now.From;
            now = null;
            Last = how;
            notBefore = Time.time + 3f;
            one.MyStats.Rooted = false;
            if (how == End.Hit) return;
            open = one; openHits = OpenHits; openUntil = Time.time + OpenFor;
            KeystoneVisuals.Wave(one.transform.position + Vector3.up, 2.5f, new Color(1f, .9f, .5f), .2f, .5f);
            TierBossMechanics.Announce(how == End.Interrupted ? "Interrupted! Your next 3 hits are stronger" : "Dodged! Your next 3 hits are stronger", new Color(1f, .9f, .5f));
        }

        // A skill made to interrupt works even on an enemy that cannot be stunned.
        internal static void SkillUsed(Skill skill, Character target)
        {
            if (now != null && target == now.From && (skill.Interrupt || skill.SkillName is "Kick" or "Shield Bash" or "Stunning Strike")) Finish(End.Interrupted);
        }

        internal static void Interrupt(Character target) { if (now != null && target != null && target == now.From) Finish(End.Interrupted); }

        internal static void Before(Character target, Character attacker, bool added, ref int damage, ref int baseDamage)
        {
            if (openHits <= 0 || added || damage <= 0 || target == null || target != open || Time.time >= openUntil || attacker == null
                || attacker != GameData.PlayerStats?.Myself || FusionGameplay.BoonPeriodic) return;
            openHits--;
            damage = (int)Math.Min(2000000000d, Math.Round(damage * (double)OpenBonus));
            baseDamage = (int)Math.Min(2000000000d, Math.Round(baseDamage * (double)OpenBonus));
        }

        internal static void ForgetForTest() { if (now?.From != null) now.From.MyStats.Rooted = false; now = null; open = null; openHits = 0; notBefore = 0f; Next.Clear(); }
    }
}
