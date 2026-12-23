using System;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private Button spellbookReset;
        private TMP_Text spellbookResetLabel;
        private Stats confirmingResetFor;

        private static void UpdateSpellbookRebirth(SpellBook __instance) => active?.UpdateRebirthAction(__instance);

        private void UpdateRebirthAction(SpellBook book)
        {
            if (book != GameData.PlayerSpellBook) return;
            var player = GameData.PlayerStats;
            bool available = book.Spellbook != null && book.Spellbook.activeInHierarchy && CanResetAllSpells(player);
            if (!available || confirmingResetFor != player) confirmingResetFor = null;
            if (available && spellbookReset == null) AddResetButton(book);
            if (spellbookReset == null) return;
            if (spellbookReset.gameObject.activeSelf != available) spellbookReset.gameObject.SetActive(available);
            if (!available) return;
            string label = confirmingResetFor != null ? "Confirm Level & Gear Reset" : "Character Rebirth";
            if (spellbookResetLabel.text != label) spellbookResetLabel.text = label;
        }

        private void AddResetButton(SpellBook book)
        {
            var hotkey = book.Spellbook.GetComponentsInChildren<Button>(true).FirstOrDefault(button =>
                Enumerable.Range(0, button.onClick.GetPersistentEventCount())
                    .Any(index => button.onClick.GetPersistentMethodName(index) == nameof(SpellBook.StartHotkey))
                || string.Equals(button.GetComponentInChildren<TMP_Text>(true)?.text, "Make Hotkey", StringComparison.OrdinalIgnoreCase));
            var action = new GameObject("Reset All Spells", typeof(RectTransform), typeof(Image), typeof(Button));
            action.layer = book.Spellbook.layer;
            var rect = (RectTransform)action.transform;
            rect.SetParent(book.Spellbook.transform, false);
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(1f, 0f);
            rect.sizeDelta = new Vector2(218f, 34f);
            rect.anchoredPosition = new Vector2(-14f, 9f);

            var image = action.GetComponent<Image>();
            var native = hotkey?.targetGraphic as Image;
            if (native != null)
            {
                image.sprite = native.sprite;
                image.type = native.type;
                image.color = native.color;
            }
            else image.color = new Color32(54, 57, 78, 255);

            var label = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI));
            label.layer = action.layer;
            var labelRect = (RectTransform)label.transform;
            labelRect.SetParent(rect, false);
            labelRect.anchorMin = Vector2.zero;
            labelRect.anchorMax = Vector2.one;
            labelRect.offsetMin = new Vector2(5f, 2f);
            labelRect.offsetMax = new Vector2(-5f, -2f);
            spellbookResetLabel = label.GetComponent<TMP_Text>();
            var sourceLabel = hotkey?.GetComponentInChildren<TMP_Text>(true);
            if (sourceLabel != null) spellbookResetLabel.font = sourceLabel.font;
            spellbookResetLabel.alignment = TextAlignmentOptions.Center;
            spellbookResetLabel.fontSize = 17f;
            spellbookResetLabel.color = new Color32(255, 231, 183, 255);
            spellbookResetLabel.raycastTarget = false;

            var button = action.GetComponent<Button>();
            button.targetGraphic = image;
            if (hotkey != null) button.colors = hotkey.colors;
            button.onClick.AddListener(() =>
            {
                var player = GameData.PlayerStats;
                if (!CanResetAllSpells(player)) return;
                if (confirmingResetFor == player)
                {
                    confirmingResetFor = null;
                    ResetAllSpells(player);
                }
                else
                {
                    confirmingResetFor = player;
                    LogSpellProgress("Confirm to reset your character to level 1 and spells to level 0, and delete gear and ordinary backpack items.");
                }
                UpdateRebirthAction(book);
            });
            spellbookReset = button;
        }
    }
}
