using System;
using HarmonyLib;
using UnityEngine;

namespace AscendantRealms
{
    // Vanilla reloads a character's learned spells only when the spell's RequiredLevel is above 0, because no level-0
    // spell could be learned before. The mod's scrolls can teach some (Soluna's Solar Blessing and friends), so those
    // were saved, then silently dropped every time the character loaded or zoned. This puts back every saved spell
    // the load skipped.
    internal static class SavedSpellsKeeper
    {
        internal static void Install(Harmony harmony) =>
            harmony.Patch(AccessTools.DeclaredMethod(typeof(CharSelectManager), "LoadSpellsAndSkills"),
                postfix: new HarmonyMethod(typeof(SavedSpellsKeeper), nameof(RestoreSkipped)));

        private static void RestoreSkipped()
        {
            try
            {
                var saved = GameData.CurrentCharacterSlot?.CharacterSpells;
                var known = GameData.GM?.PlayerSpells?.KnownSpells;
                var database = GameData.SpellDatabase;
                if (saved == null || known == null || database == null) return;
                int restored = 0;
                foreach (string id in saved)
                {
                    if (string.IsNullOrEmpty(id)) continue;
                    var spell = database.GetSpellByID(id);
                    if (spell == null || spell.RequiredLevel > 0 || known.Contains(spell)) continue;
                    known.Add(spell);
                    restored++;
                }
                if (restored > 0) Debug.Log($"[AscendantRealms] Kept {restored} learned level-0 spell(s) that the game would have dropped on load.");
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[AscendantRealms] Could not restore saved spells: " + exception.Message);
            }
        }
    }
}
