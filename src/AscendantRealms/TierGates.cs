using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;

namespace AscendantRealms
{
    // Other ways through a dungeon on every Heroic Tier: narrow passages on the way to its bosses are closed. Where another way
    // leads around, the passage has collapsed and stays shut. Where none does, gatekeepers hold it, and they are always among
    // the enemies that can still be reached with every passage closed, so no dungeon can lock itself.
    internal static class TierGates
    {
        internal const float Widest = 14f, Narrowest = 1.2f, FromStart = 28f, FromBoss = 14f, BetweenGates = 32f, KeeperHealth = 1.8f, Settling = .4f;
        internal const int EnoughLeft = 5;

        internal sealed class Gate
        {
            internal Vector3 At, Along;
            internal float Width;
            internal GameObject Body;
            internal readonly List<Character> Keepers = new List<Character>();
            internal int Needed;
            internal bool Collapsed, Open;
            internal int Behind;
        }

        private static readonly List<Gate> Gates = new List<Gate>();
        internal static IReadOnlyList<Gate> All => Gates;
        private static readonly Dictionary<Character, string> Names = new Dictionary<Character, string>();
        private static List<(Vector3 At, Vector3 Along, float Width)> choices;
        private static Gate trying;
        private static HashSet<SpawnPoint> before;
        private static Vector3 start;
        private static float began = -1f, nextAt, shownAt, checkAt;
        private static int phase, lost, tried;
        private static System.Random random;
        internal static bool Settled => phase == 3;
        internal static Vector3 Start => start;
        internal static string Report { get; private set; } = "";

        internal static void Forget()
        {
            foreach (var gate in Gates) if (gate.Body != null) UnityEngine.Object.Destroy(gate.Body);
            if (trying?.Body != null) UnityEngine.Object.Destroy(trying.Body);
            Gates.Clear(); Names.Clear();
            trying = null; choices = null; before = null; phase = 0; began = -1f; lost = 0; tried = 0; Report = "";
        }

        internal static void Tick(Character me, int tier)
        {
            var place = SceneManager.GetActiveScene();
            var world = TierWorlds.At(tier);
            if (began < 0f) { began = Time.time; nextAt = Time.time + 1.2f; }
            if (Time.time < nextAt) return;
            if (phase == 0)
            {
                phase = 3;
                if (world.Gates < 1 || !DungeonClear.IsDungeon(place.name) || !TierLayout.Ground(me.transform.position, out start, 5f)) return;
                random = new System.Random(unchecked(DungeonContracts.StableHash(place.name) * 13 + tier * 104729));
                choices = Passages(place);
                Report = $"{choices.Count} narrow places";
                phase = 1;
                return;
            }
            if (phase == 1)
            {
                // Closing one at a time, and looking at what can still be reached.
                if (Gates.Count >= world.Gates || choices.Count == 0 || tried >= 16) { choices = null; before = null; phase = 3; return; }
                tried++;
                var next = choices[0];
                choices.RemoveAt(0);
                before = Reached(place);
                trying = new Gate { At = next.At, Along = next.Along, Width = next.Width };
                trying.Body = Close(trying);
                nextAt = Time.time + Settling;
                phase = 2;
                return;
            }
            if (phase == 2)
            {
                phase = 1;
                var gate = trying;
                trying = null;
                var after = Reached(place);
                gate.Behind = before.Count(spawn => !after.Contains(spawn));
                gate.Collapsed = gate.Behind == 0;
                // The first is barred if the place allows it, then every other one.
                bool wanted = after.Count > 0 && (tried > 8 || gate.Collapsed == (Gates.Count % 2 == 1)) && (gate.Collapsed ? Longer(place, gate) : Hire(gate, after, world.Keepers));
                if (!wanted) { UnityEngine.Object.Destroy(gate.Body); nextAt = Time.time + Settling; return; }
                Dress(gate, TierWorlds.LightOf(tier));
                Gates.Add(gate);
                choices.RemoveAll(other => Vector3.Distance(other.At, gate.At) < BetweenGates);
                Report += $"; {(gate.Collapsed ? "collapsed" : $"{gate.Behind} places behind {gate.Needed} keepers")} {gate.Width:0} m wide";
                return;
            }
            Watch(me, tier);
        }

        // --- Finding passages ---------------------------------------------------------------------------------------------------

        private static bool Path(Vector3 from, Vector3 to, out NavMeshPath path)
        {
            path = new NavMeshPath();
            return NavMesh.CalculatePath(from, to, NavMesh.AllAreas, path) && path.status == NavMeshPathStatus.PathComplete;
        }

        internal static float Length(NavMeshPath path)
        {
            float length = 0f;
            for (int i = 1; i < path.corners.Length; i++) length += Vector3.Distance(path.corners[i - 1], path.corners[i]);
            return length;
        }

        private static IEnumerable<SpawnPoint> Spawns(Scene place) => SpawnPointManager.SpawnPointsInScene.Where(spawn => spawn != null && spawn.gameObject.scene == place && spawn.canSpawn);
        private static bool Boss(SpawnPoint spawn, string zone) => spawn.CommonSpawns?.Count > 0 && spawn.CommonSpawns[0] != null && DungeonClear.Boss(spawn.CommonSpawns[0].GetComponent<NPC>(), zone);

        internal static HashSet<SpawnPoint> Reached(Scene place) => new HashSet<SpawnPoint>(Spawns(place)
            .Where(spawn => TierLayout.Ground(spawn.transform.position, out var at) && Path(start, at, out _)));

        private static List<(Vector3, Vector3, float)> Passages(Scene place)
        {
            var spawns = Spawns(place).ToArray();
            var bosses = spawns.Where(spawn => Boss(spawn, place.name)).Select(spawn => spawn.transform.position).ToArray();
            var ends = bosses.Concat(spawns.OrderByDescending(spawn => Vector3.Distance(spawn.transform.position, start)).Take(4).Select(spawn => spawn.transform.position)).ToArray();
            var exits = UnityEngine.Object.FindObjectsOfType<Zoneline>().Select(exit => exit.transform.position).ToArray();
            var found = new List<(Vector3 At, Vector3 Along, float Width)>();
            foreach (var end in ends)
            {
                if (!TierLayout.Ground(end, out var goal) || !Path(start, goal, out var path)) continue;
                float walked = 0f, whole = Length(path);
                for (int i = 1; i < path.corners.Length; i++)
                {
                    var step = path.corners[i] - path.corners[i - 1];
                    var along = Vector3.ProjectOnPlane(step, Vector3.up).normalized;
                    for (float at = 1f; at < step.magnitude && along != Vector3.zero; at += 3f)
                    {
                        if (walked + at < FromStart || whole - walked - at < FromBoss || !TierLayout.Ground(path.corners[i - 1] + step.normalized * at, out var spot, 2f)) continue;
                        if (found.Any(other => Vector3.Distance(other.At, spot) < 6f)) continue;
                        if (!Across(spot, along, out var middle, out var straight, out float width)) continue;
                        if (spawns.Any(spawn => Vector3.Distance(spawn.transform.position, middle) < 7f) || exits.Any(exit => Vector3.Distance(exit, middle) < 14f)
                            || bosses.Any(boss => Vector3.Distance(boss, middle) < FromBoss)) continue;
                        found.Add((middle, straight, width));
                    }
                    walked += step.magnitude;
                }
            }
            // Narrow doors first, but every tier its own.
            return found.OrderBy(entry => entry.Width * .5f + random.Next(12)).ToList();
        }

        // The narrowest line across the passage near a spot, turning a little each way.
        private static bool Across(Vector3 spot, Vector3 along, out Vector3 middle, out Vector3 straight, out float width)
        {
            middle = spot; straight = along; width = float.MaxValue;
            foreach (float turn in new[] { 0f, 20f, -20f, 40f, -40f })
            {
                var way = Quaternion.Euler(0f, turn, 0f) * along;
                var side = Vector3.Cross(Vector3.up, way);
                if (!NavMesh.Raycast(spot, spot + side * Widest, out var right, NavMesh.AllAreas) || !NavMesh.Raycast(spot, spot - side * Widest, out var left, NavMesh.AllAreas)) continue;
                float wide = Vector3.Distance(right.position, left.position);
                if (wide >= width || Mathf.Abs(right.position.y - left.position.y) > 1.5f) continue;
                width = wide; middle = (right.position + left.position) / 2f; straight = way;
            }
            return width >= Narrowest && width <= Widest;
        }

        // A detour has to be worth noticing: some way to a boss got longer.
        private static bool Longer(Scene place, Gate gate) => Spawns(place).Where(spawn => Boss(spawn, place.name)).Any(boss =>
            TierLayout.Ground(boss.transform.position, out var at) && Path(start, at, out var path) && Length(path) > Vector3.Distance(start, gate.At) && !Near(path, gate.At));
        private static bool Near(NavMeshPath path, Vector3 at) => path.corners.Any(corner => Vector3.Distance(corner, at) < 2f);

        // --- Keepers ------------------------------------------------------------------------------------------------------------

        private static bool Hire(Gate gate, HashSet<SpawnPoint> open, int count)
        {
            string zone = SceneManager.GetActiveScene().name;
            var able = open.Where(spawn => spawn.SpawnedNPC != null && spawn.SpawnedNPC.GetComponent<Character>() is Character one && one.Alive && one.MyStats != null && one.MyStats.CurrentMaxHP > 0
                && !Names.ContainsKey(one) && !TierLayout.Extra(spawn) && Champions.Refusal(spawn.SpawnedNPC, one, zone) == null).ToArray();
            // Too little left on this side: the dungeon would be over before it began.
            if (able.Length < EnoughLeft + count) return false;
            var distant = able.Select(spawn => (Spawn: spawn, Away: TierLayout.Ground(spawn.transform.position, out var at) && Path(start, at, out var path) ? Length(path) : 0f))
                .Where(entry => entry.Away > 20f && Vector3.Distance(entry.Spawn.transform.position, gate.At) > 12f).OrderByDescending(entry => entry.Away).ToList();
            if (distant.Count < count) return false;
            var pool = distant.Take(Math.Max(count, distant.Count * 2 / 3)).ToList();
            while (gate.Keepers.Count < count && pool.Count > 0)
            {
                var pick = pool[random.Next(pool.Count)];
                pool.Remove(pick);
                // Two of them never stand together, if it can be helped.
                if (pool.Count > count && gate.Keepers.Any(other => Vector3.Distance(other.transform.position, pick.Spawn.transform.position) < 25f)) continue;
                gate.Keepers.Add(pick.Spawn.SpawnedNPC.GetComponent<Character>());
            }
            foreach (var keeper in gate.Keepers)
            {
                Champions.ScaleHealth(keeper.MyStats, KeeperHealth);
                Names[keeper] = DungeonClear.BossName(keeper.MyNPC);
            }
            gate.Needed = gate.Keepers.Count;
            return gate.Needed > 0;
        }

        internal static bool Keeps(Character one) => !(one is null) && Names.ContainsKey(one);
        private static bool Holds(Character keeper) => keeper != null && keeper.Alive;

        private static void Watch(Character me, int tier)
        {
            nextAt = Time.time + .25f;
            if (Gates.Count == 0) return;
            bool free = CoopInvites.Running || DungeonRuns.Going;
            foreach (var gate in Gates.Where(gate => !gate.Open))
            {
                if (!free && (gate.Collapsed || gate.Keepers.Any(Holds))) continue;
                Unlock(gate, tier, !free);
            }
            if (Time.time >= shownAt)
            {
                shownAt = Time.time + 1.2f;
                var tint = TierWorlds.LightOf(tier);
                foreach (var keeper in Gates.Where(gate => !gate.Open).SelectMany(gate => gate.Keepers).Where(Holds))
                {
                    if (Vector3.Distance(keeper.transform.position, me.transform.position) > 60f) continue;
                    var plate = keeper.MyNPC != null ? keeper.MyNPC.NamePlateTxt : null;
                    if (plate != null && plate.text.IndexOf('\n') < 0) plate.text = $"{plate.text}\n<size=75%><color=#{ColorUtility.ToHtmlStringRGB(Color.Lerp(tint, Color.white, .25f))}>Gatekeeper</color></size>";
                    KeystoneVisuals.Ring(keeper.transform.position + Vector3.up * .1f, 1.7f, tint);
                    KeystoneVisuals.Bolt(keeper.transform.position + Vector3.up * 2.6f, keeper.transform.position + Vector3.up * 8f, tint, .14f);
                }
            }
            if (Time.time < checkAt || GameData.InCombat || !me.Alive) return;
            checkAt = Time.time + 3f;
            // Whoever ends up on the wrong side (a fall, a teleport) is let out.
            if (!TierLayout.Ground(me.transform.position, out var spot, 3f)) return;
            var closed = Gates.Where(gate => !gate.Open).ToArray();
            bool fine = closed.Length == 0 || closed.SelectMany(gate => gate.Keepers).Where(Holds).Any(keeper => TierLayout.Ground(keeper.transform.position, out var at) && Path(spot, at, out _))
                || closed.All(gate => gate.Collapsed) && Path(spot, start, out _);
            lost = fine ? 0 : lost + 1;
            if (lost < 4) return;
            lost = 0;
            foreach (var gate in closed) Unlock(gate, tier, false);
            UpdateSocialLog.LogAdd("The passages give way and let you through.", "yellow");
        }

        private static void Unlock(Gate gate, int tier, bool earned)
        {
            gate.Open = true;
            if (gate.Body != null) UnityEngine.Object.Destroy(gate.Body);
            if (!earned) return;
            KeystoneVisuals.GroundPulse(gate.At, TierWorlds.LightOf(tier), 5f, KeystoneParticles.Motion.Impact);
            TierBossMechanics.Announce("A barred passage opens", TierWorlds.LightOf(tier));
            UpdateSocialLog.LogAdd($"The gatekeeper has fallen, and a passage opens {TierWorlds.Way(gate.At)}.", "yellow");
            TierWorlds.Deed(3);
        }

        internal static string Status()
        {
            var closed = Gates.Where(gate => !gate.Open).ToArray();
            var barred = closed.Where(gate => !gate.Collapsed).ToArray();
            var me = GameData.PlayerStats?.Myself;
            if (me == null || closed.Length == 0) return null;
            if (barred.Length == 0) return closed.Length == 1 ? "A passage has collapsed: find another way" : $"{closed.Length} passages have collapsed: find another way";
            var near = barred.SelectMany(gate => gate.Keepers).Where(Holds).OrderBy(keeper => Vector3.Distance(keeper.transform.position, me.transform.position)).FirstOrDefault();
            int left = barred.Sum(gate => gate.Keepers.Count(Holds));
            return near == null ? null : $"{(left == 1 ? "Gatekeeper" : $"{left} gatekeepers")}: {TierWorlds.Way(near.transform.position)}";
        }

        // --- What closes them ---------------------------------------------------------------------------------------------------

        private static Material stone, veil;

        private static GameObject Close(Gate gate)
        {
            var body = new GameObject("Ascendant closed passage");
            body.transform.SetPositionAndRotation(gate.At, Quaternion.LookRotation(gate.Along));
            // Enemies walk a little away from the walls, so the real passage is wider than their part of it.
            float Side(Vector3 way) => Physics.Raycast(gate.At + Vector3.up * 1.2f, way, out var wall, gate.Width / 2f + 3f, 1, QueryTriggerInteraction.Ignore) ? wall.distance + .3f : gate.Width / 2f + 1.2f;
            float right = Side(body.transform.right), left = Side(-body.transform.right);
            gate.Width = right + left;
            body.transform.position += body.transform.right * (right - left) / 2f;
            var shut = body.AddComponent<BoxCollider>();
            shut.center = Vector3.up * 3.5f;
            shut.size = new Vector3(gate.Width, 9f, 1.2f);
            var hole = body.AddComponent<NavMeshObstacle>();
            hole.shape = NavMeshObstacleShape.Box;
            hole.center = Vector3.up * .5f;
            hole.size = new Vector3(gate.Width + 1f, 4f, 1.2f);
            hole.carveOnlyStationary = false;
            hole.carving = true;
            return body;
        }

        private static void Dress(Gate gate, Color tint)
        {
            var body = gate.Body.transform;
            float high = Physics.Raycast(gate.At + Vector3.up, Vector3.up, out var roof, 7f, 1, QueryTriggerInteraction.Ignore) ? roof.distance + 1f : 5f;
            void Block(Vector3 at, Vector3 size, Quaternion turn, Material material, Color color)
            {
                var part = GameObject.CreatePrimitive(PrimitiveType.Cube);
                UnityEngine.Object.Destroy(part.GetComponent<Collider>());
                part.transform.SetParent(body, false);
                part.transform.localPosition = at; part.transform.localRotation = turn; part.transform.localScale = size;
                var renderer = part.GetComponent<Renderer>();
                renderer.sharedMaterial = material;
                var block = new MaterialPropertyBlock();
                block.SetColor("_Color", color);
                renderer.SetPropertyBlock(block);
            }
            if (stone == null) stone = new Material(Shader.Find("Standard") ?? Shader.Find("Diffuse")) { hideFlags = HideFlags.HideAndDontSave };
            if (veil == null) veil = new Material(Shader.Find("Sprites/Default")) { hideFlags = HideFlags.HideAndDontSave };
            float half = gate.Width / 2f;
            if (gate.Collapsed)
            {
                // A heap of broken stone, higher in the middle rows, up to the roof.
                var look = new System.Random((int)(gate.At.x * 10f) + (int)(gate.At.z * 10f));
                float R(float low, float top) => low + (float)look.NextDouble() * (top - low);
                for (float x = -half; x <= half; x += 1.05f)
                    for (float y = .3f; y < high; y += 1.1f)
                    {
                        float shade = R(.24f, .4f);
                        Block(new Vector3(x + R(-.3f, .3f), y, R(-.45f, .45f)), new Vector3(R(1.2f, 1.9f), R(1.1f, 1.6f), R(1f, 1.7f)), Quaternion.Euler(R(-28f, 28f), R(0f, 90f), R(-28f, 28f)),
                            stone, new Color(shade, shade * .95f, shade * .88f));
                    }
                return;
            }
            // Two pillars and a veil of the host's colour.
            foreach (float x in new[] { -half + .35f, half - .35f }) Block(new Vector3(x, high / 2f, 0f), new Vector3(.7f, high, .9f), Quaternion.identity, stone, new Color(.22f, .21f, .24f));
            Block(new Vector3(0f, high - .3f, 0f), new Vector3(gate.Width, .6f, .9f), Quaternion.identity, stone, new Color(.22f, .21f, .24f));
            for (int i = 0; i < 3; i++) Block(new Vector3(0f, high / 2f, (i - 1) * .22f), new Vector3(gate.Width - .7f, high, .03f), Quaternion.identity, veil, new Color(tint.r, tint.g, tint.b, .3f));
        }
    }
}
