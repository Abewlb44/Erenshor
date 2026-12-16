using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AscendantRealms;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AscendantRealms
{
    internal sealed class WellTravel
    {
        internal const int LocalFare = 10;
        internal const int CrossZoneFare = 25;

        internal sealed class Stop
        {
            public string Scene, Zone, Name;
            public Vector3 Well, Landing;
            public bool Sun;
            public float Heading;
        }

        private const int DiscoveryFileVersion = 1;

        private string path;
        private int sceneHandle = -1;
        private Transform[] sceneWells = Array.Empty<Transform>();
        private bool scannedWells;
        private readonly List<Stop> visited = new List<Stop>();
        private float nextScan, nextTravel;
        internal Stop Nearby { get; private set; }
        internal IReadOnlyList<Stop> Visited => visited;
        internal string Error { get; private set; }

        private static bool AtSameWell(Stop first, Stop second) => first.Scene == second.Scene
            && (first.Name == TravelWell.Name && second.Name == TravelWell.Name
                || (first.Well - second.Well).sqrMagnitude <= 1f);

        internal void Update(Stats player, string characterPath)
        {
            if (characterPath == null || !FusionTestSession.IsActive(player) || GameData.Zoning)
            {
                Nearby = null;
                return;
            }
            bool newProfile = path != characterPath;
            if (newProfile)
            {
                path = characterPath;
                visited.Clear();
                Error = null;
                try { visited.AddRange(Read(path)); }
                catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException || ex is ArgumentException)
                {
                    Error = "Could not read your discovered wells.";
                    Debug.LogWarning("[AscendantRealms] Well travel. " + ex);
                }
                nextScan = 0f;
            }
            var scene = SceneManager.GetActiveScene();
            if (scene.handle != sceneHandle || newProfile)
            {
                sceneHandle = scene.handle;
                scannedWells = false;
                Nearby = null;
                nextScan = 0f;
            }
            if (Time.unscaledTime < nextScan) return;
            nextScan = Time.unscaledTime + .3f;
            var position = player.Myself.transform.position;
            if (!scannedWells)
            {
                sceneWells = GameObject.FindGameObjectsWithTag("Bind").Where(well => well.scene == scene)
                    .Select(well => well.transform).ToArray();
                var existing = visited.FirstOrDefault(stop => stop.Scene == scene.name && stop.Name == TravelWell.Name);
                if (sceneWells.Length == 0 && TravelWell.Place(TravelZones.Find(scene.name), position, existing?.Well) is Transform well)
                    sceneWells = new[] { well };
                scannedWells = sceneWells.Length > 0 || TravelZones.Find(scene.name) == null;
            }
            var near = sceneWells.Where(well => well != null && well.gameObject.activeInHierarchy
                && (well.position - position).sqrMagnitude <= 25f)
                .OrderBy(well => (well.position - position).sqrMagnitude).FirstOrDefault();
            Nearby = near == null ? null : Discover(near, player);
        }

        internal Stop Discover(Transform well, Stats player)
        {
            var scene = SceneManager.GetActiveScene();
            var actor = player?.Myself;
            if (path == null || Error != null || well == null || actor == null || !actor.Alive || GameData.Zoning
                || !well.CompareTag("Bind") || well.gameObject.scene != scene
                || (actor.transform.position - well.position).sqrMagnitude > 25f) return null;
            string zone = GameData.SceneName;
            var stop = new Stop
            {
                Scene = scene.name,
                Zone = string.IsNullOrWhiteSpace(zone) ? scene.name : zone,
                Name = well.name,
                Well = well.position,
                Landing = actor.transform.position,
                Heading = actor.transform.eulerAngles.y,
                Sun = GameData.usingSun
            };
            var existing = visited.FirstOrDefault(entry => AtSameWell(entry, stop));
            if (existing != null) return stop.Name == TravelWell.Name ? stop : existing;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                using (var guard = new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
                {
                    var merged = Read(path).ToList();
                    existing = merged.FirstOrDefault(entry => AtSameWell(entry, stop));
                    if (existing == null)
                    {
                        merged.Add(stop);
                        string pending = path + ".pending";
                        try
                        {
                            Write(pending, merged);
                            AtomicSidecar.Replace(pending, path);
                        }
                        finally { if (File.Exists(pending)) File.Delete(pending); }
                    }
                    visited.Clear();
                    visited.AddRange(merged);
                }
                return existing ?? stop;
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException || ex is ArgumentException)
            {
                Error = "Could not save your discovered wells.";
                Debug.LogWarning("[AscendantRealms] Well travel. " + ex);
                return null;
            }
        }

        private static IEnumerable<Stop> Read(string profile)
        {
            if (!File.Exists(profile)) return Array.Empty<Stop>();
            using (var reader = new BinaryReader(File.OpenRead(profile)))
            {
                if (reader.ReadInt32() != DiscoveryFileVersion)
                    throw new InvalidDataException("Unknown well discovery version.");
                int count = reader.ReadInt32();
                if (count < 0 || count > reader.BaseStream.Length / 32)
                    throw new InvalidDataException("Invalid well discovery count.");
                var stops = new List<Stop>(count);
                for (int i = 0; i < count; i++)
                {
                    stops.Add(new Stop
                    {
                        Scene = reader.ReadString(),
                        Zone = reader.ReadString(),
                        Name = reader.ReadString(),
                        Well = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle()),
                        Landing = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle()),
                        Sun = reader.ReadBoolean(),
                        Heading = reader.ReadSingle()
                    });
                }
                return stops;
            }
        }

        private static void Write(string pending, List<Stop> stops)
        {
            using (var writer = new BinaryWriter(File.Create(pending)))
            {
                writer.Write(DiscoveryFileVersion);
                writer.Write(stops.Count);
                foreach (var stop in stops)
                {
                    writer.Write(stop.Scene);
                    writer.Write(stop.Zone);
                    writer.Write(stop.Name);
                    writer.Write(stop.Well.x);
                    writer.Write(stop.Well.y);
                    writer.Write(stop.Well.z);
                    writer.Write(stop.Landing.x);
                    writer.Write(stop.Landing.y);
                    writer.Write(stop.Landing.z);
                    writer.Write(stop.Sun);
                    writer.Write(stop.Heading);
                }
            }
        }

        internal IEnumerable<Stop> Destinations(Stop source) =>
            source == null ? Enumerable.Empty<Stop>() : visited.Where(stop => !AtSameWell(source, stop))
                .OrderBy(stop => stop.Zone, StringComparer.CurrentCultureIgnoreCase).ThenBy(stop => stop.Scene, StringComparer.Ordinal);

        internal static int Fare(Stop source, Stop target) => source.Scene == target.Scene ? LocalFare : CrossZoneFare;

        internal bool CanTravel(Stats player, Stop source, Stop target, out string message)
        {
            var inventory = GameData.PlayerInv;
            if (!FusionTestSession.IsActive(player) || !player.Myself.Alive || source == null || target == null
                || Nearby == null || !AtSameWell(Nearby, source) || source.Scene != SceneManager.GetActiveScene().name
                || (player.Myself.transform.position - source.Well).sqrMagnitude > 25f)
                message = "Stand near a discovered well.";
            else if (GameData.InCombat || GameData.Zoning || Time.unscaledTime < nextTravel) message = "Wait until you are out of combat to travel.";
            else if (AtSameWell(source, target) || !visited.Any(stop => AtSameWell(stop, target))
                || !Application.CanStreamedLevelBeLoaded(target.Scene)) message = "This destination is unavailable.";
            else if (inventory == null || inventory.Gold < Fare(source, target)) message = $"Travel requires {Fare(source, target)} gold.";
            else { message = null; return true; }
            return false;
        }

        internal bool TryTravel(Stats player, Stop source, Stop target, out string message)
        {
            if (!CanTravel(player, source, target, out message)) return false;
            // Use the recorded stop even if a stale menu supplied a different landing position.
            target = visited.First(stop => AtSameWell(stop, target));
            var inventory = GameData.PlayerInv;
            int cost = Fare(source, target);
            bool local = source.Scene == target.Scene;
            var changer = GameData.SceneChange;
            if (!local && changer == null) { message = "Travel is unavailable right now."; return false; }
            inventory.Gold -= cost;
            nextTravel = Time.unscaledTime + 1f;
            try
            {
                if (local)
                {
                    var actor = player.Myself.transform;
                    var controller = actor.GetComponent<CharacterController>();
                    bool enabled = controller != null && controller.enabled;
                    if (enabled) controller.enabled = false;
                    try
                    {
                        actor.SetPositionAndRotation(target.Landing, Quaternion.Euler(0, target.Heading, 0));
                        Physics.SyncTransforms();
                    }
                    finally { if (enabled) controller.enabled = true; }
                }
                else changer.ChangeSceneSafe(target.Scene, target.Landing, target.Sun, target.Heading);
            }
            catch (Exception ex)
            {
                inventory.Gold += cost;
                message = "Travel failed. Your fare was returned.";
                Debug.LogWarning("[AscendantRealms] Well travel. " + ex);
                return false;
            }
            Nearby = null;
            message = $"Traveled to {target.Zone} for {cost} gold.";
            UpdateSocialLog.LogAdd(new ChatLogLine(message, ChatLogLine.LogType.SystemMessages, "yellow"));
            return true;
        }
    }
}

public partial class AscendantRealmsPlugin
{
    private readonly WellTravel wellTravel = new WellTravel();
    private SetBind travelBind;
    private Rect travelButton, travelWindow;
    private WellTravel.Stop travelSource;
    private Vector2 travelScroll;
    private string travelMessage;

    private static void RememberWellWindow(SetBind __instance)
    {
        if (activeAtlas == null) return;
        activeAtlas.travelBind = __instance;
        activeAtlas.travelSource = null;
    }

    private void UpdateWellTravel()
    {
        var player = GameData.PlayerStats;
        wellTravel.Update(player, FusionTestSession.StoragePath(player) is string profile ? profile + ".wells-v1" : null);
        if (wellTravel.Nearby == null || travelSource != null
            && (wellTravel.Nearby.Scene != travelSource.Scene || (wellTravel.Nearby.Well - travelSource.Well).sqrMagnitude > 1f))
            travelSource = null;
        if (travelSource == null) travelWindow = default;
        var nativeWindow = travelBind == null ? null : AccessTools.Field(typeof(SetBind), "BindWindow").GetValue(travelBind) as GameObject;
        travelButton = default;
        if (nativeWindow == null || !nativeWindow.activeInHierarchy || wellTravel.Nearby == null
            || nativeWindow.transform is not RectTransform layout) return;
        var canvas = layout.GetComponentInParent<Canvas>();
        var camera = canvas == null || canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
        var corners = new Vector3[4];
        layout.GetWorldCorners(corners);
        var point = RectTransformUtility.WorldToScreenPoint(camera, (corners[0] + corners[3]) * .5f);
        travelButton = new Rect(Mathf.Clamp(point.x - 75, 4, Mathf.Max(4, Screen.width - 154)),
            Mathf.Clamp(Screen.height - point.y + 5, 4, Mathf.Max(4, Screen.height - 34)), 150, 28);
    }

    private bool CloseWellTravel()
    {
        if (travelSource == null) return false;
        travelSource = null;
        travelWindow = default;
        escapeClosedFrame = Time.frameCount;
        return true;
    }

    private void DrawWellTravel()
    {
        if (travelSource == null)
        {
            if (travelButton.width > 0 && GUI.Button(travelButton, "Well Travel", theme.Tab))
            {
                travelSource = wellTravel.Nearby;
                travelScroll = Vector2.zero;
                travelMessage = null;
                travelBind.CloseBindWindow();
                travelButton = default;
            }
            return;
        }

        float width = Mathf.Min(520, Screen.width - 20);
        float height = Mathf.Min(408, Screen.height - 20);
        travelWindow = new Rect((Screen.width - width) / 2, (Screen.height - height) / 2, width, height);
        skin.Panel(travelWindow);
        GUI.BeginGroup(travelWindow);
        try
        {
            Text(new Rect(15, 7, width - 65, 34), "Well Travel", heading, AtlasBoardSkin.Light);
            if (GUI.Button(new Rect(width - 43, 9, 29, 24), "×", theme.Tab)) { CloseWellTravel(); return; }
            var zone = TravelZones.Find(travelSource.Scene);
            Text(new Rect(15, 47, width - 30, 23),
                $"{zone?.Name ?? travelSource.Zone} · {zone?.Levels ?? "Mob levels unknown"} · {GameData.PlayerInv?.Gold ?? 0:N0}g",
                detail, AtlasBoardSkin.Gold);
            var stops = wellTravel.Destinations(travelSource).ToArray();
            if (stops.Length == 0) Text(new Rect(15, 75, width - 30, 45), "Visit another well to unlock it here.", detail, AtlasBoardSkin.Light);
            const int rowHeight = 48;
            travelScroll = GUI.BeginScrollView(new Rect(13, 74, width - 26, height - 122), travelScroll,
                new Rect(0, 0, width - 44, stops.Length * rowHeight));
            try
            {
                bool enabled = GUI.enabled;
                for (int i = 0; i < stops.Length; i++)
                {
                    var stop = stops[i];
                    var area = TravelZones.Find(stop.Scene);
                    string label = area?.Name ?? stop.Zone;
                    if (stops.Count(other => other.Scene == stop.Scene) + (travelSource.Scene == stop.Scene ? 1 : 0) > 1)
                        label += $" · Well {wellTravel.Visited.Where(other => other.Scene == stop.Scene).ToList().IndexOf(stop) + 1}";
                    float row = i * rowHeight;
                    Text(new Rect(3, row + 2, width - 155, 21), label, detail, AtlasBoardSkin.Light);
                    Text(new Rect(3, row + 23, width - 155, 20), area?.Levels ?? "Mob levels unknown", detail, AtlasBoardSkin.Muted);
                    GUI.enabled = enabled && wellTravel.CanTravel(GameData.PlayerStats, travelSource, stop, out _);
                    if (GUI.Button(new Rect(width - 137, row + 8, 86, 27), $"{WellTravel.Fare(travelSource, stop)}g", theme.Action))
                    {
                        if (wellTravel.TryTravel(GameData.PlayerStats, travelSource, stop, out travelMessage))
                        { CloseWellTravel(); break; }
                    }
                }
                GUI.enabled = enabled;
            }
            finally { GUI.EndScrollView(); }
            Text(new Rect(15, height - 36, width - 30, 28), travelMessage ?? "Travel is available out of combat.", detail, AtlasBoardSkin.Muted);
        }
        finally { GUI.EndGroup(); }
    }
}
