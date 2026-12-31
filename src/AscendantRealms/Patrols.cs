using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;

namespace AscendantRealms
{
    // Patrols: outdoors, on every tier, a few groups of three to five walk long rounds through the zone. They come on top of the
    // enemies that live there and are of their kinds. A leader with a name of its own goes first: a champion, more likely to carry
    // gear. In a group of four or more the last one trails behind, and can be caught without the rest. They are squads of the
    // layout (TierLayout), so they respawn, fight together and have the same jobs as those. As with all squads, not in co-op:
    // the others would not see the same enemies.
    internal static class Patrols
    {
        internal const int Fewest = 2, Most = 5, PerPatrol = 25, Stops = 4;
        internal const float Shortest = 45f, Longest = 150f, StartClear = 60f, ExitClear = 32f, PeopleClear = 30f, FoeClear = 14f, BossClear = 25f, CampClear = 40f,
            Trail = 20f, RestMost = 40f, Respawn = 28800f, LeaderGear = .5f, Notice = 60f;
        private const int Ways = 90;
        internal static bool Paused;

        private static readonly string[] Names = { "Varga", "Skarn", "Oldra", "Brakk", "Thessa", "Morrow", "Ulgar", "Nettle", "Corvane", "Hask", "Ysmere", "Drovik", "Tarn", "Ruska", "Fenwick", "Ashka" };
        private static readonly string[] Titles = { "the Restless", "Far-Walker", "the Tracker", "Longstride", "the Watchful", "Dustfoot", "the Relentless", "Nightstep" };

        private sealed class Told { internal TierLayout.Squad Squad; internal bool Promoted, Announced; internal float Since; }
        private static readonly Dictionary<Character, Told> leaders = new Dictionary<Character, Told>();
        private static float tickAt;

        // The leader's own name, for its name plate and the log.
        internal static string NameOf(Character one) => !(one is null) && leaders.TryGetValue(one, out var told) ? told.Squad.Name : null;
        internal static bool Leads(Character one) => !(one is null) && leaders.ContainsKey(one);
        internal static IEnumerable<TierLayout.Squad> All => TierLayout.Squads.Where(squad => squad.Patrol);
        internal static int SizeAt(int tier, int level, int pick) => tier > 0 ? 4 + pick % 2 : level < 12 ? 3 : 3 + pick % 2;

        // --- Their rounds -------------------------------------------------------------------------------------------------------

        // Called while the zone is arranged, before its first enemy appears.
        internal static string Plan(Scene place, int tier, List<SpawnPoint> all, List<SpawnPoint> free, System.Random random)
        {
            if (Paused || !DungeonClear.IsOutdoor(place.name) || free.Count < 12) return "";
            var exits = UnityEngine.Object.FindObjectsOfType<Zoneline>().SelectMany(exit => exit.GetComponentsInChildren<Collider>()).ToArray();
            var entrance = TravelZones.Find(place.name)?.Entrance;
            // Villagers and guards, whether they stand there already or are about to.
            var people = all.Where(spawn => TierLayout.Kind(spawn) is NPC npc && !DungeonClear.Combatant(npc)).Select(spawn => spawn.transform.position)
                .Concat(UnityEngine.Object.FindObjectsOfType<NPC>().Where(npc => npc.gameObject.scene == place && !npc.SimPlayer && !npc.MiningNode && !npc.TreasureChest && npc.GetComponent<MiningNode>() == null && !DungeonClear.Combatant(npc))
                    .Select(npc => npc.transform.position)).ToArray();
            var great = all.Where(spawn => TierLayout.Kind(spawn) is NPC npc && DungeonClear.Boss(npc, place.name)).Select(spawn => spawn.transform.position).ToArray();
            var camp = EnemyCamps.Site;
            bool Near(Vector3[] places, Vector3 at, float reach) { foreach (var one in places) if ((one - at).sqrMagnitude < reach * reach) return true; return false; }
            bool Open(Vector3 at, float exitClear) => !Near(people, at, PeopleClear) && !Near(great, at, BossClear) && (camp == Vector3.zero || Vector3.Distance(camp, at) > CampClear)
                && (entrance == null || Vector3.Distance(entrance.Value, at) > exitClear) && exits.All(exit => exit.bounds.SqrDistance(at) > exitClear * exitClear);
            int wanted = Mathf.Clamp(Mathf.RoundToInt(free.Count / (float)PerPatrol), Fewest, Most), ways = Ways, made = 0;
            var stops = free.Select(spawn => TierLayout.Ground(spawn.transform.position, out var ground) ? ground : (Vector3?)null).Where(at => at != null).Select(at => at.Value).Where(at => Open(at, ExitClear)).ToList();
            var path = new NavMeshPath();
            int Level(SpawnPoint spawn) => TierLayout.Kind(spawn).GetComponent<Stats>().Level + spawn.levelMod;
            // The strongest of a zone keep to their corner of it.
            int usual = free.Select(Level).OrderBy(level => level).ElementAt(free.Count / 2);
            var names = Names.OrderBy(_ => random.Next()).ToArray();
            foreach (var seed in free.OrderBy(_ => random.Next()).ToArray())
            {
                if (made >= wanted || ways <= 0) break;
                if (Level(seed) > usual + 4 || !TierLayout.Ground(seed.transform.position, out var start) || !Open(start, StartClear) || All.Any(other => Vector3.Distance(other.Centre, start) < 70f)) continue;
                var foes = all.Where(spawn => TierLayout.Kind(spawn) is NPC npc && DungeonClear.Combatant(npc) && !TierLayout.Friends(seed, spawn)).Select(spawn => spawn.transform.position).ToArray();
                if (Near(foes, start, FoeClear)) continue;
                var round = new List<Vector3> { start };
                // Always on to somewhere new, as far as the zone lets them.
                while (round.Count < Stops && ways > 0)
                {
                    var from = round[round.Count - 1];
                    Vector3? next = null;
                    foreach (var at in stops.Where(at => Vector3.Distance(at, from) > Shortest && Vector3.Distance(at, from) < Longest && round.All(old => Vector3.Distance(old, at) > Shortest)).OrderBy(_ => random.Next()).Take(5).ToArray())
                    {
                        if (--ways < 0) break;
                        if (!NavMesh.CalculatePath(from, at, NavMesh.AllAreas, path) || path.status != NavMeshPathStatus.PathComplete || !Clear(path.corners, spot => Open(spot, ExitClear) && !Near(foes, spot, FoeClear))) continue;
                        next = at;
                        break;
                    }
                    if (next == null) break;
                    round.Add(next.Value);
                }
                if (round.Count < 2) continue;
                var squad = new TierLayout.Squad { Centre = start, Moving = true, Patrol = true, Name = names[made] + " " + Titles[random.Next(Titles.Length)] };
                // There and back again.
                squad.Round = round.Concat(Enumerable.Reverse(round).Skip(1).Take(round.Count - 2)).ToList();
                TierLayout.Enlist(squad, seed, SizeAt(tier, Level(seed), random.Next(2)), tier);
                made++;
            }
            return $", {made} of {wanted} patrols ({Ways - Math.Max(0, ways)} ways tried)";
        }

        // Every ten meters or so of the way.
        private static bool Clear(Vector3[] corners, Func<Vector3, bool> open)
        {
            float length = 0f;
            for (int i = 1; i < corners.Length; i++)
            {
                float part = Vector3.Distance(corners[i - 1], corners[i]);
                if ((length += part) > Longest * 2f) return false;
                for (float at = 0f; at < part; at += 10f) if (!open(Vector3.Lerp(corners[i - 1], corners[i], at / part))) return false;
            }
            return true;
        }

        // --- Their leaders ------------------------------------------------------------------------------------------------------

        // Told as an enemy of a squad appears.
        internal static void Appeared(Character one, TierLayout.Slot slot)
        {
            if (one != null && slot.Squad?.Patrol == true && slot.Squad.Slots[0] == slot) leaders[one] = new Told { Squad = slot.Squad, Since = Time.time };
        }

        internal static void Tick(Character me)
        {
            if (leaders.Count == 0 || Time.time < tickAt) return;
            tickAt = Time.time + .5f;
            foreach (var pair in leaders.ToArray())
            {
                var one = pair.Key;
                var told = pair.Value;
                if (one == null || !TierLayout.Squads.Contains(told.Squad)) { leaders.Remove(one); continue; }
                // A fallen one keeps its name until its body is gone: its loot asks for it.
                if (!one.Alive || one.MyNPC == null || one.MyStats == null || one.MyStats.CurrentMaxHP <= 0) continue;
                if (!told.Promoted)
                {
                    if (one.MyNPC.NamePlate == null || Time.time - told.Since < 1f) continue;
                    told.Promoted = true;
                    if (one.MyStats.Level >= Champions.LowestLevel)
                        Champions.Promote(one, new[] { Champions.Trait.Vampiric, Champions.Trait.Frenzied, Champions.Trait.Warded }[UnityEngine.Random.Range(0, 3)]);
                }
                if (told.Announced || Vector3.Distance(one.transform.position, me.transform.position) > Notice) continue;
                told.Announced = true;
                int others = TierSquads.SquadOf(one).Count(other => other != null && other != one && other.Alive);
                UpdateSocialLog.LogAdd($"A patrol passes {ZoneEvents.Where(one.transform.position, me.transform.position)}: {told.Squad.Name} and {others} more. "
                    + (told.Squad.Slots.Count >= 4 ? "The last of them trails behind. " : "") + "Ambush them, or let them pass.", "yellow");
            }
        }
    }
}
