using System;
using System.Collections.Generic;
using HarmonyLib;
using TMPro;
using UnityEngine;

namespace AscendantRealms
{
    // Co-op players on the minimap and in the world. ErenshorCoop builds other players from sims, so vanilla gives them
    // a cyan sim arrow that hides past a short range and a name tag that follows the "show sim names" option. This
    // draws each player with their own gold arrow and name, built from the vanilla NPC map arrow so it sits on the map
    // layer; a player beyond the map's edge stays pinned to the edge, pointing their way. Their name tag always shows.
    internal static class CoopMarkers
    {
        private static readonly Color Gold = new Color(1f, .72f, .18f);
        private const float ArrowScale = 1.7f, EdgeFraction = .82f, LabelHeight = .085f;

        private sealed class Marker
        {
            internal GameObject Arrow;
            internal SpriteRenderer Sprite;
            internal TextMeshPro Label;
            internal Quaternion BaseRotation;
            internal Vector3 BaseScale;
            internal float LabelUnitHeight;
        }

        private static readonly Dictionary<Character, Marker> markers = new Dictionary<Character, Marker>();
        private static readonly HashSet<Character> players = new HashSet<Character>();
        private static readonly List<Character> stale = new List<Character>();
        private static readonly AccessTools.FieldRef<NPC, Character> NpcSelf = AccessTools.FieldRefAccess<NPC, Character>("Myself");
        private static readonly AccessTools.FieldRef<NPC, SpriteRenderer> NpcArrow = AccessTools.FieldRefAccess<NPC, SpriteRenderer>("MapArrow");
        private static readonly AccessTools.FieldRef<Minimap, float> MapCamSize = AccessTools.FieldRefAccess<Minimap, float>("CamSize");
        private static Minimap minimap;
        private static float nextScan;

        internal static void Install(Harmony harmony)
        {
            harmony.Patch(AccessTools.DeclaredMethod(typeof(NPC), "HandleNameTag"),
                postfix: new HarmonyMethod(typeof(CoopMarkers), nameof(ShowName)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(NPC), "HandleMinimapStuff"),
                postfix: new HarmonyMethod(typeof(CoopMarkers), nameof(HideSimArrow)));
        }

        private static void ShowName(NPC __instance)
        {
            var self = __instance == null ? null : NpcSelf(__instance);
            if (self == null || !players.Contains(self) || !self.Alive) return;
            if (__instance.NamePlateTxt != null && !__instance.NamePlateTxt.enabled) __instance.NamePlateTxt.enabled = true;
        }

        // Our gold arrow replaces the cyan sim arrow, so the player isn't drawn twice.
        private static void HideSimArrow(NPC __instance)
        {
            if (__instance == null) return;
            var arrow = NpcArrow(__instance);
            if (arrow != null && players.Contains(NpcSelf(__instance))) arrow.enabled = false;
        }

        internal static void Tick()
        {
            if (Time.unscaledTime >= nextScan)
            {
                nextScan = Time.unscaledTime + .5f;
                players.Clear();
                if (CoopInvites.Running && !GameData.InCharSelect)
                    foreach (var friend in CoopInvites.Friends())
                        if (friend.Character != null) players.Add(friend.Character);
            }

            stale.Clear();
            foreach (var pair in markers)
                if (pair.Key == null || !players.Contains(pair.Key)) stale.Add(pair.Key);
            foreach (var character in stale) Remove(character);

            var me = GameData.PlayerControl;
            if (me == null || players.Count == 0) return;
            var camera = MapCamera();
            bool mapOn = GameData.UseMap && camera != null;
            foreach (var character in players)
            {
                if (character == null) continue;
                if (!markers.TryGetValue(character, out var marker))
                {
                    marker = Create(character);
                    if (marker == null) continue;
                    markers[character] = marker;
                }
                if (marker.Arrow == null) { markers.Remove(character); continue; }
                bool show = mapOn && character.Alive && character.gameObject.activeInHierarchy;
                if (marker.Arrow.activeSelf != show) marker.Arrow.SetActive(show);
                if (show) Place(marker, character, camera);
                // Keep the name tag up even when HandleNameTag isn't running this frame.
                var npc = character.GetComponent<NPC>();
                if (npc != null && npc.NamePlateTxt != null && character.Alive && !npc.NamePlateTxt.enabled) npc.NamePlateTxt.enabled = true;
            }
        }

        private static Camera MapCamera()
        {
            if (minimap == null) minimap = UnityEngine.Object.FindObjectOfType<Minimap>();
            return minimap != null && minimap.MapCam != null && minimap.MapCam.isActiveAndEnabled ? minimap.MapCam : null;
        }

        private static Marker Create(Character character)
        {
            var prefab = GameData.Misc?.NPCMapArrow;
            if (prefab == null) return null;
            var arrow = UnityEngine.Object.Instantiate(prefab, character.transform.position + Vector3.up, prefab.transform.rotation);
            arrow.name = "AR Co-op Map Arrow";
            var sprite = arrow.GetComponent<SpriteRenderer>();
            if (sprite != null)
            {
                sprite.color = Gold;
                sprite.sortingOrder += 5;
            }
            var marker = new Marker { Arrow = arrow, Sprite = sprite, BaseRotation = prefab.transform.rotation, BaseScale = arrow.transform.localScale };

            var labelObject = new GameObject("AR Co-op Map Name") { layer = arrow.layer };
            labelObject.transform.SetParent(arrow.transform, false);
            var label = labelObject.AddComponent<TextMeshPro>();
            var font = character.GetComponent<NPC>()?.NamePlateTxt?.font;
            if (font != null) label.font = font;
            label.text = Name(character);
            label.fontSize = 10f;
            label.color = Gold;
            label.outlineWidth = .25f;
            label.outlineColor = Color.black;
            label.alignment = TextAlignmentOptions.Center;
            label.enableWordWrapping = false;
            label.sortingOrder = (sprite != null ? sprite.sortingOrder : 0) + 1;
            marker.Label = label;
            marker.LabelUnitHeight = Mathf.Max(.01f, label.GetPreferredValues(label.text).y);
            return marker;
        }

        private static string Name(Character character)
        {
            foreach (var friend in CoopInvites.Friends())
                if (friend.Character == character) return friend.Name;
            return character.GetComponent<NPC>()?.NPCName ?? "Friend";
        }

        private static void Place(Marker marker, Character character, Camera camera)
        {
            float half = camera.orthographic ? camera.orthographicSize : Mathf.Max(10f, MapCamSize(minimap));
            var centre = camera.transform.position;
            var offset = character.transform.position - centre;
            offset.y = 0f;
            float edge = half * EdgeFraction;
            bool pinned = offset.magnitude > edge;
            float yaw;
            Vector3 position;
            if (pinned)
            {
                offset = offset.normalized * edge;
                yaw = Mathf.Atan2(offset.x, offset.z) * Mathf.Rad2Deg;
                position = new Vector3(centre.x + offset.x, GameData.PlayerControl.transform.position.y + 1f, centre.z + offset.z);
            }
            else
            {
                yaw = character.transform.eulerAngles.y;
                position = character.transform.position + Vector3.up;
            }
            // Map sizes grow as you zoom out, so the arrow and name grow with them and look the same size on screen.
            float zoom = Mathf.Max(.5f, half / 30f);
            var arrow = marker.Arrow.transform;
            arrow.position = position;
            arrow.rotation = Quaternion.Euler(0f, yaw, 0f) * marker.BaseRotation;
            arrow.localScale = marker.BaseScale * ArrowScale * zoom;
            if (marker.Sprite != null) marker.Sprite.color = pinned ? new Color(Gold.r, Gold.g, Gold.b, .8f) : Gold;

            // The name reads upright on the map whichever way the map is turned, just below the arrow.
            var label = marker.Label.transform;
            float height = half * 2f * LabelHeight;
            label.rotation = camera.transform.rotation;
            label.position = position - camera.transform.up * (height * 1.1f) + Vector3.up * .05f;
            var parentScale = arrow.lossyScale;
            float scale = height / marker.LabelUnitHeight;
            label.localScale = new Vector3(scale / Mathf.Max(1e-4f, parentScale.x), scale / Mathf.Max(1e-4f, parentScale.y),
                scale / Mathf.Max(1e-4f, parentScale.z));
        }

        private static void Remove(Character character)
        {
            if (markers.TryGetValue(character, out var marker) && marker.Arrow != null) UnityEngine.Object.Destroy(marker.Arrow);
            markers.Remove(character);
        }
    }
}
