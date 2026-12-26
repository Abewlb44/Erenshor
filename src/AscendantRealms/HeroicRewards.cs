using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;

namespace AscendantRealms
{
    internal static class HeroicRewards
    {
        private const float CharacterXpPerTier = .5f;
        private const float SpellXpPerTier = .20f;
        private static Func<int> activeTier;
        private static Func<NPC, bool> isTrialTestEnemy;
        private static Func<NPC, bool> hasKillCredit;
        private static bool nativeGoldScaling;
        private static readonly ConditionalWeakTable<LootTable, CoinRoll> coinRolls = new ConditionalWeakTable<LootTable, CoinRoll>();
        private static Stats coinOwner;
        private static double coinRemainder;

        private sealed class CoinRoll
        {
            internal int BaseGold;
            internal bool Credited;
        }

        internal static void Connect(Type provider, Harmony harmony)
        {
            if (provider == null) return;
            var engine = provider.Assembly;
            MethodInfo Method(string type, string name, Type[] parameters = null) =>
                engine.GetType(type) is Type owner ? AccessTools.DeclaredMethod(owner, name, parameters) : null;
            void Patch(MethodInfo method, string prefix)
            {
                if (method != null) harmony.Patch(method, prefix: new HarmonyMethod(typeof(HeroicRewards), prefix));
            }

            var difficulty = AccessTools.DeclaredMethod(provider, "GetEffectiveDifficultyTier")
                ?? AccessTools.DeclaredPropertyGetter(provider, "DifficultyScale");
            if (difficulty == null) return;
            activeTier = (Func<int>)Delegate.CreateDelegate(typeof(Func<int>), difficulty);
            var chosen = AccessTools.DeclaredPropertyGetter(provider, "DifficultyScale");
            if (chosen != null && chosen.IsStatic && chosen.ReturnType == typeof(int) && chosen.GetParameters().Length == 0)
                selectedTier = (Func<int>)Delegate.CreateDelegate(typeof(Func<int>), chosen);
            var test = Method("ErenshorDifficultyMod.NPCClassificationHelpers", "IsTrialTestEnemy", new[] { typeof(NPC) });
            isTrialTestEnemy = test == null ? null : (Func<NPC, bool>)Delegate.CreateDelegate(typeof(Func<NPC, bool>), test);
            var credit = Method("ErenshorDifficultyMod.NPCClassificationHelpers", "HasPlayerOrRaidKillCredit", new[] { typeof(NPC) });
            hasKillCredit = credit == null ? null : (Func<NPC, bool>)Delegate.CreateDelegate(typeof(Func<NPC, bool>), credit);

            const string levels = "ErenshorDifficultyMod.SpellLevelingHelpers";
            nativeGoldScaling = engine.GetType(levels) != null;
            var experience = Method("ErenshorHeroicdifficulty.Config.Patch_ExperienceScaling", "Prefix")
                ?? Method("ErenshorDifficultyMod.Patch_ExperienceScaling", "Prefix");
            if (experience != null)
                harmony.Patch(experience, postfix: new HarmonyMethod(typeof(HeroicRewards), nameof(ScaleAwardedExperience)),
                    transpiler: new HarmonyMethod(typeof(HeroicRewards), nameof(ScaleCharacterExperience)));
            var killExperience = Method("ErenshorHeroicdifficulty.Config.Patch_Character_DoDeath_HeroicXP", "ProcessHeroicXPFromKill");
            if (killExperience != null)
                harmony.Patch(killExperience, transpiler: new HarmonyMethod(typeof(HeroicRewards), nameof(ExtendHeroicExperience)));
            Patch(Method(levels, "GrantCastXP"), nameof(False));
            Patch(Method(levels, "GetPowerMultiplier"), nameof(One));
            Patch(Method(levels, "GetManaCostMultiplier"), nameof(One));
            Patch(Method(levels, "GetDisplayLevel"), nameof(Zero));
            Patch(Method(levels, "GetDisplayTier"), nameof(Zero));
            Patch(Method("ErenshorDifficultyMod.DamageCalculationHelpers", "GetHeroicTierDamageBonusMultiplierTierOnly"), nameof(One));
            const string bar = "ErenshorHeroicdifficulty.Spells.SpellbookXPBarUI";
            Patch(Method(bar, "Show", new[] { typeof(SpellbookSlot), typeof(string) }), nameof(Skip));
            Patch(Method(bar, "SetSelected"), nameof(Skip));
            Patch(Method(bar, "RefreshVisibleBar"), nameof(Skip));
            Patch(Method("ErenshorDifficultyMod.Patch_SimInspect_Awake_SpellHover", "Postfix"), nameof(Skip));
            Patch(Method("ErenshorHeroicdifficulty.Config.Patch_EnhanceSlotEquipBonus", "ApplyBonus"), nameof(Skip));
            const string slots = "ErenshorHeroicdifficulty.Slot.ArmorSlotLeveling";
            foreach (string name in new[] { "PromoteSimArmorSlot", "ApplyCrystalToSimSlot" })
                Patch(Method(slots, name), nameof(False));
            const string currency = "ErenshorHeroicdifficulty.Config.HeroicCurrencyRoller";
            foreach (string name in new[] { "RollShardForGroupedSims", "RollCrystalsForGroupedSims" })
                Patch(Method(currency, name), nameof(Skip));
            var crystalRoll = Method(currency, "RollForCrystals");
            if (crystalRoll != null)
                harmony.Patch(crystalRoll, transpiler: new HarmonyMethod(typeof(HeroicRewards), nameof(PatchCrystalDropEligibility)));
            Patch(AccessTools.DeclaredMethod(provider, "GrantSimDailyEnhanceCurrency"), nameof(NoDailyUpgradeCurrency));
            Patch(AccessTools.DeclaredMethod(provider, "DrawImGuiInterface"), nameof(Skip));
            Patch(AccessTools.DeclaredMethod(provider, "DrawTrialSelectWindow"), nameof(Skip));
            Patch(AccessTools.DeclaredMethod(provider, "OpenIntroduction"), nameof(Skip));
            Patch(AccessTools.DeclaredMethod(provider, "DrawIntroductionWindow"), nameof(Skip));

            if (!nativeGoldScaling)
            {
                // Keep legacy item ID resolution while preventing new Heroic variants and spell tomes.
                Patch(Method("ErenshorDifficultyMod.Patch_LootTable_Consolidated", "Postfix"), nameof(Skip));
                Patch(Method("ErenshorDifficultyMod.Patch_TierTome_LootDrop", "Postfix"), nameof(Skip));
                Patch(Method("ErenshorDifficultyMod.SpellEnhancementScaling", "GetEnhancementDamageMultiplier"), nameof(One));
                Patch(Method("ErenshorDifficultyMod.HeroicUtilities", "GetHeroicTierDamageBonusMultiplier"), nameof(One));
                var legacySpellPatches = new[] { "Patch_SmithingCombine_SpellEnhancement", "Patch_ItemIcon_OnPointerUp_SpellEnhancement",
                    "Patch_VendorWindow_AddSpellMold", "Patch_SpellProgressionTome_UseIntercept" };
                foreach (string name in legacySpellPatches)
                {
                    var owner = engine.GetType("ErenshorDifficultyMod." + name);
                    if (owner == null) continue;
                    foreach (var method in owner.GetMethods(AccessTools.allDeclared).Where(method => method.Name == "Prefix" || method.Name == "Postfix"))
                    {
                        if (method.ReturnType == typeof(bool)) Patch(method, nameof(True));
                        else if (method.ReturnType == typeof(void)) Patch(method, nameof(Skip));
                    }
                }
            }
            var loot = AccessTools.DeclaredMethod(typeof(LootTable), "InitLootTable");
            DungeonLoot.Install(harmony);
            LootQuality.Install(harmony);
            CombinedLoot.Install(harmony);
            harmony.Patch(loot, transpiler: new HarmonyMethod(typeof(HeroicRewards), nameof(PatchBaseLootOdds)),
                postfix: new HarmonyMethod(typeof(HeroicRewards), nameof(AfterLoot))
            {
                priority = Priority.Last,
                after = new[] { "com.sedating.erenshordifficulty" }
            });
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Character), "DoDeath"),
                transpiler: new HarmonyMethod(typeof(HeroicRewards), nameof(PatchRebirthCoin)));
        }

        internal static float CharacterExperienceMultiplier() =>
            (1f + CharacterXpPerTier * (activeTier?.Invoke() ?? 0)) * AwardMultiplier;

        // Rebirths, enchantments and a zone whose journal is finished.
        private static float AwardMultiplier => RebirthBonuses.XpMultiplier(GameData.PlayerStats)
            * (1f + ZoneJournal.MasteryExperience(ZoneJournal.Masteries(UnityEngine.SceneManagement.SceneManager.GetActiveScene().name)));

        internal static float SpellExperienceMultiplier(int tier, Stats player) =>
            (1f + SpellXpPerTier * tier) * RebirthBonuses.XpMultiplier(player);

        internal static int ActiveTier => activeTier?.Invoke() ?? 0;
        // The tier the player has chosen, whatever the zone they stand in reads.
        internal static int SelectedTier => selectedTier?.Invoke() ?? ActiveTier;
        private static Func<int> selectedTier;

        private static int CrystalMinimumEnemyLevel(int tier) => tier > 0 ? 0 : 33;

        private static int CrystalTrialRequirement(int tier) => tier > 0 ? 1 : 0;

        private static IEnumerable<CodeInstruction> PatchCrystalDropEligibility(IEnumerable<CodeInstruction> instructions)
        {
            var code = instructions.ToList();
            var level = AccessTools.Field(typeof(Stats), nameof(Stats.Level));
            int minimum = code.FindIndex(1, code.Count - 2, instruction => instruction.LoadsConstant(33));
            int trial = code.FindIndex(instruction => instruction.operand is MethodInfo method && method.Name == "HasTrialTierBeenBeaten");
            int normalTrial = trial < 0 ? -1 : code.FindIndex(trial + 1,
                instruction => instruction.operand is MethodInfo method && method.Name == "HasTrialTierBeenBeaten");
            if (minimum < 1 || !code[minimum - 1].LoadsField(level) || code[minimum + 1].opcode != OpCodes.Clt
                || trial <= minimum || !code[trial - 1].LoadsConstant(0)
                || normalTrial <= trial || !code[normalTrial - 1].LoadsConstant(1))
            {
                Debug.LogWarning("[AscendantRealms] Could not locate the native crystal drop eligibility checks.");
                return code;
            }
            // The common-only Normal branch repeats the shared trial check with a higher requirement.
            code[normalTrial - 1].opcode = OpCodes.Ldc_I4_0;
            code[normalTrial - 1].operand = null;
            UseDifficulty(trial - 1, nameof(CrystalTrialRequirement));
            UseDifficulty(minimum, nameof(CrystalMinimumEnemyLevel));
            return code;

            void UseDifficulty(int index, string helper)
            {
                code[index].opcode = OpCodes.Ldarg_0;
                code[index].operand = null;
                code.Insert(index + 1, new CodeInstruction(OpCodes.Call, AccessTools.DeclaredMethod(typeof(HeroicRewards), helper)));
            }
        }

        internal static float DropMultiplier(int tier) =>
            tier <= 0 ? 1f : 1.2f + .8f * (Mathf.Min(10, tier) - 1) / 9f;

        internal static float BoostDropChance(float chance, int tier) => Mathf.Clamp01(chance * DropMultiplier(tier));

        private static bool IsEnemyLoot(LootTable loot)
        {
            var npc = loot.GetComponent<NPC>();
            return npc != null && !npc.SimPlayer && !npc.MiningNode && !npc.TreasureChest && isTrialTestEnemy?.Invoke(npc) != true;
        }

        private static float BoostLootFraction(float chance, LootTable loot) =>
            IsEnemyLoot(loot) && !DungeonLoot.Handles(loot, ActiveTier) ? BoostDropChance(chance, ActiveTier) : chance;

        private static float BoostLootPercent(float chance, LootTable loot) =>
            IsEnemyLoot(loot) && !DungeonLoot.Handles(loot, ActiveTier) ? Mathf.Min(100f, chance * DropMultiplier(ActiveTier)) : chance;

        private static IEnumerable<CodeInstruction> PatchBaseLootOdds(IEnumerable<CodeInstruction> instructions)
        {
            var code = instructions.ToList();
            var rarityThresholds = new HashSet<float> { .33f, 2.3f, 7f, 15f, 70f };
            var randomValue = AccessTools.PropertyGetter(typeof(UnityEngine.Random), nameof(UnityEngine.Random.value));
            int rarityCount = 0, specialCount = 0;
            for (int branch = code.Count - 1; branch >= 4; branch--)
            {
                if (!code[branch].Branches(out _) || code[branch].opcode.FlowControl != FlowControl.Cond_Branch) continue;
                bool rarity = code[branch - 1].opcode == OpCodes.Ldc_R4 && code[branch - 1].operand is float percent
                    && rarityThresholds.Contains(percent) && code[branch - 2].IsLdloc();
                bool special = code[branch - 1].opcode == OpCodes.Ldc_R4 && code[branch - 2].Calls(randomValue)
                    || code[branch - 1].opcode == OpCodes.Mul && code[branch - 2].IsLdloc()
                        && code[branch - 3].opcode == OpCodes.Ldc_R4 && code[branch - 4].Calls(randomValue);
                if (!rarity && !special) continue;
                if (rarity) rarityCount++; else specialCount++;
                var load = new CodeInstruction(OpCodes.Ldarg_0);
                load.labels.AddRange(code[branch].labels);
                code[branch].labels.Clear();
                code.Insert(branch, load);
                code.Insert(branch + 1, new CodeInstruction(OpCodes.Call, AccessTools.DeclaredMethod(typeof(HeroicRewards),
                    rarity ? nameof(BoostLootPercent) : nameof(BoostLootFraction))));
            }
            if (rarityCount != 5 || specialCount == 0) throw new InvalidOperationException("Could not locate Erenshor's enemy loot rolls.");
            return code;
        }

        private static void ScaleAwardedExperience(ref int __0)
        {
            if (__0 > 0) __0 = (int)Math.Min(int.MaxValue,
                Math.Round(__0 * (double)AwardMultiplier));
        }

        private static IEnumerable<CodeInstruction> PatchRebirthCoin(IEnumerable<CodeInstruction> instructions)
        {
            var code = instructions.ToList();
            var alive = AccessTools.DeclaredField(typeof(Character), "Alive");
            int write = code.FindIndex(i => i.StoresField(alive));
            if (write < 1 || !code[write - 1].LoadsConstant(0))
                throw new InvalidOperationException("Could not locate the confirmed death for rebirth coin.");
            code.InsertRange(write + 1, new[] { new CodeInstruction(OpCodes.Ldarg_0),
                new CodeInstruction(OpCodes.Call, AccessTools.DeclaredMethod(typeof(HeroicRewards), nameof(CreditRebirthCoin))) });
            return code;
        }

        private static void CreditRebirthCoin(Character defeated)
        {
            var npc = defeated.MyNPC;
            var player = GameData.PlayerStats;
            if (npc == null || hasKillCredit?.Invoke(npc) != true) return;
            var loot = defeated.GetComponent<LootTable>();
            if (loot == null || !IsEnemyLoot(loot)) return;
            var roll = coinRolls.GetValue(loot, _ => new CoinRoll());
            if (roll.Credited) return;
            roll.Credited = true;
            Champions.EnrichGold(defeated, loot);
            DungeonTwists.EnrichGold(defeated, loot);
            RankEquipmentDrops(loot, ActiveTier, () => UnityEngine.Random.value);
            FusionGameplay.DropSkillRebirthScroll(defeated, loot, UnityEngine.Random.value);
            if (roll.BaseGold <= 0) return;
            long rebirths = FusionGameplay.CompletedRebirths(player);
            if (rebirths <= 0) return;
            if (coinOwner != player) { coinOwner = player; coinRemainder = 0d; }
            double due = (double)roll.BaseGold * rebirths * .03d + coinRemainder;
            double coins = Math.Floor(due + 1e-8);
            coinRemainder = Math.Max(0d, due - coins);
            loot.MyGold = (int)Math.Min(int.MaxValue, loot.MyGold + coins);
        }

        private static IEnumerable<CodeInstruction> ExtendHeroicExperience(IEnumerable<CodeInstruction> instructions)
        {
            var code = instructions.ToList();
            var level = AccessTools.DeclaredField(typeof(Stats), nameof(Stats.Level));
            var ascension = AccessTools.DeclaredField(typeof(Stats), nameof(Stats.CurrentAscensionXP));
            int levelLoad = code.FindIndex(i => i.LoadsField(level));
            int ascensionStart = code.FindIndex(i => i.LoadsField(ascension)) - 1;
            int minimum = code.FindIndex(i => i.LoadsConstant(31));
            int reward = code.FindIndex(i => i.LoadsConstant(30));
            var pow = AccessTools.DeclaredMethod(typeof(Mathf), nameof(Mathf.Pow));
            int multiply = code.FindIndex(i => i.Calls(pow)) + 1;
            if (ascensionStart < 0 || levelLoad <= ascensionStart || !code[levelLoad + 1].LoadsConstant(35)
                || code[levelLoad + 2].opcode != OpCodes.Clt || minimum < 1 || code[minimum + 1].opcode != OpCodes.Clt
                || reward <= minimum || multiply <= reward || code[multiply].opcode != OpCodes.Mul)
                throw new InvalidOperationException("Could not locate Heroic kill XP eligibility and award.");

            Replace(reward - 1, multiply + 1, new CodeInstruction(OpCodes.Ldarg_0), Call(nameof(BaseHeroicKillExperience)));
            Replace(minimum - 1, minimum + 2, new CodeInstruction(OpCodes.Ldc_I4_0));
            Replace(levelLoad, levelLoad + 3, Call(nameof(IneligibleForHeroicExperience)));
            code[levelLoad - 1].labels.InsertRange(0, code[ascensionStart].labels);
            code.RemoveRange(ascensionStart, levelLoad - 1 - ascensionStart);
            return code;

            CodeInstruction Call(string method) => new CodeInstruction(OpCodes.Call, AccessTools.DeclaredMethod(typeof(HeroicRewards), method));
            void Replace(int start, int end, params CodeInstruction[] replacement)
            {
                replacement[0].labels.AddRange(code[start].labels);
                code.RemoveRange(start, end - start);
                code.InsertRange(start, replacement);
            }
        }

        private static bool IneligibleForHeroicExperience(Stats player) => !FusionGameplay.HasReachedSpellResetLevel(player);

        private static float BaseHeroicKillExperience(int level) => level < 31
            ? Mathf.Lerp(1f, 6f, (level - 1f) / 30f) : 6f * Mathf.Pow(level - 30f, 1.6807f);

        private static IEnumerable<CodeInstruction> ScaleCharacterExperience(IEnumerable<CodeInstruction> instructions)
        {
            var code = instructions.ToList();
            // The Heroic XP hook also handles a pending profile reset. Change only its ordinary XP multiplier.
            int addition = Enumerable.Range(3, code.Count - 3).SingleOrDefault(i =>
                code[i].opcode == OpCodes.Add && code[i - 1].opcode == OpCodes.Conv_R4 && code[i - 2].IsLdloc()
                && code[i - 3].opcode == OpCodes.Ldc_R4 && Equals(code[i - 3].operand, 1f));
            if (addition == 0) throw new InvalidOperationException("Could not locate Heroic character XP scaling.");
            var perTier = new CodeInstruction(OpCodes.Ldc_R4, CharacterXpPerTier);
            perTier.labels.AddRange(code[addition].labels);
            code[addition].labels.Clear();
            code.Insert(addition, perTier);
            code.Insert(addition + 1, new CodeInstruction(OpCodes.Mul));
            return code;
        }

        internal static void Disconnect()
        {
            activeTier = null;
            selectedTier = null;
            isTrialTestEnemy = null;
            hasKillCredit = null;
            coinOwner = null;
            coinRemainder = 0;
        }

        private static bool Skip() => false;
        private static bool False(ref bool __result) { __result = false; return false; }
        private static bool True(ref bool __result) { __result = true; return false; }
        private static bool Zero(ref int __result) { __result = 0; return false; }
        private static bool One(ref float __result) { __result = 1f; return false; }
        private static bool NoDailyUpgradeCurrency(ref int __3, ref int __4) { __3 = 0; __4 = 0; return false; }

        private static void AfterLoot(LootTable __instance)
        {
            if (DungeonClear.Rerolling) return;
            LootQuality.Settle(__instance);
            if (!IsEnemyLoot(__instance)) return;
            int tier = activeTier?.Invoke() ?? 0;
            var roll = coinRolls.GetValue(__instance, _ => new CoinRoll());
            roll.BaseGold = nativeGoldScaling ? Mathf.RoundToInt((float)__instance.MyGold / (1 + tier)) : __instance.MyGold;
            roll.Credited = false;
            if (tier <= 0) return;
            if (!nativeGoldScaling) __instance.MyGold = Mathf.RoundToInt(__instance.MyGold * (1f + .1f * tier));
            AddBonusDrop(__instance, tier, UnityEngine.Random.value);
        }

        private static readonly float[] RankedDropWeights = { 0f, 1f, .53f, .30f, .16f, .09f, .055f, .028f, .012f };

        internal static float RankedDropChance(int tier, int rank)
        {
            if (tier <= 0 || rank <= 0 || rank >= RankedDropWeights.Length || rank > tier + 1) return 0f;
            return (.05f + .02f * Mathf.Min(10, tier)) * RankedDropWeights[rank] * (rank > tier ? .06f : 1f);
        }

        internal static int RollEquipmentRank(int tier, float roll)
        {
            for (int rank = Mathf.Min(tier + 1, RankedDropWeights.Length - 1); rank > 0; rank--)
            {
                float chance = RankedDropChance(tier, rank);
                if (roll < chance) return rank;
                roll -= chance;
            }
            return 0;
        }

        internal static void RankEquipmentDrops(LootTable loot, int tier, Func<float> roll)
        {
            if (DungeonLoot.Handles(loot, tier)) return;
            if (tier <= 0 || loot.ActualDrops == null || loot.ActualDropsQual == null
                || loot.ActualDrops.Count != loot.ActualDropsQual.Count) return;
            for (int i = 0; i < loot.ActualDrops.Count; i++)
            {
                int quality = loot.ActualDropsQual[i];
                if (quality == 1 && EquipmentFusion.CanFuse(loot.ActualDrops[i]))
                    loot.ActualDropsQual[i] = EquipmentFusion.StandardQuality(RollEquipmentRank(tier, roll()));
            }
        }

        // Elites with perks: each piece of gear they drop has this chance to arrive fused, warlords and secret bosses more. The
        // ranks follow the same limits as every other drop at that tier: up to the tier itself, and rarely one above it.
        internal static float EliteFusedChance(int tier, bool great) => Mathf.Min(.9f, (great ? .65f : .45f) + .03f * Mathf.Clamp(tier, 0, 10));

        internal static int RollEliteRank(int tier, bool great, float chance, Func<float> roll)
        {
            if (chance >= EliteFusedChance(tier, great)) return 0;
            int Rank()
            {
                float total = 0f;
                for (int rank = 1; rank < RankedDropWeights.Length; rank++) total += Mathf.Max(tier, 1) >= rank ? RankedDropWeights[rank] : RankedDropChance(tier, rank) > 0f ? RankedDropWeights[rank] * .06f : 0f;
                float left = roll() * total;
                for (int rank = 1; rank < RankedDropWeights.Length; rank++)
                {
                    float weight = Mathf.Max(tier, 1) >= rank ? RankedDropWeights[rank] : RankedDropChance(tier, rank) > 0f ? RankedDropWeights[rank] * .06f : 0f;
                    if (left < weight) return rank;
                    left -= weight;
                }
                return 1;
            }
            // Warlords and secret bosses keep the better of two rolls.
            return great ? Math.Max(Rank(), Rank()) : Rank();
        }

        internal static void FuseEliteDrops(LootTable loot, bool great, int tier, Func<float> roll)
        {
            if (loot.ActualDrops == null || loot.ActualDropsQual == null || loot.ActualDrops.Count != loot.ActualDropsQual.Count) return;
            for (int i = 0; i < loot.ActualDrops.Count; i++)
            {
                if (!EquipmentFusion.CanFuse(loot.ActualDrops[i])) continue;
                int rank = RollEliteRank(tier, great, roll(), roll);
                if (rank > Math.Max(0, EquipmentFusion.RankOf(loot.ActualDropsQual[i]))) loot.ActualDropsQual[i] = EquipmentFusion.StandardQuality(rank);
            }
        }

        internal static bool AddBonusDrop(LootTable loot, int tier, float roll)
        {
            if (DungeonLoot.Handles(loot, tier)) return false;
            if (tier <= 0 || roll >= .03f * Mathf.Min(10, tier) * Rebirth.LootFactor || loot.ActualDrops == null || loot.ActualDropsQual == null
                || loot.ActualDrops.Count != loot.ActualDropsQual.Count || loot.ActualDrops.Count >= loot.MaxNumberDrops) return false;
            var pool = new[] { loot.RareDrop, loot.UncommonDrop }.Where(items => items != null)
                .SelectMany(items => items).Where(item => item != null && !loot.ActualDrops.Contains(item)).Distinct().ToArray();
            if (pool.Length == 0) return false;
            loot.ActualDrops.Add(pool[UnityEngine.Random.Range(0, pool.Length)]);
            loot.ActualDropsQual.Add(1);
            return true;
        }
    }
}
