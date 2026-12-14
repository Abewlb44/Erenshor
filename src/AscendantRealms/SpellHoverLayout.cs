using System.Runtime.CompilerServices;
using TMPro;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private static readonly ConditionalWeakTable<TMP_Text, SpellHoverStyle> spellHoverStyles =
            new ConditionalWeakTable<TMP_Text, SpellHoverStyle>();

        private static void FitSpellHover()
        {
            var text = GameData.Misc?.SpellDesc;
            if (text == null) return;
            var native = spellHoverStyles.GetValue(text, value => new SpellHoverStyle(value));
            text.enableAutoSizing = true;
            text.fontSizeMax = native.AutoSize ? native.MaxSize : native.FontSize;
            text.fontSizeMin = text.fontSizeMax * .55f;
        }

        private static void ResetSpellHover()
        {
            if (active != null) active.hoveredHotkey = null;
            var text = GameData.Misc?.SpellDesc;
            if (text == null || !spellHoverStyles.TryGetValue(text, out var native)) return;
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

            internal SpellHoverStyle(TMP_Text text)
            {
                AutoSize = text.enableAutoSizing;
                FontSize = text.fontSize;
                MinSize = text.fontSizeMin;
                MaxSize = text.fontSizeMax;
            }
        }
    }
}
