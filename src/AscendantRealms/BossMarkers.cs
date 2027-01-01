using System;
using System.Collections.Generic;
using HarmonyLib;
using TMPro;
using UnityEngine;

namespace AscendantRealms
{
    // The living bosses of the area on the minimap and on the large map: a skull with the boss's name. One beyond the edge
    // stays on the edge, in its direction. A defeated boss leaves the map.
    internal static class BossMarkers
    {
        private const float SmallIcon = .1f, BigIcon = .056f, SmallText = .058f, BigText = .031f, Storey = 9f;
        private const int ShownOnSmall = 8;
        internal static readonly Color BossColor = new Color(1f, .33f, .22f);

        private sealed class Marker
        {
            internal GameObject Root;
            internal SpriteRenderer Skull;
            internal TextMeshPro Label;
            internal string Name;
            internal Color Tint;
            internal float TextHeight, TextWidth, Distance;
            internal bool Pinned;
        }

        private static readonly Dictionary<Character, Marker> markers = new Dictionary<Character, Marker>();
        private static readonly Dictionary<Character, Color> bosses = new Dictionary<Character, Color>();
        private static readonly List<Character> gone = new List<Character>();
        private static readonly List<Marker> order = new List<Marker>();
        private static readonly List<Rect> written = new List<Rect>();
        private static readonly AccessTools.FieldRef<Minimap, bool> BigMap = AccessTools.FieldRefAccess<Minimap, bool>("bigMap");
        private static readonly AccessTools.FieldRef<Minimap, RectTransform> Window = AccessTools.FieldRefAccess<Minimap, RectTransform>("Mask");
        // Whether the large map lies over this part of the screen (measured from the top).
        internal static bool LargeMapOver(Rect area)
        {
            if (minimap == null || !GameData.UseMap || !BigMap(minimap) || Window(minimap) == null || !Window(minimap).gameObject.activeInHierarchy) return false;
            Window(minimap).GetWorldCorners(corners);
            return Rect.MinMaxRect(corners[0].x, Screen.height - corners[2].y, corners[2].x, Screen.height - corners[0].y).Overlaps(area);
        }
        private static Minimap minimap;
        private static Sprite skull;
        private static float nextScan, nextLook;
        private static int scene;

        internal static int Shown { get; private set; }
        internal static IEnumerable<(Character Boss, string Name, Vector3 At, bool Named, bool Pinned)> ShownForTest()
        {
            foreach (var pair in markers)
                if (pair.Value.Root != null && pair.Value.Root.activeSelf) yield return (pair.Key, pair.Value.Name, pair.Value.Root.transform.position, pair.Value.Label.gameObject.activeSelf, pair.Value.Pinned);
        }
        internal static Minimap MapForTest => minimap;

        internal static void Tick()
        {
            Shown = 0;
            int here = UnityEngine.SceneManagement.SceneManager.GetActiveScene().handle;
            if (GameData.Zoning || GameData.InCharSelect || GameData.PlayerControl == null || here != scene)
            {
                Clear();
                scene = here;
                nextScan = 0f;
                if (GameData.Zoning || GameData.InCharSelect || GameData.PlayerControl == null) return;
            }
            var camera = GameData.UseMap ? MapCamera() : null;
            if (camera == null) { foreach (var marker in markers.Values) Show(marker, false); return; }
            if (Time.unscaledTime >= nextScan)
            {
                nextScan = Time.unscaledTime + 1f;
                Scan();
            }

            bool big = BigMap(minimap);
            // What the window lets through of the camera's picture, in metres around the camera.
            var seen = Seen(camera);
            float high = seen.height, icon = high * (big ? BigIcon : SmallIcon), text = high * (big ? BigText : SmallText);
            var inside = new Rect(seen.x + icon * .6f, seen.y + icon * .6f, seen.width - icon * 1.2f, high - icon * 1.2f);
            var centre = camera.transform.position;
            float playerHeight = GameData.PlayerControl.transform.position.y;
            order.Clear();
            foreach (var pair in bosses)
            {
                var boss = pair.Key;
                markers.TryGetValue(boss, out var marker);
                if (!Fights(boss)) { Show(marker, false); continue; }
                if (marker == null || marker.Root == null) markers[boss] = marker = Create(boss);
                marker.Tint = pair.Value;
                var flat = camera.transform.InverseTransformPoint(boss.transform.position);
                marker.Distance = new Vector2(flat.x, flat.y).magnitude;
                marker.Pinned = !inside.Contains(new Vector2(flat.x, flat.y));
                if (marker.Pinned)
                {
                    // Where the line from the player to the boss meets the edge.
                    // The lower edge is above the map's name and buttons.
                    float foot = seen.y + high * (big ? .15f : .29f);
                    float share = Mathf.Min(1f, (flat.x < 0f ? -inside.xMin : inside.xMax) / Mathf.Max(.01f, Mathf.Abs(flat.x)), (flat.y < 0f ? -foot : inside.yMax) / Mathf.Max(.01f, Mathf.Abs(flat.y)));
                    flat.x *= share; flat.y *= share;
                }
                // Right under the map's camera, so that no roof or upper floor hides it.
                marker.Root.transform.position = camera.transform.TransformPoint(new Vector3(flat.x, flat.y, camera.nearClipPlane + 1f));
                marker.Root.transform.rotation = camera.transform.rotation;
                float higher = boss.transform.position.y - playerHeight;
                Write(marker, NameOf(boss) + (higher > Storey ? " (above)" : higher < -Storey ? " (below)" : ""));
                order.Add(marker);
            }

            // The nearest come first: a name that would cover another is left out, and the small map names only the nearest boss.
            order.Sort((one, other) => one.Distance.CompareTo(other.Distance));
            written.Clear();
            for (int i = 0; i < order.Count; i++)
            {
                var marker = order[i];
                bool show = big || i < ShownOnSmall;
                Show(marker, show);
                if (!show) continue;
                Shown++;
                marker.Skull.transform.localScale = Vector3.one * icon;
                marker.Skull.color = marker.Pinned ? new Color(marker.Tint.r, marker.Tint.g, marker.Tint.b, .8f) : marker.Tint;
                float scale = Mathf.Min(text / marker.TextHeight, seen.width * .94f / Mathf.Max(.01f, marker.TextWidth));
                marker.Label.transform.localScale = Vector3.one * scale;
                var at = camera.transform.InverseTransformPoint(marker.Root.transform.position);
                // Below the skull, or above it near the lower edge; and inside the map at the sides.
                float down = at.y < seen.y + high * (big ? .2f : .38f) ? 1f : -1f, width = marker.TextWidth * scale;
                float limit = Mathf.Max(0f, seen.width * .48f - width / 2f), aside = Mathf.Clamp(at.x, seen.center.x - limit, seen.center.x + limit) - at.x;
                var place = new Vector2(aside, down * (icon + text) * .55f);
                marker.Label.transform.localPosition = new Vector3(place.x, place.y, -.05f);
                var area = new Rect(at.x + place.x - width / 2f, at.y + place.y - text / 2f, width, text);
                bool named = big || i == 0;
                if (named) foreach (var other in written) if (other.Overlaps(area)) { named = false; break; }
                if (named) written.Add(area);
                if (marker.Label.gameObject.activeSelf != named) marker.Label.gameObject.SetActive(named);
            }
        }

        private static void Scan()
        {
            bosses.Clear();
            string zone = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;
            if (NPCTable.LiveNPCs != null)
                foreach (var npc in NPCTable.LiveNPCs)
                {
                    var self = npc == null ? null : npc.GetComponent<Character>();
                    if (self == null || !Fights(self)) continue;
                    if (VillainStory.Owns(npc)) { bosses[self] = VillainStory.Light; continue; }
                    if (!DungeonClear.Combatant(npc)) continue;
                    var traits = Champions.TraitsOf(self);
                    if ((traits & (Champions.Trait.World | Champions.Trait.Secret | Champions.Trait.Nemesis | Champions.Trait.Captain)) != 0) bosses[self] = Champions.TintOf(self);
                    else if (DungeonClear.Boss(npc, zone)) bosses[self] = BossLinks.Owns(self) ? BossLinks.Tint : BossColor;
                }
            gone.Clear();
            foreach (var pair in markers) if (pair.Key == null || !bosses.ContainsKey(pair.Key)) gone.Add(pair.Key);
            foreach (var boss in gone)
            {
                if (markers[boss].Root != null) UnityEngine.Object.Destroy(markers[boss].Root);
                markers.Remove(boss);
            }
        }

        private static bool Fights(Character boss) => boss != null && boss.Alive && boss.gameObject.activeInHierarchy;

        private static string NameOf(Character boss) => Champions.OwnName(boss) ?? DungeonClear.BossName(boss.GetComponent<NPC>());

        private static Camera MapCamera()
        {
            if (minimap == null && Time.unscaledTime >= nextLook)
            {
                nextLook = Time.unscaledTime + 1f;
                minimap = UnityEngine.Object.FindObjectOfType<Minimap>();
            }
            return minimap != null && minimap.MapCam != null && minimap.MapCam.isActiveAndEnabled && minimap.MapCam.orthographic ? minimap.MapCam : null;
        }

        private static readonly Vector3[] corners = new Vector3[4];
        private static UnityEngine.UI.RawImage picture;
        private static Rect Seen(Camera camera)
        {
            float half = camera.orthographicSize, wide = half * camera.aspect;
            var whole = new Rect(-wide, -half, wide * 2f, half * 2f);
            var window = Window(minimap);
            if (picture == null && window != null)
                foreach (var one in window.GetComponentsInChildren<UnityEngine.UI.RawImage>(true)) if (one.texture != null && one.texture == camera.targetTexture) { picture = one; break; }
            if (window == null || picture == null) return whole;
            var rect = picture.rectTransform.rect;
            if (rect.width < 1f || rect.height < 1f) return whole;
            window.GetWorldCorners(corners);
            Vector2 Place(Vector3 corner)
            {
                var at = picture.rectTransform.InverseTransformPoint(corner);
                return new Vector2(Mathf.Lerp(whole.xMin, whole.xMax, (at.x - rect.xMin) / rect.width), Mathf.Lerp(whole.yMin, whole.yMax, (at.y - rect.yMin) / rect.height));
            }
            Vector2 low = Place(corners[0]), top = Place(corners[2]);
            return top.x - low.x < 1f || top.y - low.y < 1f ? whole : Rect.MinMaxRect(low.x, low.y, top.x, top.y);
        }
        internal static string SeenForTest => minimap == null ? "no map" : $"{Seen(minimap.MapCam)} of {minimap.MapCam.orthographicSize:0} high, picture {(picture == null ? "not found" : picture.name + " " + picture.rectTransform.rect.size)}, window {((Window(minimap))?.rect.size)}";

        private static void Show(Marker marker, bool show)
        {
            if (marker?.Root != null && marker.Root.activeSelf != show) marker.Root.SetActive(show);
        }

        private static void Clear()
        {
            foreach (var marker in markers.Values) if (marker.Root != null) UnityEngine.Object.Destroy(marker.Root);
            markers.Clear();
            bosses.Clear();
        }

        private static Marker Create(Character boss)
        {
            // The layer that only the map's camera sees.
            var arrow = GameData.Misc?.NPCMapArrow;
            int layer = arrow != null ? arrow.layer : boss.gameObject.layer;
            var like = arrow != null ? arrow.GetComponent<SpriteRenderer>() : null;
            var root = new GameObject("AR Boss Map Marker") { layer = layer };
            var icon = new GameObject("Skull") { layer = layer };
            icon.transform.SetParent(root.transform, false);
            var sprite = icon.AddComponent<SpriteRenderer>();
            sprite.sprite = Skull();
            if (like != null) { sprite.sortingLayerID = like.sortingLayerID; sprite.sortingOrder = like.sortingOrder + 8; }
            var words = new GameObject("Name") { layer = layer };
            words.transform.SetParent(root.transform, false);
            var label = words.AddComponent<TextMeshPro>();
            var font = boss.GetComponent<NPC>()?.NamePlateTxt?.font;
            if (font != null) label.font = font;
            label.fontSize = 10f;
            label.outlineWidth = .25f;
            label.outlineColor = Color.black;
            label.alignment = TextAlignmentOptions.Center;
            label.enableWordWrapping = false;
            label.sortingLayerID = sprite.sortingLayerID;
            label.sortingOrder = sprite.sortingOrder + 1;
            return new Marker { Root = root, Skull = sprite, Label = label };
        }

        private static void Write(Marker marker, string name)
        {
            marker.Label.color = Color.Lerp(marker.Tint, Color.white, .45f);
            if (marker.Name == name) return;
            marker.Name = marker.Label.text = name;
            var size = marker.Label.GetPreferredValues(name);
            marker.TextHeight = Mathf.Max(.01f, size.y);
            marker.TextWidth = size.x;
        }

        // '#' takes the colour of the boss, '.' is the dark outline and the eyes.
        private static readonly string[] Drawing =
        {
            "    ........    ",
            "  ..########..  ",
            " .############. ",
            " .############. ",
            ".##############.",
            ".##...####...##.",
            ".##....##....##.",
            ".##....##....##.",
            ".##...####...##.",
            " .#####..#####. ",
            " .####....####. ",
            "  ..########..  ",
            "   .#.##.##.    ",
            "   .#.##.##.    ",
            "   .#######.    ",
            "    .......     "
        };

        private static Sprite Skull()
        {
            if (skull != null) return skull;
            const int times = 4;
            int side = Drawing.Length;
            var picture = new Texture2D(side * times, side * times, TextureFormat.RGBA32, false) { name = "AR boss skull", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            for (int y = 0; y < side * times; y++)
                for (int x = 0; x < side * times; x++)
                {
                    char part = Drawing[side - 1 - y / times][x / times];
                    picture.SetPixel(x, y, part == '#' ? Color.white : part == '.' ? new Color(.05f, .02f, .02f, 1f) : Color.clear);
                }
            picture.Apply();
            return skull = Sprite.Create(picture, new Rect(0f, 0f, side * times, side * times), new Vector2(.5f, .5f), side * times);
        }
    }
}
