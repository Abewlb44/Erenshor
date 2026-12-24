using System.Linq;
using System.Runtime.CompilerServices;
using TMPro;
using UnityEngine;

namespace AscendantRealms
{
    // The spell hover box: a text too long for it gets a wider, taller box in a readable size instead of being cut off.
    internal sealed partial class FusionGameplay
    {
        private const float HoverTextWidth = 224f, HoverTextSize = 12f;

        private static readonly ConditionalWeakTable<TMP_Text, SpellHoverStyle> spellHoverStyles =
            new ConditionalWeakTable<TMP_Text, SpellHoverStyle>();

        private static void FitSpellHover()
        {
            var text = GameData.Misc?.SpellDesc;
            if (text == null) return;
            if (!spellHoverStyles.TryGetValue(text, out var native)) spellHoverStyles.Add(text, native = new SpellHoverStyle(text));
            native.RestoreBox();
            float largest = native.AutoSize ? native.MaxSize : native.FontSize;
            text.enableAutoSizing = false;
            text.fontSize = largest;
            var box = text.rectTransform;
            bool fits = text.GetPreferredValues(text.text, box.rect.width, 0f).y <= box.rect.height;
            if (!fits) largest = Mathf.Min(largest, HoverTextSize);
            if (!fits && native.Box != null)
            {
                text.fontSize = largest;
                var frame = native.Box;
                float scale = Mathf.Max(.01f, frame.lossyScale.y), half = frame.rect.height * scale / 2f, middle = frame.position.y;
                // Away from the icon under the pointer, and never past the edge of the screen.
                bool below = (active?.hoveredHotkey != null ? active.hoveredHotkey.transform.position.y : Input.mousePosition.y) > middle;
                float room = Mathf.Max(0f, below ? middle - half : Screen.height - middle - half) / scale - 4f;
                float extra = Mathf.Clamp(text.GetPreferredValues(text.text, HoverTextWidth, 0f).y + 4f - box.rect.height, 0f, Mathf.Max(0f, room));
                native.Grow(HoverTextWidth, extra, below);
                // The estimate runs high for long texts: close the gap it would leave.
                text.ForceMeshUpdate();
                if (extra > 0f && !text.isTextOverflowing)
                    native.Grow(HoverTextWidth, Mathf.Clamp(text.textBounds.size.y + 8f - (box.rect.height - extra), 0f, extra), below);
            }
            text.enableAutoSizing = true;
            text.fontSizeMax = largest;
            text.fontSizeMin = largest * .55f;
        }

        // Giving the box its own size back also puts it back where it opened: the game had already moved it off the screen.
        private static void CloseSpellHover()
        {
            ResetSpellHover();
            if (GameData.Misc?.SpellTT != null) GameData.Misc.SpellTT.transform.position = new Vector3(-1000f, 0f, -1000f);
        }

        private static void ResetSpellHover()
        {
            if (active != null) active.hoveredHotkey = active.pointedHotkey = null;
            var text = GameData.Misc?.SpellDesc;
            if (text == null || !spellHoverStyles.TryGetValue(text, out var native)) return;
            native.RestoreBox();
            text.enableAutoSizing = native.AutoSize;
            text.fontSizeMin = native.MinSize;
            text.fontSizeMax = native.MaxSize;
            text.fontSize = native.FontSize;
            spellHoverStyles.Remove(text);
        }

        private sealed class SpellHoverStyle
        {
            internal readonly bool AutoSize;
            internal readonly float FontSize, MinSize, MaxSize;
            internal readonly RectTransform Box;
            private readonly RectTransform text;
            private readonly Vector2 place;
            private readonly (RectTransform Part, Vector2 Size, Vector2 At)[] parts;
            private bool grown;

            internal SpellHoverStyle(TMP_Text text)
            {
                AutoSize = text.enableAutoSizing;
                FontSize = text.fontSize;
                MinSize = text.fontSizeMin;
                MaxSize = text.fontSizeMax;
                this.text = text.rectTransform;
                Box = GameData.Misc.SpellTT == null ? null : GameData.Misc.SpellTT.transform as RectTransform;
                if (Box == null || this.text.parent != Box) { Box = null; return; }
                place = Box.anchoredPosition;
                parts = Box.Cast<Transform>().OfType<RectTransform>().Append(Box).Select(part => (part, part.sizeDelta, part.anchoredPosition)).ToArray();
            }

            internal void Grow(float width, float extra, bool down)
            {
                grown = true;
                var frame = parts[parts.Length - 1].Size;
                foreach (var (part, size, at) in parts)
                {
                    if (part == Box) continue;
                    if (part == text) part.sizeDelta = new Vector2(width, size.y + extra);
                    else if (size.y >= frame.y - 1f) part.sizeDelta = size + new Vector2(0f, extra);
                    else part.anchoredPosition = at + new Vector2(0f, at.y > parts.First(one => one.Part == text).At.y ? extra / 2f : -extra / 2f);
                }
                Box.sizeDelta = frame + new Vector2(0f, extra);
                Box.anchoredPosition = place + new Vector2(0f, down ? -extra / 2f : extra / 2f);
            }

            internal void RestoreBox()
            {
                if (!grown || Box == null) return;
                grown = false;
                foreach (var (part, size, at) in parts)
                    if (part != null) { part.sizeDelta = size; part.anchoredPosition = at; }
            }
        }
    }
}
