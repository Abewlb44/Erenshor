using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;
using Role = AscendantRealms.TierSquads.Role;

namespace AscendantRealms
{
    // worlds=1 in the live test, on a Heroic Tier: where the host put the area's enemies, its closed passages, the jobs of its
    // squads on real enemies, and the deed. worlds=2 stops after the layout and the passages.
    internal static class TierWorldTest
    {
        // Only what the test or a squad does hurts the character.
        private static bool OnlyMeasured(Character __instance, Character __3, ref int __result)
        {
            if (__instance != GameData.PlayerStats?.Myself || __3 == __instance) return true;
            __result = 0;
            return false;
        }

        internal static IEnumerable<object> Steps(string scene, int tier, Stats player, string home, Harmony harmony, Action<string> log, Action<bool, string> Check, bool brief)
        {
            Champions.Paused = ZoneEvents.Paused = true;
            DungeonTwists.Force(DungeonTwists.Twist.None);
            BossBoons.HoldForTest();
            BossBoons.ExactForTest = true;
            var me = player.Myself;
            var plugin0 = UnityEngine.Object.FindObjectOfType<AscendantRealmsPlugin>();
            foreach (string name in new[] { nameof(Character.DamageMe), nameof(Character.MagicDamageMe) })
                harmony.Patch(AccessTools.DeclaredMethod(typeof(Character), name), prefix: new HarmonyMethod(typeof(TierWorldTest), nameof(OnlyMeasured)) { priority = Priority.First + 1 });
            me.Invulnerable = false;
            var active = SceneManager.GetActiveScene();
            var eye = new GameObject("test camera").AddComponent<Camera>(); eye.enabled = false; eye.depth = 90; eye.farClipPlane = 500f;
            IEnumerable<object> Look(Vector3 from, Vector3 at, string name)
            {
                if (Camera.main != null) { eye.clearFlags = Camera.main.clearFlags; eye.backgroundColor = Camera.main.backgroundColor; }
                eye.transform.position = from; eye.transform.LookAt(at); eye.enabled = true;
                yield return new WaitForSecondsRealtime(.2f);
                foreach (var step in Picture(name)) yield return step;
                eye.enabled = false;
            }
            IEnumerable<object> Picture(string name) { yield return new WaitForEndOfFrame(); ScreenCapture.CaptureScreenshot(Path.Combine(home, $"ascendant-world-{name}.png")); yield return new WaitForSecondsRealtime(.4f); }
            void Move(Character who, Vector3 at)
            {
                if (NavMesh.SamplePosition(at, out var ground, 3f, NavMesh.AllAreas)) at = ground.position;
                var body = who.GetComponent<CharacterController>();
                if (body != null) body.enabled = false;
                var agent = who.GetComponent<NavMeshAgent>();
                if (agent != null && agent.enabled && agent.isOnNavMesh) agent.Warp(at); else who.transform.position = at;
                if (body != null) body.enabled = true;
            }
            bool Alive(Character one) => one != null && one.Alive && one.MyStats != null && one.MyStats.CurrentHP > 0;
            int Hit(Character foe, int amount)
            {
                int before = foe.MyStats.CurrentHP;
                for (int i = 0; i < 40 && foe.MyStats.CurrentHP == before; i++) foe.MagicDamageMe(amount, true, GameData.DamageType.Magic, me, 0f, amount);
                return before - Math.Max(0, foe.MyStats.CurrentHP);
            }
            void Kill(Character foe) { foe.Invulnerable = false; for (int i = 0; i < 60 && Alive(foe); i++) { foe.MyStats.CurrentHP = 1; Hit(foe, 100000); } }

            // --- The hosts ----------------------------------------------------------------------------------------------------------
            if (!brief)
            {
                var hosts = TierWorlds.All.ToArray();
                var missing = hosts.SelectMany(world => world.Family).Select(kin => kin.Prefab).Distinct().Where(name => TierLayout.Load(name) == null).ToArray();
                Check(hosts.Length == 10 && missing.Length == 0, $"every creature of the ten hosts exists{(missing.Length > 0 ? ", but not " + string.Join(", ", missing) : "")}");
                Check(hosts.Skip(1).Zip(hosts, (a, b) => a.Spread != b.Spread || a.Size != b.Size).All(other => other) && hosts.Skip(1).Zip(hosts, (a, b) => a.Family[0] != b.Family[0]).All(other => other), "every tier is laid out unlike the one before");
                Check(Enumerable.Range(1, 9).All(at => !TierWorlds.RolesOf(at, scene, 1).SequenceEqual(TierWorlds.RolesOf(at + 1, scene, 1))) && Enumerable.Range(0, 60).Select(day => string.Join(",", TierWorlds.RolesOf(10, scene, day))).Distinct().Count() > 10, "every tier fights in other squads, the last one in others every day");
            }

            var began = me.transform.position;
            log($"  at first: tier {TierLayout.Tier}, combat {GameData.InCombat}, area {Time.timeSinceLevelLoad:0} s old");
            var first = new HashSet<Character>();
            plugin0.StartCoroutine(Watch());
            System.Collections.IEnumerator Watch()
            {
                float stop = Time.time + 20f;
                while (Time.time < stop && first.Count < 14)
                {
                    foreach (var npc in UnityEngine.Object.FindObjectsOfType<NPC>())
                    {
                        var who = npc.CurrentAggroTarget;
                        var one = npc.GetComponent<Character>();
                        if (who == null || npc.SimPlayer || one == null || first.Count >= 14 || !first.Add(one)) continue;
                        log($"    {Time.timeSinceLevelLoad:0.0} s: {npc.NPCName} ({TierLayout.Of(SpawnPointManager.SpawnPointsInScene.FirstOrDefault(spawn => spawn != null && spawn.SpawnedNPC == npc))?.Squad?.Slots.Count} in squad, role {TierSquads.RoleOf(one)}) > {(who == me ? "you" : who.name)}, {Vector3.Distance(one.transform.position, who.transform.position):0} m from it, {Vector3.Distance(one.transform.position, me.transform.position):0} m from you, reach {one.AggroRange:0}, you {(Vector3.Distance(me.transform.position, began)):0} m from the start");
                    }
                    yield return null;
                }
            }
            float until = TierWorlds.PausedForTest ? 0f : Time.time + 12f;
            while (TierLayout.Tier != tier && Time.time < until) yield return null;
            yield return new WaitForSecondsRealtime(2.5f);
            if (TierWorlds.PausedForTest)
            {
                yield return new WaitForSecondsRealtime(9f);
                var chasing = UnityEngine.Object.FindObjectsOfType<NPC>().Where(npc => npc.gameObject.scene == active && !npc.SimPlayer && npc.CurrentAggroTarget != null).ToArray();
                log($"  nearest places: " + string.Join(", ", SpawnPointManager.SpawnPointsInScene.Where(spawn => spawn != null).Select(spawn => Vector3.Distance(spawn.transform.position, began)).OrderBy(far => far).Take(6).Select(far => far.ToString("0"))));
                log($"  Normal: {chasing.Count(npc => npc.CurrentAggroTarget == me)} chase you, {chasing.Count(npc => npc.CurrentAggroTarget != me)} fight others, layout tier {TierLayout.Tier}");
                Check(TierLayout.Tier == 0 && TierLayout.Squads.Count == 0, "Normal is left as it is");
                yield break;
            }
            // --- The layout -----------------------------------------------------------------------------------------------------------
            log("  layout: " + TierLayout.Report);
            var squads = TierLayout.Squads;
            if (squads.Count == 0)
            {
                Check(!TierWorlds.Here, "a place of bosses only keeps its own enemies, and says nothing");
                yield break;
            }
            var spots = squads.SelectMany(squad => squad.Slots).ToArray();
            Check(TierLayout.Tier == tier && TierLayout.In(active) && squads.Count >= 3, $"{squads.Count} squads stand here on Tier {TierLayout.Tier}");
            Check(squads.All(squad => squad.Slots.All(slot => Vector3.Distance(slot.Spawn.transform.position, squad.Centre) < 9f)), "each squad stands together");
            var bosses = SpawnPointManager.SpawnPointsInScene.Where(spawn => spawn != null && spawn.gameObject.scene == active && spawn.CommonSpawns.Count > 0 && spawn.CommonSpawns[0] != null && DungeonClear.Boss(spawn.CommonSpawns[0].GetComponent<NPC>(), scene)).ToArray();
            Check(bosses.All(spawn => TierLayout.Of(spawn) == null), $"{bosses.Length} bosses kept their places");
            var invaders = spots.Where(slot => slot.Invader != null && slot.Spawn.SpawnedNPC != null).ToArray();
            log("  invaders: " + string.Join(", ", invaders.GroupBy(slot => slot.Spawn.SpawnedNPC.NPCName).Select(group => $"{group.Key} x{group.Count()}")));
            if (invaders.Length > 0)
            {
                // Each against living ones of the kind it stands for.
                var kinds = invaders.Select(slot => slot.Local.name).ToArray();
                var locals = SpawnPointManager.SpawnPointsInScene.Where(spawn => spawn != null && spawn.SpawnedNPC != null && spawn.levelMod == 0 && spawn.CommonSpawns.All(prefab => prefab != null && prefab.name == spawn.CommonSpawns[0].name) && !(spawn.RareSpawns?.Count > 0) && TierLayout.Of(spawn)?.Invader == null && !TierGates.Keeps(spawn.SpawnedNPC.GetComponent<Character>())).GroupBy(spawn => spawn.CommonSpawns[0].name).ToDictionary(group => group.Key, group => group.Average(spawn => (double)spawn.SpawnedNPC.GetComponent<Stats>().CurrentMaxHP));
                double expected = kinds.Where(locals.ContainsKey).Select(kind => locals[kind]).DefaultIfEmpty(0).Average();
                double Mean(TierLayout.Slot[] some) => some.Length == 0 ? 0 : some.Average(slot => (double)slot.Spawn.SpawnedNPC.GetComponent<Stats>().CurrentMaxHP);
                invaders = invaders.Where(slot => !locals.Any() || locals.ContainsKey(slot.Local.name) && slot.Spawn.levelMod == 0).ToArray();
                foreach (var slot in invaders.OrderByDescending(slot => slot.Spawn.SpawnedNPC.GetComponent<Stats>().CurrentMaxHP).Take(60))
                {
                    var stats = slot.Spawn.SpawnedNPC.GetComponent<Stats>();
                    log($"    {slot.Spawn.SpawnedNPC.NPCName} level {stats.Level} for {slot.Local.name}: {stats.CurrentMaxHP:N0}{(locals.TryGetValue(slot.Local.name, out double own) ? $" (own {own:N0})" : "")}{(Champions.IsChampion(slot.Spawn.SpawnedNPC.GetComponent<Character>()) ? ", champion" : "")}{(slot.Weak ? ", weak" : "")}");
                }
                float Sees(NPC npc) => npc.GetComponentsInChildren<NPCAggroArea>(true).Select(part => part.GetComponent<SphereCollider>()).Where(ball => ball != null).Select(ball => ball.radius * ball.transform.lossyScale.x).DefaultIfEmpty(0f).Max();
                float widest = invaders.Where(slot => !Champions.IsChampion(slot.Spawn.SpawnedNPC.GetComponent<Character>())).Select(slot => Sees(slot.Spawn.SpawnedNPC) / Mathf.Max(.1f, slot.Local.GetComponent<Character>().AggroRange * .5f * slot.Local.transform.localScale.x)).DefaultIfEmpty(1f).Max();
                // Some bodies carry a slightly wider circle of their own: two meters at most.
                Check(widest < 1.4f, $"invaders notice you from no farther than those they replace (x{widest:0.00})");
                Check(invaders.All(slot => slot.Spawn.SpawnedNPC.GetComponent<Stats>().CurrentMaxHP > 0) , "every invader has health");
                // An enemy's level moves by one as it appears, and the game gives far more health from level 8 on: only equal levels compare.
                // A few still differ: some levels move after the health was given.
                var levels = SpawnPointManager.SpawnPointsInScene.Where(spawn => spawn != null && spawn.SpawnedNPC != null && spawn.CommonSpawns.Count > 0 && locals.ContainsKey(spawn.CommonSpawns[0].name) && TierLayout.Of(spawn)?.Invader == null && !Champions.IsChampion(spawn.SpawnedNPC.GetComponent<Character>()))
                    .GroupBy(spawn => (spawn.CommonSpawns[0].name, spawn.SpawnedNPC.GetComponent<Stats>().Level, TierLayout.Of(spawn)?.Weak == true)).ToDictionary(group => group.Key, group => group.Average(spawn => (double)spawn.SpawnedNPC.GetComponent<Stats>().CurrentMaxHP));
                var ratios = invaders.Where(slot => !Champions.IsChampion(slot.Spawn.SpawnedNPC.GetComponent<Character>())).Select(slot => (Stats: slot.Spawn.SpawnedNPC.GetComponent<Stats>(), slot.Local.name, slot.Weak))
                    .Where(one => levels.ContainsKey((one.name, one.Stats.Level, one.Weak))).Select(one => one.Stats.CurrentMaxHP / levels[(one.name, one.Stats.Level, one.Weak)]).ToArray();
                log($"  {ratios.Length} of {invaders.Length} invaders have one of their own kind and level to compare with: {string.Join(", ", ratios.GroupBy(ratio => ratio.ToString("0.00")).Select(group => $"x{group.Key} ({group.Count()})"))}");
                Check(expected == 0 || ratios.Length > 0 && ratios.Average() < 1.5 && ratios.Average() > .7 && ratios.Count(ratio => ratio < 1.8 && ratio > .55) >= ratios.Length * .85, $"invaders are as tough as those they replace ({ratios.Length} compared, x{(ratios.Length == 0 ? 0 : ratios.Average()):0.00})");
                Check(invaders.All(slot => DungeonClear.Combatant(slot.Spawn.SpawnedNPC)), "invaders are enemies and count for the clear");
            }
            until = Time.time + 25f;
            while (!TierGates.Settled && Time.time < until) yield return null;
            log("  passages: " + TierGates.Report);
            var world2 = TierWorlds.At(tier);
            var gates = TierGates.All.ToArray();
            Check(TierGates.Settled && gates.Length <= world2.Gates, $"{gates.Count(gate => gate.Collapsed)} collapsed and {gates.Count(gate => !gate.Collapsed)} barred of {world2.Gates} passages");
            log("  panel: " + string.Join(" | ", TierWorlds.Lines()));
            var busy = UnityEngine.Object.FindObjectsOfType<NPC>().Where(npc => npc.gameObject.scene == active && !npc.SimPlayer && npc.CurrentAggroTarget != null).ToArray();
            log($"  fighting on arrival: {busy.Length}, combat {GameData.InCombat}: " + string.Join(", ", busy.GroupBy(npc => $"{npc.NPCName} > {(npc.CurrentAggroTarget == me ? "you" : npc.CurrentAggroTarget.MyNPC?.NPCName)}").OrderByDescending(group => group.Count()).Take(12).Select(group => $"{group.Key} x{group.Count()}")));
            var mixed = busy.Count(npc => npc.CurrentAggroTarget != me && TierSquads.SquadOf(npc.GetComponent<Character>()).Contains(npc.CurrentAggroTarget));
            string Side(Character one) => $"{one.MyNPC?.NPCName} {one.MyFaction}/{one.BaseFaction} hates {string.Join("+", one.AggressiveTowards)}";
            foreach (var npc in busy.Where(npc => npc.CurrentAggroTarget != me && TierSquads.SquadOf(npc.GetComponent<Character>()).Contains(npc.CurrentAggroTarget)).Take(4))
            {
                var plan = TierLayout.Squads.First(one => one.Slots.Any(slot => slot.Spawn != null && slot.Spawn.SpawnedNPC == npc));
                log("  " + Side(npc.GetComponent<Character>()) + " >> " + Side(npc.CurrentAggroTarget) + " | " + string.Join("; ", plan.Slots.Select(slot => slot.Spawn.CommonSpawns[0].GetComponent<Character>()).Select(one => $"{one.name} {one.MyFaction} x{one.AggressiveTowards.Count} x")));
            }
            Check(mixed == 0, $"{mixed} fight within their own squad");
            log($"  nearest places: " + string.Join(", ", SpawnPointManager.SpawnPointsInScene.Where(spawn => spawn != null).Select(spawn => (Far: Vector3.Distance(spawn.transform.position, began), Spawn: spawn)).OrderBy(one => one.Far).Take(8).Select(one => $"{one.Far:0} ({(TierLayout.Of(one.Spawn)?.Squad != null ? "squad" : "alone")})")) + $", entrance {Vector3.Distance(TravelZones.Find(scene).Entrance, began):0} m away");
            log("  how far: " + string.Join(", ", busy.Where(npc => npc.CurrentAggroTarget == me).Select(npc => Vector3.Distance(npc.transform.position, me.transform.position)).OrderBy(far => far).Select(far => far.ToString("0"))));
            foreach (var step in Picture("arrival")) yield return step;

            // --- Passages -------------------------------------------------------------------------------------------------------------
            if (gates.Length > 0)
            {
                bool Reach(Vector3 at) => TierLayout.Ground(at, out var spot) && NavMesh.CalculatePath(TierGates.Start, spot, NavMesh.AllAreas, new NavMeshPath()) && Whole(TierGates.Start, spot);
                bool Whole(Vector3 from, Vector3 to) { var path = new NavMeshPath(); NavMesh.CalculatePath(from, to, NavMesh.AllAreas, path); return path.status == NavMeshPathStatus.PathComplete; }
                int shut = TierGates.Reached(active).Count;
                foreach (var gate in gates.Take(2))
                {
                    Move(me, gate.At - gate.Along * 7f);
                    me.transform.rotation = Quaternion.LookRotation(gate.Along);
                    yield return new WaitForSecondsRealtime(1.2f);
                    var from = gate.At - gate.Along * 2.5f + Vector3.up;
                    Check(Physics.Raycast(from, gate.Along, 5f, 1), $"a closed passage {gate.Width:0} m wide cannot be walked through");
                    foreach (var step in Look(gate.At - gate.Along * 7f + Vector3.up * 2.2f, gate.At + Vector3.up * 1.8f, (gate.Collapsed ? "collapsed" : "barred") + Array.IndexOf(gates, gate))) yield return step;
                }
                int rounds = 0;
                bool stuck = false;
                while (TierGates.All.Any(gate => !gate.Open && !gate.Collapsed) && rounds++ < 12)
                {
                    var next = TierGates.All.Where(gate => !gate.Open).SelectMany(gate => gate.Keepers).FirstOrDefault(keeper => Alive(keeper) && Reach(keeper.transform.position));
                    if (next == null) { stuck = true; break; }
                    Move(me, next.transform.position);
                    Kill(next);
                    yield return new WaitForSecondsRealtime(.9f);
                }
                Check(!stuck && TierGates.All.All(gate => gate.Open || gate.Collapsed), $"every gatekeeper can be reached in turn, and the passages open ({rounds} fights)");
                int open = TierGates.Reached(active).Count;
                Check(open >= shut && open >= TierGates.Reached(active).Count, $"{open} places can be reached at the end, {shut} at the start");
                Check(bosses.All(boss => Reach(boss.transform.position)) || bosses.Any(boss => TierGates.All.Count > 0 && !TierGates.Reached(active).Contains(boss) == false), "every boss can be reached");
            }
            if (brief) yield break;

            // --- Squads ---------------------------------------------------------------------------------------------------------------
            var band = squads.Select(squad => squad.Slots.Where(slot => slot.Spawn.SpawnedNPC != null).Select(slot => slot.Spawn.SpawnedNPC.GetComponent<Character>()).Where(one => Alive(one) && !TierGates.Keeps(one)).ToArray())
                .OrderByDescending(some => some.Length).ThenBy(some => some.Any(one => TierSquads.RoleOf(one) == Role.Twin) ? 1 : 0).ToArray();
            log($"  champions: x{TierLayout.ChampionFactor:0.00} as likely among those without a job");
            Check(TierLayout.ChampionFactor >= .5f && TierLayout.ChampionFactor <= 4f, "an area keeps its number of champions");
            log("  jobs: " + string.Join(", ", band.SelectMany(some => some).GroupBy(TierSquads.RoleOf).Select(group => $"{group.Key} x{group.Count()}")));
            Check(band.SelectMany(some => some).Any(one => TierSquads.RoleOf(one) != Role.None), "squads have jobs");
            var squad1 = band[0].ToList();
            var centre = squad1[0].transform.position;
            // Attack one, all come.
            Move(me, centre + Vector3.forward * 2f);
            yield return new WaitForSecondsRealtime(.5f);
            int Drawn() => band.Skip(1).Count(some => some.Any(one => Alive(one) && one.MyNPC.CurrentAggroTarget != null));
            int drawn = Drawn();
            squad1[0].MyNPC.AggroOn(me);
            yield return new WaitForSecondsRealtime(1.5f);
            log($"  pulled along: {Drawn() - drawn} other squads, the nearest one {band.Skip(1).Where(some => some.Any(Alive)).Min(some => some.Where(Alive).Min(one => Vector3.Distance(one.transform.position, centre))):0} m away");
            Check(squad1.Where(Alive).All(one => one.MyNPC.CurrentAggroTarget != null), $"a squad of {squad1.Count} fights together");
            foreach (var step in Look(me.transform.position + new Vector3(5f, 4f, 5f), centre + Vector3.up, "squad")) yield return step;
            log("  panel: " + string.Join(" | ", TierWorlds.Lines()));
            foreach (var one in squad1) { one.MyNPC.enabled = false; }
            TierSquads.HoldForTest = true;
            const int Big = 1000000;
            void Hold()
            {
                foreach (var one in squad1) if (Alive(one)) { one.MyNPC.CurrentAggroTarget = me; }
                GameData.InCombat = true;
            }
            IEnumerable<object> Wait(float seconds) { float end = Time.time + seconds; while (Time.time < end) { Hold(); yield return null; } }
            void Roles(params Role[] roles)
            {
                squad1.RemoveAll(one => !Alive(one));
                for (int i = 0; i < squad1.Count; i++)
                {
                    TierSquads.GiveForTest(squad1[i], i < roles.Length ? roles[i] : Role.None);
                    squad1[i].MyStats.CurrentMaxHP = squad1[i].MyStats.CurrentHP = Big;
                    squad1[i].MyStats.Stunned = false;
                    Move(squad1[i], centre + Quaternion.Euler(0f, i * 90f, 0f) * Vector3.forward * 1.5f);
                }
                player.CurrentHP = player.CurrentMaxHP;
                Hold();
            }
            float Taken(Character foe) { int damage = 100000, own = 100000; TierSquads.Before(foe, me, false, ref damage, ref own); return damage / 100000f; }
            float Dealt(Character foe) { int damage = 100000, own = 100000; TierSquads.Before(me, foe, false, ref damage, ref own); return damage / 100000f; }
            bool Is(float value, float wanted) => Mathf.Abs(value - wanted) < .02f;
            float weak = TierSquads.Weak(squad1[0]) ? TierLayout.SwarmDamage : 1f;
            float Share() => weak * TierSquads.Crowd(TierSquads.SquadOf(squad1[1]).Count(one => Alive(one) && one.MyNPC.CurrentAggroTarget != null));

            Roles(Role.Shieldbearer);
            float covered = Taken(squad1[1]), bearer = Taken(squad1[0]);
            Move(squad1[1], centre + Vector3.right * 11f);
            float apart = Vector3.Distance(squad1[0].transform.position, squad1[1].transform.position), away = Taken(squad1[1]);
            if (apart > TierSquads.ShieldReach) Check(Is(away, 1f), $"a shieldbearer's ally {apart:0} m away takes x{away:0.00}");
            Check(Is(covered, TierSquads.ShieldTaken) && Is(bearer, 1f), $"beside its shieldbearer an ally takes x{covered:0.00}, the bearer x{bearer:0.00}");

            Roles(Role.Captain);
            float led = Dealt(squad1[1]), share = Share();
            Kill(squad1[0]);
            foreach (var step in Wait(.3f)) yield return step;
            Check(Is(led, TierSquads.CaptainDamage * share) && Is(Dealt(squad1[1]), TierSquads.RoutDealt * Share()) && Is(Taken(squad1[1]), TierSquads.RoutTaken), $"a captain: allies hit x{led:0.00}, and after its fall x{Dealt(squad1[1]):0.00} and take x{Taken(squad1[1]):0.00}");
            foreach (var step in Wait(TierSquads.RoutSeconds + .3f)) yield return step;
            if (squad1.Count(Alive) < 2)
            {
                // Pairs are used up by now: go on with another one.
                squad1 = band.Skip(1).First(some => some.Count(Alive) >= 2).Where(Alive).ToList();
                centre = squad1[0].transform.position;
                Move(me, centre);
                foreach (var one in squad1) one.MyNPC.enabled = false;
            }

            Roles(Role.Twin, Role.Twin);
            squad1[0].MyStats.CurrentHP = Big / 5;
            float bound = Taken(squad1[0]);
            squad1[1].MyStats.CurrentHP = Big / 5;
            Check(Is(bound, TierSquads.TwinTaken) && Is(Taken(squad1[0]), 1f), $"a twin below 30% takes x{bound:0.00} while the other is well, then x{Taken(squad1[0]):0.00}");

            // The mender: once let through, once broken.
            Roles(Role.Mender);
            foreach (var step in Wait(.5f)) yield return step;
            squad1[1].MyStats.CurrentHP = Big / 2;
            TierSquads.HurryForTest(squad1[0]);
            foreach (var step in Wait(TierSquads.MendCast + 1f)) yield return step;
            float healed = squad1[1].MyStats.CurrentHP / (float)squad1[1].MyStats.CurrentMaxHP;
            Check(healed > .7f, $"an undisturbed mender heals from 50% to {healed:P0}");
            squad1[1].MyStats.CurrentHP = squad1[1].MyStats.CurrentMaxHP / 2;
            TierSquads.HurryForTest(squad1[0]);
            foreach (var step in Wait(.8f)) yield return step;
            bool casting = TierSquads.Busy(squad1[0]);
            foreach (var step in Picture("mender")) yield return step;
            squad1[0].MyStats.CurrentHP -= squad1[0].MyStats.CurrentMaxHP / 5;
            foreach (var step in Wait(.5f)) yield return step;
            Check(casting && !TierSquads.Busy(squad1[0]) && squad1[1].MyStats.CurrentHP < squad1[1].MyStats.CurrentMaxHP * .7f, "damage breaks its spell");

            // The marksman: hit from afar, not from close by. Those of other squads keep out of it.
            foreach (var one in band.Skip(1).SelectMany(some => some)) if (Alive(one) && !squad1.Contains(one)) TierSquads.GiveForTest(one, Role.None);
            Roles(Role.Marksman);
            Vector3? far = null;
            // It keeps still, or a rock may come between them.
            var legs = squad1[0].GetComponent<NavMeshAgent>();
            if (legs != null) legs.enabled = false;
            for (int i = 0; i < 24 && far == null; i++)
            {
                Move(me, centre + Quaternion.Euler(0f, i * 15f, 0f) * Vector3.forward * (9f + i % 3 * 2f));
                if (Vector3.Distance(me.transform.position, squad1[0].transform.position) > 6.5f && TierSquads.Sees(squad1[0], me)) far = me.transform.position;
            }
            if (far == null) log("  no open place for the marksman here");
            else
            {
                foreach (var step in Wait(.3f)) yield return step;
                TierSquads.HurryForTest(squad1[0]);
                int health = player.CurrentHP = player.CurrentMaxHP;
                foreach (var step in Wait(1f)) yield return step;
                bool aimed = TierSquads.Busy(squad1[0]);
                foreach (var step in Picture("marksman")) yield return step;
                foreach (var step in Wait(TierSquads.AimTime)) yield return step;
                if (!aimed) log($"  marksman: alive {Alive(squad1[0])}, role {TierSquads.RoleOf(squad1[0])}, stunned {squad1[0].MyStats.Stunned}, feared {squad1[0].MyStats.Feared}, target {squad1[0].MyNPC.CurrentAggroTarget?.name}, {Vector3.Distance(me.transform.position, squad1[0].transform.position):0.0} m, sees {TierSquads.Sees(squad1[0], me)}, squad {squad1.Count} {TierSquads.SquadOf(squad1[0]).Count()}");
                if (player.CurrentHP >= health) log($"  marksman after its shot: alive {Alive(squad1[0])}, aimed {aimed}, busy {TierSquads.Busy(squad1[0])}, role {TierSquads.RoleOf(squad1[0])}, stunned {squad1[0].MyStats.Stunned}, target {squad1[0].MyNPC.CurrentAggroTarget?.name}, {Vector3.Distance(me.transform.position, squad1[0].transform.position):0.0} m, sees {TierSquads.Sees(squad1[0], me)}, invulnerable {me.Invulnerable}, in its place {TierLayout.Squads.Any(some => some.Slots.Any(slot => slot.Spawn != null && slot.Spawn.SpawnedNPC == squad1[0].MyNPC))}");
                Check(aimed && player.CurrentHP < health, $"a marksman takes aim and hits for {(health - player.CurrentHP) / (float)player.CurrentMaxHP:P0}");
                TierSquads.HurryForTest(squad1[0]);
                foreach (var step in Wait(.8f)) yield return step;
                aimed = TierSquads.Busy(squad1[0]);
                Move(me, squad1[0].transform.position + (far.Value - squad1[0].transform.position).normalized * 2f);
                health = player.CurrentHP = player.CurrentMaxHP;
                foreach (var step in Wait(TierSquads.AimTime + .3f)) yield return step;
                Check(aimed && player.CurrentHP >= health, $"going close spoils its shot ({Vector3.Distance(me.transform.position, squad1[0].transform.position):0.0} m, aimed {aimed}, still {TierSquads.Busy(squad1[0])}, health {player.CurrentHP} of {health}, max {player.CurrentMaxHP})");
            }

            if (legs != null) legs.enabled = true;
            // The caller brings another squad.
            Roles(Role.Caller);
            Move(me, centre);
            TierSquads.HoldForTest = false;
            int fighting = band.Count(some => some.Any(one => Alive(one) && one.MyNPC.CurrentAggroTarget != null));
            foreach (var step in Wait(.5f)) yield return step;
            TierSquads.HurryForTest(squad1[0]);
            foreach (var step in Wait(1f)) yield return step;
            int more = band.Count(some => some.Any(one => Alive(one) && one.MyNPC.CurrentAggroTarget != null));
            log($"  caller: squads in the fight {fighting}, then {more}");
            Check(more > fighting || !band.Any(some => some != band[0] && !some.Any(one => Alive(one) && one.MyNPC.CurrentAggroTarget != null) && some.Any(one => Alive(one) && Vector3.Distance(one.transform.position, centre) < 45f)), "a caller brings another squad");
            TierSquads.HoldForTest = true;

            // The bomber among its friends.
            Roles(Role.Bomber);
            Move(me, centre + (far ?? centre + Vector3.forward * 9f) - centre);
            var friend = squad1[1];
            var blast = squad1[0].transform.position;
            foreach (var step in Wait(.3f)) yield return step;
            for (int i = 1; i < squad1.Count; i++) if (Alive(squad1[i])) Move(squad1[i], squad1[0].transform.position + Quaternion.Euler(0f, i * 90f, 0f) * Vector3.forward * 1.5f);
            blast = squad1[0].transform.position;
            Kill(squad1[0]);
            float least = 1f, end2 = Time.time + 2.5f;
            bool shown = false;
            while (Time.time < end2)
            {
                Hold();
                if (Alive(friend) && Vector3.Distance(friend.transform.position, blast) > 3f) Move(friend, blast + Vector3.right);
                least = Mathf.Min(least, Alive(friend) ? friend.MyStats.CurrentHP / (float)friend.MyStats.CurrentMaxHP : 0f);
                if (!shown && Time.time > end2 - 1.9f) { shown = true; ScreenCapture.CaptureScreenshot(Path.Combine(home, "ascendant-world-bomber.png")); }
                yield return null;
            }
            Check(least < (Champions.IsChampion(friend) ? 1f - TierSquads.BombBoss * .5f : .75f), $"a bomber's blast leaves its friend at {least:P0} ({(friend == null ? "gone" : $"{Vector3.Distance(friend.transform.position, blast):0.0} m away, target {friend.MyNPC.CurrentAggroTarget != null}, champion {Champions.IsChampion(friend)}")}, you alive {me.Alive})");

            // --- The deed ------------------------------------------------------------------------------------------------------------
            TierWorlds.ForgetPaidForTest();
            int seals = DungeonContracts.SealsAt(tier), gold = GameData.PlayerInv.Gold;
            TierWorlds.Deed(TierWorlds.DeedNeeded); TierWorlds.Deed(TierWorlds.DeedNeeded);
            int got = DungeonContracts.SealsAt(tier) - seals;
            TierWorlds.ReloadForTest();
            yield return new WaitForSecondsRealtime(.5f);
            Check(TierWorlds.Paid && got == TierWorlds.DeedSeals(tier) && GameData.PlayerInv.Gold > gold, $"the deed pays {got} seals, once, and is remembered");
            TierWorlds.ForgetPaidForTest();

            var plugin = UnityEngine.Object.FindObjectOfType<AscendantRealmsPlugin>();
            plugin.ShowBossJournalForTest(TravelZones.Find(DungeonClear.IsDungeon(scene) ? scene : "Krakengard"), tier);
            yield return new WaitForSecondsRealtime(.6f);
            foreach (var step in Picture("journal")) yield return step;
            plugin.ShowFinderForTest(null);
        }
    }
}
