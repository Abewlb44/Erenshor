#if KRAKENGARD_FIXTURE
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AscendantRealms;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

public partial class AscendantRealmsPlugin
{
    internal static IEnumerable<object> CheckTravelFinder(Stats player, Action<string> log)
    {
        void Check(bool success, string detail)
        {
            if (!success) throw new InvalidOperationException(detail);
            log("PASS " + detail);
        }

        var view = activeAtlas;
        var finder = view.dungeonFinder;
        var areaIds = Enumerable.Range(0, SceneManager.sceneCountInBuildSettings)
            .Select(index => Path.GetFileNameWithoutExtension(SceneUtility.GetScenePathByBuildIndex(index)))
            .Except(new[] { "Menu", "LoadScene", "Hidden", "Detention" }).ToArray();
        Check(TravelZones.All.Select(area => area.Scene).OrderBy(id => id).SequenceEqual(areaIds.OrderBy(id => id)),
            "All playable areas from the actual build settings have a catalog entry.");
        Check(DungeonFinder.Find(false, "").Length == 20 && DungeonFinder.Find(true, "").Length == 4,
            "Finder lists 20 dungeons and all four raids.");
        Check(DungeonFinder.Find(false, "kraken").Single().Levels == "Mob levels 9–15"
            && DungeonFinder.Find(true, "KRakEN").Length == 0, "Finder search and category results include the catalog mob level range.");

        var startArea = TravelZones.Find(SceneManager.GetActiveScene().name);
        var native = SceneWells();
        Check(native.Length >= 2 && native.All(well => well.name != TravelWell.Name), "Silkengrass keeps its existing wells.");
        var start = native[0];
        var profile = Path.Combine(Directory.GetParent(Application.dataPath).FullName, "finder-fixture-" + Guid.NewGuid().ToString("N"));
        var registry = new WellTravel();
        Vector3 startPosition = start.transform.position + 1.8f * start.transform.forward + .25f * Vector3.up;
        PositionFixturePlayer(player, startPosition);
        yield return new WaitForSecondsRealtime(.55f);
        registry.Update(player, profile);
        var source = registry.Nearby;
        Check(source != null && source.Scene == startArea.Scene, "The existing well can be discovered on a clean profile.");
        var second = native.First(well => (well.transform.position - start.transform.position).sqrMagnitude > 121f).transform;
        PositionFixturePlayer(player, second.position + 1.8f * second.forward + .25f * Vector3.up);
        yield return new WaitForSecondsRealtime(.55f);
        registry.Update(player, profile);
        var local = registry.Nearby;
        GameData.InCombat = false;
        if (GameData.PlayerInv.Gold < WellTravel.LocalFare) GameData.PlayerInv.Gold = 100;
        int localGold = GameData.PlayerInv.Gold;
        Check(local != null && registry.TryTravel(player, local, source, out _),
            "The two discoverable native wells support a same-zone trip.");
        Check(GameData.PlayerInv.Gold == localGold - WellTravel.LocalFare
            && Vector3.Distance(player.Myself.transform.position, source.Landing) < 1f,
            "Same-zone Well Travel charged 10 gold and moved the character to the recorded well.");

        var targets = new[] { TravelZones.Find("Krakengard") }.Concat(DungeonFinder.Find(true, "")).ToArray();
        GameData.InCombat = true;
        bool blocked = !finder.TryEnter(player, targets[0], out var error);
        GameData.InCombat = false;
        Check(blocked && error.Contains("combat"), "Finder refuses travel during combat.");

        view.open = view.showDungeonFinder = true;
        view.finderRaids = false;
        view.finderSelected = targets[0];
        yield return new WaitForEndOfFrame();
        ScreenCapture.CaptureScreenshot(Path.Combine(Directory.GetParent(Application.dataPath).FullName, "finder-dungeons.png"));
        view.finderRaids = true;
        view.finderSelected = targets[1];
        yield return new WaitForEndOfFrame();
        ScreenCapture.CaptureScreenshot(Path.Combine(Directory.GetParent(Application.dataPath).FullName, "finder-raids.png"));
        view.open = view.showDungeonFinder = false;

        if (Environment.GetEnvironmentVariable("AR_TRAVEL_UI_ONLY") == "1")
        {
            yield return null;
            yield break;
        }

        WellTravel.Stop dungeonStop = null;
        foreach (var target in targets)
        {
            Array.Clear(GameData.GroupMembers, 0, GameData.GroupMembers.Length);
            GameData.InCombat = false;
            Check(finder.TryEnter(player, target, out error), $"Started solo travel to {target.Name} ({error}).");
            foreach (var step in WaitForTravelFixture(target.Scene)) yield return step;
            player = GameData.PlayerStats;
            Check(Vector3.Distance(player.Myself.transform.position, target.Entrance) < 20f,
                $"{target.Name} loaded near the authored entrance.");
            var actual = SceneWells();
            Check(actual.Length == 1 && actual[0].name == TravelWell.Name && actual[0].GetComponent<Collider>().enabled,
                $"{target.Name} has a clickable entrance well.");
            if (target.Scene == "Krakengard")
            {
                var well = actual[0].transform;
                PositionFixturePlayer(player, well.position + 1.8f * well.forward + .25f * Vector3.up);
                yield return new WaitForSecondsRealtime(.55f);
                registry.Update(player, profile);
                dungeonStop = registry.Nearby;
                Check(dungeonStop != null && dungeonStop.Scene == target.Scene, "The dungeon well saved discovery.");
                var bind = GameData.GM.GetComponent<SetBind>();
                bind.OpenBindWindow(well);
                yield return null;
                Check(view.travelBind == bind && view.travelButton.width > 0, "The new well uses the native interaction and Well Travel button.");
                bind.CloseBindWindow();
                view.travelSource = view.wellTravel.Nearby;
                yield return new WaitForEndOfFrame();
                ScreenCapture.CaptureScreenshot(Path.Combine(Directory.GetParent(Application.dataPath).FullName, "well-level-ranges.png"));
                view.CloseWellTravel();
            }
            Check(finder.ReturnName(player) == startArea.Name && finder.TryReturn(player, out error),
                $"Returned from {target.Name} through the finder ({error}).");
            foreach (var step in WaitForTravelFixture(startArea.Scene)) yield return step;
            player = GameData.PlayerStats;
            Check(Vector3.Distance(player.Myself.transform.position, startPosition) < 8f,
                "The finder returned the character to the original departure point.");
        }
        registry.Update(player, profile);
        var current = registry.Nearby;
        int gold = GameData.PlayerInv.Gold;
        if (gold < WellTravel.CrossZoneFare) GameData.PlayerInv.Gold = gold = 100;
        Check(registry.TryTravel(player, current, dungeonStop, out error), $"The discovered dungeon well supports paid travel ({error}).");
        foreach (var step in WaitForTravelFixture("Krakengard")) yield return step;
        Check(GameData.PlayerInv.Gold == gold - WellTravel.CrossZoneFare
            && Vector3.Distance(GameData.PlayerStats.Myself.transform.position, dungeonStop.Landing) < 8f,
            "Well Travel charged 25 gold and arrived at the recorded dungeon well.");

        if (Environment.GetEnvironmentVariable("AR_TRAVEL_ALL_WELLS") != "1") yield break;
        foreach (var area in TravelZones.All)
        {
            if (SceneManager.GetActiveScene().name != area.Scene)
            {
                GameData.SceneChange.ChangeSceneSafe(area.Scene, area.Entrance, area.Sun, area.Heading);
                foreach (var step in WaitForTravelFixture(area.Scene)) yield return step;
            }
            var wells = SceneWells();
            Check(wells.Length > 0 && wells.Count(well => well.name == TravelWell.Name) <= 1,
                $"{area.Scene} · {wells.Length} available wells · {area.Levels}.");
        }
    }

    private static GameObject[] SceneWells()
    {
        var scene = SceneManager.GetActiveScene();
        return GameObject.FindGameObjectsWithTag("Bind").Where(well => well.scene == scene).ToArray();
    }

    internal static void PositionFixturePlayer(Stats player, Vector3 position)
    {
        var actor = player.Myself;
        var controller = actor.GetComponent<CharacterController>();
        bool enabled = controller != null && controller.enabled;
        if (enabled) controller.enabled = false;
        actor.transform.position = position;
        Physics.SyncTransforms();
        if (enabled) controller.enabled = true;
    }

    internal static IEnumerable<object> WaitForTravelFixture(string scene)
    {
        float timeout = Time.realtimeSinceStartup + 48f;
        while ((GameData.Zoning || SceneManager.GetActiveScene().name != scene || GameData.PlayerStats?.Myself == null)
            && Time.realtimeSinceStartup < timeout)
        {
            if (GameData.PlayerStats?.Myself is Character actor) actor.Invulnerable = true;
            yield return null;
        }
        if (GameData.Zoning || SceneManager.GetActiveScene().name != scene || GameData.PlayerStats?.Myself == null)
            throw new InvalidOperationException(scene + " did not finish loading.");
        GameData.PlayerStats.Myself.Invulnerable = true;
        yield return new WaitForSecondsRealtime(1.35f);
    }
}
#endif
