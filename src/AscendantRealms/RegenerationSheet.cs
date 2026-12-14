using System;
using System.Linq;
using TMPro;
using UnityEngine;

namespace AscendantRealms
{
    internal sealed class RegenerationSheet : IDisposable
    {
        private readonly TMP_Text healthValue;
        private readonly TMP_Text[] originals;
        private readonly float[] opacity;
        private readonly TextMeshProUGUI combat;
        private readonly TextMeshProUGUI rested;
        private readonly TextMeshProUGUI spellCrit;
        private readonly TextMeshProUGUI meleeCrit;

        private RegenerationSheet(TMP_Text[] originals, TextMeshProUGUI combat, TextMeshProUGUI rested,
            TextMeshProUGUI spellCrit, TextMeshProUGUI meleeCrit)
        {
            healthValue = originals[0];
            this.originals = originals;
            opacity = originals.Select(text => text.alpha).ToArray();
            this.combat = combat;
            this.rested = rested;
            this.spellCrit = spellCrit;
            this.meleeCrit = meleeCrit;
            foreach (var text in originals) text.alpha = 0f;
        }

        internal static RegenerationSheet Create(TMP_Text health, TMP_Text mana)
        {
            if (GameData.PlayerInv?.InvWindow?.transform is not RectTransform window) return null;
            var texts = window.GetComponentsInChildren<TMP_Text>(true);
            var healthCaption = FindCaption(texts, "HP Regen");
            var manaCaption = FindCaption(texts, "MP Regen");
            if (healthCaption == null || manaCaption == null) return null;

            var combat = MakeRow(window, healthCaption, "Atlas Combat Regen");
            var rested = MakeRow(window, manaCaption, "Atlas Rested Regen");
            var attackCaption = FindCaption(texts, "Atk Bonus");
            var spellCrit = attackCaption == null ? null : MakeRow(window, attackCaption, "Atlas Spell Crit", 2f);
            var meleeCrit = attackCaption == null ? null : MakeRow(window, attackCaption, "Atlas Melee Crit", 1f);
            return new RegenerationSheet(new[] { health, mana, healthCaption, manaCaption }, combat, rested, spellCrit, meleeCrit);
        }

        private static TMP_Text FindCaption(TMP_Text[] texts, string label) =>
            texts.FirstOrDefault(text => text.isActiveAndEnabled && text.text.Trim().TrimEnd(':').Trim() == label);

        private static TextMeshProUGUI MakeRow(RectTransform window, TMP_Text caption, string name, float rise = 0f)
        {
            caption.ForceMeshUpdate();
            var source = caption.rectTransform;
            var parent = (RectTransform)source.parent;
            var bounds = caption.textBounds;
            var left = parent.InverseTransformPoint(source.TransformPoint(bounds.min));
            var center = parent.InverseTransformPoint(source.TransformPoint(bounds.center));
            var right = parent.InverseTransformPoint(window.TransformPoint(new Vector3(window.rect.xMax, 0f, 0f)));
            float height = Mathf.Abs(parent.InverseTransformVector(source.TransformVector(Vector3.up * source.rect.height)).y);
            float font = Mathf.Abs(parent.InverseTransformVector(source.TransformVector(Vector3.up * caption.fontSize)).y);

            var row = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI)).GetComponent<TextMeshProUGUI>();
            var rect = row.rectTransform;
            rect.SetParent(parent, false);
            rect.anchorMin = rect.anchorMax = parent.pivot;
            rect.pivot = new Vector2(0f, .5f);
            rect.anchoredPosition = new Vector2(left.x, center.y + font * rise);
            rect.sizeDelta = new Vector2(right.x - left.x - font * .7f, Mathf.Min(height, font * 1.3f));
            row.font = caption.font;
            row.fontSharedMaterial = caption.fontSharedMaterial;
            row.fontStyle = caption.fontStyle;
            row.color = caption.color;
            row.fontSize = font;
            row.enableAutoSizing = true;
            row.fontSizeMin = font * .5f;
            row.fontSizeMax = font * .82f;
            row.alignment = TextAlignmentOptions.MidlineLeft;
            row.enableWordWrapping = false;
            row.overflowMode = TextOverflowModes.Ellipsis;
            row.raycastTarget = false;
            return row;
        }

        internal bool Matches(TMP_Text value) => healthValue == value && combat != null && rested != null;

        internal void Show(Stats player, int combatHealth, int combatMana, int restedHealth, int restedMana)
        {
            bool shown = healthValue.gameObject.activeInHierarchy;
            combat.gameObject.SetActive(shown);
            rested.gameObject.SetActive(shown);
            SetValues(combat, "Combat", combatHealth, combatMana);
            SetValues(rested, "Rested", restedHealth, restedMana);
            if (spellCrit != null)
                SetText(spellCrit, $"Spell Crit · {CriticalChanceSheet.DirectSpell(player):0.##}%");
            if (meleeCrit != null)
                SetText(meleeCrit, $"Melee Crit · {CriticalChanceSheet.Melee(player):0.##}%");
        }

        private static void SetValues(TMP_Text row, string state, int health, int mana)
        {
            SetText(row, $"{state} · {health:N0} HP / {mana:N0} MP");
        }

        private static void SetText(TMP_Text row, string value)
        {
            if (row.text != value) row.SetText(value);
        }

        public void Dispose()
        {
            for (int i = 0; i < originals.Length; i++)
                if (originals[i] != null) originals[i].alpha = opacity[i];
            if (combat != null) UnityEngine.Object.Destroy(combat.gameObject);
            if (rested != null) UnityEngine.Object.Destroy(rested.gameObject);
            if (spellCrit != null) UnityEngine.Object.Destroy(spellCrit.gameObject);
            if (meleeCrit != null) UnityEngine.Object.Destroy(meleeCrit.gameObject);
        }
    }
}
