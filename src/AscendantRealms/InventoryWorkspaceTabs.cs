using System;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace AscendantRealms
{
    internal static class InventoryWorkspaceTabs
    {
        private static readonly (string Label, int Page, float Width)[] Workspaces =
        {
            ("Constellations", -1, 1.35f), ("Fusion", 0, .76f), ("Enchanting", 3, 1.10f), ("Stats", AscendantRealmsPlugin.StatsPage, .66f)
        };

        internal static GameObject Create(RectTransform inventoryWindow)
        {
            var template = FindCosmeticTab(inventoryWindow);
            if (template == null)
            {
                Debug.LogWarning("[AscendantRealms] Could not locate the native inventory tabs.");
                return null;
            }

            var native = (RectTransform)template.transform;
            var bar = new GameObject("Ascendant Realms inventory tabs", typeof(RectTransform)).GetComponent<RectTransform>();
            bar.SetParent(native.parent, false);
            bar.anchorMin = native.anchorMin;
            bar.anchorMax = native.anchorMax;
            bar.pivot = native.pivot;
            bar.sizeDelta = native.sizeDelta;
            bar.anchoredPosition = native.anchoredPosition;
            bar.SetSiblingIndex(native.GetSiblingIndex() + 1);
            float width = native.rect.width;
            float next = width * (1f - native.pivot.x) + 3f;
            foreach (var workspace in Workspaces)
            {
                var button = UnityEngine.Object.Instantiate(template, bar, false);
                button.name = workspace.Label;
                var rect = (RectTransform)button.transform;
                rect.anchorMin = native.pivot;
                rect.anchorMax = native.pivot;
                rect.pivot = native.pivot;
                rect.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, width * workspace.Width);
                rect.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, native.rect.height);
                var border = rect.Find("Image") as RectTransform;
                if (border != null)
                    border.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, rect.rect.width);
                rect.anchoredPosition = new Vector2(next + rect.rect.width * rect.pivot.x, 0f);
                next += rect.rect.width + 3f;
                var text = button.GetComponentInChildren<TMP_Text>(true);
                if (text != null) text.text = workspace.Label;
                else
                {
                    var legacyText = button.GetComponentInChildren<Text>(true);
                    if (legacyText != null) legacyText.text = workspace.Label;
                }
                button.onClick = new Button.ButtonClickedEvent();
                int page = workspace.Page;
                button.onClick.AddListener(() => AscendantRealmsPlugin.OpenInventoryWorkspace(page));
                button.interactable = true;
                button.gameObject.SetActive(true);
            }
            return bar.gameObject;
        }

        private static Button FindCosmeticTab(Transform inventory)
        {
            for (Transform scope = inventory; scope != null; scope = scope.parent)
            {
                var buttons = scope.GetComponentsInChildren<Button>(true);
                var cosmetic = buttons.FirstOrDefault(button => HasLabel(button, "Cosmetic") || HasLabel(button, "Cosmetics"));
                if (cosmetic != null && buttons.Any(button => HasLabel(button, "Equipment"))
                    && buttons.Any(button => HasLabel(button, "Ascension"))) return cosmetic;
                if (scope.GetComponent<Canvas>() != null) break;
            }
            return null;
        }

        private static bool HasLabel(Button button, string expected)
        {
            string label = button.GetComponentInChildren<TMP_Text>(true)?.text
                ?? button.GetComponentInChildren<Text>(true)?.text;
            return string.Equals(label?.Trim(), expected, StringComparison.OrdinalIgnoreCase);
        }
    }
}
