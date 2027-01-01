using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AscendantRealms
{
    // The casters of a dungeon now and then begin a spell that must not be finished: a heavy bolt, a full heal or a chant for
    // everyone around them. A stun, an interrupting skill or enough damage stops it; the bolt also misses who is out of sight.
    // Which one it is depends on the fight, so that it can be foreseen. Bosses, champions and captains have moves of their own.
    internal static class DangerSpells
    {
        internal enum Kind { None, Bolt, Heal, Chant }
        internal enum End { None, Stopped, Hidden, Done }

        internal const float First = 5f, Every = 20f, Between = 7f, Lasts = 3.5f, BreakShare = .25f, Reach = 16f, Sight = 32f, HealBelow = .5f, ChantDamage = 1.25f, ChantSeconds = 12f;

        private sealed class Cast { internal Character From, For; internal Kind What; internal float Ends, Shown; internal int Health; }
        private static readonly Dictionary<Character, float> Next = new Dictionary<Character, float>();
        // A caster heals once in a fight.
        private static readonly HashSet<Character> Healed = new HashSet<Character>();
        private static readonly Dictionary<Character, float> Roused = new Dictionary<Character, float>();
        private static readonly HashSet<Kind> Taught = new HashSet<Kind>();
        private static readonly AccessTools.FieldRef<NPC, float> Rest = AccessTools.FieldRefAccess<NPC, float>("NPCSpellCooldown");
        private static Cast now;
        private static float tickAt, notBefore;
        private static int scene;
        internal static bool Paused, SoftForTest;
        internal static End Last { get; private set; }
        internal static bool Busy => now != null;
        internal static Character From => now?.From;
        internal static Kind What => now?.What ?? Kind.None;

        // Percent of the player's full health.
        internal static int Pain(int tier) => Math.Min(32, 24 + tier);
        private static string NameOf(Kind what) => what == Kind.Bolt ? "Doom Bolt" : what == Kind.Heal ? "Great Mending" : "War Chant";
        private static Color ColorOf(Kind what) => what == Kind.Bolt ? new Color(.85f, .3f, 1f) : what == Kind.Heal ? new Color(.45f, 1f, .5f) : new Color(1f, .5f, .2f);
        private static string Describe(Kind what) => (what == Kind.Bolt ? "Doom Bolt hits you very hard. Get out of the caster's sight, or stop it."
            : what == Kind.Heal ? "Great Mending heals a wounded enemy completely. Stop it." : $"War Chant makes every enemy near the caster hit 25% harder for {ChantSeconds:0} seconds. Stop it.")
            + " Stun the caster, use Kick or Shield Bash, or deal a quarter of its health while it casts.";

        private static Vector3 Chest(Character one) => one.transform.position + Vector3.up * 1.2f;
        private static bool Able(Character one) => one != null && one.Alive && one.MyStats != null && one.MyStats.CurrentHP > 0;
        private static float Health(Character one) => one.MyStats.CurrentMaxHP <= 0 ? 1f : one.MyStats.CurrentHP / (float)one.MyStats.CurrentMaxHP;

        internal static bool Spells(NPC npc) => npc != null && (npc.MyAttackSpells?.Count > 0 || npc.MyHealSpells?.Count > 0);

        internal static bool Caster(NPC npc, string zone)
        {
            if (npc == null || npc.SimPlayer) return false;
            var one = npc.GetComponent<Character>();
            // Many dungeons have no casters: there one of each squad knows such a power.
            if (!Spells(npc) && !TierSquads.Hexes(one) || !DungeonClear.Combatant(npc) || DungeonClear.Boss(npc, zone)) return false;
            return Able(one) && !one.Invulnerable && !Champions.IsChampion(one) && !Champions.IsSecret(one) && !Champions.IsWorld(one) && !TierTrial.Owns(npc) && !VillainStory.Owns(npc)
                && TierSquads.RoleOf(one) != TierSquads.Role.Mender && TierSquads.RoleOf(one) != TierSquads.Role.Captain;
        }

        internal static void Tick()
        {
            var player = GameData.PlayerStats;
            var me = player?.Myself;
            var active = SceneManager.GetActiveScene();
            if (scene != active.handle) { scene = active.handle; now = null; Next.Clear(); Healed.Clear(); Roused.Clear(); Taught.Clear(); }
            if (me == null || GameData.Zoning || GameData.InCharSelect || !me.Alive) { Drop(); return; }
            if (now != null) { Casting(player, me); return; }
            if (Paused || Time.time < tickAt) return;
            tickAt = Time.time + .4f;
            if (CoopInvites.Running || !DungeonClear.IsDungeon(active.name) || DungeonClear.IsRaid(active.name) || NPCTable.LiveNPCs == null) return;
            foreach (var gone in Next.Keys.Where(one => !Able(one) || one.MyNPC == null || one.MyNPC.CurrentAggroTarget == null).ToArray()) { Next.Remove(gone); Healed.Remove(gone); }
            foreach (var gone in Roused.Where(pair => pair.Key == null || Time.time >= pair.Value).Select(pair => pair.Key).ToArray()) Roused.Remove(gone);
            foreach (var npc in NPCTable.LiveNPCs)
            {
                if (npc == null || !(npc.CurrentAggroTarget is Character target) || target != me && target.Master != me || !Caster(npc, active.name)) continue;
                var one = npc.GetComponent<Character>();
                if (!Next.TryGetValue(one, out float at)) { Next[one] = Time.time + First; continue; }
                if (Time.time < at || Time.time < notBefore || WindUps.Busy || TierSquads.Busy(one) || one.MyStats.Stunned || one.MyStats.Feared) continue;
                float away = Vector3.Distance(one.transform.position, me.transform.position);
                if (away > Sight || !TierSquads.Sees(one, me)) continue;
                var (what, whom) = Choose(one, me);
                if (what == Kind.None) continue;
                Begin(one, what, whom);
                return;
            }
        }

        private static List<Character> Friends(Character one) => NPCTable.LiveNPCs.Where(npc => npc != null && !npc.SimPlayer && npc.CurrentAggroTarget != null && DungeonClear.Combatant(npc))
            .Select(npc => npc.GetComponent<Character>()).Where(other => Able(other) && (other == one || other.MyFaction == one.MyFaction || TierSquads.SquadOf(one).Contains(other))
                && Vector3.Distance(other.transform.position, one.transform.position) <= Reach).ToList();

        // What the fight asks for: a wounded friend is healed, a group is roused, and alone it strikes.
        internal static (Kind, Character) Choose(Character one, Character me)
        {
            var friends = Friends(one);
            if (!Healed.Contains(one))
            {
                var worst = friends.Where(other => Health(other) < HealBelow && !Champions.IsChampion(other) && !DungeonClear.Boss(other.MyNPC, other.gameObject.scene.name)).OrderBy(Health).FirstOrDefault();
                if (worst != null) return (Kind.Heal, worst);
            }
            if (friends.Count >= 3 && !Roused.ContainsKey(one)) return (Kind.Chant, one);
            return (Kind.Bolt, me);
        }

        internal static void Begin(Character one, Kind what, Character whom)
        {
            now = new Cast { From = one, For = whom, What = what, Ends = Time.time + Lasts, Health = one.MyStats.CurrentHP };
            Next[one] = Time.time + Every;
            Last = End.None;
            if (what == Kind.Heal) Healed.Add(one);
            one.MyStats.Rooted = true;
            TierBossMechanics.Announce($"{NameOf(what)}! Stop the {(Spells(one.MyNPC) ? "caster" : "hexer")}{(what == Kind.Bolt ? " or hide" : "")}", ColorOf(what));
            if (Taught.Add(what)) UpdateSocialLog.LogAdd(Describe(what), "yellow");
        }

        private static void Casting(Stats player, Character me)
        {
            var one = now.From;
            if (!Able(one) || one.MyNPC == null || one.MyNPC.CurrentAggroTarget == null) { Drop(); return; }
            // The game clears this whenever it counts the effects on an enemy.
            one.MyStats.Rooted = true;
            // Nothing else is cast meanwhile.
            Rest(one.MyNPC) = Mathf.Max(Rest(one.MyNPC), 30f);
            var color = ColorOf(now.What);
            bool seen = now.What != Kind.Bolt || TierSquads.Sees(one, me);
            if (Time.time >= now.Shown)
            {
                now.Shown = Time.time + .2f;
                KeystoneVisuals.Ring(Chest(one) + Vector3.up * .9f, .4f + (now.Ends - Time.time) * .45f, color);
                if (now.What != Kind.Chant && now.For != null && now.For != one) KeystoneVisuals.Bolt(Chest(one), Chest(now.For), seen ? color : Color.gray, .05f);
                if (now.What == Kind.Chant) KeystoneVisuals.Ring(one.transform.position + .5f * Vector3.up, Reach * .5f, color);
            }
            if (one.MyStats.Stunned || one.MyStats.Feared || now.Health - one.MyStats.CurrentHP >= one.MyStats.CurrentMaxHP * BreakShare) { Stop(); return; }
            if (Time.time < now.Ends) return;
            var what = now.What; var whom = now.For;
            Finish(seen ? End.Done : End.Hidden);
            if (what == Kind.Bolt)
            {
                if (!seen) { UpdateSocialLog.LogAdd("The Doom Bolt misses: the caster lost sight of you.", "lightblue"); return; }
                KeystoneVisuals.Bolt(Chest(one), Chest(me), Color.white, .35f);
                int damage = TierBossMechanics.Blow(player, Pain(HeroicRewards.ActiveTier), one);
                UpdateSocialLog.LogAdd($"Doom Bolt hits you for {damage:N0}.", "red");
            }
            else if (what == Kind.Heal)
            {
                if (!Able(whom)) return;
                whom.MyStats.CurrentHP = whom.MyStats.CurrentMaxHP;
                KeystoneVisuals.Bolt(Chest(one), Chest(whom), color, .3f);
                KeystoneVisuals.Wave(Chest(whom), 2.5f, color, .2f, .6f);
                UpdateSocialLog.LogAdd($"{DungeonClear.BossName(whom.MyNPC)} is healed completely.", "red");
            }
            else
            {
                foreach (var other in Friends(one)) { Roused[other] = Time.time + ChantSeconds; KeystoneVisuals.Wave(Chest(other), 1.8f, color, .2f, .6f); }
                UpdateSocialLog.LogAdd($"The chant rouses them: they hit 25% harder for {ChantSeconds:0} seconds.", "red");
            }
        }

        private static void Finish(End how)
        {
            var one = now.From;
            now = null;
            Last = how;
            notBefore = Time.time + Between;
            if (one != null && one.MyStats != null) one.MyStats.Rooted = false;
        }

        private static void Drop() { if (now != null) Finish(End.None); }

        private static void Stop()
        {
            var one = now.From;
            string name = NameOf(now.What);
            Finish(End.Stopped);
            KeystoneVisuals.GroundPulse(one.transform.position, Color.white, 1.6f, KeystoneParticles.Motion.Impact);
            TierBossMechanics.Announce($"{name} stopped!", new Color(1f, .9f, .5f));
            TierWorlds.Deed(1);
        }

        // Skills and spells made to interrupt work even on an enemy that cannot be stunned.
        internal static bool Interrupt(Character target)
        {
            if (now == null || target == null || target != now.From) return false;
            Stop();
            return true;
        }

        internal static void SkillUsed(Skill skill, Character target)
        {
            if (skill.Interrupt || skill.SkillName is "Kick" or "Shield Bash" or "Stunning Strike") Interrupt(target);
        }

        internal static void Before(Character target, Character attacker, bool added, ref int damage, ref int baseDamage)
        {
            if (SoftForTest && target == GameData.PlayerStats?.Myself && !TierBossMechanics.Resolving) damage = baseDamage = 1;
            if (Roused.Count == 0 || added || damage <= 0 || attacker is null || target == attacker || TierBossMechanics.Resolving || !Roused.TryGetValue(attacker, out float until) || Time.time >= until) return;
            damage = (int)Math.Min(2000000000d, Math.Round(damage * (double)ChantDamage));
            baseDamage = (int)Math.Min(2000000000d, Math.Round(baseDamage * (double)ChantDamage));
        }

        internal static bool RousedForTest(Character one) => Roused.TryGetValue(one, out float until) && Time.time < until;
        internal static void ForgetForTest() { Drop(); Last = End.None; notBefore = 0f; Next.Clear(); Healed.Clear(); Roused.Clear(); }
    }
}
