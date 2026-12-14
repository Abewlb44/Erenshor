#if PALADIN_FIXTURE
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private IEnumerable<object> PrepareLocalWellTravel(Stats player)
        {
            RequirePaladinTest(FusionTestSession.IsTestInstall && SceneManager.GetActiveScene().name == "Silkengrass",
                "The isolated Druid is in Silkengrass Meadowlands");
            var home = NativeWells().OrderBy(well => (well.position - new Vector3(285.73f, 32.58f, 472.67f)).sqrMagnitude).First();
            var other = NativeWells().OrderBy(well => (well.position - new Vector3(666.65f, 38.42f, 185.26f)).sqrMagnitude).First();
            RequirePaladinTest((home.position - other.position).sqrMagnitude > 100f, "Both real Silkengrass wells are available");

            var atlas = HarmonyLib.AccessTools.Field(typeof(AscendantRealmsPlugin), "activeAtlas").GetValue(null);
            var registry = (WellTravel)HarmonyLib.AccessTools.Field(typeof(AscendantRealmsPlugin), "wellTravel").GetValue(atlas);
            StandAtWell(other);
            yield return new WaitForSecondsRealtime(.65f);
            var destination = registry.Nearby;
            StandAtWell(home);
            yield return new WaitForSecondsRealtime(.65f);
            var source = registry.Nearby;
            RequirePaladinTest(source != null && destination != null && (source.Well - home.position).sqrMagnitude < 4f
                && (destination.Well - other.position).sqrMagnitude < 4f
                && registry.Destinations(source).Any(stop => stop.Scene == "Silkengrass" && stop.Well == destination.Well),
                "Both wells are discovered in the test Druid's travel registry");

            var inventory = GameData.PlayerInv;
            inventory.Gold = Math.Max(20, inventory.Gold);
            RequirePaladinTest(registry.CanTravel(player, source, destination, out _) && WellTravel.Fare(source, destination) == 10,
                $"The destination costs 10 gold and the Druid has {inventory.Gold} gold");
            HarmonyLib.AccessTools.Field(typeof(AscendantRealmsPlugin), "travelSource").SetValue(atlas, source);
            yield return new WaitForSecondsRealtime(.5f);
            var window = (Rect)HarmonyLib.AccessTools.Field(typeof(AscendantRealmsPlugin), "travelWindow").GetValue(atlas);
            RequirePaladinTest(window.width > 0 && window.height > 0 && NearRecordedWell(source),
                "Well Travel is open beside the starting well, ready for the player");
        }

        private IEnumerable<object> VerifyWellTravel(Stats player)
        {
            if (Environment.GetEnvironmentVariable("AR_WELL_LOCAL") == "1")
            {
                foreach (var step in VerifyLocalWellTravel()) yield return step;
                yield break;
            }
            string scratch = PaladinFixtureOutput + ".well-probe";
            int originalGold = GameData.PlayerInv.Gold;
            var scenes = Enumerable.Range(0, SceneManager.sceneCountInBuildSettings)
                .Select(index => Path.GetFileNameWithoutExtension(SceneUtility.GetScenePathByBuildIndex(index))).ToArray();
            PaladinLog("SCENES | " + string.Join(", ", scenes));
            var travel = new WellTravel();
            try
            {
                Transform first = NativeWells().FirstOrDefault();
                RequirePaladinTest(first != null, "Found a native well in " + SceneManager.GetActiveScene().name);
                StandAtWell(first);
                travel.Update(player, scratch);
                var home = travel.Nearby;
                RequirePaladinTest(home != null && travel.Visited.Count == 1 && !travel.Destinations(home).Any(),
                    $"Walking to the {home?.Zone} well discovered it and left all unvisited destinations unavailable");
                var binder = GameData.GM.GetComponent<SetBind>();
                binder.OpenBindWindow(first);
                var nativeWindow = HarmonyLib.AccessTools.Field(typeof(SetBind), "BindWindow").GetValue(binder) as GameObject;
                RequirePaladinTest(nativeWindow != null && nativeWindow.activeInHierarchy,
                    "The native well interaction still opens its bind panel");
                yield return new WaitForSecondsRealtime(.45f);
                var atlas = HarmonyLib.AccessTools.Field(typeof(AscendantRealmsPlugin), "activeAtlas").GetValue(null);
                var button = (Rect)HarmonyLib.AccessTools.Field(typeof(AscendantRealmsPlugin), "travelButton").GetValue(atlas);
                RequirePaladinTest(button.width > 0 && button.height > 0, "Well Travel appears beside the native bind panel");
                binder.CloseBindWindow();

                var local = NativeWells().FirstOrDefault(well => (well.position - first.position).sqrMagnitude > 100f);
                if (local != null)
                {
                    StandAtWell(local);
                    yield return new WaitForSecondsRealtime(.35f);
                    travel.Update(player, scratch);
                    var near = travel.Nearby;
                    GameData.PlayerInv.Gold = 100;
                    RequirePaladinTest(near != null && travel.TryTravel(player, near, home, out _) && GameData.PlayerInv.Gold == 90
                        && NearRecordedWell(home), "A second well in the same zone charged exactly 10 gold and moved the player");
                }

                string[] nearbyZones = { "PortAzure", "Azure", "Tutorial", "Stowaway", "StowawaysStep", "Vitheo", "Azynthi", "Willow", "Sunscar", "Cleft" };
                var candidates = nearbyZones.Concat(scenes.Where(scene => scene.IndexOf("Azure", StringComparison.OrdinalIgnoreCase) >= 0
                    || scene.IndexOf("Tutorial", StringComparison.OrdinalIgnoreCase) >= 0 || scene.IndexOf("Willow", StringComparison.OrdinalIgnoreCase) >= 0))
                    .Distinct().Where(scene => scene != home.Scene && Application.CanStreamedLevelBeLoaded(scene));
                Transform second = null;
                foreach (var scene in candidates)
                {
                    PaladinLog("SEARCH | " + scene);
                    GameData.SceneChange.ChangeSceneSafe(scene, new Vector3(0f, 4f, 0f), true, 0f);
                    float deadline = Time.realtimeSinceStartup + 24f;
                    while ((GameData.Zoning || SceneManager.GetActiveScene().name != scene) && Time.realtimeSinceStartup < deadline)
                        yield return null;
                    if (GameData.Zoning || SceneManager.GetActiveScene().name != scene)
                        throw new InvalidOperationException("The native scene transition did not finish in " + scene);
                    yield return new WaitForSecondsRealtime(1.0f);
                    second = NativeWells().FirstOrDefault();
                    if (second != null) break;
                }
                RequirePaladinTest(second != null, "Found a second native well in " + SceneManager.GetActiveScene().name);
                StandAtWell(second);
                player = GameData.PlayerStats;
                travel.Update(player, scratch);
                var current = travel.Nearby;
                RequirePaladinTest(current != null && current.Scene != home.Scene
                    && travel.Destinations(current).Any(stop => stop.Scene == home.Scene),
                    $"The {home.Zone} well is available from the discovered {current?.Zone} well");

                var reloaded = new WellTravel();
                reloaded.Update(player, scratch);
                current = reloaded.Nearby;
                RequirePaladinTest(reloaded.Visited.Any(stop => stop.Scene == home.Scene) && current != null,
                    "Both stops survived reloading the character's discovery data");
                GameData.PlayerInv.Gold = 24;
                RequirePaladinTest(!reloaded.TryTravel(player, current, home, out _) && GameData.PlayerInv.Gold == 24,
                    "The cross-zone trip was refused at 24 gold without a charge");
                GameData.PlayerInv.Gold = 100;
                GameData.InCombat = true;
                RequirePaladinTest(!reloaded.TryTravel(player, current, home, out _) && GameData.PlayerInv.Gold == 100,
                    "The well refused travel in combat without a charge");
                GameData.InCombat = false;
                RequirePaladinTest(reloaded.TryTravel(player, current, home, out var message), "Started real well travel: " + message);
                float until = Time.realtimeSinceStartup + 25f;
                while ((GameData.Zoning || !NearRecordedWell(home)) && Time.realtimeSinceStartup < until) yield return null;
                PaladinLog($"Well arrival: scene {SceneManager.GetActiveScene().name} / {home.Scene}, zoning {GameData.Zoning}, gold {GameData.PlayerInv.Gold}, player {GameData.PlayerStats.Myself.transform.position}, well {home.Well}, landing {home.Landing}");
                RequirePaladinTest(!GameData.Zoning && NearRecordedWell(home) && GameData.PlayerInv.Gold == 75,
                    $"Arrived beside the {home.Zone} well and paid exactly 25 gold");
            }
            finally
            {
                if (GameData.PlayerInv != null) GameData.PlayerInv.Gold = originalGold;
                foreach (string suffix in new[] { "", ".lock", ".pending" }) File.Delete(scratch + suffix);
            }
        }

        private IEnumerable<object> VerifyLocalWellTravel()
        {
            var startZone = SceneManager.GetActiveScene().name;
            var priority = new[] { "Silkengrass", startZone, "Azure", "Stowaway", "Tutorial", "Elderstone", "Willowwatch", "Azynthi",
                "Krakengard", "Braxonia", "Duskenlight", "Blight", "ShiveringStep", "PrielPlateau", "Rockshade" };
            var zones = priority.Concat(Enumerable.Range(0, SceneManager.sceneCountInBuildSettings)
                .Select(index => Path.GetFileNameWithoutExtension(SceneUtility.GetScenePathByBuildIndex(index))))
                .Distinct().Where(zone => zone != "Menu" && zone != "LoadScene" && zone != "Hidden" && Application.CanStreamedLevelBeLoaded(zone));
            const float minWellSeparationSquared = 121f;
            string scratch = PaladinFixtureOutput + ".local-well-probe";
            foreach (string zone in zones)
            {
                if (SceneManager.GetActiveScene().name != zone)
                {
                    if (GameData.PlayerStats?.Myself != null) GameData.PlayerStats.Myself.Invulnerable = true;
                    GameData.SceneChange.ChangeSceneSafe(zone, new Vector3(0f, 4f, 0f), true, 0f);
                    float deadline = Time.realtimeSinceStartup + 24f;
                    while ((GameData.Zoning || SceneManager.GetActiveScene().name != zone) && Time.realtimeSinceStartup < deadline)
                        yield return null;
                    if (GameData.Zoning || SceneManager.GetActiveScene().name != zone)
                    {
                        PaladinLog("UNSCANNED | " + zone);
                        continue;
                    }
                    yield return new WaitForSecondsRealtime(.55f);
                }
                var wells = NativeWells().ToArray();
                PaladinLog($"LOCAL SCAN | {zone} | {wells.Length} native wells");
                var pair = (from first in wells from second in wells
                    where (first.position - second.position).sqrMagnitude >= minWellSeparationSquared
                    select new[] { first, second }).FirstOrDefault();
                if (pair == null) continue;
                foreach (var step in CheckLocalWellTrip(scratch, pair[0], pair[1], "two native wells")) yield return step;
                yield break;
            }

            PaladinLog("LOCAL SCAN | No same-zone pair of native wells found; using a temporary second well.");
            GameData.SceneChange.ChangeSceneSafe(startZone, new Vector3(0f, 4f, 0f), true, 0f);
            float until = Time.realtimeSinceStartup + 24f;
            while ((GameData.Zoning || SceneManager.GetActiveScene().name != startZone) && Time.realtimeSinceStartup < until)
                yield return null;
            yield return new WaitForSecondsRealtime(.55f);
            var native = NativeWells().First();
            var temporary = new GameObject("Temporary ErenTest bind well");
            try
            {
                temporary.tag = "Bind";
                temporary.transform.position = native.position + Vector3.right * 16f;
                foreach (var step in CheckLocalWellTrip(scratch, native, temporary.transform, "one native well and one temporary ErenTest well"))
                    yield return step;
            }
            finally { UnityEngine.Object.Destroy(temporary); }
        }

        private IEnumerable<object> CheckLocalWellTrip(string scratch, Transform first, Transform second, string pairDescription)
        {
            var player = GameData.PlayerStats;
            var inventory = GameData.PlayerInv;
            int originalGold = inventory.Gold;
            bool originalCombat = GameData.InCombat;
            var travel = new WellTravel();
            try
            {
                player.Myself.Invulnerable = true;
                StandAtWell(first);
                travel.Update(player, scratch);
                var destination = travel.Nearby;
                StandAtWell(second);
                yield return new WaitForSecondsRealtime(.35f);
                travel.Update(player, scratch);
                var source = travel.Nearby;
                PaladinLog($"LOCAL STOPS | source {source?.Name} at {source?.Well}; destination {destination?.Name} at {destination?.Well}; discovered {travel.Visited.Count}");
                RequirePaladinTest(destination != null && source != null && source.Scene == destination.Scene
                    && travel.Destinations(source).Any(stop => stop.Scene == destination.Scene && stop.Well == destination.Well)
                    && WellTravel.Fare(source, destination) == 10,
                    $"Found the 10-gold route in {GameData.SceneName} using {pairDescription}");
                GameData.InCombat = false;
                inventory.Gold = 9;
                RequirePaladinTest(!travel.TryTravel(player, source, destination, out _) && inventory.Gold == 9,
                    "The trip refused 9 gold without a charge");
                inventory.Gold = 10;
                int sceneHandle = SceneManager.GetActiveScene().handle;
                bool moved = travel.TryTravel(player, source, destination, out string message);
                var position = player.Myself.transform.position;
                RequirePaladinTest(moved && inventory.Gold == 0 && SceneManager.GetActiveScene().handle == sceneHandle
                    && (position - destination.Landing).sqrMagnitude < .01f && (position - source.Well).sqrMagnitude > 25f,
                    $"Paid exactly 10 gold, landed at the chosen well without a zone reload. {message}");
                yield return new WaitForSecondsRealtime(1.1f);
                travel.Update(player, scratch);
                var returnSource = travel.Nearby;
                RequirePaladinTest(returnSource != null && returnSource.Well == destination.Well && NearRecordedWell(destination),
                    "The Druid stayed beside the destination well after the game resumed");
                GameData.InCombat = false;
                inventory.Gold = 35;
                RequirePaladinTest(travel.TryTravel(player, returnSource, source, out _) && inventory.Gold == 25
                    && SceneManager.GetActiveScene().handle == sceneHandle && NearRecordedWell(source),
                    "The return trip landed at the original well and also deducted exactly 10 gold");
            }
            finally
            {
                inventory.Gold = originalGold;
                GameData.InCombat = originalCombat;
                foreach (string suffix in new[] { "", ".lock", ".pending" }) File.Delete(scratch + suffix);
            }
        }

        private static IEnumerable<Transform> NativeWells()
        {
            var scene = SceneManager.GetActiveScene();
            return GameObject.FindGameObjectsWithTag("Bind").Where(well => well.scene == scene).Select(well => well.transform);
        }

        private static void StandAtWell(Transform well)
        {
            Vector3 position = well.position;
            if (NavMesh.SamplePosition(position + Vector3.right * 2f, out var spot, 2.5f, NavMesh.AllAreas))
                position = spot.position + Vector3.up * .15f;
            GameData.PlayerStats.Myself.transform.position = position;
            Physics.SyncTransforms();
        }

        private static bool NearRecordedWell(WellTravel.Stop stop) =>
            SceneManager.GetActiveScene().name == stop.Scene
            && (GameData.PlayerStats.Myself.transform.position - stop.Well).sqrMagnitude <= 25f;
    }
}
#endif
