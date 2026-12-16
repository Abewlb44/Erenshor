using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace AscendantRealms
{
    internal static class HeroicCombatCaps
    {
        internal const string Aegis = "Braxonian Aegis";
        internal const int AegisResistancePerRank = 2;
        internal const string ArmorMastery = "Armor Mastery";
        internal const int ArmorPerRank = 5;
        internal const int ArmorMaxRank = 10;
        internal const string CrystalAttunement = "Crystal Attunement";
        internal const int MasteryExperiencePerRank = 5;
        internal const int CrystalMaxRank = 15;
        internal const string SurgeOfMana = "Surge of Mana";
        private static Func<Character, bool> companion;
        private static Func<Character, Dictionary<string, int>> ranks;
        private static Func<string, Character, int> bonus;
        private static Func<float> timedHaste;
        private static Func<Stats, string, float> timedEffect;
        private static Func<float> heroicSpellMultiplier;
        [ThreadStatic] private static HitScope hit;

        private sealed class HitScope
        {
            internal readonly Character Target;
            internal bool Covered;
            internal HitScope(Character target) { Target = target; }
        }

        internal static void Connect(Type provider, Harmony harmony)
        {
            if (provider == null) return;
            var engine = provider.Assembly;
            var utilities = engine.GetType("ErenshorHeroicdifficulty.Config.HeroicUtilities")
                ?? engine.GetType("ErenshorDifficultyMod.HeroicUtilities");
            companion = Bind<Func<Character, bool>>(utilities, "IsPlayerOrCompanionCharacter", typeof(Character));
            ranks = Bind<Func<Character, Dictionary<string, int>>>(provider, "GetAARanksForCharacter", typeof(Character));
            bonus = Bind<Func<string, Character, int>>(provider, "GetAARankBonusValue", typeof(string), typeof(Character));
            heroicSpellMultiplier = Bind<Func<float>>(utilities, "GetHeroicTierDamageBonusMultiplier");
            const string aa = "ErenshorHeroicdifficulty.AA.AA.";
            timedHaste = Bind<Func<float>>(engine.GetType(aa + "TimedAABuffs"), "get_CurrentHastePercent");
            timedEffect = Bind<Func<Stats, string, float>>(engine.GetType("ErenshorHeroicdifficulty.AA.ActivatedAA.ActivatedAAEffects"),
                "GetTimedBuffValue", typeof(Stats), typeof(string));

            Patch(provider, "ApplyUtilityEffect", nameof(ApplyDruidSurgeOfMana));

            var ceiling = engine.GetType(aa + "AscensionSystemHelpers") ?? engine.GetType("ErenshorDifficultyMod.AscensionSystemHelpers");
            if (ranks != null)
            {
                Patch(ceiling, "GetResistCeiling", nameof(UseResistanceCurve));
                RegisterArmorMastery(provider);
                var slots = engine.GetType("ErenshorHeroicdifficulty.Slot.ArmorSlotLeveling");
                var crystalExperience = slots == null ? null : AccessTools.DeclaredMethod(slots, "GetEffectiveCrystalXpValue");
                if (crystalExperience != null)
                    harmony.Patch(crystalExperience, transpiler: new HarmonyMethod(typeof(HeroicCombatCaps), nameof(ReplaceCrystalBonus)));
            }
            if (bonus != null)
            {
                Patch(engine.GetType(aa + "Patch_BattleInstincts_Haste"), "Postfix", nameof(UseCombinedHaste));
                Patch(engine.GetType(aa + "Patch_AdrenalineRush_Haste"), "Postfix", nameof(UseCombinedHaste));
                var guard = engine.GetType(aa + "Patch_Monk_PhysicalMitigation");
                if (guard != null)
                {
                    Patch(guard, "Prefix", nameof(UseCombinedGuard));
                    harmony.Patch(AccessTools.DeclaredMethod(typeof(Character), nameof(Character.DamageMe)),
                        prefix: new HarmonyMethod(typeof(HeroicCombatCaps), nameof(EnterHit)) { priority = Priority.First },
                        finalizer: new HarmonyMethod(typeof(HeroicCombatCaps), nameof(LeaveHit)));
                }
                foreach (string name in new[] { "Patch_RiposteTraining_BonusDodge", "Patch_VanishingStep_LowHealthAvoidance", "Patch_Monk_Avoidance" })
                {
                    var type = engine.GetType(aa + name);
                    var method = type == null ? null : AccessTools.DeclaredMethod(type, "Postfix");
                    if (method != null)
                        harmony.Patch(method, transpiler: new HarmonyMethod(typeof(HeroicCombatCaps), nameof(TaperAvoidanceRoll)));
                }
                var reflection = engine.GetType(aa + "Patch_VengefulGuard_DamageReflect");
                if (reflection != null)
                    harmony.Patch(AccessTools.DeclaredMethod(reflection, "Postfix"),
                        transpiler: new HarmonyMethod(typeof(HeroicCombatCaps), nameof(CapPassiveReflection)));
            }

            void Patch(Type type, string methodName, string prefix)
            {
                var method = type == null ? null : AccessTools.DeclaredMethod(type, methodName);
                if (method != null) harmony.Patch(method, prefix: new HarmonyMethod(typeof(HeroicCombatCaps), prefix));
            }
        }

        internal static int DruidSurgeOfMana(int maxMana, int nativeRestore) =>
            Math.Min(nativeRestore, FusionGameplay.ManaSupportRestore(maxMana, 25));

        internal static float RegenerationMultiplier(Character actor) =>
            1f + Math.Max(0, bonus?.Invoke("Rapid Recovery", actor) ?? 0) / 100f;

        internal static int DirectSpellCriticalBonus(Character actor) => actor == null || bonus == null ? 0
            : bonus("Critical Mind", actor) + bonus("Spell Casting Fury", actor) + bonus("Improved Spell Casting Fury", actor);

        internal static float ArcaneMightMultiplier(Character actor) =>
            1f + Math.Max(0, bonus?.Invoke("Arcane Might", actor) ?? 0) / 100f;

        internal static int ItemProcBonusRolls(Character actor) => (DirectSpellCriticalBonus(actor) > 0 ? 1 : 0)
            + ((bonus?.Invoke("Overwhelming Force", actor) ?? 0) > 0 ? 1 : 0);

        internal static int PreviewHeroicSpellHit(int amount, Character actor)
        {
            int threads = 0;
            ranks?.Invoke(actor)?.TryGetValue("Threads of Ley", out threads);
            float multiplier = heroicSpellMultiplier?.Invoke() ?? 1f;
            return multiplier > 1f || threads > 0
                ? Mathf.RoundToInt(amount * multiplier + amount * (.02f * threads)) : amount;
        }

        internal static int MeleeCriticalBonus(Character actor) => actor == null || bonus == null ? 0
            : bonus("Windblade's Precision", actor);

        internal static float FlatHealthRegeneration(Stats player) =>
            (bonus?.Invoke("Innate Regeneration", player.Myself) ?? 0)
            + player.CurrentMaxHP * (bonus?.Invoke("Natural Healing", player.Myself) ?? 0) / 1000f;

        internal static float FlatManaRegeneration(Stats player) =>
            (bonus?.Invoke("Mental Clarity", player.Myself) ?? 0)
            + player.GetCurrentMaxMana() * (bonus?.Invoke("Mind Rejuvenation", player.Myself) ?? 0) / 1000f;

        private static bool ApplyDruidSurgeOfMana(object[] __args)
        {
            var player = GameData.PlayerStats;
            if (!WorldrootGameplay.IsDruid(player) || !__args.OfType<Character>().Contains(player.Myself)) return true;
            var definition = __args.FirstOrDefault(arg => arg?.GetType().Name == "ActivatedAADefinition");
            if (definition == null || (string)AccessTools.Property(definition.GetType(), "Name")?.GetValue(definition) != SurgeOfMana)
                return true;
            var strengths = AccessTools.Property(definition.GetType(), "BuffStrengthPerRank")?.GetValue(definition) as int[];
            int rank = __args.OfType<int>().FirstOrDefault();
            if (strengths == null || rank < 1 || rank > strengths.Length) return true;

            int maxMana = player.GetCurrentMaxMana();
            int restored = Math.Min(Math.Max(0, maxMana - player.CurrentMana), DruidSurgeOfMana(maxMana, strengths[rank - 1]));
            player.CurrentMana += restored;
            UpdateSocialLog.LogAdd(new ChatLogLine($"Surge of Mana restored {restored} mana.", ChatLogLine.LogType.SystemMessages, "#25DDF5"));
            return false;
        }

        private static void RegisterArmorMastery(Type provider)
        {
            if (!(AccessTools.DeclaredField(provider, "AATable")?.GetValue(null) is IList table)) return;
            var definition = provider.GetNestedType("AADefinition", System.Reflection.BindingFlags.Public |
                System.Reflection.BindingFlags.NonPublic);
            if (definition == null) return;
            var name = AccessTools.DeclaredField(definition, "Name");
            if (table.Cast<object>().Any(entry => entry != null && (string)name.GetValue(entry) == ArmorMastery)) return;

            var entry = Activator.CreateInstance(definition, true);
            name.SetValue(entry, ArmorMastery);
            Set("Description", $"+{ArmorPerRank} AC per rank. Rank 1 makes the class's armor mitigation cap a soft cap. " +
                "Above that point, extra armor starts at one quarter of its usual effectiveness and tapers further.");
            Set("CostPerRank", Enumerable.Repeat(2, ArmorMaxRank).ToArray());
            Set("TierRequiredPerRank", Enumerable.Repeat(1, ArmorMaxRank).ToArray());
            Set("BonusPerRank", Enumerable.Range(1, ArmorMaxRank).Select(rank => rank * ArmorPerRank).ToArray());
            var category = AccessTools.DeclaredField(definition, "Category");
            category?.SetValue(entry, Enum.Parse(category.FieldType, "General"));
            table.Add(entry);

            void Set(string field, object value) => AccessTools.DeclaredField(definition, field)?.SetValue(entry, value);
        }

        private static T Bind<T>(Type type, string name, params Type[] parameters) where T : Delegate
        {
            var method = type == null ? null : AccessTools.DeclaredMethod(type, name, parameters);
            return method == null ? null : (T)Delegate.CreateDelegate(typeof(T), method);
        }

        internal static void Disconnect()
        {
            companion = null;
            ranks = null;
            bonus = null;
            timedHaste = null;
            timedEffect = null;
            hit = null;
        }

        internal static bool UsesCurves(Character character) => character != null
            && FusionTestSession.IsActive(GameData.PlayerStats)
            && (character == GameData.PlayerStats.Myself || companion?.Invoke(character) == true);

        // The provider returns player ranks for non-Sim NPCs. Summoned pets have no AA profile of their own.
        private static int Rank(Character character, string ability) =>
            UsesCurves(character) && (character == GameData.PlayerStats.Myself || character.MyNPC?.SimPlayer == true)
            && ranks?.Invoke(character)?.TryGetValue(ability, out int rank) == true ? rank : 0;

        internal static int Resistance(Character defender) => AegisResistancePerRank * Rank(defender, Aegis);

        internal static int ArmorRanks(Character defender) => Mathf.Clamp(Rank(defender, ArmorMastery), 0, ArmorMaxRank);

        internal static int MasteryExperienceBonus(Character caster) =>
            Mathf.Clamp(Rank(caster, CrystalAttunement), 0, CrystalMaxRank) * MasteryExperiencePerRank;

        private static IEnumerable<CodeInstruction> ReplaceCrystalBonus(IEnumerable<CodeInstruction> instructions)
        {
            var code = instructions.ToList();
            int index = code.FindIndex(i => i.opcode == OpCodes.Ldstr && Equals(i.operand, CrystalAttunement));
            if (index < 0 || code[index + 1].opcode != OpCodes.Ldarg_2
                || !(code[index + 2].operand is System.Reflection.MethodInfo multiplier)
                || multiplier.Name != "GetAARankBonusMultiplier")
                throw new InvalidOperationException("Could not locate Crystal Attunement's slot XP bonus.");

            code[index].opcode = OpCodes.Ldc_R4;
            code[index].operand = 1f;
            code.RemoveRange(index + 1, 2);
            return code;
        }

        private static bool UseResistanceCurve(ref int __result) { __result = int.MaxValue; return false; }

        internal static float Haste(Stats stats) => (bonus?.Invoke("Battle Instincts", stats.Myself) ?? 0)
            + (stats == GameData.PlayerStats ? timedHaste?.Invoke() ?? 0f : 0f);

        private static bool UseCombinedHaste(Stats __0) => !UsesCurves(__0?.Myself);

        private static void EnterHit(Character __instance, out HitScope __state)
        {
            __state = hit;
            hit = UsesCurves(__instance) ? new HitScope(__instance) : null;
        }

        private static void LeaveHit(HitScope __state) => hit = __state;

        internal static float IncludePhysicalGuard(Character defender)
        {
            if (hit == null || hit.Target != defender) return 0f;
            hit.Covered = true;
            return Guard(defender);
        }

        private static float Guard(Character defender) => (bonus?.Invoke("Combat Stability", defender) ?? 0)
            + (bonus?.Invoke("Innate Defense", defender) ?? 0) + (timedEffect?.Invoke(defender.MyStats, "Stonestance") ?? 0f);

        private static bool UseCombinedGuard(Stats __0, ref int __1, GameData.DamageType __2)
        {
            var defender = __0?.Myself;
            if (!UsesCurves(defender)) return true;
            if (__2 == GameData.DamageType.Physical && __1 > 0 && (hit == null || hit.Target != defender || !hit.Covered))
                __1 = Mathf.Max(0, Mathf.RoundToInt(__1 * (1f - RebirthBonuses.SharedGuard(Guard(defender),
                    RebirthBonuses.Progress(RebirthBonuses.OwnerStats(defender))) / 100f)));
            return false;
        }

        private static IEnumerable<CodeInstruction> TaperAvoidanceRoll(IEnumerable<CodeInstruction> instructions)
        {
            var code = instructions.ToList();
            var range = AccessTools.Method(typeof(UnityEngine.Random), nameof(UnityEngine.Random.Range), new[] { typeof(int), typeof(int) });
            int roll = code.FindIndex(instruction => instruction.Calls(range));
            if (roll < 0 || !code[roll + 2].opcode.Equals(OpCodes.Clt))
                throw new InvalidOperationException("Could not locate the Heroic AA avoidance roll.");
            code.InsertRange(roll + 2, new[] { new CodeInstruction(OpCodes.Ldarg_0), new CodeInstruction(OpCodes.Call,
                AccessTools.DeclaredMethod(typeof(HeroicCombatCaps), nameof(TaperAvoidanceChance))) });
            return code;
        }

        private static int TaperAvoidanceChance(int raw, Character target) => Mathf.RoundToInt(RebirthBonuses.Avoidance(raw,
            RebirthBonuses.Progress(RebirthBonuses.OwnerStats(target))));

        private static IEnumerable<CodeInstruction> CapPassiveReflection(IEnumerable<CodeInstruction> instructions)
        {
            var code = instructions.ToList();
            int lookup = code.FindIndex(i => i.operand is System.Reflection.MethodInfo method && method.Name == "GetAARankBonusValue");
            if (lookup < 0) throw new InvalidOperationException("Could not locate passive Heroic reflection.");
            code.InsertRange(lookup + 1, new[] { new CodeInstruction(OpCodes.Ldarg_0), new CodeInstruction(OpCodes.Call,
                AccessTools.DeclaredMethod(typeof(HeroicCombatCaps), nameof(ApplyReflectionLimit))) });
            return code;
        }

        private static int ApplyReflectionLimit(int percent, Character defender) => Mathf.RoundToInt(
            RebirthBonuses.Reflection(percent, RebirthBonuses.Progress(RebirthBonuses.OwnerStats(defender))));
    }
}
