using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace AscendantRealms
{
    internal static class HealingCriticals
    {
        internal const string NativeAscensionId = "29551128";
        private static Func<string, Character, int> heroicBonus;

        internal static bool Applies(Character caster) => caster != null && FusionTestSession.IsActive(caster.MyStats);

        internal static void Connect(Type provider, Harmony harmony)
        {
            var original = provider?.Assembly.GetType("ErenshorHeroicdifficulty.AA.AA.Patch_CriticalMind_HealCrit");
            var prefix = original == null ? null : AccessTools.DeclaredMethod(original, "Prefix");
            var bonus = provider == null ? null : AccessTools.DeclaredMethod(provider, "GetAARankBonusValue",
                new[] { typeof(string), typeof(Character) });
            if (prefix == null || bonus == null) return;
            harmony.Patch(prefix, prefix: new HarmonyMethod(typeof(HealingCriticals), nameof(UseStandaloneCrit)));
            heroicBonus = (Func<string, Character, int>)Delegate.CreateDelegate(typeof(Func<string, Character, int>), bonus);
            var passives = provider.Assembly.GetType("ErenshorHeroicdifficulty.AA.AA.Patch_HealingPassives_SpellHeal");
            var healPrefix = passives == null ? null : AccessTools.DeclaredMethod(passives, "Prefix");
            if (healPrefix != null)
                harmony.Patch(healPrefix, transpiler: new HarmonyMethod(typeof(HealingCriticals), nameof(ReplaceGiftLookup)));
        }

        private static bool UseStandaloneCrit(Character __1) => !Applies(__1);

        private static IEnumerable<CodeInstruction> ReplaceGiftLookup(IEnumerable<CodeInstruction> instructions)
        {
            var code = instructions.ToList();
            int gift = code.FindIndex(instruction => instruction.opcode == OpCodes.Ldstr && Equals(instruction.operand, "Healing Gift"));
            if (gift < 0 || gift + 2 >= code.Count || code[gift + 2].opcode != OpCodes.Call)
                throw new InvalidOperationException("Could not locate Heroic's independent Healing Gift roll.");
            code[gift + 2].operand = AccessTools.DeclaredMethod(typeof(HealingCriticals), nameof(GetLegacyGift));
            return code;
        }

        private static int GetLegacyGift(string name, Character caster) => Applies(caster) ? 0 : heroicBonus?.Invoke(name, caster) ?? 0;

        internal static void Disconnect() => heroicBonus = null;

        internal static (float Critical, float Exceptional) Chances(Character caster, bool nativeHealingAscension)
        {
            if (!Applies(caster)) return default;
            float rating = EquipmentEnchantments.RawBonus(caster.MyStats, EquipmentEnchantments.Kind.Precise);
            float progress = RebirthBonuses.Progress(caster.MyStats);
            float exceptional = Mathf.Clamp(RebirthBonuses.ExceptionalHeal(heroicBonus?.Invoke("Healing Gift", caster) ?? 0,
                progress), 0, 100);
            int native = nativeHealingAscension
                ? 20 * Mathf.Clamp(caster.MySkills?.GetAscensionRank(NativeAscensionId) ?? 0, 0, 3) : 0;
            return (Mathf.Clamp((rating + RebirthBonuses.CriticalChance(caster.MyStats)) * .25f + native
                + EquipmentEnchantments.Bonus(caster.MyStats, EquipmentEnchantments.Kind.Merciful), 0,
                RebirthBonuses.HealCriticalCap - exceptional), exceptional);
        }

        internal static float Roll(Character caster, bool nativeHealingAscension)
        {
            var (critical, exceptional) = Chances(caster, nativeHealingAscension);
            if (critical + exceptional <= 0f) return 1f;
            float roll = UnityEngine.Random.Range(0f, 100f);
            if (exceptional >= 100f || roll < exceptional) return 2f;
            return roll < exceptional + critical ? 1.5f : 1f;
        }

        internal static string Describe(Character caster, bool nativeHealingAscension)
        {
            var (critical, exceptional) = Chances(caster, nativeHealingAscension);
            if (critical > 0 && exceptional > 0) return $"Heal crit {critical:0.##}% · Exceptional heal {exceptional:0.##}%";
            if (exceptional > 0) return $"Exceptional heal {exceptional:0.##}%";
            return critical > 0 ? $"Heal crit {critical:0.##}%" : "";
        }
    }
}
