using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Emit;
using HarmonyLib;
using TMPro;
using UnityEngine;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private void InstallCombatSoftCaps()
        {
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Character), "CheckResistAmount"),
                postfix: PatchMethod(nameof(ApplyPlayerResistanceCap)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(NPC), "CheckTargetInnateAvoidance"),
                transpiler: PatchMethod(nameof(PatchAvoidanceRolls)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(CalcStats), "UpdateDisplayStats"),
                postfix: PatchMethod(nameof(UpdateArmorCapDisplay)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(CalcStats), "Update"),
                postfix: PatchMethod(nameof(RefreshVisibleArmorCap)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Stats), nameof(Stats.GetCurrentAC)),
                postfix: PatchMethod(nameof(AddMasteryArmor)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Stats), "MitigatePhysical"),
                prefix: PatchMethod(nameof(BypassStonebreakArmor)),
                transpiler: PatchMethod(nameof(PatchArmorMitigation)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Stats), nameof(Stats.CalcStats)),
                postfix: PatchMethod(nameof(ApplySummonMasteryStats)));
        }

        private static bool BypassStonebreakArmor(Stats __instance, int __0, ref int __result)
        {
            if (active?.stonebreakPierceTarget != __instance) return true;
            __result = __0;
            return false;
        }

        private static void AddMasteryArmor(Stats __instance, ref int __result) =>
            __result += HeroicCombatCaps.ArmorRanks(__instance.Myself) * HeroicCombatCaps.ArmorPerRank
                + (active?.VeilArmor(__instance.Myself) ?? 0);

        private static float ResolveArmorMitigation(Stats defender, float rawMitigation, float ceiling)
        {
            if (rawMitigation <= ceiling) return rawMitigation;
            if (HeroicCombatCaps.ArmorRanks(defender.Myself) == 0) return ceiling;

            // Headroom scales with the damage the class still takes at its native armor cap.
            float headroom = (1f - ceiling) / 3f;
            return RebirthBonuses.RaisedCurve(ceiling + (rawMitigation - ceiling) * .25f, ceiling, ceiling + headroom,
                ceiling, ceiling + headroom, RebirthBonuses.Progress(defender));
        }

        private static IEnumerable<CodeInstruction> PatchArmorMitigation(IEnumerable<CodeInstruction> instructions)
        {
            var code = instructions.ToList();
            var armor = AccessTools.DeclaredField(typeof(Stats), "CurrentAC");
            int armorLoad = code.FindIndex(instruction => instruction.LoadsField(armor));
            int clamp = Enumerable.Range(2, code.Count - 4).SingleOrDefault(i =>
                (code[i].opcode == OpCodes.Ble_Un_S || code[i].opcode == OpCodes.Ble_Un)
                && code[i - 2].IsLdloc() && code[i - 1].IsLdloc() && code[i + 1].IsLdloc() && code[i + 2].IsStloc()
                && Equals(code[i - 2].operand, code[i + 2].operand)
                && Equals(code[i - 1].operand, code[i + 1].operand));
            if (armorLoad < 0 || clamp == 0)
                throw new InvalidOperationException("Could not locate the native armor mitigation cap.");

            code[armorLoad].opcode = OpCodes.Call;
            code[armorLoad].operand = AccessTools.DeclaredMethod(typeof(FusionGameplay), nameof(MitigationArmor));
            var defender = new CodeInstruction(OpCodes.Ldarg_0);
            defender.labels.AddRange(code[clamp - 2].labels);
            code[clamp - 2].labels.Clear();
            code[clamp].opcode = OpCodes.Call;
            code[clamp].operand = AccessTools.DeclaredMethod(typeof(FusionGameplay), nameof(ResolveArmorMitigation));
            code.RemoveAt(clamp + 1);
            code.Insert(clamp - 2, defender);
            return code;
        }

        [HarmonyPriority(Priority.Last)]
        [HarmonyAfter("com.sedating.erenshordifficulty")]
        private static void ApplyPlayerResistanceCap(Character __instance, int __1, ref float __result)
        {
            int fortress = active?.FortressResistanceFor(__instance, GameData.PlayerStats?.Myself) ?? 0;
            if (fortress == 0 && !PlayerSideDefender(__instance)) return;
            float bonus = HeroicCombatCaps.Resistance(__instance) + fortress;
            float progress = RebirthBonuses.Progress(RebirthBonuses.OwnerStats(__instance));
            // __1 is the attacker's level, passed by the game but unused by it; without one, assume an even fight.
            int attackerLevel = __1 > 0 ? __1 : __instance.MyStats?.Level ?? 1;
            __result = DefensePressure.EffectiveResistPercent(__result * 100f + bonus, attackerLevel, HeroicRewards.ActiveTier, progress) * .01f;
        }

        private static bool PlayerSideDefender(Character defender) =>
            HeroicCombatCaps.UsesCurves(defender) || active?.CompanionMasteryKey(defender) != null;

        // Armor used when a hit is mitigated: reduced by Heroic difficulty tier for your character and companions.
        private static int MitigationArmor(Stats defender)
        {
            int armor = defender.GetCurrentAC();
            if (armor <= 0 || !PlayerSideDefender(defender.Myself)) return armor;
            return Mathf.RoundToInt(armor / DefensePressure.Armor(HeroicRewards.ActiveTier));
        }

        internal static float EffectiveAvoidance(float chance) => AtlasPassives.Taper(chance, 30f, 25f);

        private static int PlayerAvoidanceRoll(int chance, Character defender) =>
            HeroicCombatCaps.UsesCurves(defender)
                ? Mathf.RoundToInt(RebirthBonuses.Avoidance(chance,
                    RebirthBonuses.Progress(RebirthBonuses.OwnerStats(defender)))) : chance;

        private static int PlayerDodgeRoll(int chance, Character defender)
        {
            var game = active;
            int bonus = game?.FortressDodgeFor(defender, GameData.PlayerStats?.Myself) ?? 0;
            if (game?.HasBoon(defender, Boon.Veil) == true) bonus += game.veilDodge;
            if (defender != null && defender == GameData.PlayerStats?.Myself)
                bonus += Mathf.RoundToInt(EquipmentEnchantments.Bonus(GameData.PlayerStats, EquipmentEnchantments.Kind.Elusive));
            return bonus == 0 ? PlayerAvoidanceRoll(chance, defender)
                : Mathf.RoundToInt(RebirthBonuses.Avoidance(chance + bonus,
                    RebirthBonuses.Progress(RebirthBonuses.OwnerStats(defender))));
        }

        private static IEnumerable<CodeInstruction> PatchAvoidanceRolls(IEnumerable<CodeInstruction> instructions)
        {
            var code = instructions.ToList();
            var roll = AccessTools.Method(typeof(UnityEngine.Random), nameof(UnityEngine.Random.Range),
                new[] { typeof(int), typeof(int) });
            var checks = new List<(int Branch, bool Dodge)>();
            var dodge = AccessTools.DeclaredField(typeof(Stats), "AscDodgeBonus");
            for (int i = 2; i < code.Count; i++)
            {
                if (!code[i].Calls(roll) || !code[i - 1].LoadsConstant(100)) continue;
                int branch = code.FindIndex(i + 1, instruction => instruction.Branches(out _));
                if (branch >= 0 && (code[branch].opcode == OpCodes.Bge || code[branch].opcode == OpCodes.Bge_S))
                    checks.Add((branch, code.Skip(i + 1).Take(branch - i - 1).Any(instruction => instruction.LoadsField(dodge))));
            }
            if (checks.Count != 4 || checks.Count(check => check.Dodge) != 1)
                throw new InvalidOperationException("Could not locate the native parry, dodge and block odds.");
            var cap = AccessTools.DeclaredMethod(typeof(FusionGameplay), nameof(PlayerAvoidanceRoll));
            var dodgeCap = AccessTools.DeclaredMethod(typeof(FusionGameplay), nameof(PlayerDodgeRoll));
            for (int i = checks.Count - 1; i >= 0; i--)
            {
                var (branch, isDodge) = checks[i];
                var target = new CodeInstruction(OpCodes.Ldarg_1);
                target.labels.AddRange(code[branch].labels);
                code[branch].labels.Clear();
                code.Insert(branch, target);
                code.Insert(branch + 1, new CodeInstruction(OpCodes.Call, isDodge ? dodgeCap : cap));
            }
            return code;
        }

        private static void UpdateArmorCapDisplay(Stats ___PlayerStats, TextMeshProUGUI ___DispAC, TextMeshProUGUI ___DispMR,
            TextMeshProUGUI ___DispER, TextMeshProUGUI ___DispPR, TextMeshProUGUI ___DispVR)
        {
            if (___DispAC == null || !FusionTestSession.IsActive(___PlayerStats)) return;
            var attacker = DamagePreviewTarget(___PlayerStats)?.MyStats;
            ShowEffectiveResists(___PlayerStats, attacker, ___DispMR, ___DispER, ___DispPR, ___DispVR);
            int? cap = ArmorCapAtAverageHit(___PlayerStats, attacker);
            string value = cap.HasValue ? $"{___PlayerStats.GetCurrentAC()}/{cap.Value}" : $"{___PlayerStats.GetCurrentAC()}/—";
            if (___DispAC.text != value) ___DispAC.SetText(value);
        }

        // The game only redraws the sheet when the inventory opens or a vanilla status effect changes, so buffs this mod
        // applies (auras, keystone buffs) left attack bonus, haste, Resonance and attributes frozen while it was open.
        private static float nextSheetRedraw;

        private static void RefreshVisibleArmorCap(CalcStats __instance, Stats ___PlayerStats, TextMeshProUGUI ___DispAC, TextMeshProUGUI ___DispMR,
            TextMeshProUGUI ___DispER, TextMeshProUGUI ___DispPR, TextMeshProUGUI ___DispVR)
        {
            if (___DispAC == null || !___DispAC.isActiveAndEnabled) return;
            if (Time.unscaledTime >= nextSheetRedraw)
            {
                nextSheetRedraw = Time.unscaledTime + .5f;
                __instance.UpdateDisplayStats(); // its postfix redraws AC and resists too
                return;
            }
            UpdateArmorCapDisplay(___PlayerStats, ___DispAC, ___DispMR, ___DispER, ___DispPR, ___DispVR);
        }

        // "95 (63%)": the resistance value, then the damage it blocks against your target (or a same-level mob).
        private static void ShowEffectiveResists(Stats player, Stats attacker, params TextMeshProUGUI[] labels)
        {
            if (player?.Myself == null) return;
            int level = attacker?.Level ?? player.Level;
            float bonus = HeroicCombatCaps.Resistance(player.Myself);
            float progress = RebirthBonuses.Progress(player);
            int[] raw = { player.GetCurrentMR(), player.GetCurrentER(), player.GetCurrentPR(), player.GetCurrentVR() };
            for (int i = 0; i < labels.Length && i < raw.Length; i++)
            {
                if (labels[i] == null) continue;
                float percent = DefensePressure.EffectiveResistPercent(raw[i] + bonus, level, HeroicRewards.ActiveTier, progress);
                string value = $"{raw[i]} ({percent:0}%)";
                if (labels[i].text != value) labels[i].SetText(value);
            }
        }

        internal static int? ArmorCapAtAverageHit(Stats defender, Stats attacker)
        {
            var classes = GameData.ClassDB;
            var type = defender?.CharacterClass;
            if (classes == null || type == null || type.MitigationBonus <= 0f) return null;

            bool paladin = type == classes.Paladin;
            bool reaver = type == classes.Reaver;
            float ceiling = paladin ? .86f : reaver ? .78f : .70f;
            bool tank = paladin || reaver;
            double shield = tank && defender.MyInv != null && defender.MyInv.SecondaryShield ? 1.2 : 1;
            int delta = (attacker?.Level ?? defender.Level) - defender.Level;
            if (delta > 0 && attacker?.CharacterClass == classes.Duelist) delta = 0;
            double level = delta > 0 ? .98 : delta < 0 ? 1.02 : 1;
            // Match vanilla's ordinary NPC of the defender's level when there is no selected enemy.
            double levelProgress = Mathf.Clamp01((defender.Level - 20f) / 20f);
            double levelScale = levelProgress * levelProgress * (3 - 2 * levelProgress);
            double referenceAttack = (100 + 40d * (defender.Level - 1)) * (1 + .33 * levelScale);
            double hit = 1 + (attacker == null ? referenceAttack : attacker.AttackAbility);
            double penetration = 1 - (attacker?.ArmorPenPercentage ?? 0f) / 100d;
            double averageRoll = (16.5 + (tank ? 1 : 0) - (attacker?.AtkRollModifier ?? 0)) * type.MitigationBonus;
            double flatMitigation = type.MitigationBonus * shield * level / hit;
            double perArmor = flatMitigation * penetration * averageRoll * shield / 20d;
            if (hit <= 0 || perArmor <= 0) return null;
            double required = Math.Ceiling((ceiling - flatMitigation) / perArmor * DefensePressure.Armor(HeroicRewards.ActiveTier));
            return required <= int.MaxValue ? (int)Math.Max(0, required) : (int?)null;
        }
    }
}
