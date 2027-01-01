using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using TMPro;
using UnityEngine;

namespace AscendantRealms
{
    internal sealed partial class WorldrootGameplay : IDisposable
    {
        private static WorldrootGameplay active;
        private static readonly FieldInfo MaxManaField = AccessTools.Field(typeof(Stats), "CurrentMaxMana");

        private readonly Harmony harmony = new Harmony("com.abewlb44.ascendantrealms.worldroot");
        private readonly GrandAtlas preview = new GrandAtlas();
        private string atlasPath;
        private Stats atlasPlayer;
        private AtlasStore store;
        private Stats lastVitalsPlayer;
        private int lastVitalsLevel;
        private Spell lastEquippedAura;
        private RegenCarry healthCarry;
        private RegenCarry manaCarry;
        private RegenerationSheet regenerationSheet;
        private CastSpeedRow castSpeedRow;

        internal bool HasActiveCharacter => FusionTestSession.IsActive(GameData.PlayerStats);
        internal string StorageStatus { get; private set; }
        internal int AtlasExperience => HasActiveCharacter ? StoreFor(GameData.PlayerStats)?.Experience ?? 0 : 0;

        internal GrandAtlas CurrentAtlas
        {
            get
            {
                var player = GameData.PlayerStats;
                if (!FusionTestSession.IsActive(player)) return preview;
                return StoreFor(player)?.AtLevel(FusionGameplay.AtlasProgressionLevel(player)) ?? preview;
            }
        }

        private AtlasStore StoreFor(Stats player)
        {
            try
            {
                string path = FusionTestSession.StoragePath(player);
                if (path == null) return null;
                if (player != atlasPlayer || path != atlasPath)
                {
                    atlasPlayer = player;
                    atlasPath = path;
                    store = null;
                    StorageStatus = null;
                    if (FusionGameplay.IsPaladin(player))
                    {
                        string paladinPath = path + ".paladin-atlas";
                        bool exists = File.Exists(paladinPath);
                        var paladinStore = new AtlasStore(paladinPath, paladin: true);
                        if (!exists)
                        {
                            int previousXp = new AtlasStore(path + ".atlas").Experience;
                            paladinStore.ImportIfNew(FusionGameplay.MigratePaladinAtlas(new FusionLedger(path + ".fusion")), previousXp);
                        }
                        store = paladinStore;
                    }
                    else if (FusionGameplay.IsReaver(player))
                    {
                        string reaverPath = path + ".reaver-atlas";
                        bool exists = File.Exists(reaverPath);
                        var reaverStore = new AtlasStore(reaverPath, reaver: true);
                        // The Reaver tree is new: carry the character's earned Atlas experience over once.
                        if (!exists)
                            reaverStore.ImportIfNew(new GrandAtlas(paladin: false, reaver: true), new AtlasStore(path + ".atlas").Experience);
                        store = reaverStore;
                    }
                    else store = new AtlasStore(path + ".atlas");
                }
                return store;
            }
            catch (Exception exception) when (exception is IOException || exception is InvalidDataException || exception is UnauthorizedAccessException)
            {
                ReportStorageFailure(exception);
                return null;
            }
        }

        internal bool ForgetAtlasExperience()
        {
            try { var kept = StoreFor(GameData.PlayerStats); kept?.ForgetExperience(); if (kept != null) Refresh(); return kept != null; }
            catch (Exception exception) when (exception is IOException || exception is InvalidDataException || exception is UnauthorizedAccessException) { ReportStorageFailure(exception); return false; }
        }

        internal bool ChangeAtlas(Func<GrandAtlas, bool> change)
        {
            var player = GameData.PlayerStats;
            if (!FusionTestSession.IsActive(player)) return false;
            try
            {
                bool changed = StoreFor(player)?.Change(FusionGameplay.AtlasProgressionLevel(player), change) ?? false;
                if (changed) StorageStatus = null;
                return changed;
            }
            catch (Exception exception) when (exception is IOException || exception is InvalidDataException || exception is UnauthorizedAccessException)
            {
                ReportStorageFailure(exception);
                Refresh();
                return false;
            }
        }

        private void ReportStorageFailure(Exception exception)
        {
            if (StorageStatus != null) return;
            StorageStatus = "Atlas progress could not be saved or loaded.";
            Debug.LogError("[AscendantRealms] Atlas progress. " + exception);
        }

        internal void SyncCharacter()
        {
            var player = GameData.PlayerStats;
            if (!FusionTestSession.IsActive(player))
            {
                lastVitalsPlayer = null;
                lastEquippedAura = null;
                return;
            }
            var aura = EquippedAura(player);
            bool auraChanged = lastEquippedAura != aura;
            if (lastVitalsPlayer == player && lastVitalsLevel == player.Level && !auraChanged) return;
            lastVitalsPlayer = player;
            lastVitalsLevel = player.Level;
            lastEquippedAura = aura;
            RecalculateVitals(player, auraChanged);
        }

        internal static WorldrootGameplay TryInstall()
        {
            WorldrootGameplay gameplay = null;
            try
            {
                gameplay = new WorldrootGameplay();
                gameplay.Patch(nameof(Stats.CalcStats), prefix: nameof(BeforeCalcStats), postfix: nameof(AfterCalcStats), transpiler: nameof(PatchAttributes));
                gameplay.Patch(nameof(Stats.CalcStats), postfix: nameof(KeepVitals));
                gameplay.Patch(nameof(Stats.HealMe), prefix: nameof(BeforeSpellHeal),
                    arguments: new[] { typeof(Spell), typeof(int), typeof(bool), typeof(bool), typeof(Character) });
                gameplay.Patch(nameof(Stats.TickEffects), transpiler: nameof(PatchHealingTicks), arguments: new[] { typeof(bool) });
                gameplay.Patch("RegenEffects", transpiler: nameof(PatchRegenTicks), arguments: new[] { typeof(float) });
                gameplay.Patch(nameof(Stats.GetCurrentHPRegen), postfix: nameof(AfterRegenDisplay));
                gameplay.Patch(AccessTools.DeclaredMethod(typeof(CalcStats), nameof(CalcStats.UpdateDisplayStats)),
                    postfix: nameof(ShowRegeneration), name: "regeneration display");
                gameplay.InstallAuraHooks();
                gameplay.Patch(nameof(Stats.EarnedXP), transpiler: nameof(RecordExperienceGain), arguments: new[] { typeof(int) });
                gameplay.Patch(nameof(Stats.RaidAddXP), transpiler: nameof(RecordExperienceGain), arguments: new[] { typeof(int) });
                gameplay.InstallMixedTalentHooks();
                active = gameplay;
                try { gameplay.Patch("isCriticalAttack", transpiler: nameof(ApplyEnchantCriticalChance), arguments: Type.EmptyTypes); }
                catch (Exception exception) { Debug.LogWarning("[AscendantRealms] Precise enchantment hook unavailable. " + exception); }
                Debug.Log($"[AscendantRealms] {typeof(WorldrootGameplay).Assembly.GetName().Version.ToString(3)} Atlas gameplay hooks installed");
                return gameplay;
            }
            catch (Exception exception)
            {
                gameplay?.harmony.UnpatchSelf();
                Debug.LogError("[AscendantRealms] Worldroot could not install its gameplay hooks. " + exception);
                return null;
            }
        }

        private void Patch(string name, string prefix = null, string postfix = null,
            string transpiler = null, Type[] arguments = null)
        {
            Patch(AccessTools.DeclaredMethod(typeof(Stats), name, arguments ?? Type.EmptyTypes),
                prefix, postfix, transpiler, name);
        }

        private void Patch(MethodInfo original, string prefix = null, string postfix = null,
            string transpiler = null, string name = null)
        {
            if (original == null) throw new MissingMethodException(name ?? prefix ?? postfix ?? transpiler);
            harmony.Patch(original, PatchMethod(prefix), PatchMethod(postfix), PatchMethod(transpiler));
        }

        private void InstallMixedTalentHooks()
        {
            var startSpell = AccessTools.GetDeclaredMethods(typeof(CastSpell)).Single(method =>
                method.Name == nameof(CastSpell.StartSpell) && method.GetParameters().Length == 2
                && method.GetParameters()[0].ParameterType == typeof(Spell));
            Patch(startSpell, transpiler: nameof(PatchCastingMana));
            foreach (var method in AccessTools.GetDeclaredMethods(typeof(CastSpell)).Where(method =>
                (method.Name == nameof(CastSpell.StartSpell) || method.Name == "StartSpellNoAnim")
                && method.GetParameters().Length >= 2 && method.GetParameters()[0].ParameterType == typeof(Spell)))
                Patch(method, transpiler: nameof(PatchCastTime));
            Patch(AccessTools.DeclaredMethod(typeof(SpellVessel), "ResolveSpell", Type.EmptyTypes),
                transpiler: nameof(PatchResolvedMana));
            Patch(AccessTools.DeclaredMethod(typeof(SpellVessel), "ResolveSpell", Type.EmptyTypes),
                transpiler: nameof(PatchNativeHealingCritical));
            Patch(AccessTools.DeclaredMethod(typeof(SpellVessel), "EndSpell", Type.EmptyTypes),
                transpiler: nameof(PatchSharedRecovery));
            Patch(AccessTools.DeclaredMethod(typeof(PlayerCombat), "HandleDamageResult",
                new[] { typeof(Character), typeof(int).MakeByRefType(), typeof(bool), typeof(bool) }),
                prefix: nameof(BeforeMeleeDamage));
        }

        private static HarmonyMethod PatchMethod(string name) => name == null ? null : new HarmonyMethod(OwnMethod(name));
        private static MethodInfo OwnMethod(string name) => AccessTools.DeclaredMethod(typeof(WorldrootGameplay), name);

        internal static bool IsDruid(Stats player) => !GameData.InCharSelect && player != null
            && player.Myself != null && !player.Myself.isNPC && GameData.CurrentCharacterSlot != null
            && GameData.SaveSlots != null && !string.IsNullOrEmpty(player.MyName)
            && GameData.ClassDB != null && GameData.ClassDB.Druid != null
            && player.CharacterClass == GameData.ClassDB.Druid;

        private static GrandAtlas AtlasFor(Stats stats) => active != null && stats != null
            && FusionTestSession.IsActive(stats) ? active.CurrentAtlas : null;

        private static int Bonus(Stats stats, AtlasStat stat) => (AtlasFor(stats)?.Passive(stat) ?? 0)
            + (stat == AtlasStat.AuraPotency ? Mathf.RoundToInt(3f * RebirthBonuses.Progress(stats)) : 0);

        internal static float CombinedBonus(Stats stats, AtlasStat stat, EquipmentEnchantments.Kind affix) =>
            AtlasPassives.Diminish(stat, (AtlasFor(stats)?.RawPassive(stat) ?? 0)
                + EquipmentEnchantments.RawBonus(stats, affix)
                + (stat == AtlasStat.BuffPotency || stat == AtlasStat.BuffDuration ? 3f * RebirthBonuses.Progress(stats) : 0f));

        internal static float PhysicalDamagePercent(Stats stats) =>
            CombinedBonus(stats, AtlasStat.MeleeDamage, EquipmentEnchantments.Kind.Forceful)
            + FusionGameplay.StonebreakPhysicalBonus(stats);

        internal static float RegenBonus(Stats stats, AtlasStat stat) => AtlasPassives.Diminish(stat,
            (AtlasFor(stats)?.RawPassive(stat) ?? 0) + RebirthBonuses.RegenPercent(stats)
            + (stat == AtlasStat.ManaRegeneration ? EquipmentEnchantments.RawBonus(stats, EquipmentEnchantments.Kind.Spiritual) : 0f))
            // Squire's Discipline sits outside the regeneration taper so its full early bonus applies.
            + (stat == AtlasStat.ManaRegeneration ? SquiresDiscipline.ManaRegenerationPercent(stats) : 0f);

        private static IEnumerable<CodeInstruction> RecordExperienceGain(IEnumerable<CodeInstruction> instructions)
        {
            var code = instructions.ToList();
            var ascension = AccessTools.Field(typeof(Stats), nameof(Stats.CurrentAscensionXP));
            var gains = Enumerable.Range(1, code.Count - 1).Where(i => code[i].StoresField(ascension)
                && code[i - 1].opcode == OpCodes.Add).ToArray();
            if (gains.Length != 1) throw new InvalidOperationException("Could not locate the native combat or raid experience gain.");
            InsertAt(code, gains[0], new CodeInstruction(OpCodes.Ldarg_0),
                new CodeInstruction(OpCodes.Call, OwnMethod(nameof(CreditAtlasExperience))));
            return code;
        }

        private static int CreditAtlasExperience(int nextVanillaExperience, Stats stats)
        {
            var gameplay = active;
            if (gameplay == null || !FusionTestSession.IsActive(stats) || stats.Level < GrandAtlas.MaxEarnedLevel)
                return nextVanillaExperience;
            int amount = nextVanillaExperience - stats.CurrentAscensionXP;
            try
            {
                var store = gameplay.StoreFor(stats);
                if (store != null && amount > 0)
                {
                    int spent = store.AtLevel(stats.Level).Spent;
                    store.GainExperience(amount);
                    gameplay.StorageStatus = null;
                    if (store.AtLevel(stats.Level).Spent != spent)
                    {
                        gameplay.Refresh();
                        FusionGameplay.RefreshKeystoneBook();
                    }
                }
            }
            catch (Exception exception) when (exception is IOException || exception is InvalidDataException || exception is UnauthorizedAccessException)
            {
                gameplay.ReportStorageFailure(exception);
            }
            return nextVanillaExperience;
        }

        // Flat base mana every class gets from level 1, before percentage mana bonuses.
        internal const int StartingManaBonus = 150;

        private static int Scale(int amount, int percent) => ScalePercent(amount, percent);

        private static int ScalePercent(int amount, float percent) => percent == 0 ? amount :
            amount + Mathf.RoundToInt(amount * (percent / 100f));

        private const string HeroicTiers = "com.sedating.erenshordifficulty";

        private static void BeforeCalcStats(Stats __instance, out (int Health, int Mana) __state) => __state = (__instance.CurrentHP, __instance.CurrentMana);

        // Heroic Tiers cuts health and mana down to the maximum without this mod's bonuses.
        [HarmonyAfter(HeroicTiers), HarmonyPriority(Priority.LowerThanNormal)]
        private static void KeepVitals(Stats __instance, (int Health, int Mana) __state, int ___CurrentMaxMana)
        {
            if (AtlasFor(__instance) == null) return;
            if (__instance.CurrentHP < __state.Health) __instance.CurrentHP = Math.Max(__instance.CurrentHP, Math.Min(__state.Health, __instance.CurrentMaxHP));
            if (__instance.CurrentMana < __state.Mana) __instance.CurrentMana = Math.Max(__instance.CurrentMana, Math.Min(__state.Mana, ___CurrentMaxMana));
        }

        // The former order, for comparison: Heroic Tiers last.
        internal static void OldOrderForTest(bool old)
        {
            var target = AccessTools.DeclaredMethod(typeof(Stats), nameof(Stats.CalcStats), Type.EmptyTypes);
            active.harmony.Unpatch(target, OwnMethod(nameof(AfterCalcStats)));
            active.harmony.Patch(target, postfix: old ? new HarmonyMethod(OwnMethod(nameof(AfterCalcStats))) { after = null, priority = Priority.First } : PatchMethod(nameof(AfterCalcStats)));
        }

        // When an attribute passes its ceiling, Heroic Tiers works out health, mana, armor and resistances anew from base,
        // equipment and buffs, so these bonuses come after it.
        [HarmonyAfter(HeroicTiers)]
        private static void AfterCalcStats(Stats __instance, ref int ___CurrentMaxMana, ref int ___CurrentAC, ref int ___CurrentRes,
            ref int ___CurrentMR, ref int ___CurrentER, ref int ___CurrentPR, ref int ___CurrentVR,
            ref float ___actualRunSpeed, ref int ___CurrentMaxStamina, ref int ___AtkRollModifier, ref float ___ArmorPenPercentage, ref int ___CurrentDS)
        {
            FusionGameplay.ApplySummonRankStats(__instance, ref ___CurrentAC, ___CurrentMaxMana, ref ___CurrentMR, ref ___CurrentER,
                ___CurrentPR, ___CurrentVR);
            FusionGameplay.ApplyRankResists(__instance, ref ___CurrentMR, ref ___CurrentER, ref ___CurrentPR);
            FusionGameplay.ApplyLunarMadnessStats(__instance, ref ___CurrentAC, ref ___AtkRollModifier);
            ___AtkRollModifier += FusionGameplay.AuraStatPoints(__instance, FusionGameplay.AuraStat.AttackBonus);
            ___CurrentRes += FusionGameplay.AuraStatPoints(__instance, FusionGameplay.AuraStat.Resonance);
            var atlas = AtlasFor(__instance);
            if (atlas == null) return;
            ___AtkRollModifier += SquiresDiscipline.AttackRoll(__instance) + AdventurersGrit.AttackRoll(__instance);
            ___CurrentMaxMana += StartingManaBonus;
            __instance.CurrentMaxHP = ScalePercent(__instance.CurrentMaxHP,
                CombinedBonus(__instance, AtlasStat.Health, EquipmentEnchantments.Kind.Fortified))
                + Mathf.RoundToInt(EquipmentEnchantments.Bonus(__instance, EquipmentEnchantments.Kind.Vitality));
            ___CurrentMaxMana = ScalePercent(___CurrentMaxMana,
                CombinedBonus(__instance, AtlasStat.Mana, EquipmentEnchantments.Kind.Mindful)) + atlas.WorldrootMaxMana()
                + AuraReserveMana(__instance, Bonus(__instance, AtlasStat.AuraPotency))
                + Mathf.RoundToInt(EquipmentEnchantments.Bonus(__instance, EquipmentEnchantments.Kind.Reservoir));
            ___CurrentAC = Scale(___CurrentAC, atlas.Passive(AtlasStat.Armor));
            ___CurrentMR += Mathf.RoundToInt(CombinedBonus(__instance, AtlasStat.MagicResistance, EquipmentEnchantments.Kind.Spellward));
            ___CurrentER += Mathf.RoundToInt(CombinedBonus(__instance, AtlasStat.ElementalResistance, EquipmentEnchantments.Kind.Elementward));
            ___CurrentPR += Mathf.RoundToInt(CombinedBonus(__instance, AtlasStat.PoisonResistance, EquipmentEnchantments.Kind.Antivenom));
            ___CurrentVR += Mathf.RoundToInt(CombinedBonus(__instance, AtlasStat.VoidResistance, EquipmentEnchantments.Kind.Voidward));
            int prismatic = Mathf.RoundToInt(EquipmentEnchantments.Bonus(__instance, EquipmentEnchantments.Kind.Prismatic));
            ___CurrentMR += prismatic;
            ___CurrentER += prismatic;
            ___CurrentPR += prismatic;
            ___CurrentVR += prismatic;
            ___CurrentDS += Mathf.RoundToInt(EquipmentEnchantments.Bonus(__instance, EquipmentEnchantments.Kind.Thorned));
            ___actualRunSpeed *= 1f + EquipmentEnchantments.Bonus(__instance, EquipmentEnchantments.Kind.Fleet) / 100f;
            float progress = RebirthBonuses.Progress(__instance);
            float vital = .1f * progress;
            ___CurrentMaxStamina = RebirthBonuses.BaseStamina + Mathf.RoundToInt(RebirthBonuses.BaseStamina
                * (vital + EquipmentEnchantments.Bonus(__instance, EquipmentEnchantments.Kind.Enduring) / 100f));
            ___ArmorPenPercentage += RebirthBonuses.ArmorPenetration(__instance);
            if (progress <= 0f) return;
            __instance.CurrentMaxHP += Mathf.RoundToInt(RebirthBonuses.BaseHealth(__instance) * vital);
            ___CurrentMaxMana += Mathf.RoundToInt(RebirthBonuses.BaseMana(__instance) * vital);
            ___CurrentAC += Mathf.RoundToInt(8f * progress);
            ___CurrentRes += Mathf.RoundToInt(2f * progress);
            ___AtkRollModifier += Mathf.RoundToInt(2f * progress);
            ___actualRunSpeed *= 1f + RebirthBonuses.MovePercent(__instance) / 100f;
        }

        private static Stats CasterStats(CastSpell caster) => caster != null && caster.MyChar != null ? caster.MyChar.MyStats : null;

        private static int DiscountMana(int cost, int percent, Stats stats)
        {
            if (cost <= 0) return cost;
            float progress = RebirthBonuses.Progress(stats);
            if (percent == 0 && progress <= 0f) return cost;
            float discount = RebirthBonuses.RaisedCurve(percent + 2f * progress, 35f, 60f, 38f, 65f, progress);
            return Math.Max(1, ScalePercent(cost, -discount));
        }

        // What a spell costs after the bonuses that apply to all of them, in percent of its price.
        internal static float DiscountedManaPercent(Stats stats) => DiscountMana(10000, Bonus(stats, AtlasStat.ManaEfficiency), stats) / 100f;

        private static int CastingMana(Spell spell, CastSpell caster)
        {
            var stats = CasterStats(caster);
            return EffectiveCastingMana(spell, stats);
        }

        internal static int EffectiveCastingMana(Spell spell, Stats stats) =>
            CastingManaAtRank(spell, stats, FusionGameplay.CastingRank(spell, stats));

        internal static int CastingManaAtRank(Spell spell, Stats stats, int rank)
        {
            if (spell == null || spell.ManaCost <= 0) return 0;
            var atlas = AtlasFor(stats);
            int discount = (atlas?.WorldrootSpellModifier(spell.Id, manaCost: true) ?? 0) + (atlas?.Passive(AtlasStat.ManaEfficiency) ?? 0)
                + FusionGameplay.ManaDiscount(spell, rank);
            int baseCost = spell.ManaCost;
            bool native = !spell.WornEffect && !string.IsNullOrEmpty(spell.Id) && spell.Id.All(char.IsDigit);
            int premium;
            if ((IsDruid(stats) || FusionGameplay.PaladinPrototypeActive && stats == GameData.PlayerStats)
                && native && SpellConstellations.IsForClass(spell, stats.CharacterClass))
            {
                float levelProgress = Mathf.InverseLerp(1f, 35f, spell.RequiredLevel);
                baseCost = Mathf.CeilToInt(baseCost * Mathf.Lerp(1.10f, 1.35f, levelProgress));
                premium = (int)((baseCost * (long)Mathf.Clamp(rank, 0, FusionLedger.MaxRank) + 9) / 10);
            }
            else premium = FusionGameplay.RankedManaPremium(baseCost, rank);

            if (native && rank > 0) premium += LowLevelFusionManaPremium(spell, baseCost, rank);
            return DiscountMana(baseCost, discount, stats) + premium;
        }

        internal static int LowLevelFusionManaPremium(Spell spell, int baseCost, int rank)
        {
            if (spell.RequiredLevel >= 21 || !(FusionGameplay.IsDamageSpell(spell) || FusionGameplay.IsHealingSpell(spell)))
                return 0;
            float earlySpellWeight = 1f - Mathf.InverseLerp(1f, 21f, spell.RequiredLevel);
            float rankProgress = Mathf.InverseLerp(0f, FusionLedger.MaxRank, rank);
            return Mathf.RoundToInt((12f + baseCost * .5f) * earlySpellWeight * rankProgress * rankProgress);
        }

        internal const int PeriodicSpellPowerPercent = 33;

        internal static (float General, int Specific) SpellDamageModifiers(Stats caster, Spell spell, bool periodic,
            GameData.DamageType? damageType = null, Spell effect = null, bool bleeding = false)
        {
            if (spell == null) return default;
            var atlas = AtlasFor(caster);
            var school = AtlasSpellSchools.Native(spell, damageType ?? spell.MyDamageType, effect, bleeding);
            float general = StackedSpellDamage(caster, spell.Id, periodic, school)
                + (periodic ? 0 : FusionGameplay.RankCountercastBonus(caster));
            return (general, (atlas?.WorldrootSpellModifier(spell.Id, manaCost: false) ?? 0)
                + DungeonLoot.SignatureSpellBonus(caster, spell.Id, periodic, school, damageType ?? spell.MyDamageType));
        }

        private static float RawSpellPower(Stats caster, GrandAtlas atlas) =>
            (atlas?.RawPassive(AtlasStat.SpellDamage) ?? 0)
            + EquipmentEnchantments.RawBonus(caster, EquipmentEnchantments.Kind.Arcane);

        internal static int SpellSchoolDamage(Stats caster, AtlasStat school) => AtlasFor(caster)?.RawPassive(school) ?? 0;

        internal static float SpellCriticalChance(Stats caster) =>
            (AtlasFor(caster)?.RawPassive(AtlasStat.SpellCriticalChance) ?? 0)
            + EquipmentEnchantments.RawBonus(caster, EquipmentEnchantments.Kind.SpellPrecision)
            + FusionGameplay.AuraStatFor(caster, FusionGameplay.AuraStat.SpellCrit);

        internal static float StackedSpellDamage(Stats caster, string spellId, bool periodic, AtlasStat? school = null)
        {
            var atlas = AtlasFor(caster);
            float spellPower = RawSpellPower(caster, atlas);
            return AtlasPassives.Diminish(AtlasStat.SpellDamage,
                (periodic ? spellPower * (PeriodicSpellPowerPercent / 100f) + (atlas?.RawPassive(AtlasStat.PeriodicDamage) ?? 0)
                    + EquipmentEnchantments.RawBonus(caster, EquipmentEnchantments.Kind.Withering) : spellPower)
                + (school.HasValue ? atlas?.RawPassive(school.Value) ?? 0 : 0)
                + EquipmentEnchantments.SpellDamage(caster, spellId));
        }

        internal static float SpellHealingPercent(Stats caster, int fusionBonus)
        {
            var atlas = AtlasFor(caster);
            return fusionBonus + RebirthBonuses.HealingPercent(caster) + FusionGameplay.AuraStatFor(caster, FusionGameplay.AuraStat.Healing)
                + AtlasPassives.Diminish(AtlasStat.Healing,
                (atlas?.RawPassive(AtlasStat.Healing) ?? 0)
                + EquipmentEnchantments.RawBonus(caster, EquipmentEnchantments.Kind.Rejuvenating)
                + RawSpellPower(caster, atlas) / 3f);
        }

        internal static int ScaleSpellHealing(int amount, float flat, Stats caster, int fusionBonus) =>
            FusionGameplay.ScaleCombined(amount + flat, SpellHealingPercent(caster, fusionBonus));

        private static void BeforeMeleeDamage(Stats ___myStats, ref int __1)
        {
            var atlas = AtlasFor(___myStats);
            if (__1 > 0 && FusionTestSession.IsActive(___myStats))
                __1 = FusionGameplay.ScaleCombined(__1, PhysicalDamagePercent(___myStats)
                    + SquiresDiscipline.MeleeDamagePercent(___myStats) + AdventurersGrit.MeleeDamagePercent(___myStats)) + (atlas?.WorldrootMeleeDamage() ?? 0);
        }

        private static void AfterRegenDisplay(Stats __instance, ref int __result) =>
            __result = ScalePercent(__result, RegenBonus(__instance, AtlasStat.Regeneration));

        private static void ShowRegeneration(Stats ___PlayerStats, TMP_Text ___DispManaRegen, TMP_Text ___DispRegen, TMP_Text ___DispStr, TMP_Text ___DispEnd, TMP_Text ___DispDex,
            TMP_Text ___DispAgi, TMP_Text ___DispInt, TMP_Text ___DispWis, TMP_Text ___DispCha, TMP_Text ___DispRef, TMP_Text ___DispHaste)
        {
            if (active == null || !FusionTestSession.IsActive(___PlayerStats)) return;
            if (___DispHaste != null && ___DispHaste.gameObject.activeInHierarchy)
            {
                if (active.castSpeedRow?.Matches(___DispHaste) != true)
                {
                    active.castSpeedRow?.Dispose();
                    active.castSpeedRow = CastSpeedRow.Create(new[] { ___DispStr, ___DispEnd, ___DispDex, ___DispAgi, ___DispInt, ___DispWis, ___DispCha, ___DispRef, ___DispHaste });
                }
                active.castSpeedRow?.Show(___PlayerStats);
            }
            if (___DispManaRegen != null)
                ___DispManaRegen.text = active.ManaRegenerationPerTick(___PlayerStats).ToString();
            if (___DispRegen != null)
                ___DispRegen.text = HealthRegenerationPerTick(___PlayerStats).ToString("0.#");

            if (___DispRegen == null || ___DispManaRegen == null || !___DispRegen.gameObject.activeInHierarchy) return;
            if (active.regenerationSheet == null || !active.regenerationSheet.Matches(___DispRegen))
            {
                active.regenerationSheet?.Dispose();
                active.regenerationSheet = RegenerationSheet.Create(___DispRegen, ___DispManaRegen);
            }
            if (active.regenerationSheet == null) return;
            float heroic = HeroicCombatCaps.RegenerationMultiplier(___PlayerStats.Myself);
            active.regenerationSheet.Show(___PlayerStats,
                active.PreviewHealthTick(___PlayerStats, heroic), active.PreviewManaTick(___PlayerStats, heroic),
                active.PreviewHealthTick(___PlayerStats, 50f * heroic), active.PreviewManaTick(___PlayerStats, 50f * heroic));
        }

        internal static float HealthRegenerationPerTick(Stats player)
        {
            return active?.PreviewHealthTick(player, PlayerRegenerationMultiplier(player)) ?? 0;
        }

        private int PreviewHealthTick(Stats player, float multiplier)
        {
            if (player.StopAllRegen || player.CombatStance?.StopRegen == true) return 0;
            float neutral = player.Level + Mathf.RoundToInt((2 * player.EndScaleMod / 100f) * player.GetCurrentEnd());
            RegenCarry preview = healthCarry;
            return Mathf.RoundToInt(Regenerate(neutral * multiplier, player, AtlasStat.Regeneration, ref preview))
                + Mathf.RoundToInt(HeroicCombatCaps.FlatHealthRegeneration(player) * multiplier);
        }

        private int ManaRegenerationPerTick(Stats player) => PreviewManaTick(player, PlayerRegenerationMultiplier(player));

        private int PreviewManaTick(Stats player, float multiplier)
        {
            if (player.StopAllRegen) return 0;
            int amount = Mathf.RoundToInt(multiplier * (player.WisScaleMod / 140f) * player.GetCurrentWis());
            // Preview the next tick without advancing its fractional bonus carry.
            RegenCarry preview = manaCarry;
            return (int)Regenerate(amount, player, AtlasStat.ManaRegeneration, ref preview)
                + Mathf.RoundToInt(HeroicCombatCaps.FlatManaRegeneration(player) * multiplier);
        }

        private static float PlayerRegenerationMultiplier(Stats player)
        {
            // Stats.Update uses these timers even when the combat indicator has already cleared.
            float multiplier = player.RecentDmg <= 0f && player.RecentCast <= 0f ? 50f
                : GameData.PlayerControl?.Sitting == true ? 26f : 1f;
            return multiplier * HeroicCombatCaps.RegenerationMultiplier(player.Myself);
        }

        private static void BeforeSpellHeal(Stats __instance, Spell __0, ref int __1, ref bool __2, bool __3, Character __4)
        {
            if (__1 > 0 && __0 != null && !__0.WornEffect && __4 != null)
            {
                if (__3)
                {
                    __1 = FusionGameplay.RankedNativeManaRestore(FusionGameplay.NativeManaRestore(__0, __instance, __1), FusionGameplay.CastingRank(__0, __4.MyStats))
                        + FusionGameplay.ManaMasteryBonus(__4.MyStats, __0);
                    return;
                }
                if (DungeonLoot.IsProc(__0))
                    __1 = Math.Min(__1, __0.TargetHealing);
                __1 = DungeonItemSpells.TryGet(__0, out var itemEffect)
                    ? DungeonItemSpells.Amount(__0, __1, itemEffect.Tier, __4.MyStats)
                    : FusionGameplay.ScaleItemSpellAmount(__0, __4.MyStats, __1);
                __1 = ScaleSpellHealing(__1, FusionGameplay.DirectHealingMasteryBonus(__4.MyStats, __0),
                    __4.MyStats, FusionGameplay.SpellPower(__0, __4.MyStats));
                __1 = FusionGameplay.HolyHealingReceived(__instance, __1);
                if (!__0.Lifetap && __0.Type == Spell.SpellType.Heal && !__2)
                {
                    float critical = HealingCriticals.Roll(__4, nativeHealingAscension: true);
                    __2 = critical > 1f;
                    __1 = Mathf.RoundToInt(__1 * critical);
                }
            }
        }

        private static int ScaleHealingTick(int amount, Stats recipient, int effectIndex)
        {
            if (active == null) return amount;
            var effect = recipient.StatusEffects[effectIndex];
            if (amount > 0 && effect.Effect != null && !effect.Effect.WornEffect && effect.Owner != null)
            {
                var (healingPercent, extra) = FusionGameplay.RankedHealingTick(effect, effect.Owner.MyStats);
                amount = FusionGameplay.EquipmentHealingTick(effect, effect.Owner.MyStats, amount);
                int scaled = ScaleSpellHealing(amount, FusionGameplay.PeriodicMasteryBonus(effect, effect.Owner.MyStats) + extra,
                    effect.Owner.MyStats, healingPercent);
                scaled = FusionGameplay.HolyHealingReceived(recipient, scaled);
                if (!effect.Effect.Lifetap)
                {
                    scaled = Mathf.RoundToInt(scaled * HealingCriticals.Roll(effect.Owner, nativeHealingAscension: false));
                    scaled = SpellForms.Healed(FusionGameplay.FormTickKey(effect, effect.Owner), recipient.Myself, scaled);
                }
                int healed = Math.Min(scaled, recipient.CurrentMaxHP - recipient.CurrentHP);
                FusionGameplay.PeriodicEffect(effect, effect.Owner, recipient, healed, healing: true);
                FusionGameplay.RecordPeriodicMastery(effect, effect.Owner, healed);
                FusionGameplay.RecordNativeSpellTick(effect, effect.Owner, recipient, healed, healing: true);
                return scaled;
            }
            return amount;
        }

        private static Character DamageTickCaster(StatusEffect effect)
        {
            if (effect.fromPlayer && effect.CreditDPS != null && effect.CreditDPS.MyStats == GameData.PlayerStats)
                return effect.CreditDPS;
            return effect.Owner;
        }

        private static float ScaleDamageTick(float amount, Stats recipient, int effectIndex)
        {
            var effect = recipient.StatusEffects[effectIndex];
            var caster = DamageTickCaster(effect);
            if (amount <= 0f || effect.Effect == null || effect.Effect.WornEffect || caster == null) return amount;
            return FusionGameplay.ApplyPeriodicDamage(effect, caster.MyStats, amount, recipient: recipient);
        }

        private static int ObserveDamageTick(int amount, Stats recipient, int effectIndex)
        {
            var effect = recipient.StatusEffects[effectIndex];
            var caster = DamageTickCaster(effect);
            if (amount > 0 && effect.Effect != null && !effect.Effect.WornEffect && caster != null)
                FusionGameplay.PeriodicEffect(effect, caster, recipient, amount, healing: false);
            return amount;
        }

        private static int DamageTickWithMastery(Character target, int amount, bool fromPlayer, GameData.DamageType element,
            Character credit, bool offhand, bool critical, int hate, Stats recipient, int effectIndex)
        {
            var effect = recipient.StatusEffects[effectIndex];
            var source = DamageTickCaster(effect);
            int before = recipient.CurrentHP;
            WorldBoss.Ticking = effect.Owner != null ? effect.Owner : effect.CreditDPS != null ? effect.CreditDPS : source;
            var form = SpellForms.Enter(FusionGameplay.FormTickKey(effect, source), true);
            int result;
            try { result = target.DamageMe(amount, fromPlayer, element, credit, offhand, critical, hate); }
            finally { SpellForms.Leave(form); }
            WorldBoss.Ticking = null;
            int dealt = before - Math.Max(0, recipient.CurrentHP);
            FusionGameplay.IgniteFromNativeTick(effect, source, target, dealt);
            FusionGameplay.ApplyBloodPactSpellTick(effect, source, target, dealt);
            FusionGameplay.RecordPeriodicMastery(effect, source, dealt);
            FusionGameplay.RecordNativeSpellTick(effect, source, recipient, dealt, healing: false);
            FusionGameplay.ApplySelectedDotMilestones(effect, source, recipient, dealt);
            return result;
        }

        private static int BleedTickWithMastery(Character target, int amount, bool fromPlayer, Character credit,
            Stats recipient, int effectIndex)
        {
            var effect = recipient.StatusEffects[effectIndex];
            var source = DamageTickCaster(effect);
            if (source != null && effect.Effect != null && !effect.Effect.WornEffect && amount > 0)
            {
                amount = Mathf.RoundToInt(FusionGameplay.ApplyPeriodicDamage(effect, source.MyStats, amount,
                    includeFlat: effect.Effect.TargetDamage <= 0, recipient: recipient, bleeding: true));
                amount = ScalePercent(amount, RebirthBonuses.DamagePercent(RebirthBonuses.OwnerStats(source)));
            }
            int before = recipient.CurrentHP;
            WorldBoss.Ticking = effect.Owner != null ? effect.Owner : effect.CreditDPS != null ? effect.CreditDPS : source;
            amount = SpellForms.Bleed(target, source, amount, FusionGameplay.FormTickKey(effect, source), out var formed);
            int result = target.BleedDamageMe(amount, fromPlayer, credit);
            WorldBoss.Ticking = null;
            int dealt = before - Math.Max(0, recipient.CurrentHP);
            formed?.Invoke(dealt);
            if (dealt > 0 && recipient.CurrentHP <= 0)
                FusionGameplay.ObserveBlightLethalHit(target);
            FusionGameplay.IgniteFromNativeTick(effect, source, target, dealt);
            FusionGameplay.ApplyBloodPactSpellTick(effect, source, target, dealt);
            FusionGameplay.RecordPeriodicMastery(effect, source, dealt);
            FusionGameplay.RecordNativeSpellTick(effect, source, recipient, dealt, healing: false);
            if (effect.Effect?.TargetDamage <= 0 && source != null && dealt > 0)
                FusionGameplay.PeriodicEffect(effect, source, recipient, dealt, healing: false);
            FusionGameplay.ApplySelectedDotMilestones(effect, source, recipient, dealt);
            return result;
        }

        private static float ScaleRegenTick(float amount, Stats player) => active == null ? amount :
            Regenerate(amount, player, AtlasStat.Regeneration, ref active.healthCarry);

        private static float ScaleManaRegenTick(float amount, Stats player) => active == null ? amount :
            Regenerate(amount, player, AtlasStat.ManaRegeneration, ref active.manaCarry);

        private static float Regenerate(float amount, Stats player, AtlasStat stat, ref RegenCarry carry)
        {
            var atlas = AtlasFor(player);
            float percent = RegenBonus(player, stat);
            if (percent == 0 || amount <= 0f) return amount;
            if (carry.Player != player || carry.Atlas != atlas || carry.Percent != percent)
            {
                carry.Player = player;
                carry.Atlas = atlas;
                carry.Percent = percent;
                carry.Remainder = 0;
            }
            double bonus = carry.Remainder + amount * percent / 100.0;
            int whole = (int)Math.Floor(bonus + 1e-9);
            carry.Remainder = Math.Max(0, bonus - whole);
            return Mathf.RoundToInt(amount) + whole;
        }

        private struct RegenCarry
        {
            internal Stats Player;
            internal GrandAtlas Atlas;
            internal float Percent;
            internal double Remainder;
        }

        internal void Refresh()
        {
            if (!HasActiveCharacter) return;
            RecalculateVitals(GameData.PlayerStats);
        }

        private void RecalculateVitals(Stats stats, bool auraChanged = false)
        {
            if (auraChanged || EquippedAura(stats) != null || stats.StatusEffects?.Any(status =>
                status != null && status.Owner == stats.Myself && IsTimedStatBuff(status.Effect)) == true)
                recalculateAuraStats(stats);
            stats.CalcStats();
            stats.CurrentHP = Math.Min(stats.CurrentHP, stats.CurrentMaxHP);
            stats.CurrentMana = Math.Min(stats.CurrentMana, (int)MaxManaField.GetValue(stats));
        }

        public void Dispose()
        {
            if (active != this) return;
            var atlas = AtlasFor(GameData.PlayerStats);
            bool hadVitalBonus = atlas != null && atlas.Spent > 0;
            regenerationSheet?.Dispose();
            castSpeedRow?.Dispose();
            castSpeedRow = null;
            active = null;
            harmony.UnpatchSelf();
            if (hadVitalBonus && HasActiveCharacter) RecalculateVitals(GameData.PlayerStats);
        }

        private static IEnumerable<CodeInstruction> PatchCastingMana(IEnumerable<CodeInstruction> instructions) =>
            PatchManaReads(instructions, expectedReads: 1, useVessel: false);

        private static IEnumerable<CodeInstruction> PatchAttributes(IEnumerable<CodeInstruction> instructions)
        {
            var code = instructions.ToList();
            string[] name = { "CurrentStr", "CurrentEnd", "CurrentDex", "CurrentAgi", "CurrentInt", "CurrentWis", "CurrentCha" };
            for (int i = 0; i < name.Length; i++)
            {
                var field = AccessTools.Field(typeof(Stats), name[i]);
                int store = code.FindIndex(instruction => instruction.StoresField(field));
                if (field == null || field.FieldType != typeof(int) || store < 0 ||
                    code.Count(instruction => instruction.StoresField(field)) != 1)
                    throw new InvalidOperationException("Could not locate the native attribute write for " + name[i] + ".");
                InsertAt(code, store, new CodeInstruction(OpCodes.Ldarg_0),
                    new CodeInstruction(OpCodes.Ldc_I4, (int)AtlasStat.Strength + i),
                    new CodeInstruction(OpCodes.Call, OwnMethod(nameof(ApplyAttribute))));
            }
            return code;
        }

        private static int ApplyAttribute(int amount, Stats stats, AtlasStat stat)
        {
            amount += FusionGameplay.PermanentScrollAttribute(stats, stat);
            var atlas = AtlasFor(stats);
            if (atlas == null) return amount;
            return amount + Mathf.RoundToInt(AtlasPassives.Diminish(stat,
                atlas.RawPassive(stat) + RebirthBonuses.Attribute(stats)));
        }

        private static IEnumerable<CodeInstruction> PatchCastTime(IEnumerable<CodeInstruction> instructions)
        {
            var code = instructions.ToList();
            var castTime = AccessTools.Field(typeof(CastSpell), "castTime");
            int write = code.FindIndex(instruction => instruction.StoresField(castTime));
            if (write < 0 || code.Count(instruction => instruction.StoresField(castTime)) != 1)
                throw new InvalidOperationException("Could not locate the native cast time.");
            InsertAt(code, write, new CodeInstruction(OpCodes.Ldarg_1), new CodeInstruction(OpCodes.Ldarg_0),
                new CodeInstruction(OpCodes.Call, OwnMethod(nameof(ApplyCastTime))));
            return code;
        }

        private static float ApplyCastTime(float time, Spell spell, CastSpell caster)
        {
            var stats = CasterStats(caster);
            float adjusted = FusionGameplay.ApplyLucidMind(time, FusionGameplay.CastTime(time, spell, stats), spell, stats)
                - time * CastSpeedReduction(stats) / 100f;
            adjusted = ApplyTimingCurve(time, adjusted, AtlasStat.CastSpeed, stats);
            adjusted = FusionGameplay.SpendRankQuickcast(time, adjusted, spell, stats);
            return FusionGameplay.HostileCastTime(FusionGameplay.AlphaCompanionCastTime(adjusted, stats), stats);
        }

        // How much shorter casts are, after diminishing returns: what the character sheet shows.
        internal static float CastSpeed(Stats stats) => 100f - 100f * ApplyTimingCurve(1f, 1f - CastSpeedReduction(stats) / 100f, AtlasStat.CastSpeed, stats);

        internal static float CastSpeedReduction(Stats stats) => (AtlasFor(stats)?.RawPassive(AtlasStat.CastSpeed) ?? 0)
                + EquipmentEnchantments.RawBonus(stats, EquipmentEnchantments.Kind.Swiftcast)
                + EquipmentEnchantments.RawBonus(stats, EquipmentEnchantments.Kind.Haste)
                + 2f * RebirthBonuses.Progress(stats)
                + FusionGameplay.AuraStatFor(stats, FusionGameplay.AuraStat.CastHaste);

        internal static int KeystoneMana(int cost, int rank, int level35RankTenCost, int level, Stats stats)
        {
            double benchmark = level35RankTenCost * (Mathf.Clamp(level, 1, 35) / 35d);
            double rankTenCost = Math.Max(cost * 2.6d, benchmark);
            double rankProgress = Mathf.Clamp(rank, 0, 10) / 10d;
            int rankedCost = (int)Math.Round(cost * Math.Pow(rankTenCost / cost, rankProgress));
            return DiscountMana(rankedCost, Bonus(stats, AtlasStat.ManaEfficiency), stats);
        }

#if PALADIN_FIXTURE
        internal static int PreviousLinearKeystoneMana(int cost, int rank, Stats stats) =>
            DiscountMana(cost, Bonus(stats, AtlasStat.ManaEfficiency), stats) + FusionGameplay.RankedManaPremium(cost, rank);
#endif

        internal static float KeystoneSharedRecovery(Stats stats, int rankReduction, float masteryReduction = 0f) =>
            ApplyTimingCurve(.5f, .5f * (1f - ((AtlasFor(stats)?.RawPassive(AtlasStat.Recovery) ?? 0)
                + 2f * RebirthBonuses.Progress(stats) + rankReduction + masteryReduction) / 100f),
                AtlasStat.Recovery, stats);

        private static IEnumerable<CodeInstruction> PatchSharedRecovery(IEnumerable<CodeInstruction> instructions)
        {
            var code = instructions.ToList();
            var cooldown = AccessTools.Field(typeof(Hotkeys), "Cooldown");
            var writes = Enumerable.Range(1, code.Count - 1).Where(i => code[i].StoresField(cooldown)
                && code[i - 1].opcode == OpCodes.Ldc_R4 && Equals(code[i - 1].operand, 20f)).ToArray();
            if (writes.Length != 1) throw new InvalidOperationException("Could not locate the native global cooldown.");
            var spell = AccessTools.Field(typeof(SpellVessel), "spell");
            var source = AccessTools.Field(typeof(SpellVessel), "SpellSource");
            InsertAt(code, writes[0], new CodeInstruction(OpCodes.Ldarg_0), new CodeInstruction(OpCodes.Ldfld, spell),
                new CodeInstruction(OpCodes.Ldarg_0), new CodeInstruction(OpCodes.Ldfld, source),
                new CodeInstruction(OpCodes.Call, OwnMethod(nameof(ApplySharedRecovery))));
            var individualCooldown = AccessTools.Field(typeof(Spell), nameof(Spell.Cooldown));
            var cooldownReads = Enumerable.Range(0, code.Count).Where(i => code[i].LoadsField(individualCooldown)).Reverse().ToArray();
            foreach (int i in cooldownReads)
                InsertAt(code, i + 1, new CodeInstruction(OpCodes.Ldarg_0), new CodeInstruction(OpCodes.Ldfld, spell),
                    new CodeInstruction(OpCodes.Ldarg_0), new CodeInstruction(OpCodes.Ldfld, source),
                    new CodeInstruction(OpCodes.Call, OwnMethod(nameof(ApplyIndividualRecovery))));
            return code;
        }

        private static float ApplyIndividualRecovery(float time, Spell spell, CastSpell caster) =>
            FusionGameplay.UtilityIndividualRecovery(time, spell, CasterStats(caster));

        private static float ApplySharedRecovery(float time, Spell spell, CastSpell caster)
        {
            var stats = CasterStats(caster);
            float benefit = (AtlasFor(stats)?.RawPassive(AtlasStat.Recovery) ?? 0) + 2f * RebirthBonuses.Progress(stats);
            float adjusted = FusionGameplay.SharedRecovery(time, spell, stats) - time * benefit / 100f;
            return ApplyTimingCurve(time, adjusted, AtlasStat.Recovery, stats);
        }

        internal static float ApplyTimingCurve(float nativeTime, float adjusted, AtlasStat stat, Stats stats = null)
        {
            if (nativeTime <= 0f || adjusted >= nativeTime) return adjusted;
            float raw = (1f - adjusted / nativeTime) * 100f;
            float progress = RebirthBonuses.Progress(stats);
            float effective = stat == AtlasStat.Recovery
                ? RebirthBonuses.RaisedCurve(raw, 30f, 60f, 35f, 65f, progress)
                : RebirthBonuses.RaisedCurve(raw, 25f, 55f, 30f, 60f, progress);
            return nativeTime * (1f - effective / 100f);
        }

        private static IEnumerable<CodeInstruction> ApplyEnchantCriticalChance(IEnumerable<CodeInstruction> instructions)
        {
            var code = instructions.ToList();
            int call = code.FindLastIndex(ins => ins.opcode == OpCodes.Call && ins.operand is MethodInfo method
                && method.DeclaringType == typeof(UnityEngine.Random) && method.Name == nameof(UnityEngine.Random.Range)
                && method.ReturnType == typeof(int));
            if (call < 2 || call + 2 >= code.Count || code[call - 2].opcode != OpCodes.Ldc_I4_0
                || (code[call - 1].opcode != OpCodes.Ldc_I4_S && code[call - 1].opcode != OpCodes.Ldc_I4)
                || !code[call + 1].opcode.Name.StartsWith("ldloc", StringComparison.Ordinal)
                || (code[call + 2].opcode != OpCodes.Bge_S && code[call + 2].opcode != OpCodes.Bge))
                throw new InvalidOperationException("Could not locate the native critical hit roll. "
                    + string.Join(" | ", code.Skip(Math.Max(0, call - 2)).Take(5).Select(ins => ins.ToString())));
            code[call - 2].opcode = OpCodes.Ldarg_0;
            code[call - 2].operand = null;
            code[call - 1].opcode = code[call + 1].opcode;
            code[call - 1].operand = code[call + 1].operand;
            code[call].operand = OwnMethod(nameof(RollCriticalHit));
            code[call + 1].opcode = OpCodes.Nop;
            code[call + 2].opcode = OpCodes.Brfalse;
            return code;
        }

        private static bool RollCriticalHit(Stats stats, int nativeChance)
        {
            float bonus = MeleeCriticalBonus(stats);
            int cap = FusionTestSession.IsActive(stats) ? (int)RebirthBonuses.WeaponCriticalCap : 100;
            if (bonus <= 0f || nativeChance >= cap) return UnityEngine.Random.Range(0, 100) < Mathf.Min(nativeChance, cap);
            return UnityEngine.Random.value * 100f < Mathf.Min(cap, nativeChance + bonus);
        }

        internal static float MeleeCriticalBonus(Stats stats) =>
            EquipmentEnchantments.RawBonus(stats, EquipmentEnchantments.Kind.Precise) + RebirthBonuses.CriticalChance(stats)
            + FusionGameplay.AuraStatFor(stats, FusionGameplay.AuraStat.CritChance);

        private static IEnumerable<CodeInstruction> PatchResolvedMana(IEnumerable<CodeInstruction> instructions) =>
            PatchManaReads(instructions, expectedReads: 5, useVessel: true);

        private static IEnumerable<CodeInstruction> PatchNativeHealingCritical(IEnumerable<CodeInstruction> instructions)
        {
            var code = instructions.ToList();
            int id = code.FindIndex(instruction => instruction.opcode == OpCodes.Ldstr
                && Equals(instruction.operand, HealingCriticals.NativeAscensionId));
            if (id < 0 || id + 3 >= code.Count || code[id + 3].opcode != OpCodes.Mul)
                throw new InvalidOperationException("Could not locate the native healing critical roll.");
            code[id + 2].opcode = OpCodes.Ldarg_0;
            code[id + 2].operand = null;
            code[id + 3].opcode = OpCodes.Ldfld;
            code[id + 3].operand = AccessTools.Field(typeof(SpellVessel), "SpellSource");
            InsertAt(code, id + 4, new CodeInstruction(OpCodes.Ldfld, AccessTools.Field(typeof(CastSpell), nameof(CastSpell.MyChar))),
                new CodeInstruction(OpCodes.Call, OwnMethod(nameof(LegacyHealingChance))));
            return code;
        }

        private static int LegacyHealingChance(int rank, Character caster) => HealingCriticals.Applies(caster) ? 0 : rank * 20;

        private static IEnumerable<CodeInstruction> PatchManaReads(IEnumerable<CodeInstruction> instructions,
            int expectedReads, bool useVessel)
        {
            var code = instructions.ToList();
            var manaCost = AccessTools.Field(typeof(Spell), nameof(Spell.ManaCost));
            var source = useVessel ? AccessTools.Field(typeof(SpellVessel), "SpellSource") : null;
            var reads = Enumerable.Range(0, code.Count).Where(index => code[index].LoadsField(manaCost)).ToArray();
            if (reads.Length != expectedReads || (useVessel && source == null))
                throw new InvalidOperationException("Could not identify the vanilla mana cost calculation.");

            for (int i = reads.Length - 1; i >= 0; i--)
            {
                int index = reads[i];
                code[index].opcode = OpCodes.Call;
                code[index].operand = OwnMethod(nameof(CastingMana));
                var instance = new CodeInstruction(OpCodes.Ldarg_0);
                if (useVessel) InsertAt(code, index, instance, new CodeInstruction(OpCodes.Ldfld, source));
                else InsertAt(code, index, instance);
            }
            return code;
        }

        private static IEnumerable<CodeInstruction> PatchRegenTicks(IEnumerable<CodeInstruction> instructions)
        {
            var code = instructions.ToList();
            var round = AccessTools.Method(typeof(Mathf), nameof(Mathf.RoundToInt));
            foreach (var (field, helper) in new[]
            {
                (nameof(Stats.CurrentHP), nameof(ScaleRegenTick)),
                (nameof(Stats.CurrentMana), nameof(ScaleManaRegenTick))
            })
            {
                var target = AccessTools.Field(typeof(Stats), field);
                int index = code.FindIndex(instruction => instruction.StoresField(target)) - 2;
                if (index < 0 || !code[index].Calls(round) || code[index + 1].opcode != OpCodes.Add)
                    throw new InvalidOperationException("Could not find the native regen calculation for " + field + ".");
                InsertAt(code, index, new CodeInstruction(OpCodes.Ldarg_0),
                    new CodeInstruction(OpCodes.Call, OwnMethod(helper)));
            }
            return code;
        }

        private static IEnumerable<CodeInstruction> PatchHealingTicks(IEnumerable<CodeInstruction> instructions)
        {
            var code = instructions.ToList();
            var targetHealing = AccessTools.Field(typeof(Spell), nameof(Spell.TargetHealing));
            var health = AccessTools.Field(typeof(Stats), nameof(Stats.CurrentHP));
            var statusEffects = AccessTools.PropertyGetter(typeof(Stats), nameof(Stats.StatusEffects));

            var healingReads = Enumerable.Range(0, code.Count).Where(i => code[i].LoadsField(targetHealing)).ToArray();
            if (healingReads.Length != 2)
                throw new InvalidOperationException("Could not identify the vanilla healing tick calculation.");

            int read = healingReads[1];
            int store = code.FindIndex(read + 1, instruction => instruction.StoresField(health));
            int start = store - 5;
            // Recover the existing locals for the effect index and amount from the surrounding IL.
            if (start <= read || !code[read + 1].IsStloc() || !code[read + 3].Calls(statusEffects)
                || !code[read + 4].IsLdloc() || code[read + 5].opcode != OpCodes.Ldelem_Ref
                || code[start].opcode != OpCodes.Ldarg_0 || code[start + 1].opcode != OpCodes.Ldarg_0
                || !code[start + 2].LoadsField(health) || !code[start + 3].IsLdloc()
                || !Equals(code[start + 3].operand, code[read + 1].operand)
                || code[start + 4].opcode != OpCodes.Add)
                throw new InvalidOperationException("Could not locate the vanilla healing tick HP write.");

            var effectIndex = code[read + 4];
            InsertAt(code, start,
                CopyOpcode(code[start + 3]), new CodeInstruction(OpCodes.Ldarg_0), CopyOpcode(effectIndex),
                new CodeInstruction(OpCodes.Call, OwnMethod(nameof(ScaleHealingTick))), CopyOpcode(code[read + 1]));
            var targetDamage = AccessTools.Field(typeof(Spell), nameof(Spell.TargetDamage));
            var damageReads = Enumerable.Range(0, read).Where(i => code[i].LoadsField(targetDamage)).ToArray();
            var round = AccessTools.Method(typeof(Mathf), nameof(Mathf.RoundToInt));
            if (damageReads.Length < 2) throw new InvalidOperationException("Could not locate the damage tick input.");
            int roundIndex = code.FindIndex(damageReads[1] + 1, instruction => instruction.Calls(round));
            if (roundIndex < damageReads[1] || roundIndex - damageReads[1] > 28 || !code[roundIndex + 1].IsStloc())
                throw new InvalidOperationException("Could not locate the vanilla damage tick calculation.");
            InsertAt(code, roundIndex + 1, new CodeInstruction(OpCodes.Ldarg_0), CopyOpcode(effectIndex),
                new CodeInstruction(OpCodes.Call, OwnMethod(nameof(ObserveDamageTick))));
            InsertAt(code, roundIndex, new CodeInstruction(OpCodes.Ldarg_0), CopyOpcode(effectIndex),
                new CodeInstruction(OpCodes.Call, OwnMethod(nameof(ScaleDamageTick))));
            WrapTickDamage(code, effectIndex, nameof(Character.DamageMe), nameof(DamageTickWithMastery));
            WrapTickDamage(code, effectIndex, nameof(Character.BleedDamageMe), nameof(BleedTickWithMastery));
            return code;
        }

        private static void WrapTickDamage(List<CodeInstruction> code, CodeInstruction effectIndex, string original, string replacement)
        {
            var target = AccessTools.DeclaredMethod(typeof(Character), original);
            int index = code.FindIndex(instruction => instruction.Calls(target));
            if (index < 0) throw new InvalidOperationException("Could not locate the native damage tick call: " + original);
            code[index].opcode = OpCodes.Call;
            code[index].operand = OwnMethod(replacement);
            InsertAt(code, index, new CodeInstruction(OpCodes.Ldarg_0), CopyOpcode(effectIndex));
        }

        private static CodeInstruction CopyOpcode(CodeInstruction instruction) => new CodeInstruction(instruction.opcode, instruction.operand);

        private static void InsertAt(List<CodeInstruction> code, int index, params CodeInstruction[] inserted)
        {
            inserted[0].labels.AddRange(code[index].labels);
            code[index].labels.Clear();
            code.InsertRange(index, inserted);
        }
    }
}
