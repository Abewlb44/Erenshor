using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace AscendantRealms
{
    // The mod's own panels are drawn over the game's windows. While an item's or spell's text is open, those in its place step aside.
    internal static class HoverText
    {
        private static readonly AccessTools.FieldRef<ItemInfoWindow, GameObject> Window = AccessTools.FieldRefAccess<ItemInfoWindow, GameObject>("ParentWindow");
        private static readonly AccessTools.FieldRef<ItemInfoWindow, CompareEquipment> First = AccessTools.FieldRefAccess<ItemInfoWindow, CompareEquipment>("Compare1Script");
        private static readonly AccessTools.FieldRef<ItemInfoWindow, CompareEquipment> Second = AccessTools.FieldRefAccess<ItemInfoWindow, CompareEquipment>("Compare2Script");
        private static readonly List<Rect> Open = new List<Rect>();
        private static readonly Vector3[] Corners = new Vector3[4];
        private static int frame = -1;

        // In the coordinates of OnGUI.
        internal static bool Over(Rect area)
        {
            if (frame != Time.frameCount)
            {
                frame = Time.frameCount;
                Open.Clear();
                var items = GameData.ItemInfoWindow;
                if (items != null)
                {
                    Add(Window(items));
                    Add(First(items)?.gameObject);
                    Add(Second(items)?.gameObject);
                }
                Add(GameData.Misc?.SpellTT);
            }
            foreach (var one in Open) if (one.Overlaps(area)) return true;
            return false;
        }

        private static void Add(GameObject panel)
        {
            if (panel == null || !panel.activeInHierarchy || !(panel.transform is RectTransform rect)) return;
            rect.GetWorldCorners(Corners);
            var canvas = panel.GetComponentInParent<Canvas>()?.rootCanvas;
            var camera = canvas == null || canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
            Vector2 low = RectTransformUtility.WorldToScreenPoint(camera, Corners[0]), high = RectTransformUtility.WorldToScreenPoint(camera, Corners[2]);
            Open.Add(Rect.MinMaxRect(low.x, Screen.height - high.y, high.x, Screen.height - low.y));
        }
    }
}
