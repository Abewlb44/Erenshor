using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;

namespace AscendantRealms
{
    // "Cast Speed" under Haste on the character sheet: how much shorter the character's gear, Atlas and auras make its casts.
    // The nine rows of the column move a little closer together to make room for it.
    internal sealed class CastSpeedRow : IDisposable
    {
        private static readonly string[] Rows = { "Str", "End", "Dex", "Agi", "Int", "Wis", "Cha", "Res", "Haste" };

        private readonly TMP_Text haste, caption, value;
        private readonly List<(RectTransform Rect, Vector3 At)> moved = new List<(RectTransform, Vector3)>();

        private CastSpeedRow(TMP_Text haste, TMP_Text caption, TMP_Text value) { this.haste = haste; this.caption = caption; this.value = value; }

        internal bool Matches(TMP_Text shown) => haste == shown && value != null && caption != null;

        internal static CastSpeedRow Create(TMP_Text[] values)
        {
            var haste = values[Rows.Length - 1];
            if (values.Any(one => one == null) || GameData.PlayerInv?.InvWindow?.transform is not RectTransform window) return null;
            var texts = window.GetComponentsInChildren<TMP_Text>(true);
            var captions = Rows.Select(name => texts.FirstOrDefault(text => text.isActiveAndEnabled && text.text.Trim().TrimEnd(':').Trim() == name)).ToArray();
            var last = captions[Rows.Length - 1];
            if (last == null) return null;

            var caption = Copy(last, "Atlas Cast Speed Label");
            caption.text = "Cast Speed:";
            caption.enableWordWrapping = false;
            caption.overflowMode = TextOverflowModes.Overflow;
            caption.enableAutoSizing = false;
            caption.fontSize = last.fontSize * .66f;
            // The game keeps each number inside its label, so the copied label already has one.
            var value = haste.transform.IsChildOf(last.transform) ? caption.GetComponentsInChildren<TMP_Text>(true).FirstOrDefault(text => text != caption) : null;
            if (value != null) value.name = "Atlas Cast Speed";
            var row = new CastSpeedRow(haste, caption, value ?? Copy(haste, "Atlas Cast Speed"));

            var up = window.up;
            float Height(TMP_Text text) => Vector3.Dot(text.rectTransform.position, up);
            float step = (Height(values[0]) - Height(haste)) / (Rows.Length - 1);
            if (captions.All(one => one != null))
            {
                // The top row rises by half a row, the new one ends where Haste was.
                float closer = step * (Rows.Length - .5f) / Rows.Length;
                for (int i = 0; i < Rows.Length; i++)
                    foreach (var text in new[] { captions[i], values[i] })
                    {
                        var rect = text.rectTransform;
                        if (row.moved.Any(entry => entry.Rect == rect || rect.IsChildOf(entry.Rect))) continue;
                        row.moved.Add((rect, rect.localPosition));
                        rect.position += up * (step * .5f + i * (step - closer));
                    }
            }
            else
            {
                caption.rectTransform.position -= up * step;
                if (value == null) row.value.rectTransform.position -= up * step;
            }
            return row;
        }

        private static TMP_Text Copy(TMP_Text source, string name)
        {
            var copy = UnityEngine.Object.Instantiate(source.gameObject, source.transform.parent, false);
            copy.name = name;
            // Only the text: anything else on it belongs to the original.
            foreach (var other in copy.GetComponents<MonoBehaviour>()) if (other is not TMP_Text) UnityEngine.Object.Destroy(other);
            var text = copy.GetComponent<TMP_Text>();
            text.raycastTarget = false;
            return text;
        }

        internal void Show(Stats player)
        {
            string text = $"{WorldrootGameplay.CastSpeed(player):0.#}%";
            if (value.text != text) value.text = text;
        }

        public void Dispose()
        {
            foreach (var (rect, at) in moved) if (rect != null) rect.localPosition = at;
            if (caption != null) UnityEngine.Object.Destroy(caption.gameObject);
            if (value != null) UnityEngine.Object.Destroy(value.gameObject);
        }
    }
}
