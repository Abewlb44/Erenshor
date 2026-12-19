using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace AscendantRealms
{
    // The game ties each buff icon to a fixed status slot, so when an earlier buff ends its icon leaves a hole in the
    // row. Each frame this slides the shown icons left into the first places, in slot order, and parks empty ones at
    // the end (where this mod's own status icons are drawn). It only swaps the icons' places among themselves, so
    // any shift applied to the whole row (such as the ward bar) is kept.
    internal static class StatusRowCompactor
    {
        private static List<StatusEffectIcon> icons;
        private static readonly Dictionary<StatusEffectIcon, int> places = new Dictionary<StatusEffectIcon, int>();

        internal static void Tick()
        {
            var list = GameData.PlayerStats?.StatusIcons;
            if (list == null || list.Count < 2) return;
            if (!ReferenceEquals(list, icons) || places.Count != list.Count || places.Keys.Any(icon => icon == null))
            {
                icons = list;
                places.Clear();
                if (list.Any(icon => icon == null || icon.Icon == null)) { icons = null; return; }
                int place = 0;
                foreach (var icon in list.OrderBy(icon => icon.SlotIndex)) places[icon] = place++;
            }

            // Where each place currently is on screen.
            var positions = new Vector3[list.Count];
            foreach (var pair in places) positions[pair.Value] = pair.Key.transform.localPosition;

            int next = 0;
            var ordered = list.OrderBy(icon => icon.SlotIndex).ToList();
            foreach (var icon in ordered.Where(Shown)) Move(icon, next++, positions);
            foreach (var icon in ordered.Where(icon => !Shown(icon))) Move(icon, next++, positions);
        }

        private static bool Shown(StatusEffectIcon icon) => icon.Icon.enabled && icon.Icon.sprite != null;

        private static void Move(StatusEffectIcon icon, int place, Vector3[] positions)
        {
            if (places[icon] == place) return;
            places[icon] = place;
            icon.transform.localPosition = positions[place];
        }
    }
}
