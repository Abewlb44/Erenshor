using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace AscendantRealms
{
    // An aura item's own spell details (the game's "Hitpoints +20" lines) show the stats at the aura's current mastery,
    // in the game's wording, with the growth in brackets: "Hitpoints +26 (20+6)".
    internal sealed partial class FusionGameplay
    {
        // Spell fields whose aura value grows with mastery and Aura Potency (see WorldrootGameplay.LevelledAuraStats).
        private static readonly HashSet<string> LevelledAuraFields = new HashSet<string>
        {
            nameof(Spell.HP), nameof(Spell.AC), nameof(Spell.Str), nameof(Spell.Dex), nameof(Spell.End), nameof(Spell.Agi),
            nameof(Spell.Wis), nameof(Spell.Int), nameof(Spell.Cha), nameof(Spell.MR), nameof(Spell.ER), nameof(Spell.PR),
            nameof(Spell.VR), nameof(Spell.AtkRollModifier), nameof(Spell.DamageShield)
        };

        [System.ThreadStatic] private static Spell detailedAuraItem;

        private static void NoteDetailedAura(Spell __0, Item ___CurrentlyDisplaying)
        {
            var aura = ___CurrentlyDisplaying?.Aura;
            detailedAuraItem = aura != null && __0 != null && (__0 == aura || __0 == aura.StatusEffectToApply) ? aura : null;
        }

        private static IEnumerable<CodeInstruction> PatchAuraDetailStats(IEnumerable<CodeInstruction> instructions)
        {
            var formatInt = AccessTools.DeclaredMethod(typeof(ItemInfoWindow), "FormatMod", new[] { typeof(int) });
            var formatFloat = AccessTools.DeclaredMethod(typeof(ItemInfoWindow), "FormatMod", new[] { typeof(float) });
            var levelled = AccessTools.DeclaredMethod(typeof(FusionGameplay), nameof(FormatLevelledAuraStat));
            var levelledRate = AccessTools.DeclaredMethod(typeof(FusionGameplay), nameof(FormatLevelledAuraRate));
            bool dropPercent = false;
            FieldInfo lastField = null;
            int patched = 0;
            foreach (var code in instructions)
            {
                if (dropPercent && code.opcode == OpCodes.Ldstr && code.operand is string suffix && suffix.StartsWith("%"))
                {
                    dropPercent = false;
                    code.operand = suffix.Substring(1); // the rate text below carries its own % signs
                    yield return code;
                    continue;
                }
                if (code.opcode == OpCodes.Call && Equals(code.operand, formatFloat) && lastField != null
                    && (lastField.Name == nameof(Spell.Haste) || lastField.Name == nameof(Spell.percentLifesteal)))
                {
                    yield return new CodeInstruction(OpCodes.Call, levelledRate).WithLabels(code.labels);
                    dropPercent = true;
                    patched++;
                    lastField = null;
                    continue;
                }
                if (code.opcode == OpCodes.Call && Equals(code.operand, formatInt) && lastField != null
                    && LevelledAuraFields.Contains(lastField.Name))
                {
                    yield return new CodeInstruction(OpCodes.Ldstr, lastField.Name);
                    yield return new CodeInstruction(OpCodes.Call, levelled).WithLabels(code.labels);
                    patched++;
                    lastField = null;
                    continue;
                }
                lastField = code.opcode == OpCodes.Ldfld && code.operand is FieldInfo field && field.DeclaringType == typeof(Spell) ? field : null;
                yield return code;
            }
            if (patched < LevelledAuraFields.Count + 1) UnityEngine.Debug.LogWarning($"[AscendantRealms] Aura detail stats: only {patched} lines patched.");
        }

        private static string FormatLevelledAuraStat(ItemInfoWindow window, int amount, string field)
        {
            string vanilla = VanillaMod(amount);
            var aura = detailedAuraItem;
            if (aura == null || amount <= 0) return vanilla;
            int current = WorldrootGameplay.LevelledAuraAmount(aura, amount, GameData.PlayerStats);
            return current == amount ? vanilla : $"{VanillaMod(current)} ({amount}+{current - amount})";
        }

        private static string FormatLevelledAuraRate(ItemInfoWindow window, float amount)
        {
            var aura = detailedAuraItem;
            float current = aura == null || amount <= 0f ? amount : WorldrootGameplay.LevelledAuraRate(aura, amount, GameData.PlayerStats);
            return Mathf.Approximately(current, amount) ? VanillaRate(amount) + "%"
                : $"{VanillaRate(current)}% ({amount:0.#}%+{current - amount:0.#}%)";
        }

        // Same text as the game's private ItemInfoWindow.FormatMod(float).
        private static string VanillaRate(float value) => value > 0f ? $"<color=#00FF00>+{value:0.#}</color>"
            : value < 0f ? $"<color=#FF0000>{value:0.#}</color>" : "0";

        // Same text as the game's private ItemInfoWindow.FormatMod(int).
        private static string VanillaMod(int value) => value > 0 ? $"<color=#00FF00>+{value}</color>"
            : value < 0 ? $"<color=#FF0000>{value}</color>" : "0";
    }
}
