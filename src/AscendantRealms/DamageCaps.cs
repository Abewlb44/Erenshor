using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Emit;
using HarmonyLib;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private void InstallDamageCaps()
        {
            harmony.Patch(AccessTools.DeclaredMethod(typeof(SpellVessel), "ResolveSpell"),
                transpiler: PatchMethod(nameof(RemovePlayerSpellSnapshotCeiling)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Character), nameof(Character.MagicDamageMe)),
                transpiler: PatchMethod(nameof(RemovePlayerSpellHitCeiling)));
        }

        private static IEnumerable<CodeInstruction> RemovePlayerSpellSnapshotCeiling(IEnumerable<CodeInstruction> instructions)
        {
            var code = instructions.ToList();
            var source = AccessTools.DeclaredField(typeof(SpellVessel), "SpellSource");
            int compare = FindDamageCeiling(code);
            InsertRebirthCall(code, compare, nameof(SpellSnapshotCeiling), new CodeInstruction(OpCodes.Ldarg_0),
                new CodeInstruction(OpCodes.Ldfld, source));
            return code;
        }

        private static IEnumerable<CodeInstruction> RemovePlayerSpellHitCeiling(IEnumerable<CodeInstruction> instructions)
        {
            var code = instructions.ToList();
            InsertRebirthCall(code, FindDamageCeiling(code), nameof(DamageCeiling), new CodeInstruction(OpCodes.Ldarg_S, (byte)4));
            return code;
        }

        private static int FindDamageCeiling(List<CodeInstruction> code)
        {
            var matches = Enumerable.Range(2, code.Count - 2).Where(i => code[i - 2].LoadsConstant(15)
                && code[i - 1].opcode == OpCodes.Mul && (code[i].opcode == OpCodes.Ble || code[i].opcode == OpCodes.Ble_S)).ToArray();
            if (matches.Length != 1) throw new InvalidOperationException("Could not locate the native spell damage ceiling.");
            return matches[0];
        }

        private static int SpellSnapshotCeiling(int native, CastSpell caster) => DamageCeiling(native, caster?.MyChar);

        private static int DamageCeiling(int native, Character attacker) =>
            FusionTestSession.IsActive(RebirthBonuses.OwnerStats(attacker)) ? int.MaxValue : native;
    }
}
