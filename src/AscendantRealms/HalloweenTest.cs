using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;

namespace AscendantRealms
{
    // halloween=1 in the live test, started in Stowaway: the crypt opens without a key and leads through to the tomb.
    internal static class HalloweenTest
    {
        internal static IEnumerable<object> Steps(string home, Action<string> log, Action<bool, string> Check)
        {
            var scene = SceneManager.GetActiveScene();
            var player = GameData.PlayerControl.transform;
            var caster = GameData.PlayerStats.Myself;
            caster.Invulnerable = true;
            var door = HalloweenEvent.Crypt(scene);
            var portal = HalloweenEvent.Portal(scene);
            Check(door != null && portal != null && door.RequiredKey == null, "the crypt needs no key");
            if (door == null || portal == null) yield break;
            int lit = portal.transform.parent.Cast<Transform>().Count(one => one.name.StartsWith("pumpkin", StringComparison.Ordinal) && one.gameObject.activeInHierarchy);
            Check(lit >= 10, $"{lit} pumpkins are lit");

            var outside = new Vector3(591f, 39.8f, 662f);
            var from = TravelZones.Find(HalloweenEvent.Home).Entrance;
            var route = new NavMeshPath();
            bool ground = NavMesh.SamplePosition(from, out var start, 15f, -1) & NavMesh.SamplePosition(outside, out var end, 15f, -1);
            if (ground) NavMesh.CalculatePath(start.position, end.position, -1, route);
            log($"  on foot from the arrival point to the crypt: {route.status}, ends {(route.corners.Length > 0 ? Vector3.Distance(route.corners.Last(), outside) : -1f):0.0} m short, {string.Join(" ", route.corners.Where((_, i) => i % 8 == 0).Select(at => at.ToString("0")))}");
            // One search gives up on a way this long; it is checked in two legs below.

            var stops = new (string Name, Vector3 At)[] { ("arrival", from), ("village", new Vector3(596, 72, 436)), ("gate outside", new Vector3(672, 29.5f, 420)), ("gate inside", new Vector3(684, 29.5f, 432)), ("pumpkin road", new Vector3(719, 24, 474)), ("graveyard", outside), ("lookout", new Vector3(535, 65, 640)) };
            for (int i = 0; i < stops.Length; i++)
                for (int j = i + 1; j < stops.Length; j++)
                {
                    var leg = new NavMeshPath();
                    if (NavMesh.SamplePosition(stops[i].At, out var a, 10f, -1) && NavMesh.SamplePosition(stops[j].At, out var b, 10f, -1)) NavMesh.CalculatePath(a.position, b.position, -1, leg);
                    log($"  {stops[i].Name} to {stops[j].Name}: {leg.status}");
                    if (stops[i].Name == "arrival" && stops[j].Name == "village" || stops[i].Name == "village" && stops[j].Name == "graveyard") Check(leg.status == NavMeshPathStatus.PathComplete, $"on foot from the {stops[i].Name} to the {stops[j].Name}");
                }
            Keys(log);

            void Put(Vector3 at, Vector3 look)
            {
                var controller = player.GetComponent<CharacterController>();
                if (controller != null) controller.enabled = false;
                player.SetPositionAndRotation(at, Quaternion.LookRotation(Vector3.ProjectOnPlane(look - at, Vector3.up)));
                if (controller != null) controller.enabled = true;
                Physics.SyncTransforms();
            }
            Put(outside + .3f * Vector3.up, portal.transform.position);
            yield return new WaitForSecondsRealtime(1.5f);
            ScreenCapture.CaptureScreenshot(Path.Combine(home, "ascendant-crypt-closed.png"));
            yield return new WaitForSecondsRealtime(.6f);
            door.OpenOrShut();
            yield return new WaitForSecondsRealtime(3f);
            ScreenCapture.CaptureScreenshot(Path.Combine(home, "ascendant-crypt-open.png"));
            yield return new WaitForSecondsRealtime(.6f);
            var leaf = door.GetComponent<Collider>();
            Check(leaf == null || !leaf.enabled || !door.isClosed, "its door opens");

            foreach (var (destination, at) in new[] { (HalloweenEvent.Dungeon, Vector3.zero), ("ShiveringTomb", Vector3.zero) })
            {
                var exit = UnityEngine.Object.FindObjectsOfType<Zoneline>().FirstOrDefault(one => one.DestinationZone == destination);
                Check(exit != null, $"there is a way on to {destination}");
                if (exit == null) yield break;
                Put(exit.transform.position, exit.transform.position + Vector3.forward);
                float until = Time.realtimeSinceStartup + 45f;
                while (Time.realtimeSinceStartup < until && (GameData.Zoning || SceneManager.GetActiveScene().name != destination)) yield return null;
                yield return new WaitForSecondsRealtime(4f);
                Check(SceneManager.GetActiveScene().name == destination && !GameData.Zoning, $"walking in leads to {destination}");
                if (SceneManager.GetActiveScene().name != destination) yield break;
                caster.Invulnerable = true;
                ScreenCapture.CaptureScreenshot(Path.Combine(home, $"ascendant-{destination}.png"));
                yield return new WaitForSecondsRealtime(.6f);
                var foes = UnityEngine.Object.FindObjectsOfType<NPC>().Where(npc => DungeonClear.Combatant(npc)).ToArray();
                Check(foes.Length > 0, $"{foes.Length} enemies are there");
                Keys(log);
            }
        }

        // Where each key a door of this zone asks for comes from: anything in the zone or in the quests that names it.
        private static void Keys(Action<string> log)
        {
            {
                var loot = UnityEngine.Object.FindObjectsOfType<LootTable>(true).Concat(SpawnPointManager.SpawnPointsInScene.Where(one => one != null)
                    .SelectMany(one => (one.CommonSpawns ?? new List<GameObject>()).Concat(one.RareSpawns ?? new List<GameObject>())).Where(one => one != null).Select(one => one.GetComponent<LootTable>())).Where(one => one != null).Distinct().ToArray();
                foreach (var locked in UnityEngine.Object.FindObjectsOfType<Door>(true).Where(one => one.RequiredKey != null).GroupBy(one => one.RequiredKey))
                {
                    var key = locked.Key;
                    var holders = loot.Where(one => new[] { one.GuaranteeOneDrop, one.CommonDrop, one.UncommonDrop, one.RareDrop, one.LegendaryDrop }.Any(list => list != null && list.Contains(key))).Select(one => one.name).Distinct().ToArray();
                    log($"  {key.ItemName} (door at {locked.First().transform.position:0}): dropped by {(holders.Length == 0 ? "nobody here" : string.Join(", ", holders))}");
                    foreach (var table in Resources.FindObjectsOfTypeAll<LootTable>())
                        foreach (var field in HarmonyLib.AccessTools.GetDeclaredFields(typeof(LootTable)).Where(field => field.FieldType == typeof(List<Item>)))
                            if (field.GetValue(table) is List<Item> items && items.Contains(key)) log($"      drops from {table.name} ({field.Name}) active={table.gameObject.activeInHierarchy} at {table.transform.position:0}");
                    foreach (var script in UnityEngine.Object.FindObjectsOfType<MonoBehaviour>(true).Where(one => one != null && !(one is Door) && !(one is LootTable) && one.GetType().Assembly == typeof(Door).Assembly))
                        foreach (var field in HarmonyLib.AccessTools.GetDeclaredFields(script.GetType()).Where(field => !field.IsStatic))
                            if (field.GetValue(script) is object held && (ReferenceEquals(held, key) || held is List<Item> list && list.Contains(key) || held is Item[] many && many.Contains(key)))
                                log($"      {script.name} [{script.GetType().Name}.{field.Name}] active={script.gameObject.activeInHierarchy} at {script.transform.position:0}");
                    foreach (var asset in Resources.FindObjectsOfTypeAll<ScriptableObject>().Where(one => one != null && one.GetType().Assembly == typeof(Door).Assembly && !(one is Item)))
                        foreach (var field in HarmonyLib.AccessTools.GetDeclaredFields(asset.GetType()).Where(field => !field.IsStatic))
                            if (field.GetValue(asset) is object held && (ReferenceEquals(held, key) || held is List<Item> list && list.Contains(key) || held is Item[] many && many.Contains(key)))
                                log($"      {asset.name} [{asset.GetType().Name}.{field.Name}]");
                }
            }
        }
    }
}
