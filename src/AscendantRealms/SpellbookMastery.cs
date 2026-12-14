using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private readonly Dictionary<SpellbookSlot, SpellExperienceBar> spellbookBars = new Dictionary<SpellbookSlot, SpellExperienceBar>();
        private readonly HashSet<string> changedSpellbookExperience = new HashSet<string>(StringComparer.Ordinal);
        private AccessTools.FieldRef<SpellBook, SpellbookSlot> getSelectedSpellbookSlot;

        private sealed class SpellExperienceBar
        {
            internal string Key;
            internal Image Track;
            internal Image Fill;

            internal void Show((int Level, int Progress, int Next) progress)
            {
                float fraction = progress.Next == 0 ? 1f : (float)progress.Progress / progress.Next;
                Fill.rectTransform.anchorMax = new Vector2(Mathf.Clamp01(fraction), 1f);
                Fill.enabled = fraction > 0;
            }
        }

        private void InstallSpellbookMasteryHooks()
        {
            getSelectedSpellbookSlot = AccessTools.FieldRefAccess<SpellBook, SpellbookSlot>("CurrentSelection");
            harmony.Patch(AccessTools.DeclaredMethod(typeof(SpellBook), "Update"),
                postfix: PatchMethod(nameof(UpdateSpellbookRebirth)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(SpellbookSlot), "AssignSpell", new[] { typeof(Spell) }),
                postfix: PatchMethod(nameof(ShowSpellbookExperienceBar)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(SpellbookSlot), "ClearSpell", Type.EmptyTypes),
                postfix: PatchMethod(nameof(ClearSpellbookExperienceBar)));
        }

        private static void ShowSpellbookExperienceBar(SpellbookSlot __instance, Spell __0, bool ___HKOnly, Image ___SlotGraphic)
        {
            var game = active;
            if (___HKOnly || game == null || ___SlotGraphic == null) return;
            string key = MasteryKey(__0);
            if (key == null || game.GetLedger(GameData.PlayerStats) == null)
            {
                ClearSpellbookExperienceBar(__instance);
                return;
            }

            if (!game.spellbookBars.TryGetValue(__instance, out var bar) || bar.Track == null)
            {
                var track = CreateSpellbookBarImage("Spell XP", ___SlotGraphic.rectTransform, new Color32(20, 26, 43, 255));
                track.rectTransform.anchorMin = Vector2.zero;
                track.rectTransform.anchorMax = Vector2.right;
                track.rectTransform.offsetMin = new Vector2(1f, 1f);
                track.rectTransform.offsetMax = new Vector2(-1f, 5f);
                var fill = CreateSpellbookBarImage("Progress", track.rectTransform, new Color32(242, 182, 63, 255));
                fill.rectTransform.anchorMin = Vector2.zero;
                fill.rectTransform.offsetMin = Vector2.zero;
                fill.rectTransform.offsetMax = Vector2.zero;
                bar = new SpellExperienceBar { Track = track, Fill = fill };
                game.spellbookBars[__instance] = bar;
            }

            bar.Key = key;
            bar.Track.gameObject.SetActive(true);
            bar.Show(game.currentMastery?.Progress(key) ?? SpellMasteryBook.ProgressAt(0));
        }

        private static Image CreateSpellbookBarImage(string name, RectTransform parent, Color color)
        {
            var image = new GameObject(name, typeof(RectTransform), typeof(Image)).GetComponent<Image>();
            image.rectTransform.SetParent(parent, false);
            image.color = color;
            image.raycastTarget = false;
            return image;
        }

        private static void ClearSpellbookExperienceBar(SpellbookSlot __instance)
        {
            if (active == null || !active.spellbookBars.TryGetValue(__instance, out var bar)) return;
            bar.Key = null;
            if (bar.Track != null) bar.Track.gameObject.SetActive(false);
        }

        private void RefreshSpellbookMastery()
        {
            if (changedSpellbookExperience.Count == 0) return;
            var book = GameData.PlayerSpellBook;
            bool open = book != null && book.Spellbook != null && book.Spellbook.activeInHierarchy;
            var selected = open ? getSelectedSpellbookSlot(book) : null;
            bool refreshSelected = false;
            List<SpellbookSlot> destroyed = null;
            foreach (var entry in spellbookBars)
            {
                if (entry.Key == null)
                {
                    if (destroyed == null) destroyed = new List<SpellbookSlot>();
                    destroyed.Add(entry.Key);
                    continue;
                }
                var bar = entry.Value;
                if (bar.Key == null || bar.Track == null || !changedSpellbookExperience.Contains(bar.Key)) continue;
                bar.Show(currentMastery?.Progress(bar.Key) ?? SpellMasteryBook.ProgressAt(0));
                if (entry.Key == selected) refreshSelected = true;
            }
            if (destroyed != null)
                foreach (var slot in destroyed) spellbookBars.Remove(slot);
            changedSpellbookExperience.Clear();
            if (refreshSelected) selected.ToggleSelect(true);
        }
    }
}
