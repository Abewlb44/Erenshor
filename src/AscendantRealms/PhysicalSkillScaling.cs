using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace AscendantRealms
{
    // Vanilla physical skills, for every class, scale with Strength and weapon damage like physical spells do.
    // Vanilla builds a skill's hit three ways: a fixed power times level (Kick, Shield Bash, Stunning Strike...),
    // a share of weapon damage (Backstab-style), or a normal weapon swing. The swing already counts Strength and the
    // weapon; the weapon share gains Strength; the fixed-power skills gain the full physical spell bonus.
    internal sealed partial class FusionGameplay
    {
        private static Skill physicalSkillInUse;
        private static Character physicalSkillUser;
        private static int physicalSkillDepth;
        internal static int LastSkillStrengthBonus;

        private void InstallPhysicalSkillScaling()
        {
            foreach (var method in AccessTools.GetDeclaredMethods(typeof(UseSkill)).Where(method => method.Name is "DoSkill" or "DoSkillNoChecks"))
                harmony.Patch(method, prefix: PatchMethod(nameof(BeginPhysicalSkill)), finalizer: PatchMethod(nameof(EndPhysicalSkill)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Character), nameof(Character.DamageMe)),
                prefix: PatchMethod(nameof(AddSkillStrength)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(UseSkill), nameof(UseSkill.DoSkill), new[] { typeof(Skill), typeof(Character) }),
                transpiler: PatchMethod(nameof(UseUpgradedAreaSwing)));
        }

        // Vanilla swings Cleave with the weapon's base damage, so blessing, fusing or tiering the weapon did nothing for it.
        // The player's area swings take the upgraded damage every other swing uses.
        internal static int AreaSwingWeapon(Inventory inventory)
        {
            int plain = inventory.MH.MyItem.WeaponDmg;
            return inventory == GameData.PlayerInv && FusionTestSession.IsActive(GameData.PlayerStats) ? Math.Max(plain, inventory.MHDmg) : plain;
        }

        private static IEnumerable<CodeInstruction> UseUpgradedAreaSwing(IEnumerable<CodeInstruction> instructions)
        {
            var code = instructions.ToList();
            var hand = AccessTools.Field(typeof(Inventory), "MH");
            var item = AccessTools.Field(typeof(ItemIcon), "MyItem");
            var damage = AccessTools.Field(typeof(Item), "WeaponDmg");
            // The same three reads followed by a zero only ask whether a weapon is equipped.
            var found = Enumerable.Range(0, code.Count - 3).Where(i => code[i].LoadsField(hand) && code[i + 1].LoadsField(item)
                && code[i + 2].LoadsField(damage) && !code[i + 3].LoadsConstant(0)).ToArray();
            if (found.Length != 1) throw new InvalidOperationException($"Could not locate the weapon damage of area swings ({found.Length}).");
            code[found[0]].opcode = OpCodes.Call;
            code[found[0]].operand = AccessTools.DeclaredMethod(typeof(FusionGameplay), nameof(AreaSwingWeapon));
            code.RemoveRange(found[0] + 1, 2);
            return code;
        }

        private static void BeginPhysicalSkill(object[] __args, Character ___MyChar)
        {
            if (physicalSkillDepth++ > 0) return;
            physicalSkillInUse = __args?.OfType<Skill>().FirstOrDefault();
            physicalSkillUser = ___MyChar;
        }

        private static Exception EndPhysicalSkill(Exception __exception)
        {
            if (--physicalSkillDepth <= 0)
            {
                physicalSkillDepth = 0;
                physicalSkillInUse = null;
                physicalSkillUser = null;
            }
            return __exception;
        }

        internal static float SkillStrengthBonus(Stats user, Skill skill)
        {
            if (user == null || skill == null || skill.DmgType != GameData.DamageType.Physical) return 0f;
            float bonus = skill.ScaleOffWeapon && skill.PercentDmg == 0f ? 0f
                : skill.PercentDmg != 0f ? .6f * Math.Max(0, user.GetCurrentStr())
                : PhysicalSpellFlat(user, periodic: false);
            return skill.AESkill ? bonus * .6f : bonus;
        }

        [HarmonyPriority(Priority.High)]
        private static void AddSkillStrength(Character __instance, ref int __0, GameData.DamageType __2, Character __3)
        {
            var skill = physicalSkillInUse;
            if (skill == null || __0 <= 0 || __2 != GameData.DamageType.Physical || __3 == null || __3 != physicalSkillUser
                || __instance == __3 || !FusionTestSession.IsActive(__3.MyStats)) return;
            LastSkillStrengthBonus = Mathf.RoundToInt(SkillStrengthBonus(__3.MyStats, skill));
            __0 += LastSkillStrengthBonus;
            int signature = DungeonLoot.SignatureSkillBonus(__3.MyStats, skill);
            if (signature > 0) __0 = Mathf.RoundToInt(__0 * (1f + signature / 100f));
        }
    }
}
