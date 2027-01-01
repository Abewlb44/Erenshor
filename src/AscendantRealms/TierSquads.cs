using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AscendantRealms
{
    // Enemies of a Heroic Tier fight in squads, and some of them have a job. Every job has an answer that is about whom to
    // fight first, or where to stand, and never only about hitting harder. A squad fights together: attack one and all come.
    internal static class TierSquads
    {
        internal enum Role { None, Shieldbearer, Mender, Caller, Marksman, Bomber, Twin, Captain }
        internal static readonly Role[] All = { Role.Shieldbearer, Role.Mender, Role.Caller, Role.Marksman, Role.Bomber, Role.Twin, Role.Captain };

        internal const float Together = 16f, ShieldReach = 8f, ShieldTaken = .4f, MendEvery = 9f, MendCast = 3f, MendShare = .25f, MendBreak = .1f, MendReach = 16f,
            CallAfter = 10f, CallReach = 70f, AimEvery = 8f, AimTime = 2.5f, AimClose = 5f, AimFar = 35f, BombDelay = 1.2f, BombReach = 5f, BombShare = .35f, BombBoss = .03f,
            TwinBelow = .3f, TwinTaken = .1f, CaptainDamage = 1.25f, CaptainReach = 18f, RoutSeconds = 10f, RoutDealt = .6f, RoutTaken = 1.25f;
        internal const int AimPercent = 16, BombPercent = 14, CallMost = 4;
        // On Normal: a softer shield, less healing, and a caller that has to run to the others.
        internal const float PackShieldTaken = .6f, PackMendShare = .15f, RunAfter = 5f, RunMost = 14f, RunReach = 70f, RunNear = 8f;
        internal const int PackCallMost = 2;
        internal static bool Gentle => TierLayout.Packs && !TierTrial.Going;

        internal static string Title(Role role) => role == Role.Twin ? "Bound twins" : role.ToString();
        internal static string Describe(Role role) => Gentle && role == Role.Shieldbearer ? "Allies within 8 yards of it take 40% less damage. Kill it first, or pull the others away from it."
            : Gentle && role == Role.Mender ? "Channels for 3 seconds, then heals its pack for 15% of their health. Stun it, or deal 10% of its health meanwhile."
            : Gentle && role == Role.Caller ? "Soon it runs for the nearest pack and brings help. Kill or stun it on the way." : role switch
        {
            Role.Shieldbearer => "Allies within 8 yards of it take 60% less damage. Kill it first, or pull the others away from it.",
            Role.Mender => "Channels for 3 seconds, then heals its squad for a quarter of their health. Stun it, or deal 10% of its health meanwhile.",
            Role.Caller => "After 10 seconds of fighting it calls the nearest squad. Kill or stun it before.",
            Role.Marksman => "Takes aim for 2.5 seconds, then hits you for 16% of your health. Step up close to it, or break its line of sight.",
            Role.Bomber => "Explodes when it dies, for a third of the health of every enemy within 5 yards and 14% of yours. Kill it among its friends and step back.",
            Role.Twin => "Neither can die while the other is above 30% health. Wound both before you finish one.",
            Role.Captain => "Its squad hits 25% harder. When it falls, the others lose heart for 10 seconds: they hit 40% softer and take 25% more damage.",
            _ => ""
        };
        private static Color ColorOf(Role role) => role switch
        {
            Role.Shieldbearer => new Color(.4f, .7f, 1f), Role.Mender => new Color(.45f, 1f, .5f), Role.Caller => new Color(1f, .85f, .3f), Role.Marksman => new Color(1f, .4f, .35f),
            Role.Bomber => new Color(1f, .58f, .15f), Role.Twin => new Color(.75f, .55f, 1f), _ => new Color(1f, .75f, .35f)
        };

        // Who has a job in a squad: half of it at most, one of each. A pair of twins shares one.
        internal static Role? Share(Role[] roles, int size, int index)
        {
            if (roles.Length == 0 || size < 2) return null;
            if (roles[0] == Role.Twin) return index < size / 2 * 2 ? Role.Twin : (Role?)null;
            int jobs = Math.Min(roles.Length, Math.Max(1, size / 2));
            // Swarms have more than one of theirs.
            if (roles.Contains(Role.Bomber) && size >= 5) jobs = Math.Min(3, size / 2);
            return index < jobs ? roles[index % roles.Length] : (Role?)null;
        }

        private sealed class Band
        {
            internal TierLayout.Squad Plan;
            internal readonly List<Unit> Units = new List<Unit>();
            internal float Since, RoutUntil;
            internal bool Fighting, Broken, Called;
            internal int Step;
            internal readonly List<Transform> Marks = new List<Transform>();
            // A patrol: when it came to its stop, and where its leader went.
            internal float StopSince;
            internal readonly List<Vector3> Trail = new List<Vector3>();
        }

        private sealed class Unit
        {
            internal Character One;
            internal TierLayout.Slot Slot;
            internal Role Role;
            internal Band Band;
            internal bool Dead, Ready, Told, Rooted;
            internal float ActAt, Until, ShownAt;
            internal int From;
            internal Transform Mark;
            // Running for help: to whom, and what it runs to.
            internal Band Help;
            internal Transform Goal;
        }

        private static readonly Dictionary<Character, Unit> Units = new Dictionary<Character, Unit>();
        private static readonly Dictionary<TierLayout.Squad, Band> Bands = new Dictionary<TierLayout.Squad, Band>();
        private static readonly List<(Vector3 At, float Until, Character From)> Bombs = new List<(Vector3, float, Character)>();
        private static readonly HashSet<Role> Taught = new HashSet<Role>();
        private static int broken;
        private static float tickAt, bombShown;
        private static bool working;
        // For the live test.
        internal static bool HoldForTest;
        internal static int Broken => broken;
        internal static int Living => Bands.Values.Count(band => !band.Broken);

        internal static void Forget()
        {
            // The enemies of the new area may be here already.
            foreach (var gone in Units.Where(pair => pair.Key == null || pair.Value.Slot.Spawn == null || TierLayout.Of(pair.Value.Slot.Spawn) != pair.Value.Slot).Select(pair => pair.Key).ToArray()) Units.Remove(gone);
            foreach (var gone in Bands.Keys.Where(squad => !TierLayout.Squads.Contains(squad)).ToArray())
            {
                foreach (var mark in Bands[gone].Marks) if (mark != null) UnityEngine.Object.Destroy(mark.gameObject);
                Bands.Remove(gone);
            }
            Bombs.Clear(); Taught.Clear();
            foreach (var gone in Pace.Keys.Where(npc => npc == null).ToArray()) Pace.Remove(gone);
            broken = 0;
        }

        // How fast those of a patrol walk now. The game sets the speed anew at every step it plans.
        private static readonly Dictionary<NPC, float> Pace = new Dictionary<NPC, float>();
        private static void AfterNav(NPC __instance)
        {
            if (Pace.Count == 0 || !Pace.TryGetValue(__instance, out float pace)) return;
            if (__instance.CurrentAggroTarget != null) { Pace.Remove(__instance); return; }
            if (__instance.GetComponent<UnityEngine.AI.NavMeshAgent>() is UnityEngine.AI.NavMeshAgent agent && agent.enabled) agent.speed = pace;
        }

        internal static void Install(Harmony harmony)
        {
            harmony.Patch(AccessTools.DeclaredMethod(typeof(NPC), "UpdateNav"), postfix: new HarmonyMethod(typeof(TierSquads), nameof(AfterNav)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Character), "DoDeath", Type.EmptyTypes), prefix: new HarmonyMethod(typeof(TierSquads), nameof(Died)) { priority = Priority.Last });
        }

        // Told as an enemy appears.
        internal static void Join(Character one, TierLayout.Slot slot)
        {
            if (one == null || slot.Squad == null) return;
            if (!Bands.TryGetValue(slot.Squad, out var band)) Bands[slot.Squad] = band = new Band { Plan = slot.Squad };
            // It came back: the same place in the squad.
            foreach (var old in band.Units.Where(unit => unit.Slot == slot).ToArray()) { band.Units.Remove(old); if (!(old.One is null)) Units.Remove(old.One); }
            var made = new Unit { One = one, Slot = slot, Role = slot.Role, Band = band };
            band.Units.Add(made);
            band.Broken = band.Called = false;
            Units[one] = made;
        }

        internal static Role RoleOf(Character one) => !(one is null) && Units.TryGetValue(one, out var unit) ? unit.Role : Role.None;
        internal static IEnumerable<Character> SquadOf(Character one) => !(one is null) && Units.TryGetValue(one, out var unit) ? unit.Band.Units.Select(other => other.One) : Enumerable.Empty<Character>();
        // One without a job, in a squad where nobody casts.
        internal static bool Hexes(Character one)
        {
            if (one is null || !Units.TryGetValue(one, out var unit) || unit.Role != Role.None || unit.Slot.Squad.Patrol) return false;
            foreach (var other in unit.Band.Units) if (other.Role != Role.Mender && other.One != null && DangerSpells.Spells(other.One.MyNPC)) return false;
            return unit.Slot == unit.Slot.Squad.Slots.FirstOrDefault(slot => slot.Role == Role.None);
        }
        internal static bool Weak(Character one) => !(one is null) && Units.TryGetValue(one, out var unit) && unit.Slot.Weak;
        internal static void GiveForTest(Character one, Role role) { if (Units.TryGetValue(one, out var unit)) { unit.Role = role; unit.ActAt = unit.Until = 0f; unit.Told = true; } }
        internal static void HurryForTest(Character one) { if (Units.TryGetValue(one, out var unit)) { unit.ActAt = Time.time; unit.Band.Since = Time.time - 60f; unit.Band.Called = false; } }
        internal static bool Busy(Character one) => !(one is null) && Units.TryGetValue(one, out var unit) && unit.Until > 0f;

        private static bool Able(Character one) => one != null && one.Alive && one.MyStats != null && one.MyStats.CurrentHP > 0;
        private static bool Fights(Character one) => Able(one) && one.MyNPC != null && one.MyNPC.CurrentAggroTarget != null;
        private static Vector3 Chest(Character one) => one.transform.position + Vector3.up * 1.2f;
        private static float Apart(Character one, Character other) => Vector3.Distance(one.transform.position, other.transform.position);
        private static float Health(Character one) => one.MyStats.CurrentMaxHP <= 0 ? 1f : one.MyStats.CurrentHP / (float)one.MyStats.CurrentMaxHP;

        // --- The fight ----------------------------------------------------------------------------------------------------------

        // The squads of a trial that is over: they belong to no place of the area.
        internal static void Dissolve()
        {
            foreach (var gone in Bands.Keys.Where(squad => !TierLayout.Squads.Contains(squad)).ToArray())
            {
                foreach (var unit in Bands[gone].Units) if (!(unit.One is null)) Units.Remove(unit.One);
                foreach (var mark in Bands[gone].Marks) if (mark != null) UnityEngine.Object.Destroy(mark.gameObject);
                Bands.Remove(gone);
            }
        }

        internal static void Tick(Character me, int tier)
        {
            if (Time.time < tickAt) return;
            tickAt = Time.time + .2f;
            TickBombs(me);
            foreach (var band in Bands.Values)
            {
                if (band.Broken) continue;
                if (band.Plan.Moving) Walk(band);
                if (!band.Units.Any(unit => Able(unit.One) && Apart(unit.One, me) < 70f)) continue;
                var fighting = band.Units.FirstOrDefault(unit => Fights(unit.One));
                if (fighting == null) { band.Fighting = false; band.Called = false; Label(band, me); continue; }
                if (!band.Fighting) { band.Fighting = true; band.Since = Time.time; foreach (var unit in band.Units) { unit.ActAt = Time.time + 4f + 1.3f * band.Units.IndexOf(unit); unit.Until = 0f; } }
                Rally(band, fighting.One.MyNPC.CurrentAggroTarget);
                Label(band, me);
                foreach (var unit in band.Units.ToArray())
                    if (Fights(unit.One)) Work(band, unit, me);
            }
        }

        // One is attacked, all fight.
        private static void Rally(Band band, Character target)
        {
            if (HoldForTest || target == null) return;
            foreach (var unit in band.Units)
                if (Able(unit.One) && unit.One.MyNPC != null && unit.One.MyNPC.CurrentAggroTarget == null && band.Units.Any(other => other != unit && Fights(other.One) && Apart(other.One, unit.One) < Together))
                    unit.One.MyNPC.AggroOn(target);
        }

        private static void Work(Band band, Unit unit, Character me)
        {
            var one = unit.One;
            var color = ColorOf(unit.Role);
            bool stunned = one.MyStats.Stunned || one.MyStats.Feared;
            switch (unit.Role)
            {
                case Role.Shieldbearer:
                    if (stunned || Time.time < unit.ShownAt) return;
                    unit.ShownAt = Time.time + 1f;
                    foreach (var other in band.Units) if (other != unit && Able(other.One) && Apart(other.One, one) <= ShieldReach) KeystoneVisuals.Bolt(Chest(one), Chest(other.One), color, .06f);
                    return;
                case Role.Mender:
                    if (unit.Until > 0f)
                    {
                        if (stunned || unit.From - one.MyStats.CurrentHP >= one.MyStats.CurrentMaxHP * MendBreak)
                        {
                            unit.Until = 0f; unit.ActAt = Time.time + MendEvery;
                            KeystoneVisuals.GroundPulse(one.transform.position, Color.white, 1.6f, KeystoneParticles.Motion.Impact);
                            UpdateSocialLog.LogAdd("You broke the mender's spell.", "lightblue");
                            TierWorlds.Deed(1);
                            return;
                        }
                        KeystoneVisuals.Ring(Chest(one), .5f + (unit.Until - Time.time) * .5f, color);
                        if (Time.time < unit.Until) return;
                        unit.Until = 0f; unit.ActAt = Time.time + MendEvery;
                        foreach (var other in band.Units.Where(other => Able(other.One) && Apart(other.One, one) <= MendReach))
                        {
                            KeystoneVisuals.Bolt(Chest(one), Chest(other.One), color, .12f);
                            other.One.MyStats.CurrentHP = Math.Min(other.One.MyStats.CurrentMaxHP, other.One.MyStats.CurrentHP + Mathf.Max(1, Mathf.RoundToInt(other.One.MyStats.CurrentMaxHP * (Gentle ? PackMendShare : MendShare))));
                        }
                        return;
                    }
                    if (stunned || Time.time < unit.ActAt || !band.Units.Any(other => Able(other.One) && Health(other.One) < .85f && Apart(other.One, one) <= MendReach)) return;
                    unit.Until = Time.time + MendCast; unit.From = one.MyStats.CurrentHP;
                    TierBossMechanics.Announce("The mender is healing: stop it!", color);
                    return;
                case Role.Caller:
                    if (Gentle) { Run(band, unit, me, color, one.MyStats.Stunned || one.MyStats.Rooted); return; }
                    if (band.Called || HoldForTest) return;
                    if (Time.time >= unit.ShownAt) { unit.ShownAt = Time.time + 1f; KeystoneVisuals.Ring(Chest(one) + Vector3.up, .6f, color); }
                    if (Time.time - band.Since < CallAfter || stunned) return;
                    band.Called = true;
                    Call(band, one, me, color);
                    return;
                case Role.Marksman:
                    float away = Apart(one, me);
                    // It stands its ground as long as it sees you.
                    bool stands = away > AimClose && away < AimFar && Sees(one, me);
                    if (stands != unit.Rooted) { unit.Rooted = stands; if (stands) one.MyStats.Rooted = true; else one.MyStats.Rooted = false; }
                    if (unit.Until > 0f)
                    {
                        bool clear = away > AimClose && away < AimFar && Sees(one, me);
                        if (stunned) { unit.Until = 0f; unit.ActAt = Time.time + AimEvery; return; }
                        KeystoneVisuals.Bolt(Chest(one), Chest(me), clear ? color : Color.gray, .05f);
                        if (Time.time < unit.Until) return;
                        unit.Until = 0f; unit.ActAt = Time.time + AimEvery;
                        if (!clear) { UpdateSocialLog.LogAdd("The marksman lost its shot.", "lightblue"); TierWorlds.Deed(1); return; }
                        KeystoneVisuals.Bolt(Chest(one), Chest(me), Color.white, .3f);
                        Pain(me, AimPercent, "The marksman's shot");
                        return;
                    }
                    if (stunned || Time.time < unit.ActAt || away <= AimClose || away >= AimFar || !Sees(one, me)) return;
                    unit.Until = Time.time + AimTime;
                    TierBossMechanics.Announce("A marksman takes aim at you!", color);
                    return;
            }
        }

        private static readonly AccessTools.FieldRef<NPC, Transform> FleesTo = AccessTools.FieldRefAccess<NPC, Transform>("FearDestination");
        private static Band Nearest(Band band, Character one, float reach) => Bands.Values.Where(other => other != band && !other.Broken && !other.Fighting && other.Units.Any(unit => Able(unit.One)))
            .Select(other => (Band: other, Way: other.Units.Where(unit => Able(unit.One)).Min(unit => Apart(unit.One, one)))).Where(entry => entry.Way < reach).OrderBy(entry => entry.Way).Select(entry => entry.Band)
            .FirstOrDefault(other => other.Units.Any(unit => Able(unit.One) && ZoneEvents.Reachable(one.transform.position, unit.One.transform.position, reach * 1.6f)));

        // The caller of a pack runs as a frightened enemy does, but it knows where to. Caught, it does not try again.
        private static void Run(Band band, Unit unit, Character me, Color color, bool held)
        {
            var one = unit.One;
            if (unit.Until <= 0f)
            {
                if (band.Called || HoldForTest || held || Time.time - band.Since < RunAfter) return;
                band.Called = true;
                unit.Help = Nearest(band, one, RunReach);
                if (unit.Help == null) return;
                unit.Until = Time.time + RunMost;
                TierBossMechanics.Announce("The caller runs for help: stop it!", color);
            }
            var friend = unit.Help.Units.Where(other => Able(other.One)).OrderBy(other => Apart(other.One, one)).FirstOrDefault();
            bool there = friend != null && Apart(friend.One, one) <= RunNear;
            if (held || friend == null || there || Time.time >= unit.Until)
            {
                Rest(unit);
                if (there)
                {
                    KeystoneVisuals.Wave(one.transform.position + Vector3.up, 9f, color, .3f, .7f);
                    TierBossMechanics.Announce("The caller has brought another pack!", color);
                    foreach (var other in unit.Help.Units.Where(other => Able(other.One)).Take(PackCallMost)) other.One.MyNPC.AggroOn(me);
                }
                else if (held) UpdateSocialLog.LogAdd("You stopped the caller.", "lightblue");
                return;
            }
            if (unit.Goal == null) unit.Goal = ZoneEvents.Marker(friend.One.transform.position);
            unit.Goal.position = friend.One.transform.position;
            FleesTo(one.MyNPC) = unit.Goal;
            one.MyStats.Feared = true;
            ZoneEvents.Settle(one.MyNPC, one.transform.position);
            if (Time.time >= unit.ShownAt) { unit.ShownAt = Time.time + .6f; KeystoneVisuals.Ring(Chest(one) + Vector3.up, .6f, color); }
        }

        private static void Rest(Unit unit)
        {
            if (unit.Until > 0f && unit.Role == Role.Caller && unit.One != null && unit.One.MyStats != null) unit.One.MyStats.Feared = false;
            unit.Until = 0f;
            if (unit.Goal != null) UnityEngine.Object.Destroy(unit.Goal.gameObject);
            unit.Goal = null;
        }

        private static void Call(Band band, Character one, Character me, Color color)
        {
            if (TierTrial.Owns(one.MyNPC))
            {
                KeystoneVisuals.Wave(one.transform.position + Vector3.up, 9f, color, .3f, .7f);
                if (TierTrial.Hurry()) TierBossMechanics.Announce("The caller has called the next squad!", color);
                return;
            }
            var help = Bands.Values.Where(other => other != band && !other.Broken && !other.Fighting && other.Units.Any(unit => Able(unit.One)))
                .Select(other => (Band: other, Way: other.Units.Where(unit => Able(unit.One)).Min(unit => Apart(unit.One, one)))).Where(entry => entry.Way < CallReach)
                .OrderBy(entry => entry.Way).Select(entry => entry.Band).FirstOrDefault(other => other.Units.Any(unit => Able(unit.One) && ZoneEvents.Reachable(unit.One.transform.position, one.transform.position, CallReach * 1.6f)));
            KeystoneVisuals.Wave(one.transform.position + Vector3.up, 9f, color, .3f, .7f);
            if (help == null) { UpdateSocialLog.LogAdd("The caller cries out, but nobody is near.", "yellow"); return; }
            TierBossMechanics.Announce("The caller has called another squad!", color);
            foreach (var unit in help.Units.Where(unit => Able(unit.One)).Take(CallMost)) unit.One.MyNPC.AggroOn(me);
        }

        internal static bool Sees(Character one, Character other)
        {
            Vector3 from = one.transform.position + Vector3.up * 1.5f, way = other.transform.position + Vector3.up * 1.5f - from;
            return !Physics.RaycastAll(from, way.normalized, way.magnitude, 1, QueryTriggerInteraction.Ignore).Any(hit => hit.collider.GetComponentInParent<Character>() == null);
        }

        private static void Pain(Character me, int percent, string what)
        {
            int before = me.MyStats.CurrentHP;
            TierBossMechanics.Blow(me.MyStats, percent, me);
            if (me.MyStats.CurrentHP < before) UpdateSocialLog.LogAdd($"{what} hits you for {before - me.MyStats.CurrentHP:N0}.", "red");
        }

        private static void TickBombs(Character me)
        {
            if (Bombs.Count == 0) return;
            bool show = Time.time >= bombShown;
            if (show) bombShown = Time.time + .4f;
            for (int i = Bombs.Count - 1; i >= 0; i--)
            {
                var bomb = Bombs[i];
                if (Time.time < bomb.Until) { if (show) KeystoneVisuals.Ring(bomb.At + Vector3.up * .1f, BombReach, ColorOf(Role.Bomber)); continue; }
                Bombs.RemoveAt(i);
                KeystoneVisuals.GroundPulse(bomb.At, ColorOf(Role.Bomber), BombReach, KeystoneParticles.Motion.Embers);
                int caught = 0;
                foreach (var npc in UnityEngine.Object.FindObjectsOfType<NPC>())
                {
                    var foe = npc.GetComponent<Character>();
                    if (!Able(foe) || foe.Invulnerable || !DungeonClear.Combatant(npc) && !TierTrial.Owns(npc) && !VillainStory.Owns(npc) || Vector3.Distance(foe.transform.position, bomb.At) > BombReach) continue;
                    bool great = DungeonClear.Boss(npc, npc.gameObject.scene.name) || Champions.IsSecret(foe) || Champions.IsWorld(foe) || Champions.IsChampion(foe) || TierGates.Keeps(foe) || TierTrial.IsLord(npc) || VillainStory.Owns(npc);
                    // Never a way to wake what does not fight yet.
                    if (!Fights(foe)) continue;
                    Strike(foe, Mathf.Max(1, Mathf.RoundToInt(foe.MyStats.CurrentMaxHP * (great ? BombBoss : BombShare))), "Bomber's blast");
                    caught++;
                }
                if (caught > 0) TierWorlds.Deed(1);
                if (me.Alive && Vector3.Distance(me.transform.position, bomb.At) <= BombReach) Pain(me, BombPercent, "The bomber's blast");
            }
        }

        private static void Strike(Character foe, int amount, string name)
        {
            working = true;
            try { BossBoons.Quietly(() => FusionGameplay.BoonHit(foe, amount, GameData.DamageType.Magic, name)); }
            finally { working = false; }
        }

        // --- Hits, told by the boons' own hooks ----------------------------------------------------------------------------------

        internal static void Before(Character target, Character attacker, bool added, ref int damage, ref int baseDamage)
        {
            if (Units.Count == 0 || !TierWorlds.Here && !TierLayout.Packs && !TierTrial.Going || damage <= 0 || target == null || attacker == null || target == attacker || working || TierBossMechanics.Resolving) return;
            float factor = 1f;
            if (Units.TryGetValue(target, out var hurt)) factor *= Taken(hurt);
            if (Units.TryGetValue(attacker, out var hits)) factor *= Dealt(hits);
            if (factor == 1f) return;
            damage = (int)Math.Min(2000000000d, Math.Max(1d, Math.Round(damage * (double)factor)));
            baseDamage = (int)Math.Min(2000000000d, Math.Round(baseDamage * (double)factor));
        }

        private static float Taken(Unit unit)
        {
            float factor = Time.time < unit.Band.RoutUntil ? RoutTaken : 1f;
            if (unit.Role != Role.Shieldbearer && unit.Band.Units.Any(other => other.Role == Role.Shieldbearer && Able(other.One) && !other.One.MyStats.Stunned && Apart(other.One, unit.One) <= ShieldReach)) factor *= Gentle ? PackShieldTaken : ShieldTaken;
            if (unit.Role == Role.Twin && Health(unit.One) <= TwinBelow && unit.Band.Units.Any(other => other != unit && other.Role == Role.Twin && Able(other.One) && Health(other.One) > TwinBelow))
            {
                factor *= TwinTaken;
                if (Time.time >= unit.ShownAt)
                {
                    unit.ShownAt = Time.time + 3f;
                    foreach (var other in unit.Band.Units) if (other != unit && other.Role == Role.Twin && Able(other.One)) KeystoneVisuals.Bolt(Chest(unit.One), Chest(other.One), ColorOf(Role.Twin), .15f);
                    UpdateSocialLog.LogAdd("Its twin keeps it alive: wound the other one.", "yellow");
                }
            }
            return factor;
        }

        private static float Dealt(Unit unit)
        {
            float factor = (unit.Slot.Weak ? TierLayout.SwarmDamage : 1f) * (Gentle && !unit.Slot.Squad.Patrol && DungeonClear.IsDungeon(unit.One.gameObject.scene.name) ? Pack(unit.Band.Units.Count(other => Fights(other.One))) : Crowd(unit.Band.Units.Count(other => Fights(other.One))));
            if (Time.time < unit.Band.RoutUntil) return factor * RoutDealt;
            return unit.Role != Role.Captain && unit.Band.Units.Any(other => other.Role == Role.Captain && Able(other.One) && Apart(other.One, unit.One) <= CaptainReach) ? factor * CaptainDamage : factor;
        }

        // Two hit as they always did. Each one more adds a third of itself, so that a whole squad can be fought alone.
        internal static float Crowd(int fighting) => fighting <= 2 ? 1f : (2f + (fighting - 2) * .35f) / fighting;

        // In a dungeon on Normal they used to be met one by one, so a pack is no more than one and a half of them.
        internal static float Pack(int fighting) => fighting <= 1 ? 1f : (1f + (fighting - 1) * .25f) / fighting;

        private static void Died(Character __instance)
        {
            if (__instance == null || !Units.TryGetValue(__instance, out var unit) || unit.Dead) return;
            unit.Dead = true;
            Rest(unit);
            var band = unit.Band;
            try
            {
                var me = GameData.PlayerStats?.Myself;
                bool near = me != null && Apart(me, __instance) < 45f;
                if (unit.Role == Role.Bomber && near) Bombs.Add((__instance.transform.position, Time.time + BombDelay, __instance));
                if (unit.Role == Role.Captain && band.Units.Any(other => other != unit && !other.Dead && Able(other.One)))
                {
                    band.RoutUntil = Time.time + RoutSeconds;
                    if (near)
                    {
                        KeystoneVisuals.Wave(__instance.transform.position + Vector3.up, 9f, ColorOf(Role.Captain), .3f, .7f);
                        TierBossMechanics.Announce("The captain has fallen: they lose heart!", ColorOf(Role.Captain));
                        TierWorlds.Deed(1);
                    }
                }
                if (band.Units.Any(other => !other.Dead && Able(other.One) && other != unit)) return;
                band.Broken = true;
                if (!near) return;
                broken++;
                TierWorlds.Deed(2);
            }
            catch (Exception exception) { Debug.LogWarning("[AscendantRealms] Tier squad: " + exception); }
        }

        // --- Patrols ------------------------------------------------------------------------------------------------------------

        // The first of a squad walks its round, the others stay beside it.
        private static void Walk(Band band)
        {
            bool patrol = band.Plan.Patrol;
            if (patrol) band.Units.Sort((a, b) => band.Plan.Slots.IndexOf(a.Slot).CompareTo(band.Plan.Slots.IndexOf(b.Slot)));
            var lead = band.Units.FirstOrDefault(unit => Able(unit.One) && unit.One.MyNPC != null && unit.One.MyStats.CurrentMaxHP > 0);
            if (lead == null || band.Units.Any(unit => Fights(unit.One))) return;
            foreach (var unit in band.Units)
            {
                if (!Able(unit.One) || unit.One.MyNPC == null || unit.One.MyStats.CurrentMaxHP <= 0) continue;
                if (!unit.Ready)
                {
                    unit.Ready = true;
                    if (unit.Mark == null) { unit.Mark = ZoneEvents.Marker(unit.One.transform.position); band.Marks.Add(unit.Mark); }
                    ZoneEvents.Walk(unit.One.MyNPC, new List<Transform> { unit.Mark }, true);
                }
                if (unit == lead)
                {
                    var goal = band.Plan.Round[band.Step % band.Plan.Round.Count];
                    unit.Mark.position = goal;
                    if (patrol)
                    {
                        if (band.Trail.Count == 0 || Vector3.Distance(band.Trail[band.Trail.Count - 1], unit.One.transform.position) > 2f) { band.Trail.Add(unit.One.transform.position); if (band.Trail.Count > 40) band.Trail.RemoveAt(0); }
                        if (Vector3.Distance(unit.One.transform.position, goal) > 3.5f) band.StopSince = 0f;
                        else if (band.StopSince <= 0f) band.StopSince = Time.time;
                        // It waits for the others, but not forever for one that cannot come.
                        else if (Time.time - band.StopSince > Patrols.RestMost || Time.time - band.StopSince > 4f && band.Units.All(other => !Able(other.One) || Apart(other.One, unit.One) < Patrols.Trail + 8f)) { band.Step++; band.StopSince = 0f; }
                    }
                    else if (Vector3.Distance(unit.One.transform.position, goal) < 3.5f && band.Units.All(other => !Able(other.One) || Apart(other.One, unit.One) < 9f)) band.Step++;
                }
                else if (patrol && band.Plan.Slots.Count >= 4 && unit.Slot == band.Plan.Slots[band.Plan.Slots.Count - 1])
                {
                    // In the footsteps of the leader, a good way behind.
                    float behind = Vector3.Distance(lead.One.transform.position, band.Trail.Count > 0 ? band.Trail[band.Trail.Count - 1] : lead.One.transform.position);
                    int at = band.Trail.Count - 1;
                    while (at > 0 && behind < Patrols.Trail) { behind += Vector3.Distance(band.Trail[at], band.Trail[at - 1]); at--; }
                    if (at >= 0 && behind >= Patrols.Trail) unit.Mark.position = band.Trail[at];
                }
                else
                {
                    int place = band.Units.IndexOf(unit);
                    var beside = lead.One.transform.position + lead.One.transform.rotation * new Vector3(place % 2 == 0 ? 1.8f : -1.8f, 0f, -1.4f * ((place + 1) / 2));
                    unit.Mark.position = TierLayout.Ground(beside, out var spot, 2f) ? spot : lead.One.transform.position;
                }
                if (patrol) Keep(band, lead, unit);
                // Its home goes with it, or the game sends it back in the middle of a fight.
                ZoneEvents.Settle(unit.One.MyNPC, unit.One.transform.position);
            }
        }

        // A patrol keeps together: the game lets whoever reaches its place rest for a while, so the others walk toward a place a
        // little further on, at the pace of the leader, and it goes slower when someone falls behind.
        private static void Keep(Band band, Unit lead, Unit unit)
        {
            var agent = unit.One.GetComponent<UnityEngine.AI.NavMeshAgent>();
            if (agent == null || !agent.enabled || !agent.isOnNavMesh || unit.One.MyStats.Rooted || unit.One.MyStats.Stunned) return;
            float pace = Mathf.Max(1.5f, lead.One.MyStats.actualRunSpeed / 3f);
            bool Last(Unit one) => band.Plan.Slots.Count >= 4 && one.Slot == band.Plan.Slots[band.Plan.Slots.Count - 1];
            if (unit == lead)
            {
                float behind = band.Units.Where(other => other != lead && Able(other.One)).Select(other => Apart(other.One, lead.One) - (Last(other) ? Patrols.Trail : 0f)).DefaultIfEmpty(0f).Max();
                agent.speed = Pace[unit.One.MyNPC] = pace * (behind > 14f ? .25f : behind > 7f ? .6f : 1f);
                return;
            }
            float away = Apart(unit.One, lead.One) - (Last(unit) ? Patrols.Trail - 3f : 0f);
            if (Vector3.Distance(unit.One.transform.position, unit.Mark.position) > 2.5f) ZoneEvents.Rest(unit.One.MyNPC) = 0f;
            agent.speed = Pace[unit.One.MyNPC] = pace * (away > 14f ? 2f : away > 4.5f ? 1.35f : away < -4f ? .4f : 1f);
            if (Last(unit) || band.StopSince > 0f) return;
            var ahead = lead.One.GetComponent<UnityEngine.AI.NavMeshAgent>();
            if (ahead == null || !ahead.enabled || !ahead.hasPath || ahead.velocity.sqrMagnitude < .05f) return;
            var further = Vector3.ProjectOnPlane(ahead.steeringTarget - lead.One.transform.position, Vector3.up);
            if (TierLayout.Ground(unit.Mark.position + Vector3.ClampMagnitude(further, 5f), out var spot, 2f)) unit.Mark.position = spot;
        }

        // --- What the player sees -----------------------------------------------------------------------------------------------

        private static void Label(Band band, Character me)
        {
            foreach (var unit in band.Units)
            {
                if (!Able(unit.One)) continue;
                float away = Apart(unit.One, me);
                if (away > 45f) continue;
                bool hexes = unit.Role == Role.None && DungeonClear.IsDungeon(unit.One.gameObject.scene.name) && !CoopInvites.Running && Hexes(unit.One) && !Champions.IsChampion(unit.One);
                if (unit.Role == Role.None && !hexes && !TierGates.Keeps(unit.One)) continue;
                var plate = unit.One.MyNPC != null ? unit.One.MyNPC.NamePlateTxt : null;
                string title = unit.Role == Role.None ? hexes ? "Hexer" : "" : unit.Role == Role.Twin ? "Twin" : unit.Role.ToString();
                if (TierGates.Keeps(unit.One)) title = title.Length == 0 ? "Gatekeeper" : "Gatekeeper · " + title;
                if (plate != null && plate.text.IndexOf('\n') < 0) plate.text = $"{plate.text}\n<size=75%><color=#{ColorUtility.ToHtmlStringRGB(Color.Lerp(hexes ? new Color(.85f, .3f, 1f) : ColorOf(unit.Role), Color.white, .25f))}>{title}</color></size>";
                if (unit.Told || unit.Role == Role.None || away > 28f || !band.Fighting) continue;
                unit.Told = true;
                if (Taught.Add(unit.Role)) UpdateSocialLog.LogAdd($"{Title(unit.Role)}. {Describe(unit.Role)}", "yellow");
            }
        }

        internal static string Status()
        {
            var me = GameData.PlayerStats?.Myself;
            if (me == null || Bands.Count == 0) return null;
            var jobs = Bands.Values.Where(band => band.Fighting && !band.Broken).SelectMany(band => band.Units).Where(unit => unit.Role != Role.None && Fights(unit.One)).ToArray();
            if (jobs.Length == 0) return $"Squads broken {broken}";
            string Advice(Role role) => role switch
            {
                Role.Mender => "Mender: stop its healing", Role.Caller => "Caller: kill it before it calls", Role.Shieldbearer => "Shieldbearer: kill it first, or pull the rest away",
                Role.Captain => "Captain: its death breaks the squad", Role.Marksman => "Marksman: go close or hide", Role.Twin => "Twins: wound both, then finish them", _ => "Bomber: kill it among its friends"
            };
            var urgent = jobs.FirstOrDefault(unit => unit.Until > 0f);
            var caller = jobs.FirstOrDefault(unit => unit.Role == Role.Caller && !unit.Band.Called);
            if (urgent == null && caller != null) return $"Caller: kill it within {Mathf.Max(0, Mathf.CeilToInt(caller.Band.Since + CallAfter - Time.time))} s";
            if (urgent != null) return Advice(urgent.Role);
            return Advice(new[] { Role.Mender, Role.Shieldbearer, Role.Captain, Role.Twin, Role.Marksman, Role.Bomber }.First(role => jobs.Any(unit => unit.Role == role) || role == Role.Bomber));
        }
    }
}
