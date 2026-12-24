using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private void InstallRebirthRolls()
        {
            harmony.Patch(AccessTools.DeclaredMethod(typeof(SpellVessel), "ResolveSpell"),
                transpiler: PatchMethod(nameof(PatchRebirthSpellCrit)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Stats), nameof(Stats.TickEffects), new[] { typeof(bool) }),
                transpiler: PatchMethod(nameof(PatchRebirthPeriodicCrit)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(PlayerCombat), "ShouldDualWield"),
                transpiler: PatchMethod(nameof(PatchRebirthDualWield)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(PlayerCombat), "GetAttackCount"),
                transpiler: PatchMethod(nameof(PatchRebirthExtraStrike)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(PlayerCombat), "GetOffhandAttackCount"),
                transpiler: PatchMethod(nameof(PatchRebirthOffhandStrike)));
            foreach (var method in AccessTools.GetDeclaredMethods(typeof(Stats)).Where(
                m => m.Name == "CheckProc" || m.Name == "CheckSEProcsOnly"))
                harmony.Patch(method, transpiler: PatchMethod(nameof(PatchRebirthWeaponProc)));
        }

        private static IEnumerable<CodeInstruction> PatchRebirthSpellCrit(IEnumerable<CodeInstruction> instructions)
        {
            var code = instructions.ToList();
            var range = AccessTools.DeclaredMethod(typeof(UnityEngine.Random), nameof(UnityEngine.Random.Range),
                new[] { typeof(float), typeof(float) });
            int roll = Enumerable.Range(5, code.Count - 5).SingleOrDefault(i => code[i].Calls(range)
                && code[i - 2].opcode == OpCodes.Ldc_R4 && Equals(code[i - 2].operand, 1.1f)
                && Equals(code[i - 1].operand, 1.3f));
            if (roll < 5 || !code[roll - 5].Branches(out _))
                throw new InvalidOperationException("Could not locate the native direct-spell critical roll.");
            int proficiency = code.FindIndex(i => i.opcode == OpCodes.Ldstr && Equals(i.operand, ArcaneProficiencySkillId));
            int threshold = code.FindLastIndex(proficiency, i => i.opcode == OpCodes.Bge_Un || i.opcode == OpCodes.Bge_Un_S);
            if (proficiency <= 0 || threshold < 1 || code[threshold - 1].opcode != OpCodes.Mul)
                throw new InvalidOperationException("Could not locate the native direct-spell critical chance.");
            var field = AccessTools.DeclaredField(typeof(SpellVessel), "SpellSource");
            InsertRebirthCall(code, roll + 1, nameof(BoostNativeSpellCritical), new CodeInstruction(OpCodes.Ldarg_0),
                new CodeInstruction(OpCodes.Ldfld, field));
            InsertRebirthCall(code, roll - 5, nameof(AddNativeSpellCritical), new CodeInstruction(OpCodes.Ldarg_0),
                new CodeInstruction(OpCodes.Ldfld, field));
            InsertRebirthCall(code, threshold, nameof(CapNativeDirectCritical), new CodeInstruction(OpCodes.Ldarg_0),
                new CodeInstruction(OpCodes.Ldfld, field));
            return code;
        }

        private static bool AddNativeSpellCritical(bool native, CastSpell caster) =>
            native || RebirthBonuses.RollExtraSpellCritical(caster?.MyChar?.MyStats);
        private static float BoostNativeSpellCritical(float multiplier, CastSpell caster)
        {
            // Only reached when the spell is critical.
            if (caster?.MyChar != null && caster.MyChar == GameData.PlayerStats?.Myself) BossBoons.NativeCritical();
            return RebirthBonuses.CriticalMultiplier(multiplier, caster?.MyChar?.MyStats);
        }
        private static float CapNativeDirectCritical(float threshold, CastSpell caster) =>
            RebirthBonuses.DirectNativeCriticalThreshold(threshold, caster?.MyChar?.MyStats);

        private static IEnumerable<CodeInstruction> PatchRebirthPeriodicCrit(IEnumerable<CodeInstruction> instructions)
        {
            var code = instructions.ToList();
            int id = code.FindIndex(i => i.opcode == OpCodes.Ldstr && Equals(i.operand, CriticalDotsAscensionId));
            int compare = code.FindIndex(id + 1, i => i.opcode == OpCodes.Bge_Un || i.opcode == OpCodes.Bge_Un_S);
            int multiplier = code.FindIndex(compare + 1, i => i.opcode == OpCodes.Ldc_R4 && Equals(i.operand, 1.5f));
            if (id < 4 || compare < 0 || multiplier < 0 || !code[id - 4].IsLdloc())
                throw new InvalidOperationException("Could not locate the native damage tick critical roll.");
            CodeInstruction Index() => new CodeInstruction(code[id - 4].opcode, code[id - 4].operand);
            InsertRebirthCall(code, multiplier + 1, nameof(BoostPeriodicCritical), new CodeInstruction(OpCodes.Ldarg_0), Index());
            InsertRebirthCall(code, compare, nameof(AddPeriodicCriticalChance), new CodeInstruction(OpCodes.Ldarg_0), Index());
            return code;
        }

        private static float AddPeriodicCriticalChance(float chance, Stats target, int index)
        {
            var source = target.StatusEffects[index].Owner;
            return Mathf.Min(RebirthBonuses.DotCriticalCap, chance
                + RebirthBonuses.CriticalChance(RebirthBonuses.OwnerStats(source))
                + WorldrootGameplay.SpellCriticalChance(source?.MyStats));
        }

        private static float BoostPeriodicCritical(float multiplier, Stats target, int index)
        {
            var source = target.StatusEffects[index].Owner;
            return RebirthBonuses.CriticalMultiplier(multiplier, source?.MyStats, RebirthBonuses.OwnerStats(source));
        }

        private static IEnumerable<CodeInstruction> PatchRebirthDualWield(IEnumerable<CodeInstruction> instructions)
        {
            var code = instructions.ToList();
            var level = AccessTools.Field(typeof(Stats), nameof(Stats.Level));
            int compare = code.FindIndex(i => i.LoadsField(level)) + 1;
            if (compare < 2 || !code[compare].Branches(out _)) throw new InvalidOperationException("Could not locate dual-wield odds.");
            return ReplacePlayerRoll(code, compare, nameof(RollRebirthDualWield));
        }

        private static IEnumerable<CodeInstruction> PatchRebirthExtraStrike(IEnumerable<CodeInstruction> instructions)
        {
            var code = instructions.ToList();
            var level = AccessTools.Field(typeof(Stats), nameof(Stats.Level));
            int compare = code.FindIndex(i => i.LoadsField(level)) + 1;
            if (compare < 5 || !(code[compare].opcode == OpCodes.Blt || code[compare].opcode == OpCodes.Blt_S)
                || !code[compare - 5].IsLdloc())
                throw new InvalidOperationException("Could not locate the learned double-attack odds.");
            InsertRebirthCall(code, compare, nameof(RollRebirthExtraStrike), new CodeInstruction(code[compare - 5].opcode,
                code[compare - 5].operand), new CodeInstruction(OpCodes.Ldarg_0),
                new CodeInstruction(OpCodes.Ldfld, AccessTools.Field(typeof(PlayerCombat), "myStats")));
            code[compare + 4].opcode = OpCodes.Brtrue;
            return code;
        }

        private static IEnumerable<CodeInstruction> ReplacePlayerRoll(List<CodeInstruction> code, int compare, string helper)
        {
            InsertRebirthCall(code, compare, helper, new CodeInstruction(OpCodes.Ldarg_0),
                new CodeInstruction(OpCodes.Ldfld, AccessTools.Field(typeof(PlayerCombat), "myStats")));
            code[compare + 3].opcode = OpCodes.Brfalse;
            return code;
        }

        private static bool RollRebirthDualWield(int nativeRoll, int level, Stats stats) =>
            RollRebirthWeaponChance(nativeRoll, level, 40, stats, dualWield: true);
        private static bool RollRebirthExtraStrike(int nativeRoll, int level, int range, Stats stats) =>
            RollRebirthWeaponChance(nativeRoll, level, range, stats, dualWield: false);

        private static bool RollRebirthWeaponChance(int nativeRoll, int threshold, int denominator, Stats stats, bool dualWield)
        {
            float progress = RebirthBonuses.Progress(stats);
            float flurry = dualWield ? 0f : EquipmentEnchantments.Bonus(stats, EquipmentEnchantments.Kind.Flurry);
            if (progress <= 0f && flurry <= 0f || denominator <= 0) return nativeRoll < threshold;
            float chance = Mathf.Clamp(threshold * 100f / denominator, 0f, 100f);
            float extra = dualWield ? RebirthBonuses.DualWield(chance, progress) : Mathf.Min(100f, RebirthBonuses.ExtraStrike(chance, progress) + flurry);
            // Preserve earned native odds; the extra rebirth roll observes the cap without lowering an existing class chance.
            return nativeRoll < threshold || (extra > chance && UnityEngine.Random.value < (extra - chance) / (100f - chance));
        }

        private static IEnumerable<CodeInstruction> PatchRebirthOffhandStrike(IEnumerable<CodeInstruction> instructions)
        {
            var code = instructions.ToList();
            int compare = code.FindIndex(i => i.LoadsField(AccessTools.Field(typeof(Stats), nameof(Stats.Level)))) + 1;
            if (compare < 5 || !code[compare - 5].LoadsConstant(40) || !code[compare].Branches(out _))
                throw new InvalidOperationException("Could not locate the native offhand strike odds.");
            InsertRebirthCall(code, compare, nameof(RollRebirthExtraStrike), new CodeInstruction(OpCodes.Ldc_I4, 40),
                new CodeInstruction(OpCodes.Ldarg_0), new CodeInstruction(OpCodes.Ldfld, AccessTools.Field(typeof(PlayerCombat), "myStats")));
            code[compare + 4].opcode = OpCodes.Brtrue;
            return code;
        }

        private static IEnumerable<CodeInstruction> PatchRebirthWeaponProc(IEnumerable<CodeInstruction> instructions)
        {
            var code = instructions.ToList();
            var weapon = AccessTools.DeclaredField(typeof(Item), nameof(Item.WeaponProcChance));
            var status = AccessTools.DeclaredField(typeof(Spell), nameof(Spell.AddProcChance));
            for (int i = code.Count - 1; i >= 0; i--)
            {
                if (code[i].LoadsField(weapon) && code[i + 4].opcode == OpCodes.Mul)
                    InsertRebirthCall(code, i + 5, nameof(ApplyRebirthProcChance), new CodeInstruction(OpCodes.Ldarg_0));
                if (code[i].LoadsField(status))
                {
                    int afterAura = (code[i + 2].operand as System.Reflection.MethodInfo)?.Name == "ApplyAuraProc" ? i + 3 : i + 1;
                    InsertRebirthCall(code, afterAura, nameof(ApplyRebirthStatusProcChance), new CodeInstruction(OpCodes.Ldarg_0));
                }
            }
            return code;
        }

        private static float ApplyRebirthProcChance(float chance, Stats stats) =>
            RebirthBonuses.ProcChance(chance, RebirthBonuses.Progress(stats));
        private static int ApplyRebirthStatusProcChance(int chance, Stats stats) =>
            Mathf.RoundToInt(ApplyRebirthProcChance(chance, stats));

        private static void InsertRebirthCall(List<CodeInstruction> code, int index, string name, params CodeInstruction[] arguments)
        {
            arguments[0].labels.AddRange(code[index].labels);
            code[index].labels.Clear();
            code.InsertRange(index, arguments);
            code.Insert(index + arguments.Length, new CodeInstruction(OpCodes.Call, AccessTools.DeclaredMethod(typeof(FusionGameplay), name)));
        }
    }
}
