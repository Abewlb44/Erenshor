using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay : IDisposable
    {
        private static FusionGameplay active;
        private static readonly FieldInfo CastingSpellField = AccessTools.Field(typeof(CastSpell), "CurrentlyCasting");
        private static readonly Dictionary<string, string> EffectAliases = new Dictionary<string, string>
        {
            ["3032400"] = "61800508", ["23015504"] = "82923092", ["12168345"] = "42586336",
            ["7779982"] = "9265597", ["5030424"] = "49860096"
        };

        private readonly Harmony harmony = new Harmony("com.abewlb44.ascendantrealms.fusion");
        private readonly WorldrootGameplay worldroot;
        private readonly Dictionary<string, float> abilityCooldown = new Dictionary<string, float>();
        private readonly Dictionary<Character, (int Amount, float Expires, int ShellRank, string DefenseKey, string SpellName, int InitialAmount, float Duration)> barriers =
            new Dictionary<Character, (int, float, int, string, string, int, float)>();
        private readonly Dictionary<Character, (int Percent, float Expires)> exposures = new Dictionary<Character, (int, float)>();
        private readonly Queue<SpellEvent> pendingEvents = new Queue<SpellEvent>();
        private readonly List<TimedAction> timed = new List<TimedAction>();
        private Stats currentPlayer;
        private string currentPath;
        private FusionLedger ledger;
        private ResolveFrame resolver;
        private readonly ConditionalWeakTable<StatusEffect, Spell> periodicCastSources = new ConditionalWeakTable<StatusEffect, Spell>();
        private float nextAbility;
        private bool addedDamage;
        private bool warned;

        private FusionGameplay(WorldrootGameplay worldroot) { this.worldroot = worldroot; }
        internal string Status { get; private set; }

        internal static FusionGameplay TryInstall(WorldrootGameplay worldroot)
        {
            if (worldroot == null) return null;
            var gameplay = new FusionGameplay(worldroot);
            try
            {
                gameplay.Patch(typeof(Character), nameof(Character.DamageMe), nameof(BeforePhysicalHit), nameof(AfterPhysicalRankHit));
                gameplay.Patch(typeof(Character), nameof(Character.MagicDamageMe), nameof(BeforeHit), nameof(AfterHit));
                gameplay.harmony.Patch(AccessTools.DeclaredMethod(typeof(Character), nameof(Character.MagicDamageMe)),
                    postfix: PatchMethod(nameof(RecordNativeSpellHit)));
                var dpsFrame = AccessTools.DeclaredMethod(typeof(Character), "Update", Type.EmptyTypes);
                var resetDps = AccessTools.DeclaredMethod(typeof(Character), nameof(Character.ResetRollingDPS), Type.EmptyTypes);
                if (dpsFrame != null && resetDps != null)
                {
                    gameplay.harmony.Patch(dpsFrame, PatchMethod(nameof(BeforeDpsFrame)), PatchMethod(nameof(AfterDpsFrame)));
                    gameplay.harmony.Patch(resetDps, postfix: PatchMethod(nameof(AfterDpsReset)));
                }
                var spellHeal = AccessTools.DeclaredMethod(typeof(Stats), nameof(Stats.HealMe),
                    new[] { typeof(Spell), typeof(int), typeof(bool), typeof(bool), typeof(Character) });
                if (spellHeal == null) throw new MissingMethodException(nameof(Stats.HealMe));
                gameplay.harmony.Patch(spellHeal, prefix: PatchMethod(nameof(BeforeCompanionHeal)), postfix: PatchMethod(nameof(AfterHeal)));
                var resolve = AccessTools.DeclaredMethod(typeof(SpellVessel), "ResolveSpell", Type.EmptyTypes);
                if (resolve == null) throw new MissingMethodException("ResolveSpell");
                gameplay.harmony.Patch(resolve, prefix: PatchMethod(nameof(BeforeResolve)), finalizer: PatchMethod(nameof(AfterResolve)));
                gameplay.harmony.Patch(AccessTools.DeclaredMethod(typeof(SpellVessel), "DoMiscSpells"),
                    postfix: PatchMethod(nameof(AfterNativeWeatherSpell)));
                gameplay.harmony.Patch(resolve,
                    prefix: new HarmonyMethod(AccessTools.DeclaredMethod(typeof(MeterResolveScope), nameof(MeterResolveScope.Enter))),
                    transpiler: PatchMethod(nameof(PatchScalarSpellHeals)),
                    finalizer: new HarmonyMethod(AccessTools.DeclaredMethod(typeof(MeterResolveScope), nameof(MeterResolveScope.Leave))));
                gameplay.harmony.Patch(AccessTools.DeclaredMethod(typeof(ShowTargetEffects), "UpdateTargetEffects",
                    new[] { typeof(StatusEffect[]) }), postfix: PatchMethod(nameof(ShowBlightDebuff)));
                gameplay.harmony.Patch(AccessTools.DeclaredMethod(typeof(ShowTargetEffects), "Update", Type.EmptyTypes),
                    postfix: PatchMethod(nameof(KeepBlightDebuff)));
                gameplay.harmony.Patch(AccessTools.DeclaredMethod(typeof(TargetStatusIcon), nameof(TargetStatusIcon.OnPointerEnter)),
                    postfix: PatchMethod(nameof(HoverTargetStatus)));
                gameplay.harmony.Patch(AccessTools.DeclaredMethod(typeof(TargetStatusIcon), nameof(TargetStatusIcon.OnPointerExit)),
                    postfix: PatchMethod(nameof(ExitTargetStatus)));
                var addStatus = AccessTools.DeclaredMethod(typeof(Stats), "AddStatusEffect",
                    new[] { typeof(Spell), typeof(bool), typeof(float), typeof(Character) });
                if (addStatus == null || addStatus.ReturnType != typeof(int)) throw new MissingMethodException("AddStatusEffect");
                gameplay.harmony.Patch(addStatus, prefix: PatchMethod(nameof(RememberStatusBeforeCast)),
                    postfix: PatchMethod(nameof(RememberPeriodicCast)));
                gameplay.InstallWardBubbles();
                gameplay.InstallReaverStatus();
                gameplay.InstallPhysicalSkillScaling();
                gameplay.InstallWeaponTimer();
                var hotbar = AccessTools.DeclaredMethod(typeof(Hotkeys), nameof(Hotkeys.OnPointerEnter));
                if (hotbar == null) throw new MissingMethodException(nameof(Hotkeys.OnPointerEnter));
                gameplay.harmony.Patch(hotbar, prefix: PatchMethod(nameof(ResetSpellHover)), postfix: PatchMethod(nameof(TrackHotbarHover)));
                gameplay.harmony.Patch(AccessTools.DeclaredMethod(typeof(Hotkeys), nameof(Hotkeys.OnPointerExit)),
                    postfix: PatchMethod(nameof(EndHotbarHover)));
                gameplay.InstallHotbarHold();
                var recalculateEffects = AccessTools.DeclaredMethod(typeof(Stats), "CountStatusEffects", Type.EmptyTypes);
                if (recalculateEffects == null) throw new MissingMethodException("CountStatusEffects");
                gameplay.recalculateStatusEffects = (Action<Stats>)Delegate.CreateDelegate(typeof(Action<Stats>), recalculateEffects);
                gameplay.harmony.Patch(recalculateEffects, postfix: PatchMethod(nameof(RetainKeystoneStun)));
                gameplay.InstallKeystoneHooks();
                gameplay.InstallPaladinHooks();
                gameplay.InstallCoopBuffSync();
                gameplay.InstallSkillMasteryTooltips();
                gameplay.InstallStanceMastery();
                ClassMasters.Install();
                gameplay.InstallDreamPrisonHooks();
                gameplay.InstallEscapeHooks();
                gameplay.InstallRebirthRolls();
                gameplay.harmony.Patch(AccessTools.DeclaredMethod(typeof(Stats), nameof(Stats.GetCurrentAC), Type.EmptyTypes),
                    postfix: PatchMethod(nameof(AfterArmorCrack)));
                gameplay.harmony.Patch(AccessTools.DeclaredMethod(typeof(Stats), nameof(Stats.GetCurrentPR), Type.EmptyTypes),
                    postfix: PatchMethod(nameof(ApplyPoisonResistanceDebuffs)));
                gameplay.harmony.Patch(AccessTools.DeclaredMethod(typeof(Stats), "MitigatePhysical",
                    new[] { typeof(int), typeof(float), typeof(Stats) }), transpiler: PatchMethod(nameof(PatchPhysicalArmor)));
                gameplay.InstallGearCombatHooks();
                FusionProgress.Install(gameplay.harmony);
                SteadySave.Install(gameplay.harmony);
                gameplay.InstallEquipmentRankStats();
                CharmRanks.Install(gameplay.harmony);
                gameplay.InstallDamageCaps();
                gameplay.InstallCombatSoftCaps();
                gameplay.InstallEnchantingTooltipHooks();
                gameplay.InstallNativeEquipmentMastery();
                gameplay.InstallCompanionRecoveryHooks();
                gameplay.InstallSummonZoneTravel();
                gameplay.BindDruidVitals();
                gameplay.InstallMasterySaveHook();
                active = gameplay;
                Debug.Log(FusionTestSession.IsTestInstall ? "[AscendantRealms] Fusion enabled for isolated test."
                    : "[AscendantRealms] Fusion enabled for character profiles.");
                return gameplay;
            }
            catch (Exception exception)
            {
                gameplay.harmony.UnpatchSelf();
                Debug.LogError("[AscendantRealms] Could not initialize spell fusion. " + exception);
                return null;
            }
        }

        private void Patch(Type type, string name, string prefix, string postfix)
        {
            var method = AccessTools.GetDeclaredMethods(type).Single(m => m.Name == name);
            var parameters = method.GetParameters();
            if (parameters.Length < 4 || parameters[0].ParameterType != typeof(int) || parameters[3].ParameterType != typeof(Character))
                throw new MissingMethodException(type.Name, name);
            harmony.Patch(method, PatchMethod(prefix), PatchMethod(postfix));
        }

        private static HarmonyMethod PatchMethod(string name) => new HarmonyMethod(AccessTools.DeclaredMethod(typeof(FusionGameplay), name));

        internal bool Available => GetLedger(GameData.PlayerStats) != null;

        private FusionLedger GetLedger(Stats player)
        {
            if (!FusionTestSession.IsActive(player)) return null;
            string path;
            try { path = FusionTestSession.StoragePath(player); }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
            {
                ReportStorageFailure(exception);
                return null;
            }
            if (path == null) return null;
            if (player == currentPlayer && path == currentPath) return ledger;
            bool newSlot = path != currentPath;
            SelectMastery(path);
            currentPlayer = player;
            currentPath = path;
            ResetPaladinRuntime();
            barriers.Clear();
            exposures.Clear();
            ResetDruidEffects();
            ClearKeystoneStuns();
            if (newSlot)
            {
                abilityCooldown.Clear();
                masteryCreditWindows.Clear();
                nextAbility = 0;
                ClearPendingKeystoneCast();
            }
            pendingEvents.Clear();
            timed.Clear();
            blightDebuffs.Clear();
            enemyDebuffs.Clear();
            blightApplications.Clear();
            ledger = null;
            warned = false;
            try
            {
                ledger = new FusionLedger(path + ".fusion");
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException || exception is InvalidDataException)
            {
                ReportStorageFailure(exception);
            }
            return ledger;
        }

        private void ReportStorageFailure(Exception exception)
        {
            Status = "Could not save fusion progress. Check the Lunaris log.";
            if (warned) return;
            warned = true;
            Debug.LogError("[AscendantRealms] Fusion sidecar error. " + exception);
        }

        internal static string SpellKey(Spell spell)
        {
            if (spell == null || string.IsNullOrEmpty(spell.Id)) return null;
            string id = EffectAliases.TryGetValue(spell.Id, out var castId) ? castId : spell.Id;
            return "spell_" + id;
        }

        private static string AbilityKey(int branch, int node) => $"ability_{branch}_{node}";
        internal int SpellRank(Spell spell) => Rank(SpellKey(spell));
        internal int AbilityRank(int branch, int node) => Rank(AbilityKey(branch, node));
        internal int SpellCopies(Spell spell) => Copies(SpellKey(spell));
        internal int AbilityCopies(int branch, int node) => Copies(AbilityKey(branch, node))
            + KeystoneStacks(GameData.PlayerInv, branch, node).Sum(ScrollQuantity);
        private int Rank(string key) => GetLedger(GameData.PlayerStats)?.Rank(key) ?? 0;
        private int Copies(string key) => GetLedger(GameData.PlayerStats)?.Copies(key) ?? 0;

        internal Spell[] LearnedSpells()
        {
            var cast = GameData.PlayerStats != null && GameData.PlayerStats.Myself != null
                ? GameData.PlayerStats.Myself.GetComponent<CastSpell>() : null;
            return cast == null || cast.KnownSpells == null ? Array.Empty<Spell>() : cast.KnownSpells
                .Where(spell => spell != null && !string.IsNullOrEmpty(spell.Id) && !spell.WornEffect)
                .GroupBy(SpellKey).Select(g => g.First()).OrderBy(s => s.RequiredLevel).ThenBy(s => s.SpellName).ToArray();
        }

        internal (Spell Spell, Sprite Icon, bool Learned, int Scrolls, int Spendable)[] ScrollOptions()
        {
            var learned = LearnedSpells().ToDictionary(SpellKey);
            var scrolls = ScrollStacks(GameData.PlayerInv).ToLookup(slot => SpellKey(slot.MyItem.TeachSpell));
            return learned.Values.Concat(scrolls.Select(group => group.First().MyItem.TeachSpell))
                .GroupBy(SpellKey).Select(group =>
                {
                    bool known = learned.ContainsKey(group.Key);
                    var matching = scrolls[group.Key];
                    int count = matching.Sum(ScrollQuantity);
                    return (Spell: group.First(), Icon: matching.FirstOrDefault()?.MyItem.ItemIcon,
                        Learned: known, Scrolls: count, Spendable: SpendableScrolls(count, known));
                })
                .OrderByDescending(option => option.Scrolls > 0).ThenBy(option => option.Spell.RequiredLevel)
                .ThenBy(option => option.Spell.SpellName).ToArray();
        }

        internal static int SpendableScrolls(int count, bool learned) => learned ? count : Math.Max(0, count - 1);

        private static IEnumerable<ItemIcon> BackpackStacks(Inventory inventory) =>
            inventory == null || inventory.StoredSlots == null ? Enumerable.Empty<ItemIcon>()
                : inventory.StoredSlots.Where(slot => slot != null && slot != GameData.ItemOnCursor && slot.MyItem != null && slot.MyItem != inventory.Empty
                    && ScrollQuantity(slot) > 0).Distinct();

        private static IEnumerable<ItemIcon> ScrollStacks(Inventory inventory) => BackpackStacks(inventory)
            .Where(slot => slot.MyItem.TeachSpell != null && !slot.MyItem.TeachSpell.WornEffect && SpellKey(slot.MyItem.TeachSpell) != null);

        private static IEnumerable<ItemIcon> KeystoneStacks(Inventory inventory, int branch, int node)
        {
            string itemId = KeystoneScrollId(branch, node);
            return BackpackStacks(inventory).Where(slot => slot.MyItem.Id == itemId);
        }

        private static int ScrollQuantity(ItemIcon slot) => slot.MyItem.Stackable ? Math.Max(0, slot.Quantity) : 1;

        internal bool UpgradeSpell(Spell spell, bool all = false)
        {
            Status = null;
            string key = SpellKey(spell);
            var inventory = GameData.PlayerInv;
            if (key == null || inventory == null) return false;
            bool known = LearnedSpells().Any(learned => SpellKey(learned) == key);
            bool upgraded = MergePhysicalScrolls(key, inventory, ScrollStacks(inventory).Where(slot => SpellKey(slot.MyItem.TeachSpell) == key),
                known, all);
            if (upgraded) LogSpellProgress($"{spell.SpellName} reached fusion rank +{Rank(key)}.");
            return upgraded;
        }

        private bool MergePhysicalScrolls(string key, Inventory inventory, IEnumerable<ItemIcon> matches, bool learned, bool all)
        {
            Status = null;
            if (inventory == null) return false;
            var stacks = matches
                .Select(slot => (Slot: slot, Item: slot.MyItem, Before: slot.Quantity, Count: ScrollQuantity(slot))).ToArray();
            int spendable = SpendableScrolls(stacks.Sum(stack => stack.Count), learned);
            if (!learned && stacks.Length == 0) return false;
            var changed = new List<(ItemIcon Slot, Item Item, int Before)>();
            try
            {
                return Mutate(key, (save, id) => save.UpgradeWithScrolls(id, spendable, all, used =>
                {
                    foreach (var stack in stacks)
                    {
                        if (used == 0) break;
                        if (inventory != GameData.PlayerInv || stack.Slot.MyItem != stack.Item || stack.Slot.Quantity != stack.Before)
                            throw new InvalidOperationException("The backpack changed during scroll fusion.");
                        int take = Math.Min(used, stack.Count);
                        int left = stack.Count - take;
                        changed.Add((stack.Slot, stack.Item, stack.Before));
                        stack.Slot.Quantity = left > 0 ? left : 1;
                        if (left == 0) stack.Slot.MyItem = inventory.Empty;
                        used -= take;
                    }
                    foreach (var stack in changed) stack.Slot.UpdateSlotImage();
                }, () =>
                {
                    foreach (var stack in changed)
                    {
                        stack.Slot.MyItem = stack.Item;
                        stack.Slot.Quantity = stack.Before;
                    }
                    foreach (var stack in changed) stack.Slot.UpdateSlotImage();
                }));
            }
            catch (Exception exception)
            {
                Status = "Could not merge the scrolls. Check the Lunaris log.";
                Debug.LogError("[AscendantRealms] Scroll fusion failed. " + exception);
                return false;
            }
        }

        internal bool UpgradeAbility(int branch, int node, bool all = false)
        {
            if (!Available || branch < 0 || branch >= GrandAtlas.Specs.Length || !GrandAtlas.IsKeystone(node)) return false;
            var inventory = GameData.PlayerInv;
            string key = AbilityKey(branch, node);
            bool upgraded = MergePhysicalScrolls(key, inventory, KeystoneStacks(inventory, branch, node),
                learned: true, all: all);
            if (upgraded)
            {
                LogSpellProgress($"{GrandAtlas.Name(branch, node)} reached fusion rank +{Rank(key)}.");
                RefreshKeystoneBook();
            }
            return upgraded;
        }

        internal bool SupplyTestSpellCopies(Spell spell) => spell != null && LearnedSpells().Any(s => SpellKey(s) == SpellKey(spell))
            && SupplyTestCopies(SpellKey(spell));

        internal bool SupplyTestAbilityCopies(int branch, int node) => OwnAbility(branch, node) && SupplyTestCopies(AbilityKey(branch, node));

        private bool SupplyTestCopies(string key) =>
            FusionTestSession.IsIsolatedProfile && Mutate(key, (save, id) => save.AddCopies(id, FusionLedger.CopyLimit(id) - save.Copies(id)));

        private bool Mutate(string key, Func<FusionLedger, string, bool> action)
        {
            var save = GetLedger(GameData.PlayerStats);
            if (key == null || save == null) return false;
            try { return action(save, key); }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException || exception is InvalidDataException)
            {
                ReportStorageFailure(exception);
                return false;
            }
        }

        internal static int SpellPower(Spell spell, Stats caster)
        {
            var save = active?.GetLedger(caster);
            if (save == null) return 0;
            int rank = save.Rank(SpellKey(spell));
            return SpellLineProgression.HealingPercent(spell, rank);
        }

        internal static (int HealingPercent, int FlatHealing) RankedHealingTick(StatusEffect status, Stats caster)
        {
            var save = active?.GetLedger(caster);
            if (save == null) return default;
            var spell = active.OriginOf(status, save);
            int rank = save.Rank(SpellKey(spell));
            return (SpellLineProgression.HealingPercent(spell, rank), NativeRankHealingPerTick(spell, rank));
        }

        internal static bool IsHealingSpell(Spell spell) => spell != null && !spell.WornEffect && !IsNativeSummon(spell)
            && (spell.Type == Spell.SpellType.Heal || spell.TargetHealing > 0 || spell.CasterHealing > 0 || spell.StatusEffectToApply?.TargetHealing > 0
                || spell.StatusEffectToApply?.CasterHealing > 0);

        // Dark Ritual, Dark Pact, Emit Vitae and the like: the game files them under heals, but they restore mana.
        internal static bool RestoresMana(Spell spell) => spell != null && !spell.WornEffect && !IsNativeSummon(spell)
            && spell.Type == Spell.SpellType.Heal && spell.MyDamageType == GameData.DamageType.Magic;

        internal static bool IsDamageSpell(Spell spell) => spell != null && !spell.WornEffect && !IsNativeSummon(spell)
            && (spell.TargetDamage > 0 || spell.StatusEffectToApply?.TargetDamage > 0 || spell.BleedDamagePercent > 0 || spell.StatusEffectToApply?.BleedDamagePercent > 0 || spell.Lifetap
                || spell.Type == Spell.SpellType.Damage || EffectAliases.ContainsValue(spell.Id ?? ""));

        // Taunts such as Lunar Madness: the game files them under damage, but they only cause threat.
        internal static bool DealsNoDamage(Spell spell) => spell != null && spell.Type == Spell.SpellType.Damage && spell.TargetDamage <= 0
            && spell.BleedDamagePercent <= 0 && !spell.Lifetap && !IsGlareOfSoluna(spell) && !EffectAliases.ContainsValue(spell.Id ?? "")
            && (spell.StatusEffectToApply == null || spell.StatusEffectToApply.TargetDamage <= 0 && spell.StatusEffectToApply.BleedDamagePercent <= 0);

        internal static float DamagePercent(int rank) => 7.5f * rank;
        internal static int ManaPercent(int rank) => 8 * rank;

        internal static int RankedManaPremium(int baseCost, int rank) =>
            baseCost > 0 ? (int)((baseCost * (long)ManaPercent(rank) + 99) / 100) : 0;

        internal static int CastingRank(Spell spell, Stats caster) => spell == null || spell.WornEffect
            ? 0 : active?.GetLedger(caster)?.Rank(SpellKey(spell)) ?? 0;

        internal static float RankedDamage(float amount, int rank, Spell nativeSpell = null)
        {
            if (rank == 0 || amount <= 0) return amount;
            float increased = amount * (1f + SpellLineProgression.DamagePercent(nativeSpell, rank) / 100f);
            if (rank < 5) return increased;
            int nativeDamage = Mathf.RoundToInt(amount);
            return nativeDamage > 0 && Mathf.RoundToInt(increased) == nativeDamage ? nativeDamage + 1 : increased;
        }

        internal static float ApplyPeriodicDamage(StatusEffect status, Stats caster, float amount, bool includeFlat = true,
            Stats recipient = null, bool bleeding = false)
        {
            var save = active?.GetLedger(caster);
            var original = save == null ? status.Effect : active.OriginOf(status, save);
            int rank = save?.Rank(SpellKey(original)) ?? 0;
            float flat = includeFlat ? PeriodicMasteryBonus(status, caster) : 0;
            float scaled = ScaleNativeSpellDamage(amount, flat, rank, caster, original, periodic: true,
                damageType: status.Effect.MyDamageType, effect: status.Effect, bleeding: bleeding,
                equipmentProgress: active?.PeriodicEquipmentProgress(status));
            return save != null && IsThunderSpell(original) ? scaled * active.ThunderDamageMultiplier(recipient?.Myself) : scaled;
        }

        private const float SingleTargetDamageMultiplier = 1.15f;

        private static bool IsSingleTargetNativeDamage(Spell spell) =>
            IsDamageSpell(spell) && !IsKeystoneSpell(spell) && !spell.SelfOnly && !spell.GroupEffect && !IsNativeAreaDamage(spell)
            && (AttachedEffect(spell) is not Spell effect || !effect.GroupEffect && !IsNativeAreaDamage(effect));

        private static float ScaleNativeSpellDamage(float amount, float flat, int rank, Stats caster, Spell spell, bool periodic,
            GameData.DamageType? damageType = null, Spell effect = null, bool bleeding = false, int equipmentRank = -1,
            float? equipmentProgress = null)
        {
            amount *= equipmentProgress ?? ItemSpellProgress(spell, caster, equipmentRank) ?? 1f;
            float damageMultiplier = 1f;
            if (amount > 0 && spell != null && !spell.WornEffect && FusionTestSession.IsActive(caster))
            {
                int branch = SpellConstellations.For(spell).Branch;
                amount *= ConstellationBaseDamageMultiplier(branch);
                if (IsPaladin(caster) && IsSolunasTouch(spell)) amount *= 1.12f;
                damageMultiplier = ConstellationDamageMultiplier(branch);
                if (IsSingleTargetNativeDamage(spell)) damageMultiplier *= SingleTargetDamageMultiplier;
                if ((damageType ?? spell.MyDamageType) == GameData.DamageType.Physical)
                {
                    flat += PhysicalSpellFlat(caster, periodic);
                    damageMultiplier *= 1f + WorldrootGameplay.PhysicalDamagePercent(caster) / 100f;
                }
            }
            var (general, specific) = WorldrootGameplay.SpellDamageModifiers(caster, spell, periodic, damageType, effect, bleeding);
            return RankedDamage((amount + flat) * (1f + general / 100f) * (1f + specific / 100f), rank, spell) * damageMultiplier;
        }

        private static void AfterHotbarHover(Spell ___AssignedSpell, Hotkeys.HKType ___thisHK, string ___HKName)
        {
            if (active != null && ___AssignedSpell != null && DecodePaladin(___AssignedSpell.Id, PaladinSpellPrefix, out var art)
                && GameData.Misc != null && PaladinPrototypeActive)
            {
                active.UpdatePaladinCard(___AssignedSpell, art, GameData.PlayerStats);
                int paladinRank = active.PaladinRank(art);
                GameData.Misc.SpellName.text = PaladinArtName(art) + (paladinRank > 0 ? $" +{paladinRank}" : "");
                GameData.Misc.SpellLvl.text = "Paladin Atlas keystone";
                GameData.Misc.SpellDesc.text = ___AssignedSpell.SpellDesc;
                FitSpellHover();
                return;
            }
            if (active != null && ___AssignedSpell != null && Decode(___AssignedSpell.Id, KeystonePrefix, out int branch, out int node)
                && GameData.Misc != null && GameData.PlayerStats != null)
            {
                active.UpdateKeystoneCard(___AssignedSpell, branch, node, GameData.PlayerStats.Level, againstTarget: true);
                int keystoneRank = active.AbilityRank(branch, node);
                GameData.Misc.SpellName.text = ___AssignedSpell.SpellName + (keystoneRank > 0 ? $" +{keystoneRank}" : "");
                GameData.Misc.SpellLvl.text = "Grand Atlas keystone";
                GameData.Misc.SpellDesc.text = ___AssignedSpell.SpellDesc;
                FitSpellHover();
                return;
            }
            if (active != null && ___AssignedSpell != null && DecodeReaver(___AssignedSpell.Id, out var reaverArt)
                && GameData.Misc != null && GameData.PlayerStats != null)
            {
                active.UpdateReaverCard(___AssignedSpell, reaverArt, GameData.PlayerStats);
                int reaverRank = active.ReaverRank(reaverArt);
                GameData.Misc.SpellName.text = ReaverArtName(reaverArt) + (reaverRank > 0 ? $" +{reaverRank}" : "");
                GameData.Misc.SpellLvl.text = "Reaver Atlas keystone";
                GameData.Misc.SpellDesc.text = string.Join("\n", new[] { ___AssignedSpell.SpellDesc }.Concat(MasteryHoverLines(___AssignedSpell, GameData.PlayerStats)));
                FitSpellHover();
                return;
            }
            if (___thisHK != Hotkeys.HKType.Spell || ___AssignedSpell == null
                || string.IsNullOrEmpty(___HKName) || GameData.Misc == null) return;
            var stats = GameData.PlayerStats;
            int rank = active?.GetLedger(stats)?.Rank(SpellKey(___AssignedSpell)) ?? 0;
            bool damaging = IsDamageSpell(___AssignedSpell);
            float spellBonus = damaging ? EquipmentEnchantments.SpellDamage(stats, ___AssignedSpell.Id) : 0f;
            var mastery = MasteryHoverLines(___AssignedSpell, stats).ToArray();
            bool physicalSpell = IsDamageSpell(___AssignedSpell) && (___AssignedSpell.MyDamageType == GameData.DamageType.Physical
                || AttachedEffect(___AssignedSpell)?.MyDamageType == GameData.DamageType.Physical);
            if (!damaging && rank == 0 && spellBonus == 0 && mastery.Length == 0 && !physicalSpell
                && !IsSingleTargetNativeDamage(___AssignedSpell)
                && !(IsPaladin(stats) && (IsGlareOfSoluna(___AssignedSpell) || IsSolarWinds(___AssignedSpell)))) return;
            var tooltip = GameData.Misc;
            if (rank > 0) tooltip.SpellName.text = $"{___HKName} +{rank}";
            tooltip.SpellLvl.text = $"Mana Cost: {WorldrootGameplay.EffectiveCastingMana(___AssignedSpell, stats)}";
            string details = string.Join(" · ", NativeSpellValues(___AssignedSpell, rank, stats, compact: true).Take(3));
            string last = active?.LastSpellResult(___AssignedSpell) ?? "";
            tooltip.SpellDesc.text = string.Join("\n", new[] { details, last }.Concat(mastery)
                .Concat(details.Length == 0 ? AtlasTextSection.LinesOf(___AssignedSpell.SpellDesc ?? "").Take(1) : Array.Empty<string>())
                .Where(line => line.Length > 0));
            FitSpellHover();
        }

        internal static string DamageTooltip(Spell spell, int rank) =>
            DescribeDamage(spell, rank, GameData.PlayerStats);

        private static string DescribeDamage(Spell spell, int rank, Stats caster, bool compact = false, int equipmentRank = -1)
        {
            var amounts = new List<string>(2);
            float power = active?.MasteryPower(MasteryKey(spell)) ?? 0f;
            var target = compact ? DamagePreviewTarget(caster) : null;
            int Damage(float amount, bool periodic, bool flat = true, Spell effect = null, bool bleeding = false)
            {
                float scaled = ScaleNativeSpellDamage(amount, flat ? MasteryBonus(power, healing: false, periodic: periodic) : 0,
                    rank, caster, spell, periodic, effect?.MyDamageType, effect, bleeding, equipmentRank: equipmentRank);
                if (periodic && active != null && IsThunderSpell(spell)) scaled *= active.ThunderDamageMultiplier(target);
                return Scale(Mathf.RoundToInt(scaled), RebirthBonuses.DamagePercent(caster));
            }
            void TickCrit(Spell source, int snapshot, Spell effect)
            {
                if (!compact || caster == null) return;
                float critical = RebirthBonuses.CriticalMultiplier(CriticalTickMultiplier, caster);
                amounts.Add($"Crit: {PreviewNativeTick(source, snapshot, target, amount => Mathf.RoundToInt(Damage(amount, true, effect: effect) * critical))} / tick{ChanceText(caster, true)}");
            }
            var applied = AttachedEffect(spell);
            int nativeDamage = NativeDamageBeforeAtlas(spell, caster);
            int effectBonus = IsNativeAreaDamage(spell) ? nativeDamage - Mathf.Max(0, spell.TargetDamage) : nativeDamage;
            if (spell.TargetDamage > 0)
            {
                if (spell.Type != Spell.SpellType.StatusEffect)
                {
                    int LandedHit(int native)
                    {
                        int hit = Damage(native, periodic: false);
                        hit += active?.ThunderCrownBonus(spell, target, hit) ?? 0;
                        hit += active?.PreviewExposure(target, caster, hit) ?? 0;
                        return PreviewMagicHit(hit, target, spell.MyDamageType, NativeDirectPenetration(spell, caster),
                            DamageCeiling(spell.TargetDamage * 15, caster.Myself));
                    }
                    amounts.Add($"Damage: {LandedHit(nativeDamage)}" + (target != null ? " vs target" : ""));
                    if (compact && caster != null && spell.Type == Spell.SpellType.Damage)
                        amounts.Add($"Crit: {LandedHit(NativeDamageBeforeAtlas(spell, caster, RebirthBonuses.CriticalMultiplier(1.1f, caster)))}–"
                            + $"{LandedHit(NativeDamageBeforeAtlas(spell, caster, RebirthBonuses.CriticalMultiplier(1.3f, caster)))}{ChanceText(caster, false)}");
                    else if (compact && caster != null) amounts.Add(IsNativeAreaDamage(spell) ? "Area damage cannot crit" : "Cannot crit");
                }
                if (TargetDamageTicks(spell))
                    amounts.Add($"Damage: {PreviewNativeTick(spell, spell.TargetDamage + effectBonus, target, amount => Damage(amount, true))} / tick");
                if (TargetDamageTicks(spell)) TickCrit(spell, spell.TargetDamage + effectBonus, null);
            }
            if (applied?.TargetDamage > 0 && applied.SpellDurationInTicks > 0)
            {
                amounts.Add($"Damage: {PreviewNativeTick(applied, applied.TargetDamage + effectBonus, target, amount => Damage(amount, true, effect: applied))} / tick");
                TickCrit(applied, applied.TargetDamage + effectBonus, applied);
            }
            if (spell.BleedDamagePercent > 0 || applied?.BleedDamagePercent > 0)
            {
                var bleedTarget = GameData.PlayerControl?.CurrentTarget;
                bool standalone = spell.BleedDamagePercent > 0 ? spell.TargetDamage <= 0 : applied.TargetDamage <= 0;
                int bleed = IsCombatNpc(bleedTarget) ? Math.Min(10000, Mathf.RoundToInt(bleedTarget.MyStats.CurrentHP * .02f)) : 0;
                var bleedEffect = spell.BleedDamagePercent > 0 ? spell : applied;
                amounts.Add(bleed > 0 ? $"Bleed: {Damage(bleed, periodic: true, flat: standalone, effect: bleedEffect, bleeding: true)} / tick at current HP" : "Bleed scales with target HP");
            }
            string values = string.Join(" · ", amounts);
            if (compact) return values;
            float spellBonus = EquipmentEnchantments.SpellDamage(caster, spell.Id);
            string enchant = spellBonus > 0 ? $" · +{spellBonus:0.##}% equipped affixes" : "";
            float fusionBonus = SpellLineProgression.DamagePercent(spell, rank);
            return values.Length > 0 ? $"{values} (+{fusionBonus:0.#}% fusion{enchant})"
                : $"Spell damage +{fusionBonus:0.#}% fusion{enchant}";
        }

        internal static int ManaDiscount(Spell spell, int rank)
        {
            if (spell == null || spell.WornEffect || spell.ManaCost <= 0 || IsNativeSummon(spell)) return 0;
            return HasSpellTierNode(spell) ? Math.Min(rank, 5) + (IsWeatherTierSpell(spell) ? 5 : 0) : 0;
        }

        private static bool BeforeResolve(SpellVessel __instance, Spell ___spell, CastSpell ___SpellSource, Stats ___targ, bool ___UseMana,
            bool ___isProc, bool ___resonating, out ResolveFrame __state)
        {
            __state = null;
            var game = active;
            if (game == null || ___spell == null || ___SpellSource == null || ___SpellSource.MyChar == null) return true;
            var caster = ___SpellSource.MyChar;
            if (caster.MyStats == null) return true;
            bool playerCast = game.GetLedger(caster.MyStats) != null;
            bool relicProc = DungeonLoot.IsProc(___spell);
            bool lunarCast = ___UseMana && game.CanRefundLunar(caster, ___spell);
            bool lucidCast = ___UseMana && !___spell.WornEffect && IsDamageSpell(___spell) && game.CanEchoLucid(caster);
            if (!playerCast && !lunarCast && !lucidCast && !relicProc) return true;
            if (playerCast && (IsNativeSummon(___spell) || ___spell.CharmTarget)
                && game.ActiveBonusSummon(caster) != null)
            {
                game.ShowCastFailure("Both summon slots are occupied.");
                return false;
            }

            __state = new ResolveFrame(game.resolver, ___spell, caster, ___targ ?? caster.MyStats)
            {
                IsPlayerCast = playerCast,
                UsesMana = ___UseMana,
                ItemProc = ___isProc && !___resonating,
                IsResonance = ___resonating,
                SolunasTouchPassive = IsSolunasTouchPassive(caster, ___spell, ___UseMana, ___isProc, ___resonating),
                MasteryPower = playerCast ? game.MasteryPower(MasteryKey(___spell)) : 0f,
                LunarCast = lunarCast,
                StartingCasterMana = caster.MyStats.CurrentMana
            };
            if (playerCast)
            {
                if (game.itemClickVessels.TryGetValue(__instance, out var click))
                    __state.EquipmentSource = click.Source;
                else if (!__state.SolunasTouchPassive && (__state.ItemProc || DungeonItemSpells.TryGet(___spell, out _)))
                    __state.EquipmentSource = new EquipmentStatusSource(___spell, EquippedEffectRank(___spell, caster.MyStats));
                if (___UseMana && game.flameCrown != null && IsNativeFire(___spell)) __state.FlameCrown = game.AvailableFlameCrown(caster);
            }
            if (playerCast || lucidCast || relicProc) game.resolver = __state;
            return !playerCast || !ResolveDungeonSupportProc(__state);
        }

        private static Exception AfterResolve(ResolveFrame __state, Exception __exception)
        {
            var game = active;
            if (game == null || __state == null) return __exception;
            if (ReferenceEquals(game.resolver, __state)) game.resolver = __state.Parent;
            if (__state.IsPlayerCast && __exception == null) game.RegisterNativeSummon(__state);
            if (__exception != null) return __exception;
#if PALADIN_FIXTURE
            if (__state.IsPlayerCast && __state.UsesMana)
                observePaladinMana?.Invoke(__state.Caster.MyStats, SpellKey(__state.Spell),
                    __state.StartingCasterMana - __state.Caster.MyStats.CurrentMana);
#endif
            if (__state.LunarCast) game.RefundLunar(__state);
            if (!__state.IsPlayerCast) return null;
            bool lunarMadness = game.ApplyLunarMadness(__state);
            if (IsDefensiveSpell(__state.Spell) && Friendly(__state.Target.Myself, __state.Caster))
                game.GrantDefensiveMasteryWard(__state.Target.Myself, MasteryKey(__state.Spell), __state.RefreshedDuration());
            if (__state.EquipmentSource is { } equipment)
            {
                game.ApplyDungeonWeaponRider(__state);
                int events = __state.MasteryEvents;
                if (!IsPassiveItemStatus(equipment.Spell) && (events > 0 || __state.EquipmentStatusApplied
                    || __state.FallbackEvent() != null))
                    AddMasteryExperience(__state.Caster, MasteryKey(equipment.Spell));
                if (__state.EquipmentStatusApplied)
                    foreach (var recipient in __state.EquipmentRecipients) game.recalculateStatusEffects(recipient);
                return null;
            }
            if (!__state.UsesMana)
            {
                game.ApplyDungeonWeaponRider(__state);
                int events = __state.MasteryEvents;
                if (events == 0 && __state.ItemProc && IsUtilitySpell(__state.Spell) && !IsDefensiveSpell(__state.Spell)
                    && __state.FallbackEvent() != null) events = 1;
                if (events == 0 && lunarMadness) events = 1;
                AddMasteryExperience(__state.Caster, MasteryKey(__state.Spell), events);
                return null;
            }
            ClassCombos.SpellUsed(__state.Spell, __state.Target != null ? __state.Target.Myself : null);
            if (!__state.LunarCast) game.RefundStarlight(__state);
            var result = __state.Best ?? __state.FallbackEvent() ?? __state.TauntEvent();
            game.ConsumeStormLightning(__state, result);
            game.ObserveNativeDruidResource(__state, result);
            game.ObserveNativeOrbs(__state, result, lunarMadness);
            if (result != null) game.Queue(result);
            if (__state.MasteryEvents > 0)
                AddMasteryExperience(__state.Caster, MasteryKey(__state.Spell), __state.MasteryEvents);
            else if (lunarMadness || RestoresMana(__state.Spell) && __state.TradedForMana())
                AddMasteryExperience(__state.Caster, MasteryKey(__state.Spell));
            else if (IsUtilitySpell(__state.Spell) && !IsDefensiveSpell(__state.Spell)
                && (result != null || __state.Spell.Type == Spell.SpellType.Beneficial
                    || __state.Spell.Type == Spell.SpellType.Misc || IsTravelSpell(__state.Spell)))
                AddMasteryExperience(__state.Caster, MasteryKey(__state.Spell));
            return __exception;
        }

        private static void RememberPeriodicCast(Stats __instance, Spell __0, Character __3, int __result,
            (StatusEffect Effect, float Remaining) __state)
        {
            var game = active;
            var frame = game?.resolver;
            var spell = frame?.Caster == __3 ? frame?.Spell
                : game?.meterCast.Caster == __3 ? game?.meterCast.Spell : null;
            if (spell == null || __0 == null || __0.WornEffect || __instance.StatusEffects == null
                || __result < 0 || __result >= __instance.StatusEffects.Length
                || !MatchesCastStatus(__0, spell)) return;
            var effect = __instance.StatusEffects[__result];
            if (effect == null || effect.Effect != __0) return;
            if (frame != null && frame.Caster == __3)
            {
                if (HasSpellTierNode(frame.Spell))
                    ApplyDurationRankPerk(frame, __instance, __0, effect, __state, game.ledger.Rank(SpellKey(frame.Spell)));
                ExtendNativeBuff(__instance, effect, __state, __3);
            }
            game.periodicCastSources.Remove(effect);
            game.periodicCastSources.Add(effect, spell);
            game.RememberPeriodicEquipmentPower(effect, spell, __3.MyStats);
            if (frame == null || frame.Caster != __3) return;
            game.ObserveNativeSolarDebuff(frame, __instance, effect, __state);
            game.itemStatuses.Remove(effect);
            if (frame.EquipmentSource is { } equipment && effect.Duration > 0f && effect.Owner == __3)
            {
                game.itemStatuses.Add(effect, new EquipmentStatus(equipment));
                var recipients = frame.EquipmentRecipients ??= new HashSet<Stats>();
                recipients.Add(__instance);
            }
            if (frame.IsPlayerCast && Friendly(__instance.Myself, __3) && IsDefensiveEffect(__0))
                game.GrantDefensiveMasteryWard(__instance.Myself, MasteryKey(frame.Spell), effect.Duration);
            if (__0.TargetDamage > 0) game.RememberFlameCrownTick(frame, __instance, effect);
        }

        internal static string PeriodicAffixSpellId(StatusEffect effect) =>
            active != null && active.periodicCastSources.TryGetValue(effect, out Spell spell) ? spell.Id : effect.Effect.Id;

        private static void BeforeCompanionHeal(Stats __instance, out int __state) => __state = __instance.CurrentHP;

        private static void AfterHeal(Stats __instance, Spell __0, bool __3, Character __4, int __result, int __state)
        {
            var game = active;
            int restored = Math.Max(0, Math.Min(__instance.CurrentMaxHP, __instance.CurrentHP) - __state);
            if (game == null || restored == 0 || __3 || __0 == null || __0.WornEffect || __4 == null) return;
            game.ExtendPackBond(__instance.Myself, __4);
            var frame = game.resolver;
            if (__4 == GameData.PlayerStats?.Myself)
                game.RecordSpellHealing(DungeonLoot.IsProc(__0) ? SpellKey(__0) : MasteryAwardKey(frame, __4, __0), restored, false);
            if (MeterOwned(__4))
            {
                var spell = game.meterCast.Caster == __4 ? game.meterCast.Spell ?? __0 : __0;
                game.RecordMeter(CombatSpellRecordKey(spell), spell.SpellName, restored, true, spell);
            }
            if (frame != null && frame.Caster == __4 && (frame.Spell == __0 || frame.Spell.StatusEffectToApply == __0
                || SpellKey(__0) == SpellKey(frame.Spell)))
            {
                if (IsPaladin(GameData.PlayerStats)) game.ObservePaladinStarterHeal(frame, __instance.Myself, restored);
                if (Friendly(__instance.Myself, __4)) frame.MasteryEvents++;
                if (__result > 0) frame.Observe(new SpellEvent(frame.Spell, __4, __instance, restored, true));
            }
            else if (Friendly(__instance.Myself, __4))
                AddMasteryExperience(__4, MasteryKey(__0));
        }

        private static void BeforePhysicalHit(Character __instance, ref int __0, GameData.DamageType __2, Character __3,
            bool __5, out int __state)
        {
#if PALADIN_FIXTURE
            BeforeLiveVeilHit(__instance, __0, __3, nameof(Character.DamageMe));
#endif
            if (__0 > 0 && __5 && __2 == GameData.DamageType.Physical)
                __0 = Scale(__0, RebirthBonuses.CriticalDamagePercent(RebirthBonuses.OwnerStats(__3)));
            ApplyIncomingHit(__instance, ref __0, __3, out __state, physical: __2 == GameData.DamageType.Physical, damageType: __2);
        }

        private static void BeforeHit(Character __instance, ref int __0, GameData.DamageType __2, Character __3, ref float __4, out int __state)
        {
#if PALADIN_FIXTURE
            BeforeLiveVeilHit(__instance, __0, __3, nameof(Character.MagicDamageMe));
#endif
            if (__0 > 0) __4 += RebirthBonuses.SpellPenetration(RebirthBonuses.OwnerStats(__3));
            ApplyIncomingHit(__instance, ref __0, __3, out __state, physical: false, damageType: __2);
        }

        private static void ApplyIncomingHit(Character __instance, ref int __0, Character __3, out int __state,
            bool physical, GameData.DamageType damageType)
        {
            __state = 0;
            var game = active;
            if (game == null || __instance == null || __instance.MyStats == null || __0 <= 0 || !__instance.Alive) return;
            __state = __instance.MyStats.CurrentHP;
            var player = GameData.PlayerStats;
            if (__3 == null)
            {
                if (game.MountainImmune(__instance)) __0 = 0;
                return;
            }
            var frame = game.resolver;
            if (game.GetLedger(player) == null) return;
            var atlas = game.worldroot.CurrentAtlas;
            if (!game.addedDamage && game.periodicHitDepth == 0 && frame?.IsPlayerCast == true && frame.Caster == __3 && IsDamageSpell(frame.Spell))
            {
                __0 = Mathf.RoundToInt(ScaleNativeSpellDamage(__0, MasteryBonus(frame.MasteryPower, healing: false, periodic: false),
                    game.ledger.Rank(SpellKey(frame.Spell)), player, frame.Spell, periodic: false));
            }
            if (!game.addedDamage && __3.Master == player.Myself && !Friendly(__instance, player.Myself))
            {
                if (game.GroveState(__3) is GroveSummon summon)
                    __0 = summon.Guardian ? SentinelMeleeDamage(summon.Rank) : Math.Min(__0, SpriteMeleeDamage(summon.Rank));
                float flat = game.periodicHitDepth == 0
                    ? MasteryBonus(game.MasteryPower(game.CompanionMasteryKey(__3)), healing: false, periodic: false, summon: true) : 0f;
                __0 = ScaleCombined(__0 + flat, game.CompanionOffense(player, __3) + game.ConsumeCompanionTierSurge(__3)
                    + game.AlphaDamageFor(__3, physical));
                if (game.GroveState(__3) is GroveSummon grove)
                    __0 = Mathf.RoundToInt(__0 * SummonKeystoneDamageMultiplier(grove.Guardian));
            }
            if (!Friendly(__instance, __3))
            {
                if (!game.addedDamage) __0 = Scale(__0, RebirthBonuses.DamagePercent(RebirthBonuses.OwnerStats(__3)));
                if (game.HasBoon(__3, Boon.Lucid)) __0 = Scale(__0, LucidDamageBonus);
                __0 = game.DreamBondDamage(__3, __instance, __0);
            }
            if (!game.addedDamage && game.periodicHitDepth == 0 && frame?.IsPlayerCast == true && frame.Caster == __3
                && IsDamageSpell(frame.Spell))
                __0 += game.ThunderCrownBonus(frame.Spell, __instance, __0);
            bool barkskin = game.HasBoon(__instance, Boon.Barkskin);
            bool isPlayer = __instance == player.Myself;
            bool isCompanion = __instance.Master == player.Myself;
            bool friendlySource = Friendly(__3, player.Myself);
            int fortressGuard = friendlySource ? 0 : game.FortressGuardFor(__instance, player.Myself);
            int veilGuard = game.HasBoon(__instance, Boon.Veil) ? game.veilGuard : 0;
            float heroicGuard = physical && !friendlySource ? HeroicCombatCaps.IncludePhysicalGuard(__instance) : 0f;
            if ((isPlayer || isCompanion || barkskin || fortressGuard > 0 || veilGuard > 0 || heroicGuard > 0) && !friendlySource)
            {
                float bonus = isPlayer || isCompanion
                    ? atlas.Passive(isPlayer ? AtlasStat.Guard : AtlasStat.CompanionGuard)
                        + EquipmentEnchantments.RawBonus(player, EquipmentEnchantments.Kind.Guardian)
                    : 0f;
                bonus += game.NaturalAdaptationGuard(__instance, damageType);
                bonus += game.AscensionFormGuard();
                if (barkskin) bonus += StrengthenBuff(10);
                bonus += fortressGuard + veilGuard + heroicGuard;
                __0 = Math.Max(1, Scale(__0, -RebirthBonuses.SharedGuard(bonus,
                    RebirthBonuses.Progress(RebirthBonuses.OwnerStats(__instance)))));
            }
            if (!game.addedDamage && Friendly(__3, player.Myself) && Engaged(__instance, player.Myself)
                && game.exposures.TryGetValue(__instance, out var exposure))
            {
                game.exposures.Remove(__instance);
                if (exposure.Expires > Time.time) __0 += Math.Min(1 + player.Level / 2, Pct(__0, exposure.Percent));
            }
            if (friendlySource)
            {
                if (game.MountainImmune(__instance)) __0 = 0;
                return;
            }
            if (game.periodicHitDepth == 0) game.CreditDefensiveHit(player, __instance, __3, physical);
            __0 = game.UseMountainCover(player, __instance, __3, __0, physical);
            if (!game.barriers.TryGetValue(__instance, out var paladinWard) || paladinWard.DefenseKey != PaladinKey(PaladinArt.Dawnseal)) __0 = game.UseBarrier(player, __instance, __0);
            if (game.periodicHitDepth == 0)
            {
                if (!game.periodicKeystoneHit) __0 = game.InterceptVeil(__instance, __3, __0);
                if (isPlayer) __0 = game.SpendSentinelCover(player, __3, __0);
                if (!game.periodicKeystoneHit) __0 = game.InterceptEclipse(player, __instance, __3, __0);
            }
        }

        private int UseBarrier(Stats player, Character recipient, int damage)
        {
            if (damage <= 0 || !barriers.TryGetValue(recipient, out var ward)) return damage;
            if (ward.Expires <= Time.time) { ExpireWard(recipient); return damage; }
            int absorbed = Math.Min(ward.Amount, damage);
            ReportSpellResult(ward.SpellName, $"absorbs {absorbed} damage for {recipient.MyStats.MyName}."
                + (absorbed == ward.Amount ? " The ward breaks." : ""));
            if (ward.ShellRank > 0 || ward.DefenseKey == AbilityKey(6, 19))
                KeystoneVisuals.AncientShellImpact(recipient.transform, absorbed == ward.Amount);
            if (ward.Amount == absorbed)
            {
                barriers.Remove(recipient);
                if (packBond.Pet == recipient) packBond = default;
                if (ward.ShellRank >= 0) ScheduleAncientShellBurst(player, recipient, ward.InitialAmount, ward.ShellRank);
                if (ward.ShellRank >= 6) ScheduleShellBreak(player, recipient, ward.ShellRank);
                if (sentinelCover.Pet == recipient) sentinelCover = default;
            }
            else
            {
                ward.Amount -= absorbed;
                barriers[recipient] = ward;
            }
            return damage - absorbed;
        }

        private void ExpireWard(Character recipient)
        {
            if (!barriers.TryGetValue(recipient, out var ward)) return;
            barriers.Remove(recipient);
            var player = GameData.PlayerStats;
            if (recipient == null || !recipient.Alive || ward.Amount <= 0 || !FusionTestSession.IsActive(player)) return;
            if (ward.ShellRank >= 0)
            {
                KeystoneVisuals.AncientShellImpact(recipient.transform, broken: true);
                ScheduleAncientShellBurst(player, recipient, ward.InitialAmount, ward.ShellRank);
            }
            else if (recipient == player.Myself && ward.DefenseKey == BloodPactKey)
            {
                int rank = bloodPactWardRank;
                Schedule(player, 0f, () => BurstBloodPactWard(player, ward.Amount, rank), origin: (13, 19, rank));
            }
        }

        private static void AfterPhysicalRankHit(Character __instance, Character __3, int __state)
        {
            AfterHit(__instance, __3, __state);
            var game = active;
            if (game != null && !game.addedDamage && game.periodicHitDepth == 0 && __state > 0
                && __instance != null && __instance.MyStats != null && __instance.MyStats.CurrentHP < __state)
                game.SpendRankThorns(__instance, __3);
        }

        private static void AfterHit(Character __instance, Character __3, int __state)
        {
#if PALADIN_FIXTURE
            AfterLiveVeilHit(__instance, __3);
#endif
            var game = active;
            if (game == null || __state <= 0 || __instance == null || __instance.MyStats == null) return;
            int after = Math.Max(0, __instance.MyStats.CurrentHP);
            if (after >= __state) return;
            if (!game.TryRecordPaladinSkillHit(__3, __instance, __state - after))
                game.RecordNativeMeterDamage(__3, __instance, __state - after);
            if (after == 0) ObserveBlightLethalHit(__instance);
            if (__instance.MyStats == GameData.PlayerStats) game.ObserveRebirthHealth(__instance.MyStats, __state);
            if (__3 == null) return;
            var owner = GameData.PlayerStats?.Myself;
            if (!Friendly(__instance, __3)) game.RecordDruidCompanionHit(__3, __state - after);
            if (__instance == owner) game.AddAscensionThornDamage(__instance, __state - after);
            if (!game.addedDamage && game.periodicHitDepth == 0 && game.paladinJudgment.Enemy == __instance)
                game.TriggerPaladinJudgment(__3, __instance, __state - after, game.weaponHit && game.resolver == null);
            if (!game.addedDamage && game.periodicHitDepth == 0 && !game.periodicKeystoneHit
                && game.mercyJudgment.Target == __instance)
                game.TriggerHolyMercy(__3, __instance);
            if (__instance == owner && game.periodicHitDepth == 0 && !game.addedDamage)
            {
                game.TriggerCapstoneStance(owner, __3, retaliating: true);
                if (!Friendly(__3, owner)) DungeonWornEffects.Train(owner, offensive: false);
            }
            if (__instance == owner) game.AssignBonusSummonTarget(owner, __3);
            else if (__3 == owner) game.AssignBonusSummonTarget(owner, __instance);
            if (game.periodicHitDepth == 0 && !game.addedDamage && __3 == game.primalAvatar.Pet
                && GameData.PlayerStats != null)
                game.ObservePrimalHit(GameData.PlayerStats, __3, __instance);
            if (!game.addedDamage && game.periodicHitDepth == 0 && game.resolver is { UsesMana: true } lucidCast
                && lucidCast.Caster == __3 && IsDamageSpell(lucidCast.Spell) && !lucidCast.Spell.WornEffect)
                game.SpendLucidEcho(__3, __instance);
            if (__3 == GameData.PlayerStats?.Myself && !Friendly(__instance, __3))
            {
                if (!game.addedDamage && game.periodicHitDepth == 0)
                {
                    DungeonWornEffects.Train(__3, offensive: true);
                    game.TrainEquippedAura(__3.MyStats);
                    DungeonGearBonuses.Train(__3);
                }
                var cast = game.resolver;
                if (cast != null && IsPaladin(GameData.PlayerStats)) game.ObservePaladinNativeHit(cast, __instance, __state - after);
                if (!game.addedDamage && game.periodicHitDepth == 0 && cast != null
                    && cast.IsPlayerCast && cast.Caster == __3 && IsDamageSpell(cast.Spell))
                    game.ApplyBloodPactSpellLifesteal(__3, __instance, __state - after);
                if (!game.addedDamage && (cast == null ? game.weaponHit
                    : cast.Caster == __3 && cast.Target == __instance.MyStats && cast.Spell.TargetDamage > 0
                        && IsDamageSpell(cast.Spell)))
                {
                    if (game.periodicHitDepth == 0 && (CanOpenAgainst(__instance, __3) || after == 0 && IsCombatNpc(__instance)))
                        game.SpendBloodPact(__3, __state - after);
                    if (game.periodicHitDepth == 0)
                    {
                        game.ObservePrimalHit(__3.MyStats, __3, __instance);
                        game.TriggerTwinVenom(__3.MyStats, __instance);
                    }
                }
                if (game.weaponHit && game.resolver == null && !game.addedDamage)
                {
                    game.TriggerWeaponEnchants(__3.MyStats, __instance, __state - after);
                    game.TriggerCapstoneStance(__3, __instance, retaliating: false);
                    game.TriggerPaladinSeal(__3, __instance, __state - after);
                    game.TriggerHallowedEdge(__3, __instance, __state - after);
                    game.TriggerMoonlitOath(__3, __instance);
                }
            }
            var frame = game.resolver;
            var player = GameData.PlayerStats?.Myself;
            if (!game.addedDamage && game.periodicHitDepth == 0 && __3.Master == player && !Friendly(__instance, player))
            {
                AddMasteryExperience(player, game.CompanionMasteryKey(__3));
                game.ObserveSummonRankSkill(GameData.PlayerStats, __3, __instance, __state - after);
            }
            if (!game.addedDamage && game.periodicHitDepth == 0 && player != null && __state - after > 0)
                game.ObserveAuraHit(__3, __instance, __state - after);
            if (!game.addedDamage && frame != null && frame.Caster == __3)
            {
                game.SpendFlameCrown(frame.FlameCrown, frame, __instance, __state - after);
                if (game.periodicHitDepth == 0 && __3 == player && frame.IsPlayerCast && IsDamageSpell(frame.Spell))
                {
                    var route = SpellConstellations.For(frame.Spell);
                    game.ObserveElementalRankHit(__3.MyStats, __instance, frame.Spell, route.Branch, __state - after,
                        canFreeze: game.Rank(SpellKey(frame.Spell)) >= 10 && HasSpellTierNode(frame.Spell));
                }
                frame.Observe(new SpellEvent(frame.Spell, __3, __instance.MyStats, __state - after, false));
                if (frame.IsPlayerCast && game.periodicHitDepth == 0 && !Friendly(__instance, __3))
                    frame.MasteryEvents++;
            }
        }

        internal static void PeriodicEffect(StatusEffect status, Character caster, Stats target, int amount, bool healing)
        {
            if (amount <= 0 || active == null || caster == null || status?.Effect == null || active.addedDamage) return;
            var save = active.GetLedger(caster.MyStats);
            if (save == null) return;
            var original = active.OriginOf(status, save);
            if (!healing)
            {
                active.RememberAffliction(original, status, caster, target, amount, save.Rank(SpellKey(original)));
                active.QueueFlameCrownTick(status, target, amount);
            }
            active.Queue(new SpellEvent(original, caster, target, amount, healing, periodic: true));
        }

        private Spell OriginOf(StatusEffect status, FusionLedger save)
        {
            if (periodicCastSources.TryGetValue(status, out var original)
                && MatchesCastStatus(status.Effect, original))
                return original;
            return SpellConstellations.ForEffect(status.Effect, save);
        }

        private void Queue(SpellEvent effect)
        {
            if (pendingEvents.Count < 32) pendingEvents.Enqueue(effect);
        }

        private void TryDropKeystoneScroll(LootTable loot, Character defeated, Character source)
        {
            if (defeated.MyNPC == null || defeated.MyNPC.SimPlayer || defeated.MyNPC.NeverAggro || defeated.Master != null
                || defeated.MyNPC.MiningNode || defeated.MyNPC.TreasureChest
                || defeated.MyStats == null || loot.ActualDrops == null || loot.ActualDropsQual == null
                || loot.ActualDrops.Count != loot.ActualDropsQual.Count) return;
            int mobLevel = defeated.MyStats.Level;
            bool rolledNativeScroll = loot.ActualDrops.Any(IsNativeSpellScroll);
            RemoveOverLevelSpellScrolls(loot, mobLevel);

            var player = GameData.PlayerStats;
            if (source == null || !FusionTestSession.IsActive(player) || (source != player.Myself && source.Master != player.Myself)
                || GameData.LootWindow == null) return;
            var save = GetLedger(player);
            int lootSlots = GameData.LootWindow.LootSlots.Count;
            if (loot.ActualDrops.Count >= lootSlots)
            {
                DropBonusScrolls(loot, player.MyInv, lootSlots, mobLevel);
                return;
            }
            if (save != null && KeystoneScrollRoll(UnityEngine.Random.value)
                && (rolledNativeScroll || UnityEngine.Random.value < HeroicRewards.BoostDropChance(KeystoneStandaloneScrollBaseChance, HeroicRewards.ActiveTier)))
            {
                if (PaladinPrototypeActive) DropPaladinScroll(loot, save);
                else if (ReaverActive) DropReaverScroll(loot, save);
                else AddKeystoneScroll(loot, save);
            }
            if (loot.ActualDrops.Count < GameData.LootWindow.LootSlots.Count
                && defeated.MyStats.Level >= Math.Max(1, player.Level - 5)
                && UnityEngine.Random.value < HeroicRewards.BoostDropChance(EssenceDropRate(defeated.MyNPC.GroupEncounter,
                    loot.GuaranteeOneDrop != null && loot.GuaranteeOneDrop.Count > 0, defeated.MyNPC.MyRaidSlot != null), HeroicRewards.ActiveTier))
                AddLoot(loot, EquipmentEnchantments.Essence());
            if (loot.ActualDrops.Count < GameData.LootWindow.LootSlots.Count
                && defeated.MyStats.Level >= Math.Max(8, player.Level - 5))
            {
                string gem = EquipmentEnchantments.GemDrop(defeated.MyStats.Level, defeated.MyNPC.GroupEncounter,
                    loot.GuaranteeOneDrop != null && loot.GuaranteeOneDrop.Count > 0, defeated.MyNPC.MyRaidSlot != null,
                    UnityEngine.Random.value / HeroicRewards.DropMultiplier(HeroicRewards.ActiveTier));
                if (gem != null) AddLoot(loot, EquipmentEnchantments.Material(gem));
            }
            if (loot.ActualDrops.Count < GameData.LootWindow.LootSlots.Count)
            {
                string essenceId = EquipmentEnchantments.AdvancedEssenceDrop(HeroicRewards.ActiveTier, defeated.MyStats.Level,
                    defeated.MyNPC.GroupEncounter, loot.GuaranteeOneDrop != null && loot.GuaranteeOneDrop.Count > 0,
                    defeated.MyNPC.MyRaidSlot != null, UnityEngine.Random.value / HeroicRewards.DropMultiplier(HeroicRewards.ActiveTier));
                if (essenceId != null) AddLoot(loot, EquipmentEnchantments.Material(essenceId));
            }
            DropBonusScrolls(loot, player.MyInv, lootSlots, mobLevel);
        }

        private void AddKeystoneScroll(LootTable loot, FusionLedger save)
        {
            var abilities = AllKeystones().Where(item => EligibleCopy(save, AbilityKey(item.Branch, item.Node))).ToArray();
            if (abilities.Length == 0) return;
            var attuned = worldroot.CurrentAtlas.Allocations.Where(item => GrandAtlas.IsKeystone(item.Node)
                && EligibleCopy(save, AbilityKey(item.Branch, item.Node))).ToArray();
            var pool = attuned.Length > 0 && UnityEngine.Random.value < .75f ? attuned : abilities;
            var ability = pool[UnityEngine.Random.Range(0, pool.Length)];
            AddLoot(loot, KeystoneScroll(ability.Branch, ability.Node));
        }

        internal static IEnumerable<(int Branch, int Node)> AllKeystones()
        {
            for (int branch = 0; branch < GrandAtlas.Specs.Length; branch++)
            for (int node = 18; node <= 19; node++)
                yield return (branch, node);
        }

        internal static bool IsKeystoneScroll(Item item) =>
            item != null && (Decode(item.Id, ScrollPrefix, out _, out _) || DecodePaladin(item.Id, PaladinScrollPrefix, out _)
                || DecodeReaverId(item.Id, ReaverScrollPrefix, out _));

        internal static bool IsNativeSpellScroll(Item item) =>
            item != null && item.TeachSpell != null && !string.IsNullOrEmpty(item.TeachSpell.Id)
            && !IsKeystoneScroll(item);

        private static void AddLoot(LootTable loot, Item item)
        {
            int index = loot.ActualDrops.Count;
            while (loot.ActualDropsQual.Count < index) loot.ActualDropsQual.Add(1);
            if (loot.ActualDropsQual.Count == index) loot.ActualDropsQual.Add(1);
            else loot.ActualDropsQual[index] = 1;
            loot.ActualDrops.Add(item);
            Debug.Log("[AscendantRealms] Corpse drop: " + item.ItemName);
        }

        internal static float EssenceDropRate(bool group, bool guaranteed, bool raid) =>
            raid ? 1f : guaranteed ? (group ? .75f : .40f) : group ? .20f : .08f;

        private static bool EligibleCopy(FusionLedger save, string key) =>
            save.Rank(key) < FusionLedger.MaxRank && save.Copies(key) < FusionLedger.CopyLimit(key);

        internal static bool KeystoneScrollRoll(float roll) => roll < .90f;
        private const float KeystoneStandaloneScrollBaseChance = .032f;

        private sealed class ResolveFrame
        {
            internal readonly ResolveFrame Parent;
            internal readonly Spell Spell;
            internal readonly Character Caster;
            internal readonly Stats Target;
            internal SpellEvent Best;
            internal FlameCrownCharge FlameCrown;
            internal bool IsPlayerCast, LunarCast;
            internal int StartingCasterMana;
            internal bool UsesMana, ItemProc, IsResonance;
            internal bool PaladinOrbCredited, SolunasTouchPassive, PaladinGlareResolved;
            internal float MasteryPower;
            internal int MasteryEvents;
            internal EquipmentStatusSource? EquipmentSource;
            internal HashSet<Stats> EquipmentRecipients;
            internal bool EquipmentStatusApplied => EquipmentRecipients?.Count > 0;
            private readonly NPC petBefore;
            private readonly float oldDuration;
            private readonly int oldMana, oldHealth, oldEffects, oldCasterHealth;
            private readonly Vector3 castPosition;

            internal ResolveFrame(ResolveFrame parent, Spell spell, Character caster, Stats target)
            {
                Parent = parent;
                Spell = spell;
                Caster = caster;
                Target = target;
                petBefore = caster.MyCharmedNPC;
                oldDuration = Duration();
                oldMana = target.CurrentMana;
                oldHealth = target.CurrentHP;
                oldCasterHealth = caster.MyStats.CurrentHP;
                oldEffects = ActiveStatusCount(target);
                castPosition = caster.transform.position;
            }

            internal Character NewCompanion() =>
                Caster.MyCharmedNPC != petBefore ? AsCharacter(Caster.MyCharmedNPC) : null;

            internal float RefreshedDuration()
            {
                float current = Duration();
                return current > oldDuration ? current : 0f;
            }

            // The cast paid health or gave mana. At full mana it still pays.
            internal bool TradedForMana() => Caster.MyStats.CurrentHP < oldCasterHealth
                || Caster.MyStats.CurrentMana > StartingCasterMana || Target.CurrentMana > oldMana;

            internal void Observe(SpellEvent item) { if (Best == null || item.Amount > Best.Amount) Best = item; }

            internal SpellEvent FallbackEvent()
            {
                bool friendly = Friendly(Target.Myself, Caster);
                if (friendly && Target.CurrentHP > oldHealth)
                    return new SpellEvent(Spell, Caster, Target, Target.CurrentHP - oldHealth, true);
                bool applied = (Caster.MyCharmedNPC != null && Caster.MyCharmedNPC != petBefore) || Duration() > oldDuration
                    || (friendly && (Target.CurrentMana > oldMana || ActiveStatusCount(Target) < oldEffects))
                    || (Spell.MovementSpeed > 0 || Spell.GrantInvisibility || IsTravelSpell(Spell))
                        && (Caster.transform.position - castPosition).sqrMagnitude > 1f;
                return applied ? new SpellEvent(Spell, Caster, Target, 0, true) : null;
            }

            // A taunt, or the opposite, without damage: the game never lets it be resisted and it leaves nothing to see, so
            // being cast on a living enemy is its landing.
            internal SpellEvent TauntEvent() => (Spell.TauntSpell || Spell.JoltSpell || Spell.Aggro < 0) && DealsNoDamage(Spell) && Target?.Myself != null
                && Target.Myself.Alive && Target.Myself.isNPC && !Friendly(Target.Myself, Caster) ? new SpellEvent(Spell, Caster, Target, 0, true) : null;

            private static int ActiveStatusCount(Stats target) => target.StatusEffects?.Count(effect =>
                effect?.Effect != null && effect.Duration > 0) ?? 0;

            private float Duration()
            {
                if (Target == null || Target.StatusEffects == null) return 0;
                float duration = 0;
                foreach (var item in Target.StatusEffects)
                    if (!ReferenceEquals(item, null) && item.Owner == Caster && MatchesCastStatus(item.Effect, Spell))
                        duration = Math.Max(duration, item.Duration);
                return duration;
            }
        }

        private static bool MatchesCastStatus(Spell effect, Spell source) =>
            effect != null && source != null && (effect == source || effect == source.StatusEffectToApply
                || SpellKey(effect) == SpellKey(source)
                || source.StatusEffectToApply != null && SpellKey(effect) == SpellKey(source.StatusEffectToApply));

        private sealed class SpellEvent
        {
            internal readonly Spell Spell;
            internal readonly Character Caster;
            internal readonly Stats Target;
            internal readonly int Amount;
            internal readonly bool Healing;
            internal readonly bool Periodic;
            internal SpellEvent(Spell spell, Character caster, Stats target, int amount, bool healing, bool periodic = false)
            { Spell = spell; Caster = caster; Target = target; Amount = amount; Healing = healing; Periodic = periodic; }
        }

        private enum Rider { Mending, Chain, Grove, Exposure, Decay, Tempo, Recovery, Ward, Mana, Pet, Leech, Finish, HealChain }

        private static readonly Rider[,] RoutedRiders =
        {
            { Rider.Exposure, Rider.Chain, Rider.Finish, Rider.Tempo, Rider.Recovery, Rider.Leech, Rider.Chain },
            { Rider.Decay, Rider.Exposure, Rider.Decay, Rider.Recovery, Rider.Leech, Rider.Decay, Rider.Chain },
            { Rider.Mending, Rider.HealChain, Rider.Ward, Rider.Mana, Rider.Tempo, Rider.HealChain, Rider.Grove },
            { Rider.Mending, Rider.Grove, Rider.Mending, Rider.HealChain, Rider.Tempo, Rider.Ward, Rider.Grove },
            { Rider.Grove, Rider.HealChain, Rider.Ward, Rider.Tempo, Rider.Mana, Rider.Grove, Rider.HealChain },
            { Rider.Pet, Rider.Ward, Rider.Pet, Rider.Tempo, Rider.Mana, Rider.Recovery, Rider.Pet },
            { Rider.Recovery, Rider.Ward, Rider.Tempo, Rider.Mana, Rider.Recovery, Rider.Ward, Rider.Tempo }
        };

        private static Rider? FindRider(GrandAtlas atlas, Spell spell)
        {
            if (spell == null || spell.WornEffect || !SpellConstellations.IsForClass(spell, GameData.PlayerStats?.CharacterClass)) return null;
            var route = SpellConstellations.For(spell);
            return atlas.Owned[route.Branch, route.Node] ? RoutedRiders[(int)route.Nature, route.Step] : (Rider?)null;
        }

        internal static bool HasSpellTierNode(Spell spell) =>
            active != null && FindRider(active.worldroot.CurrentAtlas, spell).HasValue;

        internal static float CastTime(float time, Spell spell, Stats caster)
        {
            if (IsNativeSummon(spell)) return time;
            float reduction = UtilitySpellTiming(caster, spell);
            var game = active;
            string key = SpellKey(spell);
            int rank = game?.GetLedger(caster)?.Rank(key) ?? 0;
            if (IsUtilitySpell(spell)) reduction += rank;
            if (rank == 0) return time * (1f - reduction / 100f);
            var rider = FindRider(game.worldroot.CurrentAtlas, spell);
            if (!rider.HasValue) return time * (1f - reduction / 100f);
            float tempo = rider == Rider.Tempo ? time - ShortenCast(time, Math.Min(rank, 5)) : 0f;
            return time * (1f - (reduction + RankCastPerk(rank)) / 100f) - tempo;
        }

        internal static float SharedRecovery(float time, Spell spell, Stats caster)
        {
            if (IsNativeSummon(spell)) return time;
            float reduction = UtilitySpellTiming(caster, spell);
            var game = active;
            string key = SpellKey(spell);
            int rank = game?.GetLedger(caster)?.Rank(key) ?? 0;
            if (IsUtilitySpell(spell)) reduction += rank;
            if (rank == 0) return time * (1f - reduction / 100f);
            var rider = FindRider(game.worldroot.CurrentAtlas, spell);
            if (!rider.HasValue) return time * (1f - reduction / 100f);
            int riderRank = Math.Min(5, rank);
            int linkedReduction = rider == Rider.Recovery ? riderRank * 3 : riderRank;
            return time * (1f - (reduction + linkedReduction + RankRecoveryPerk(rank)) / 100f);
        }

        private static float ShortenCast(float time, int rank) => time <= 0f || rank == 0 ? time :
            time * (1f - (rank + (rank >= 4 ? 3 : 1)) / 100f);

        private static int RankCastPerk(int rank) => rank >= 10 ? 9 : rank >= 8 ? 6 : rank >= 6 ? 3 : 0;
        private static int RankRecoveryPerk(int rank) => rank >= 10 ? 8 : rank >= 9 ? 6 : rank >= 7 ? 3 : 0;

        private enum Ability { Ward, Spring, Strike, Companion, Mana, Siphon, Shelter, Recovery, Field, Control, Summon }

        // Pairs are kept in the same order as the twenty Atlas constellations.
        private static readonly Ability[,] EndStars =
        {
            { Ability.Ward, Ability.Spring }, { Ability.Field, Ability.Strike }, { Ability.Companion, Ability.Companion },
            { Ability.Strike, Ability.Field }, { Ability.Mana, Ability.Field }, { Ability.Strike, Ability.Strike },
            { Ability.Shelter, Ability.Ward }, { Ability.Shelter, Ability.Recovery }, { Ability.Strike, Ability.Strike },
            { Ability.Companion, Ability.Companion }, { Ability.Shelter, Ability.Strike }, { Ability.Recovery, Ability.Field },
            { Ability.Strike, Ability.Field }, { Ability.Siphon, Ability.Shelter }, { Ability.Shelter, Ability.Field },
            { Ability.Control, Ability.Mana }, { Ability.Recovery, Ability.Strike }, { Ability.Strike, Ability.Strike },
            { Ability.Summon, Ability.Summon }, { Ability.Strike, Ability.Mana }
        };

        private static bool RequiresEnemy(Ability ability) =>
            ability == Ability.Strike || ability == Ability.Siphon || ability == Ability.Field || ability == Ability.Control;

        private static bool GrantsEcho(Ability role) => RequiresEnemy(role) || role == Ability.Companion;

        private sealed class TimedAction
        {
            internal Stats Player;
            internal int Scene;
            internal float At;
            internal Action Apply;
            internal string SpellName;
            internal (int Branch, int Node, int Rank)? KeystoneRankSource;
            internal float? DirectMasteryPower;
            internal KeystoneResonanceCast Resonance;
        }

        internal bool OwnAbility(int branch, int node) => !PaladinPrototypeActive && !ReaverActive && Available && branch >= 0 && branch < GrandAtlas.Specs.Length
            && node >= 18 && node <= 19 && worldroot.CurrentAtlas.Owned[branch, node];

        private static string AbilityCore(Ability ability, int damage, int rank)
        {
            switch (ability)
            {
                case Ability.Ward: return $"Ward your selected ally for {AncientWardPercent}% of maximum health.";

                case Ability.Strike: return $"Strike the selected enemy for {damage} damage.";
                case Ability.Shelter: return "Ward yourself for 15% maximum health and protect one nearby ally.";
                case Ability.Recovery: return $"Heal the most injured nearby ally for {RecoveryHealPercent}% maximum health and ward them.";
                case Ability.Control: return "Gain a small self-ward while interrupting a dangerous enemy.";
                default: return "Strike the area around the selected enemy.";
            }
        }

        internal static int KeystoneDamage(int level, int rank) =>
            Scale(BaseKeystoneDamage(Math.Max(1, level)), DamagePercent(rank));

        private static int BaseKeystoneDamage(int level) => 28 + 9 * level + level * level / 20;

        private static int KeystoneDamageForRecharge(int branch, int node, int level, int rank)
        {
            bool summon = IsSummon(KeystoneTechniques[branch, node - 18]);
            if (summon) rank = 0;
            float recharge = KeystonePotencyRechargeProfile(branch, node);
            int damageAdjustment = recharge >= 120f ? 35 : recharge <= 45f ? -10 : 0;
            int payload = Scale(BaseKeystoneDamage(Math.Max(1, level)), damageAdjustment);
            if (!summon) payload = Scale(payload, recharge <= 45f ? 15 : 25);
            return Scale(payload, DamagePercent(rank));
        }

        private static float ConstellationBaseDamageMultiplier(int branch) =>
            branch == 5 ? 1.56f : branch is 3 or 13 || GrandAtlas.MotherOf(branch) is 1 or 19 ? 1.3f : 1f;

        private static float KeystoneBaseDamageMultiplier(int branch, int node) =>
            ConstellationBaseDamageMultiplier(branch) * ((branch, node) switch
            {
                (8, 18) or (8, 19) => 1.28f, // Grand Convergence and Starlight Arrow
                (13, 18) => 1.08f,           // Crimson Harvest
                (12, 19) or (14, 19) => 1.07f, // Glacial Geyser and Stonebreak Geyser
                (1, 18) or (1, 19) => 1.20f, // Thunderhead and Thunder Crown
                (16, 19) => 1.20f,           // Existing Phoenix Flame tuning
                _ => 1f
            });

        private static float ConstellationDamageMultiplier(int branch) =>
            branch switch
            {
                5 => 1.15f,
                12 => 2.4f,
                _ => GrandAtlas.MotherOf(branch) == 19 || branch == 17 ? 2f : 1f
            };

        private float KeystoneSpellDamageBonus(int branch, int node, Stats player, bool periodic, GameData.DamageType? damageType = null) =>
            WorldrootGameplay.StackedSpellDamage(player, KeystoneSpellId(branch, node), periodic,
                AtlasSpellSchools.Keystone(branch, node, damageType ?? KeystoneElement(branch, node)));

        private static int KeystonePotencyPercent(int branch, int node) =>
            OffensiveTier(KeystoneTierStyle(branch, node)) ? KeystonePotencyRechargeProfile(branch, node) <= 45f ? 20 : 35 : 0;

        private static float CanopyVolleyMultiplier(int branch, int node) =>
            KeystoneControlStyle(branch, node) == ControlStyle.Canopy ? CanopyDamageMultiplier : 1f;

        private static float KeystoneDamageScale(int branch, int node)
        {
            float scale = FireKeystoneDamageMultiplier(branch, node) > 1f || GrandAtlas.MotherOf(branch) == 19
                || KeystoneControlStyle(branch, node) == ControlStyle.Canopy || IsSummon(KeystoneTechniques[branch, node - 18])
                ? 1.5f : 1.75f;
            if (IsSingleTargetDamageKeystone(branch, node)) return scale * 1.6f * SingleTargetDamageMultiplier;
            if (IsStonebreak(branch, node)) return scale * SingleTargetDamageMultiplier;
            if (KeystoneControlStyle(branch, node) == ControlStyle.Bramble) scale *= BrambleDamageMultiplier;
            return scale * ((branch, node) switch
            {
                (3, 19) or (5, 18) or (5, 19) or (12, 18) or (12, 19) or (16, 19) => 1.30f,
                (1, 18) or (1, 19) => 1.15f,
                _ => 1f
            });
        }

        private static bool IsSingleTargetDamageKeystone(int branch, int node) => (branch, node) is
            (2, 18) or               // Alpha Strike
            (9, 18) or (9, 19) or    // Primal Avatar, Pack Sovereign
            (13, 18) or              // Crimson Harvest
            (15, 18) or (15, 19);    // Dream Prison, Lucid Mind

        private static int KeystoneDirectMasteryParts(int branch, int node, int rank)
        {
            if (IsDruidAscensionPrimary(branch, node) && !IsPaladin(GameData.PlayerStats))
                return branch is 1 or 8 ? AscensionPulses(rank) : 1;
            return (branch, node) switch
            {
                (2, 18) => 1 + AlphaExtraStrikes(rank),
                (3, 19) => BrambleVolleys(rank),
                (3, 18) or (10, 19) or (11, 19) or (12, 18) or (16, 19) => 2,
                _ => 1
            };
        }

        private int ScaleKeystonePayload(int amount, float flat, int branch, int node, int rank, Stats player, bool periodic,
            float companionBonus = 0f, GameData.DamageType? damageType = null)
        {
            if (IsCelestialDominion(branch, node))
                return Mathf.RoundToInt((amount + flat) * (1f + KeystoneSpellDamageBonus(branch, node, player, periodic, damageType) / 100f)
                    * (1f + DamagePercent(rank) / 100f));

            if (IsDarkHorizon(branch, node)) flat += EclipseDamagePerFusionRank * rank;
            float basePower = (amount * KeystoneBaseDamageMultiplier(branch, node) + flat)
                * (1f + KeystonePotencyPercent(branch, node) / 100f)
                * (1f + KeystoneSpellDamageBonus(branch, node, player, periodic, damageType) / 100f)
                * (1f + companionBonus / 100f)
                * FireKeystoneDamageMultiplier(branch, node) * ConstellationDamageMultiplier(branch)
                * EclipseDamageMultiplier(branch, node) * CanopyVolleyMultiplier(branch, node) * KeystoneDamageScale(branch, node);
            int result = Mathf.RoundToInt(basePower * (1f + DamagePercent(rank) / 100f));
            // At early levels a small poison tick can round to the same amount at Base and +1.
            if (rank == 1 && basePower > 0f && KeystoneWoundStyle(branch, node) == WoundStyle.Blight)
                result = Math.Max(result, Mathf.RoundToInt(basePower) + 1);
            return Math.Max(1, result);
        }

        private (int Direct, int Periodic) EffectiveKeystoneDamage(int branch, int node, Stats player, int rank)
        {
            int damage = KeystoneDamageForRecharge(branch, node, player.Level, 0);
            if (IsSummon(KeystoneTechniques[branch, node - 18])) rank = 0;
            return (ScaleKeystonePayload(damage, 0, branch, node, rank, player, periodic: false),
                ScaleKeystonePayload(damage, 0, branch, node, rank, player, periodic: true));
        }

        private static int PreviewKeystoneDamagePower(int branch, int node, int level, int rank) =>
            Mathf.RoundToInt(KeystoneDamageForRecharge(branch, node, level, rank)
                * KeystoneBaseDamageMultiplier(branch, node) * (1f + KeystonePotencyPercent(branch, node) / 100f)
                * FireKeystoneDamageMultiplier(branch, node) * ConstellationDamageMultiplier(branch)
                * EclipseDamageMultiplier(branch, node) * CanopyVolleyMultiplier(branch, node) * KeystoneDamageScale(branch, node));

        internal static string KeystoneHeadline(int branch, int node, int rank, int level)
        {
            if (IsLivingFortress(branch, node))
                return $"{PreviewFortressTick(level, rank)} physical damage per tick · defensive circle";
            int damage = PreviewKeystoneDamagePower(branch, node, level, rank);
            int Hit(int percent) => IsCelestialDominion(branch, node) ? Scale(percent, DamagePercent(rank)) : Pct(damage, percent)
                + (IsDarkHorizon(branch, node) ? PreviewEclipseFlatDamage(branch, node, rank) : 0);
            return KeystoneHeadlineForDamage(branch, node, rank, Hit, Hit, Hit,
                summonDamage: PreviewSummonSpellDamage(node == 18, rank),
                eclipseCap: IsTotalEclipse(branch, node) ? EclipseCounterCap(rank) : 0);
        }

        internal string CurrentKeystoneHeadline(int branch, int node, int rank, Stats player, bool againstTarget = false)
        {
            shownDamage.Clear();
            string support = KeystoneSupportValues(branch, node, rank, player);
            if (support != null) return support;
            int Shown(int amount, bool tick) { shownDamage.Add((amount, tick)); return amount; }
            int power = KeystoneDamageForRecharge(branch, node, player.Level, 0);
            var target = againstTarget ? DamagePreviewTarget(player) : null;
            var element = KeystoneElement(branch, node);
            if (KeystoneImpactStyle(branch, node) == ImpactStyle.Phoenix)
            {
                int impact = KeystoneHitDamage(Pct(power, PhoenixImpact), branch, node, rank, player, periodic: false);
                int burn = KeystoneHitDamage(PhoenixBurnBase(player.Level), branch, node, rank, player, periodic: true);
                return $"{Shown(PreviewKeystoneDamage(impact, target, element), false)} homing impact damage · {Shown(PreviewKeystoneDamage(burn, target, element), true)} per burn tick";
            }
            int Damage(int percent, bool periodic)
            {
                int input = IsCelestialDominion(branch, node) ? percent : Pct(power, percent);
                int amount = KeystoneDamageWithMastery(input, branch, node, rank, player, periodic,
                    tickMastery: !periodic && UsesThunderOrbMastery(branch, node, percent));
                if (branch == 1) amount = Mathf.RoundToInt(amount * ThunderDamageMultiplier(target));
                if (IsStonebreak(branch, node)) amount = StonebreakImpactAgainst(amount, target, rank);
                return PreviewKeystoneDamage(amount, target, element);
            }
            int Hit(int percent) => Shown(Damage(percent, periodic: false), false);
            int Tick(int percent) => Shown(Damage(percent, periodic: true), true);
            var pet = AsCharacter(player.Myself?.MyCharmedNPC);
            bool hasPet = CurrentCompanion(pet, player.Myself) && pet.MyNPC != null;
            float petOffense = hasPet ? CompanionOffense(player, pet) : 0f;
            int CompanionHit(int percent) => KeystoneHitDamage(
                Pct(power, percent), branch, node, rank, player,
                periodic: false, petOffense, fromCompanion: true);
            if (hasPet && KeystoneCompanionStyle(branch, node) == CompanionStyle.Alpha)
            {
                var attack = CompanionAttackProfile(pet);
                var strike = AlphaStrikeDamage(player, pet, rank, attack);
                var attackElement = AlphaAttackElement(attack);
                int opening = PreviewKeystoneDamage(strike.Opening, target, attackElement);
                int followUp = PreviewKeystoneDamage(strike.FollowUp, target, attackElement);
                return $"{opening} damage · {AlphaExtraStrikes(rank)} follow-up strikes at {followUp} damage";
            }
            int summon = 0, eclipseCap = 0;
            if (EndStars[branch, node - 18] == Ability.Summon)
                summon = CurrentSummonCastDamage(branch, node, rank, player);
            if (KeystoneStormStyle(branch, node) == StormStyle.Sprite)
                summon = Mathf.RoundToInt(summon * ThunderDamageMultiplier(target));
            if (IsTotalEclipse(branch, node))
                eclipseCap = CurrentEclipseCounterCap(player, rank);
            return KeystoneHeadlineForDamage(branch, node, rank, Hit, Tick, CompanionHit, summon, eclipseCap);
        }

        private int KeystoneHitDamage(int amount, int branch, int node, int rank, Stats player, bool periodic,
            float companionBonus = 0f, bool fromCompanion = false, bool grantDirectMastery = true,
            float? directMasteryPower = null, GameData.DamageType? damageType = null) =>
            KeystoneDamageWithMastery(amount, branch, node, rank, player, periodic, companionBonus, fromCompanion,
                grantDirectMastery, directMasteryPower, damageType);

        private int KeystoneDamageWithMastery(int amount, int branch, int node, int rank, Stats player, bool periodic,
            float companionBonus = 0f, bool fromCompanion = false, bool grantDirectMastery = true,
            float? directMasteryPower = null, GameData.DamageType? damageType = null, bool tickMastery = false)
        {
            string key = AbilityKey(branch, node);
            float flat;
            if (IsLivingFortress(branch, node))
            {
                var (current, permanent) = LinearSpellMastery(key);
                flat = periodic ? current + permanent : 0f;
            }
            else if (key == BloodPactKey)
            {
                var (current, permanent) = LinearSpellMastery(key);
                flat = (current + permanent) * PactDamagePerMastery;
            }
            else
                flat = MasteryBonus((periodic ? null : directMasteryPower) ?? MasteryPower(key), healing: false, periodic: periodic || tickMastery,
                    summon: EndStars[branch, node - 18] == Ability.Summon);
            bool physical = !fromCompanion && FusionTestSession.IsActive(player)
                && (damageType ?? KeystoneElement(branch, node)) == GameData.DamageType.Physical;
            if (physical)
                flat += PhysicalSpellFlat(player, periodic);
            if (!periodic)
                flat = grantDirectMastery ? flat / (tickMastery ? 1 : KeystoneDirectMasteryParts(branch, node, rank)) : 0f;
            int scaled = ScaleKeystonePayload(amount, flat, branch, node, rank, player, periodic, companionBonus, damageType);
            if (physical) scaled = Scale(scaled, WorldrootGameplay.PhysicalDamagePercent(player));
            if (!periodic && !fromCompanion) scaled = Scale(scaled, RankCountercastBonus(player));
            var element = damageType ?? KeystoneElement(branch, node);
            scaled = Scale(scaled, DungeonLoot.SignatureSpellBonus(player, KeystoneSpellId(branch, node), periodic,
                AtlasSpellSchools.Keystone(branch, node, element), element));
            return Scale(scaled, RebirthBonuses.DamagePercent(player));
        }

        private static string KeystoneHeadlineForDamage(int branch, int node, int rank,
            Func<int, int> hit, Func<int, int> tick, Func<int, int> companionHit, int summonDamage, int eclipseCap)
        {
            var impact = KeystoneImpactStyle(branch, node);
            if (impact != ImpactStyle.None) return ImpactHeadline(impact, hit, rank);
            var storm = KeystoneStormStyle(branch, node);
            var healing = KeystoneHealingStyle(branch, node);
            if (healing != HealingStyle.None) return HealingHeadline(healing);
            var wound = KeystoneWoundStyle(branch, node);
            if (wound != WoundStyle.None) return WoundHeadline(wound, hit, tick, rank);
            var control = KeystoneControlStyle(branch, node);
            if (control != ControlStyle.None) return ControlHeadline(control, hit, rank);
            var fire = KeystoneFireStyle(branch, node);
            if (fire != FireStyle.None) return FireHeadline(fire, hit, tick, rank);
            if (IsAncientTotem(branch, node)) return "Immediate ward and AC · channeled totem healing";
            if (IsSeedRescue(branch, node)) return "Delayed rescue bloom";
            if (IsVeil(branch, node)) return "Protected retreat";
            if (IsStarlightArrow(branch, node)) return $"{hit(StarlightPower)} damage · {StarlightDrain(rank) / 10f:0.#}% mana drain per enemy";
            if (IsTotalEclipse(branch, node))
                return $"Up to {eclipseCap:N0} total Void counter damage · split among enemies in the field";
            var companion = KeystoneCompanionStyle(branch, node);
            if (companion != CompanionStyle.None) return CompanionHeadline(companion, companionHit, rank);
            if (storm == StormStyle.Sweep) return $"{hit(ThunderheadPulse)} opening damage · {tick(ThunderheadPulse)} per pulse · {ThunderOrbCount(rank)} {(ThunderOrbCount(rank) == 1 ? "orb" : "orbs")} at {hit(ThunderOrbPower(storm))} damage each impact";
            if (storm == StormStyle.Spear) return $"{hit(SpearImpact)} damage · {ThunderOrbCount(rank)} {(ThunderOrbCount(rank) == 1 ? "orb" : "orbs")} at {hit(ThunderOrbPower(storm))} damage each impact";
            if (storm == StormStyle.Venom) return $"{hit(SerpentImpact)} damage · poison handoff";
            int TechniqueHit(int percent) => hit(rank >= 3 ? percent + 3 : percent);
            switch (EndStars[branch, node - 18])
            {
                case Ability.Strike: return $"{hit(100)} damage";
                case Ability.Summon: return $"Level {GroveSummonLevel(rank)} companion · {summonDamage} damage per cast";
                case Ability.Control: return $"{TechniqueHit(16)} damage · crowd control";
                case Ability.Field:
                    var technique = KeystoneTechniques[branch, node - 18];
                    return technique == Technique.Geyser ? GeyserHeadline(branch, TechniqueHit(GeyserImpactPower(branch, rank)), rank)
                        : $"{TechniqueHit(35)} damage per wave";
                default: return "Support spell";
            }
        }

        internal static AtlasTextSection[] PreviewKeystone(int branch, int node, int rank, int level)
        {
            int damage = PreviewKeystoneDamagePower(branch, node, level, rank);
            return DescribeKeystone(branch, node, rank, (damage, damage), level,
                liveDirectHit: IsCelestialDominion(branch, node) ? (int amount) => Scale(amount, DamagePercent(rank)) : null);
        }

        internal AtlasTextSection[] CurrentKeystoneSections(int branch, int node, int rank, Stats player)
        {
            var power = EffectiveKeystoneDamage(branch, node, player, rank);
            int baseDamage = KeystoneDamageForRecharge(branch, node, player.Level, 0);
            int LiveHit(int percent) => KeystoneDamageWithMastery(IsCelestialDominion(branch, node) ? percent : Pct(baseDamage, percent),
                branch, node, rank, player, periodic: false, tickMastery: UsesThunderOrbMastery(branch, node, percent));
            int LiveTick(int percent) => KeystoneHitDamage(Pct(baseDamage, percent), branch, node, rank, player, periodic: true);
            int? summonHit = EndStars[branch, node - 18] == Ability.Summon
                ? CurrentSummonCastDamage(branch, node, rank, player) : (int?)null;
            int? geyserHit = KeystoneTechniques[branch, node - 18] == Technique.Geyser
                ? KeystoneHitDamage(TechniqueDamage(baseDamage, GeyserImpactPower(branch, rank), rank),
                    branch, node, rank, player, periodic: false) : (int?)null;
            int? serpentTick = KeystoneStormStyle(branch, node) == StormStyle.Venom
                ? KeystoneHitDamage(VenomTick(baseDamage, rank, player.Level), branch, node, rank, player,
                    periodic: true, damageType: GameData.DamageType.Poison) : (int?)null;
            (int Rooted, int Immune)? brambleVenom = null;
            if (KeystoneControlStyle(branch, node) == ControlStyle.Bramble)
            {
                int venom = BrambleVenomDamage(baseDamage, rank, player.Level);
                int VenomHit(int amount) => KeystoneHitDamage(amount, branch, node, rank, player, periodic: false, grantDirectMastery: false, damageType: GameData.DamageType.Poison);
                brambleVenom = (VenomHit(venom), VenomHit(Pct(venom, 35)));
            }
            int? phoenixBurn = KeystoneImpactStyle(branch, node) == ImpactStyle.Phoenix
                ? KeystoneHitDamage(PhoenixBurnBase(player.Level), branch, node, rank, player, periodic: true) : (int?)null;
            return DescribeKeystone(branch, node, rank, power, player.Level,
                KeystoneWoundStyle(branch, node) == WoundStyle.Blight ? BlightDamage(rank, player) : default, summonHit, geyserHit,
                IsLivingFortress(branch, node) ? CurrentFortressTick(player, rank) : (int?)null,
                IsTotalEclipse(branch, node) ? CurrentEclipseCounterCap(player, rank) : (int?)null, LiveHit, LiveTick, serpentTick, brambleVenom, phoenixBurn);
        }

        private static AtlasTextSection[] DescribeKeystone(int branch, int node, int rank, (int Direct, int Periodic) power, int level,
            (int Opening, int First, int Second, int Third, int Rupture) blight = default, int? summonHit = null, int? geyserHit = null,
            int? fortressTick = null, int? eclipseCap = null, Func<int, int> liveDirectHit = null, Func<int, int> livePeriodicHit = null,
            int? serpentTick = null, (int Rooted, int Immune)? brambleVenom = null, int? phoenixBurn = null)
        {
            int damage = power.Direct;
            int index = node - 18;
            var role = EndStars[branch, index];
            var technique = KeystoneTechniques[branch, index];
            bool dedicatedDefense = IsAncientShell(branch, node) || IsLivingFortress(branch, node) || IsMountainHeart(branch, node) || IsAncientTotem(branch, node) || IsSeedRescue(branch, node);
            bool dedicatedGeyser = technique == Technique.Geyser;
            var impact = KeystoneImpactStyle(branch, node);
            var storm = KeystoneStormStyle(branch, node);
            var manaSupport = ManaSupportStyle(branch, node);
            var companion = KeystoneCompanionStyle(branch, node);
            var healing = KeystoneHealingStyle(branch, node);
            var wound = KeystoneWoundStyle(branch, node);
            var control = KeystoneControlStyle(branch, node);
            var fire = KeystoneFireStyle(branch, node);
            bool escape = IsVeil(branch, node) || IsTotalEclipse(branch, node);
            bool starlight = IsStarlightArrow(branch, node);
            bool dedicatedUtility = starlight || escape || fire != FireStyle.None || control != ControlStyle.None || wound != WoundStyle.None || healing != HealingStyle.None || companion != CompanionStyle.None || manaSupport != ManaSupport.None || dedicatedDefense || dedicatedGeyser || impact != ImpactStyle.None || storm != StormStyle.None;
            if (IsDarkHorizon(branch, node))
                liveDirectHit ??= percent => Pct(damage, percent) + PreviewEclipseFlatDamage(branch, node, rank);
            string core = impact != ImpactStyle.None ? DescribeImpact(impact, rank, damage, liveDirectHit, phoenixBurn)
                : storm != StormStyle.None && storm != StormStyle.Sprite ? DescribeStorm(storm, power, rank, level, liveDirectHit, livePeriodicHit, serpentTick)
                : escape ? DescribeEscape(branch, node, rank, eclipseCap ?? EclipseCounterCap(rank))
                : starlight ? DescribeStarlight(rank, liveDirectHit?.Invoke(StarlightPower) ?? Pct(damage, StarlightPower))
                : fire != FireStyle.None ? DescribeFire(fire, rank, power, liveDirectHit, livePeriodicHit)
                : control != ControlStyle.None ? DescribeControl(control, damage, rank, liveDirectHit, brambleVenom)
                : wound != WoundStyle.None ? DescribeWound(wound, power, rank, blight, liveDirectHit, livePeriodicHit)
                : healing != HealingStyle.None ? DescribeHealing(healing, rank)
                : companion != CompanionStyle.None ? DescribeCompanion(companion, damage, rank)
                : dedicatedDefense ? DescribeDedicatedDefense(branch, node, rank, fortressTick ?? PreviewFortressTick(level, rank))
                : manaSupport != ManaSupport.None ? DescribeManaSupport(manaSupport, rank,
                    manaSupport == ManaSupport.Lucid ? liveDirectHit?.Invoke(LucidEchoPower(rank)) ?? Pct(damage, LucidEchoPower(rank)) : 0)
                : dedicatedGeyser ? DescribeGeyser(branch, damage, rank, geyserHit)
                : role == Ability.Summon ? DescribeSummon(node == 18, summonHit
                    ?? PreviewSummonSpellDamage(node == 18, rank), rank)
                : role == Ability.Field ? DescribeTechnique(technique, damage, rank)
                : AbilityCore(role, damage, rank) + " " + DescribeTechnique(technique, damage, rank);
            var sections = new List<AtlasTextSection> { new AtlasTextSection("Spell effects", AtlasTextSection.Sentences(core)) };
            if (!IsPaladin(GameData.PlayerStats) && IsDruidAscensionPrimary(branch, node))
            {
                sections.Add(new AtlasTextSection("Ascension signature",
                    AtlasTextSection.Sentences(DruidAscensionCore(branch, rank, power.Direct))));
                sections.Add(DruidAscensionMilestones(branch, rank));
            }
            if (GrandAtlas.IsKeystone(node) && (GameData.PlayerStats == null || WorldrootGameplay.IsDruid(GameData.PlayerStats)))
                sections.Add(new AtlasTextSection("Ascension resource", AscensionResourceDescription(branch, node)));
            var perks = new List<string>();
            int masteryParts = KeystoneDirectMasteryParts(branch, node, rank);
            if (masteryParts > 1)
                perks.Add($"Flat direct-damage mastery is split evenly across {masteryParts} hits or waves per enemy.");
            if (FireKeystoneDamageMultiplier(branch, node) > 1f)
            {
                perks.Add("+100% fire keystone damage.");
                perks.Add(IgnitionDescription);
            }
            float constellationMultiplier = ConstellationDamageMultiplier(branch);
            if (constellationMultiplier > 1f && OffensiveTier(KeystoneTierStyle(branch, node)))
                perks.Add($"+{(constellationMultiplier - 1f) * 100f:0.#}% constellation spell damage.");
            if (IsTotalEclipse(branch, node) || IsDarkHorizon(branch, node))
                perks.Add($"+{EclipseDamagePerFusionRank} flat damage per fusion rank before damage multipliers.");
            var timing = new List<string>();
            if (role == Ability.Summon)
                perks.Add("Benefits from Beastlord bonuses and uses the normal companion slot.");
            else if (rank > 0)
            {
                if (OffensiveTier(KeystoneTierStyle(branch, node)) && companion != CompanionStyle.Alpha)
                    perks.Add($"+{DamagePercent(rank)}% damage.");
                if (healing != HealingStyle.None || IsAncientTotem(branch, node) || role == Ability.Recovery)
                    perks.Add($"+{FusionLedger.HealingPercent(rank)}% healing.");
                if (control == ControlStyle.None && wound == WoundStyle.None && healing == HealingStyle.None && !dedicatedDefense && companion == CompanionStyle.None && manaSupport == ManaSupport.None && !escape && role != Ability.Strike && role != Ability.Field)
                    perks.Add($"+{FusionLedger.PowerPercent(rank)}% to eligible support effects.");
                if (!dedicatedUtility) perks.Add("Casting grants a short self-ward.");
                if (!dedicatedUtility && rank >= 2 && GrantsEcho(role)) perks.Add("Offensive casts with an enemy selected refund 10% of mana spent.");
            }
            sections.Add(KeystoneMilestones(branch, node, rank));
            if (!OffensiveTier(KeystoneTierStyle(branch, node)) && BuffModifierSection() is AtlasTextSection buffs)
                sections.Add(buffs);
            if (role != Ability.Summon && rank >= 4) timing.Add("−20% individual recharge.");
            if (role != Ability.Summon && rank >= 6 && !IsRebirthRescue(branch, node))
            {
                if ((control == ControlStyle.None && wound == WoundStyle.None && healing == HealingStyle.None)
                    || KeystoneBaseCastTime(branch, node) > 0)
                    timing.Add($"−{RankCastPerk(rank)}% cast time.");
                if (RankRecoveryPerk(rank) > 0) timing.Add($"−{RankRecoveryPerk(rank)}% shared recovery.");
            }
            if (role != Ability.Summon && !dedicatedUtility && BuffDurationBonus(rank) > 0)
                timing.Add($"Keystone wards last {BuffDurationBonus(rank)}s longer.");
            sections.Add(new AtlasTextSection("Rank bonuses", perks.ToArray()));
            sections.Add(new AtlasTextSection("Timing", timing.ToArray()));
            return sections.ToArray();
        }

        internal bool CastAbility(int branch, int node)
        {
            if (IsRebirthRescue(branch, node))
            {
                Status = $"Rebirth triggers automatically below {RebirthThreshold}% health.";
                return false;
            }
            var player = GameData.PlayerStats;
            if (!OwnAbility(branch, node) || player == null || !player.Myself.Alive || GameData.PlayerControl == null) return false;
            if (pendingKeystoneCast.HasValue || !CanCastKeystone(player))
            { Status = "Wait until you can cast again."; return false; }
            string key = AbilityKey(branch, node);
            float now = Time.time;
            if (now < nextAbility || (abilityCooldown.TryGetValue(key, out float ready) && now < ready))
            { Status = "Ability is cooling down."; return false; }

            var selected = AsCharacter(GameData.PlayerControl.CurrentTarget);
            if (!TryGetKeystoneTargets(player, branch, node, selected, out var hostile, out var ally, out var pet)) return false;
            int rank = AbilityRank(branch, node);
            int mana = EffectiveKeystoneMana(branch, node, rank, player.Level, player);
            if (player.CurrentMana < mana) { Status = $"Requires {mana} mana."; return false; }
            float seconds = EffectiveKeystoneCastTime(branch, node, rank, player);
            bool convergenceCombo = IsStarlightArrow(branch, node) && HasStarlightConvergence(player.Myself, hostile);
            if (seconds > 0f)
            {
                pendingKeystoneCast = new KeystoneCast(player, branch, node, rank, mana, selected, seconds, convergenceCombo);
                PlayKeystoneAccent(KeystoneTechniques[branch, node - 18], player.transform.position, charge: true);
                Status = "Casting " + GrandAtlas.Name(branch, node) + ".";
                return true;
            }
            ReleaseKeystone(player, branch, node, rank, mana, hostile, ally, pet, convergenceCombo);
            return true;
        }

        private string damageSpellName;
        private float? castDirectMasteryPower;

        private void ReleaseKeystone(Stats player, int branch, int node, int rank, int manaCost, Character hostile, Character ally,
            Character pet, bool convergenceCombo = false)
        {
            var previousOrigin = keystoneRankSource;
            var previousName = damageSpellName;
            var previousMasteryPower = castDirectMasteryPower;
            var previousResonance = resonanceCast;
            damageSpellName = GrandAtlas.Name(branch, node);
            keystoneRankSource = (branch, node, rank);
            resonanceCast = BeginKeystoneResonance(player, AbilityKey(branch, node), damageSpellName);
            castDirectMasteryPower = IsCelestialDominion(branch, node) || KeystoneStormStyle(branch, node) is StormStyle.Sweep or StormStyle.Spear
                || KeystoneDirectMasteryParts(branch, node, rank) > 1
                ? MasteryPower(AbilityKey(branch, node)) : (float?)null;
            try
            {
                if (!IsRebirthRescue(branch, node)) ReportSpellCast(damageSpellName);
                ReleaseKeystoneCore(player, branch, node, rank, manaCost, hostile, ally, pet, convergenceCombo);
                if (IsDruidAscensionPrimary(branch, node) && !IsRebirthRescue(branch, node))
                    ReleaseDruidAscension(player, branch, rank, hostile, ally,
                        SelectedCompanion(player.Myself, hostile), KeystoneDamageForRecharge(branch, node, player.Level, 0));
                else if (node == 19)
                    GenerateAscensionResource(player, branch);
                ApplyKeystoneCastRank(player, branch, node, rank, ally, hostile, pet);
                if (MasteryOnKeystoneCast(branch, node)) AddMasteryExperience(player.Myself, AbilityKey(branch, node));
                if (!IsRebirthRescue(branch, node)) BossBoons.KeystoneUsed(AbilityKey(branch, node), manaCost);
            }
            finally
            {
                damageSpellName = previousName;
                keystoneRankSource = previousOrigin;
                castDirectMasteryPower = previousMasteryPower;
                resonanceCast = previousResonance;
            }
        }

        private void ReleaseKeystoneCore(Stats player, int branch, int node, int rank, int manaCost, Character hostile, Character ally,
            Character pet, bool convergenceCombo)
        {
#if PALADIN_FIXTURE
            int fixtureManaBefore = player.CurrentMana;
#endif
            player.CurrentMana -= manaCost;
#if PALADIN_FIXTURE
            ObserveKeystoneManaSpend?.Invoke(branch, node, player, fixtureManaBefore, player.CurrentMana);
#endif
            float now = Time.time;
            var role = EndStars[branch, node - 18];
            var technique = KeystoneTechniques[branch, node - 18];
            int damage = KeystoneDamageForRecharge(branch, node, player.Level, 0);
            var power = (Direct: damage, Periodic: damage);
            var damageType = KeystoneElement(branch, node);
            if (!IsRebirthRescue(branch, node))
                nextAbility = now + WorldrootGameplay.KeystoneSharedRecovery(player, role == Ability.Summon ? 0 : RankRecoveryPerk(rank),
                    UtilityKeystoneTiming(player, branch, node));
            abilityCooldown[AbilityKey(branch, node)] = now + EffectiveKeystoneRecharge(branch, node, rank);
            var impact = KeystoneImpactStyle(branch, node);
            var storm = KeystoneStormStyle(branch, node);
            bool activeStorm = storm != StormStyle.None && storm != StormStyle.Sprite;
            var manaSupport = ManaSupportStyle(branch, node);
            var companion = KeystoneCompanionStyle(branch, node);
            var healing = KeystoneHealingStyle(branch, node);
            var wound = KeystoneWoundStyle(branch, node);
            var control = KeystoneControlStyle(branch, node);
            var fire = KeystoneFireStyle(branch, node);
            bool escape = IsVeil(branch, node) || IsTotalEclipse(branch, node);
            if (IsStarlightArrow(branch, node) || escape || fire != FireStyle.None || control != ControlStyle.None || wound != WoundStyle.None || healing != HealingStyle.None || companion != CompanionStyle.None || manaSupport != ManaSupport.None || impact != ImpactStyle.None || activeStorm || technique == Technique.Geyser || IsLivingFortress(branch, node) || IsMountainHeart(branch, node) || IsAncientTotem(branch, node) || IsSeedRescue(branch, node))
            {
                string controlStatus = null;
                if (impact != ImpactStyle.None) ReleaseImpact(player, impact, hostile, rank, damage, damageType, manaCost);
                else if (IsStarlightArrow(branch, node)) ReleaseStarlight(player, hostile, rank, damage, convergenceCombo);
                else if (IsVeil(branch, node)) ReleaseVeil(ally, rank);
                else if (IsTotalEclipse(branch, node)) OpenEclipse(player, ally, rank);
                else if (fire != FireStyle.None) ReleaseFire(player, fire, hostile, rank, damage);
                else if (control != ControlStyle.None) controlStatus = ReleaseControl(player, control, hostile, rank, damage);
                else if (wound != WoundStyle.None) ReleaseWound(player, wound, hostile, ally, rank, power);
                else if (healing != HealingStyle.None) ReleaseKeystoneHealing(player, healing, ally, rank);
                else if (manaSupport != ManaSupport.None) ReleaseManaSupport(player, manaSupport, ally, rank);
                else if (companion != CompanionStyle.None) ReleaseCompanion(player, companion, pet, hostile, rank, damage);
                else if (activeStorm) ReleaseStorm(player, storm, hostile, rank, power);
                else if (technique == Technique.Geyser) EruptGeyser(player, branch, rank, manaCost, hostile, damage);
                else if (IsLivingFortress(branch, node)) PlaceLivingFortress(player, ally, rank);
                else if (IsMountainHeart(branch, node)) CoverWithMountain(player, rank);
                else if (IsAncientTotem(branch, node)) CastAncientTotem(player, ally, rank);
                else PlantRescueSeed(player, ally, rank);
                var focusTarget = IsMountainHeart(branch, node) ? player.Myself
                    : companion != CompanionStyle.None ? pet
                    : healing != HealingStyle.None || wound == WoundStyle.Pact || IsAncientTotem(branch, node)
                        || IsSeedRescue(branch, node) || IsLivingFortress(branch, node) || manaSupport != ManaSupport.None || escape
                        ? ally : hostile ?? ally;
                AnimateKeystone(branch, node, player.Myself, focusTarget);
                PlayKeystoneAudio(branch, node);
                Status = controlStatus ?? GrandAtlas.Name(branch, node) + " activated.";
                return;
            }
            switch (role)
            {
                case Ability.Summon: CallGroveSummon(player, node == 18, rank); break;
                case Ability.Ward:
                    bool ancientShell = IsAncientShell(branch, node);
                    int shellRank = ancientShell ? rank : -1;
                    Ward(ally, AncientWardAmount(ally.MyStats, rank),
                        10f + BuffDurationBonus(rank), shellRank);
                    if (ancientShell) FortifyRank(ally, 0, AncientShellArmorDuration(rank), AncientShellCastingArmor());
                    if (rank >= 2)
                    {
                        var secondAlly = LowestAlly(player.Myself, ally.transform.position, ally);
                        if (secondAlly != null) Ward(secondAlly, Pct(secondAlly.MyStats.CurrentMaxHP, 4), 6f + BuffDurationBonus(rank));
                    }
                    break;
                case Ability.Strike: Hit(player.Myself, hostile, damage, canOpen: true, type: damageType); break;
                case Ability.Shelter:
                    Ward(player.Myself, Scale(Pct(player.CurrentMaxHP, ShelterWardPercent), FusionLedger.PowerPercent(rank)), 8f + BuffDurationBonus(rank));
                    var guarded = LowestAlly(player.Myself, player.transform.position, player.Myself);
                    if (guarded != null) Ward(guarded, Scale(Pct(guarded.MyStats.CurrentMaxHP, rank >= 2 ? 7 : 5), FusionLedger.PowerPercent(rank)), 8f + BuffDurationBonus(rank));
                    break;
                case Ability.Recovery:
                    var recipient = LowestAlly(player.Myself, ally.transform.position, null) ?? ally;
                    HealAndWard(recipient, rank, RecoveryHealPercent, showBloom: true);
                    break;
                case Ability.Control: Ward(player.Myself, Pct(player.CurrentMaxHP, 5), 6f + BuffDurationBonus(rank)); break;
            }
            if (role != Ability.Summon) ApplyTechnique(technique, branch, node, player, ally, hostile, pet, damage, rank, damageType);
            var focus = role == Ability.Companion ? pet : RequiresEnemy(role) ? hostile : ally;
            AnimateKeystone(branch, node, player.Myself, focus ?? player.Myself);
            PlayKeystoneAudio(branch, node);
            if (role == Ability.Summon)
            {
                Status = GrandAtlas.Name(branch, node) + " summoned.";
                return;
            }
            if (rank >= 1) Ward(player.Myself, Pct(player.CurrentMaxHP, 4), 6f + BuffDurationBonus(rank));
            if (rank >= 2 && hostile != null && GrantsEcho(role)) RestoreMana(player, Pct(manaCost, 10));
            Status = GrandAtlas.Name(branch, node) + " activated.";
        }

        private static float AbilityRecharge(int branch, int node) => KeystonePacedRecharge(branch, node,
            (branch, node) is (9, 18) or (13, 18) ? 40f : KeystonePotencyRechargeProfile(branch, node) - 15f);

        // The original recharge bands define damage tuning independently of the current cooldown.
        private static float KeystonePotencyRechargeProfile(int branch, int node)
        {
            if (IsRebirthRescue(branch, node)) return 120f;
            if (KeystoneCompanionStyle(branch, node) == CompanionStyle.Alpha) return 45f;
            if (KeystoneWoundStyle(branch, node) == WoundStyle.Pact || KeystoneFireStyle(branch, node) == FireStyle.Crown) return 45f;
            if ((node == 19 && (branch == 1 || branch == 3 || branch == 15)) || (branch == 7 && node == 18)) return 45f;
            return 60f;
        }

        private float EffectiveKeystoneRecharge(int branch, int node, int rank)
        {
            bool summon = EndStars[branch, node - 18] == Ability.Summon;
            float reduction = (!summon && rank >= 4 ? 20f : 0f) + worldroot.CurrentAtlas.Passive(AtlasStat.Recovery) * .5f
                + UtilityKeystoneTiming(GameData.PlayerStats, branch, node);
            float time = AbilityRecharge(branch, node);
            return WorldrootGameplay.ApplyTimingCurve(time, time * (1f - reduction / 100f), AtlasStat.Recovery, GameData.PlayerStats);
        }

        internal void Tick()
        {
            if (Time.unscaledTime >= nextMasteryFlush)
            {
                nextMasteryFlush = Time.unscaledTime + 5f;
                FlushMastery();
            }
            RefreshKeystoneStuns();
            UpdateHotbarHold();
            RefreshHotbarHover();
            UpdateNativeCastBar();
            TrimBlightDebuffs();
            TrimUnconfirmedBlightDeaths();
            TrimArmorCracks();
            var player = GameData.PlayerStats;
            if (player != null && WorldrootGameplay.IsDruid(player)) ResetDruidAscensionResources(player);
            TrimBramblePoison(player);
            bool summonsInTransit = UpdateSummonZoneTravel(player);
            if (!summonsInTransit) UpdateBonusSummon(player);
            RefreshDruidEffects(player);
            RefreshWardBubbles(player);
            UpdateWardHud(player);
            MaintainKeystoneRoots();
            UpdateKeystoneCast(player);
            UpdatePaladinCast(player);
            UpdateReaver(player);
            UpdateReaverBlight();
            UpdateDruidRot();
            UpdateStanceMastery(player);
            if (GetLedger(player) == null || !player.Myself.Alive) return;
            TrainPassiveItemStatuses(player);
            ObserveRebirthHealth(player);
            UpdateCharacterReset(player);
            ResumePendingSkillRebirth(player);
            ResumePendingStatScroll(player);
            ResumePendingSpellExperienceScroll(player);
            if (!summonsInTransit)
            {
                UpdateGroveSummons(player);
                UpdatePetGear(player);
                RefreshSummonMastery(player);
            }
            RefreshSpellbookMastery();
            PlayMasteryChime();
            int count = pendingEvents.Count;
            for (int i = 0; i < count; i++) ApplySpellTier(player, pendingEvents.Dequeue());
            for (int i = timed.Count - 1; i >= 0; i--)
            {
                var action = timed[i];
                if (action.At > Time.time) continue;
                timed.RemoveAt(i);
                if (action.Player != player || action.Scene != player.gameObject.scene.handle) continue;
                damageSpellName = action.SpellName;
                keystoneRankSource = action.KeystoneRankSource;
                castDirectMasteryPower = action.DirectMasteryPower;
                resonanceCast = action.Resonance;
                try { action.Apply(); }
                finally { damageSpellName = null; keystoneRankSource = null; castDirectMasteryPower = null; resonanceCast = null; }
            }
            if (barriers.Count != 0)
                foreach (var target in barriers.Where(pair => pair.Key == null || pair.Value.Expires <= Time.time).Select(pair => pair.Key).ToArray())
                    ExpireWard(target);
            if (exposures.Count != 0)
                foreach (var target in exposures.Where(pair => pair.Key == null || pair.Value.Expires <= Time.time).Select(pair => pair.Key).ToArray())
                    exposures.Remove(target);
        }

        private static int Pct(int amount, int percent) => amount <= 0 ? 0 : Math.Max(1, Mathf.RoundToInt(amount * percent / 100f));
        internal static int ScaleCombined(float amount, float percent)
        {
            int whole = (int)amount;
            return whole + Mathf.RoundToInt(amount - whole + amount * (percent / 100f));
        }

        private static int Scale(int amount, float percent) => amount + Mathf.RoundToInt(amount * percent / 100f);

        private void Schedule(Stats player, float seconds, Action action, (int Branch, int Node, int Rank)? origin = null) =>
            timed.Add(new TimedAction { Player = player, Scene = player.gameObject.scene.handle, At = Time.time + seconds, Apply = action,
                SpellName = damageSpellName, KeystoneRankSource = origin ?? keystoneRankSource,
                DirectMasteryPower = !origin.HasValue && keystoneRankSource.HasValue ? castDirectMasteryPower : null,
                Resonance = !origin.HasValue && !applyingKeystoneTier ? resonanceCast : null });

        private bool Ward(Character ally, int amount, float seconds, int shellRank = -1, bool scaleBuff = true,
            string defenseKey = null, string spellName = null)
        {
            if (ally == null || ally.MyStats == null || amount <= 0 || !ally.Alive) return false;
            if (scaleBuff)
            {
                (amount, seconds) = WardValues(amount, seconds);
                defenseKey ??= ActiveDefensiveKeystoneKey();
                amount += DefensiveMasteryShield(defenseKey);
            }
            float expiry = Time.time + seconds;
            if (barriers.TryGetValue(ally, out var current))
            {
                if (current.Expires <= Time.time) ExpireWard(ally);
                else
                {
                    if (current.Amount >= amount) return false;
                    expiry = Math.Max(expiry, current.Expires);
                }
            }
            if (packBond.Pet == ally) packBond = default;
            if (sentinelCover.Pet == ally) sentinelCover = default;
            string name = spellName ?? CombatSpellName(defenseKey);
            barriers[ally] = (amount, expiry, shellRank, defenseKey, name, amount, expiry - Time.time);
            ReportSpellResult(name, $"wards {ally.MyStats.MyName} for {amount} HP ({expiry - Time.time:0.##}s).");
            EnsureWardBubble(ally);
            if (defenseKey == AbilityKey(6, 19))
                KeystoneVisuals.AncientShellCast(ally.transform);
            KeystoneVisuals.Ring(ally.transform.position, .9f, new Color(.86f, .73f, .31f));
            return true;
        }

        private void HealAndWard(Character ally, int rank, int percent, bool showBloom = false)
        {
            if (ally == null || ally.MyStats == null) return;
            int heal = Pct(ally.MyStats.CurrentMaxHP, percent);
            if (rank >= 3 && ally.MyStats.CurrentHP < ally.MyStats.CurrentMaxHP / 2) heal += Pct(ally.MyStats.CurrentMaxHP, 2);
            if (Heal(ally, heal) && showBloom) KeystoneVisuals.RecipientBloom(ally.transform);
            if (rank >= 1 || percent >= 9) Ward(ally, Pct(ally.MyStats.CurrentMaxHP, rank >= 3 ? 5 : 3), 6f + BuffDurationBonus(rank));
        }

        private static bool Heal(Character ally, int amount, bool periodic = false, string masteryKey = null,
            int effectivenessPercent = 100, int cap = int.MaxValue, bool fromDamage = false, string damageHealLabel = "Lifesteal", Action<int> onOverheal = null)
        {
            if (ally == null || !ally.Alive || ally.MyStats == null || amount <= 0) return false;
            if (onOverheal == null && ally.MyStats.CurrentHP >= ally.MyStats.CurrentMaxHP)
            {
                if (!fromDamage) active?.StoreNatureMemory(ally, amount);
                return false;
            }
            int before = ally.MyStats.CurrentHP;
            var origin = active?.keystoneRankSource;
            if (masteryKey == null && origin.HasValue)
                masteryKey = AbilityKey(origin.Value.Branch, origin.Value.Node);
            // Rebirth's rescue budget is scaled once before it is divided into pulses.
            bool rescuePulse = masteryKey == RebirthRescueKey;
            if (masteryKey != null && active != null && !fromDamage && !rescuePulse)
            {
                int rank = origin.HasValue && masteryKey == AbilityKey(origin.Value.Branch, origin.Value.Node)
                    ? origin.Value.Rank : active.Rank(masteryKey);
                var (bondRun, bondBanked) = masteryKey == PackBondMasteryKey ? active.PackBondHealingMastery() : (0, 0f);
                float power = masteryKey == PackBondMasteryKey ? bondRun + bondBanked : active.MasteryPower(masteryKey);
                amount = masteryKey == SpiritReturnMasteryKey
                    ? active.SpiritReturnHealValue(amount, rank, GameData.PlayerStats)
                    : masteryKey == TotemMasteryKey ? active.TotemHealValue(amount, GameData.PlayerStats)
                    : SpellHealingValue(amount, power, rank, GameData.PlayerStats, periodic);
            }
            if (effectivenessPercent != 100) amount = (int)((long)amount * effectivenessPercent / 100);
            if (!fromDamage && active != null) amount = Scale(amount, active.AscensionFormHealingPercent());
            var caster = GameData.PlayerStats?.Myself;
            float critical = amount > 0 && origin.HasValue && !fromDamage && !rescuePulse
                ? HealingCriticals.Roll(caster, nativeHealingAscension: !periodic) : 1f;
            if (critical > 1f) amount = Mathf.RoundToInt(amount * critical);
            if (!fromDamage) amount = SpellForms.Healed(masteryKey ?? healFormKey, ally, HolyHealingReceived(ally.MyStats, amount));
            amount = Math.Min(amount, cap);
            if (amount <= 0) return false;
            int missing = Math.Max(0, ally.MyStats.CurrentMaxHP - before);
            if (missing > 0) ally.MyStats.HealMe(amount);
            if (onOverheal == null && !fromDamage && amount > missing) active?.StoreNatureMemory(ally, amount - missing);
            if (onOverheal != null && amount > missing) onOverheal(amount - missing);
            if (ally.MyStats.CurrentHP <= before) return false;
            int restored = ally.MyStats.CurrentHP - before;
            active?.RecordSpellHealing(masteryKey, restored, periodic);
            if (!fromDamage) active?.ConsiderHealingResonance(ally, amount);
            active?.RecordMeter(masteryKey, active.CombatSpellName(masteryKey), restored, true);
            string healKind = critical > 1f ? " [Critical Heal]" : fromDamage ? $" [{damageHealLabel}]" : periodic ? " [Heal Tick]" : "";
            ReportSpellResult(active?.CombatSpellName(masteryKey),
                $"heals {ally.MyStats.MyName} for {restored} HP.{healKind}", critical > 1f ? "yellow" : "lightblue");
            if (masteryKey != null && masteryKey != PackBondMasteryKey)
                AddMasteryExperience(caster, masteryKey);
            KeystoneVisuals.Ring(ally.transform.position, .9f, new Color(.46f, .91f, .55f));
            return true;
        }

        // For heals that keep their own accounts.
        private static string healFormKey;

        private static int RestoreMana(Stats stats, int amount, string spellName = null)
        {
            int before = stats.CurrentMana;
            stats.CurrentMana = Math.Min(stats.GetCurrentMaxMana(), stats.CurrentMana + amount);
            int restored = stats.CurrentMana - before;
            if (restored > 0) ReportSpellResult(spellName ?? active?.CombatSpellName(),
                $"restores {restored} mana to {stats.MyName}.");
            return Math.Max(0, restored);
        }

        private int Hit(Character source, Character target, int amount, bool canOpen = false,
            GameData.DamageType type = GameData.DamageType.Physical, string spellName = null, bool periodic = false,
            bool masteryScaled = true, float companionBonus = 0f, bool pierceArmor = false, bool grantDirectMastery = true,
            bool requireLineOfSight = true, Spell spellSource = null, string damageLabelOverride = null, string formKey = null)
        {
            var owner = source.Master == GameData.PlayerStats?.Myself ? source.Master : null;
            var engagement = owner ?? source;
#if KRAKENGARD_FIXTURE
            ResonanceHitDiagnostic?.Invoke($"Hit input {amount}, visible {Visible(target)}, addedDamage {addedDamage}, open {CanOpenAgainst(target, engagement)}, alive {target.Alive}, faction {target.MyFaction}");
#endif
            if (amount <= 0 || (requireLineOfSight && !Visible(target)) || addedDamage
                || !(canOpen ? CanOpenAgainst(target, engagement) : Engaged(target, engagement))) return 0;
            string mastery = keystoneRankSource.HasValue
                ? AbilityKey(keystoneRankSource.Value.Branch, keystoneRankSource.Value.Node)
                : !applyingKeystoneTier ? CompanionMasteryKey(source) : null;
            // Rank procs built from damage already dealt carry the pet bonus in their input.
            if (masteryScaled && keystoneRankSource.HasValue && GameData.PlayerStats != null)
            {
                var (branch, node, rank) = keystoneRankSource.Value;
                amount = KeystoneDamageWithMastery(amount, branch, node, rank, GameData.PlayerStats, periodic, companionBonus,
                    fromCompanion: owner != null, grantDirectMastery: grantDirectMastery, directMasteryPower: castDirectMasteryPower, damageType: type,
                    tickMastery: IsThunderOrbHit(spellName));
            }
            else if (masteryScaled && owner != null)
            {
                float offense = CompanionOffense(owner.MyStats, source) + AlphaDamageFor(source, physical: type == GameData.DamageType.Physical);
                amount = ScaleOwnedCompanionHit(amount, MasteryPower(mastery),
                    periodic, offense, owner.MyStats);
                if (GroveState(source) is GroveSummon grove)
                    amount = Mathf.RoundToInt(amount * SummonKeystoneDamageMultiplier(grove.Guardian));
            }
            else
            {
                float flat = masteryScaled ? MasteryBonus(MasteryPower(mastery), healing: false, periodic: periodic) : 0;
                amount += Mathf.RoundToInt(flat);
                if (!periodic && keystoneRankSource.HasValue && owner == null && spellName != AncientShellBurstName)
                    amount = Scale(amount, RankCountercastBonus(source.MyStats));
                if (masteryScaled) amount = Scale(amount, RebirthBonuses.DamagePercent(RebirthBonuses.OwnerStats(source)));
            }
#if PALADIN_FIXTURE
            int fixtureNonCriticalDamage = amount;
#endif
            if (pierceArmor && keystoneRankSource is { Branch: 14, Node: 19 } stonebreak)
                amount = StonebreakImpactAgainst(amount, target, stonebreak.Rank);
            // Every keystone can strike critically, the Reaver's included.
            float critical = !pierceArmor && masteryScaled && (keystoneRankSource.HasValue || spellSource != null && DecodeReaver(spellSource.Id, out _)) && source == GameData.PlayerStats?.Myself
                ? RollKeystoneDamageCritical(source, periodic) : 1f;
            if (critical > 1f) amount = Mathf.RoundToInt(amount * critical);
            if (keystoneRankSource?.Branch == 1 || owner != null && GroveState(source)?.Guardian == false
                && type == GameData.DamageType.Elemental)
                amount = Mathf.RoundToInt(amount * ThunderDamageMultiplier(target));
            if (owner != null || engagement == GameData.PlayerStats?.Myself)
                amount = Scale(amount, AscensionFormDamagePercent(type));
            int health = target.MyStats.CurrentHP;
            int ownerDamage = owner == null ? 0 : RollingDamage(owner);
            int petDamage = owner == null ? 0 : RollingDamage(source);
            var previousPierceTarget = stonebreakPierceTarget;
            bool wasPeriodic = periodicKeystoneHit;
            var form = SpellForms.Enter(owner != null ? null : formKey ?? (spellSource != null ? MasteryKey(spellSource) : keystoneRankSource.HasValue ? mastery : null), periodic);
            addedDamage = true;
            periodicKeystoneHit = periodic;
            BossBoons.Critical = critical > 1f;
            try
            {
                if (pierceArmor) stonebreakPierceTarget = target.MyStats;
#if KRAKENGARD_FIXTURE
                int nativeResult = type == GameData.DamageType.Physical
                    ? target.DamageMe(amount, true, default, source, false, false, 0)
                    : target.MagicDamageMe(amount, true, type, source, 0f, amount);
                ResonanceHitDiagnostic?.Invoke($"Native hit {nativeResult}, input {amount}, HP before {health}, after {target.MyStats.CurrentHP}");
#else
                if (type == GameData.DamageType.Physical) target.DamageMe(amount, true, default, source, false, false, 0);
                else target.MagicDamageMe(amount, true, type, source, 0f, amount);
#endif
            }
            finally
            {
                BossBoons.Critical = false;
                stonebreakPierceTarget = previousPierceTarget;
                periodicKeystoneHit = wasPeriodic;
                addedDamage = false;
                SpellForms.Leave(form);
            }
            int dealt = Math.Max(0, health - Math.Max(0, target.MyStats.CurrentHP));
            if (dealt > 0 && !periodic && mercyJudgment.Target == target)
                TriggerHolyMercy(source, target);
            if (keystoneRankSource.HasValue && !applyingKeystoneTier)
                ConsiderKeystoneResonance(resonanceCast, source, target, dealt, type);
            if (spellSource == null)
                RecordKeystoneMeterDamage(source, target, mastery, spellName ?? CombatSpellName(mastery), dealt, type);
            else if (MeterOwned(source))
                RecordMeter(CombatSpellRecordKey(spellSource), spellSource.SpellName, dealt, false, spellSource, type);
#if PALADIN_FIXTURE
            if (keystoneRankSource is { } fixtureOrigin)
                ObserveSchoolComponent?.Invoke(fixtureOrigin.Branch, fixtureOrigin.Node, type, spellName, target, fixtureNonCriticalDamage, dealt);
#endif
            if (dealt > 0 && !periodic && keystoneRankSource.HasValue && masteryScaled)
                SpendLucidEcho(source, target);
            if (masteryScaled && keystoneRankSource.HasValue && engagement == GameData.PlayerStats?.Myself && dealt > 0)
                RecordSpellDamage(mastery, target, dealt, periodic, spellName switch
                {
                    "Endless Blight rupture" => "rupture",
                    HorizonImpactName => "impact",
                    HorizonCollapseName => "collapse",
                    _ => null
                });
            if (owner != null && RollingDamage(owner) == ownerDamage && RollingDamage(source) > petDamage)
                owner.CreditDPS(RollingDamage(source) - petDamage);
            string name = spellName ?? CombatSpellName(mastery);
            if (dealt > 0 && engagement == GameData.PlayerStats?.Myself)
            {
                if (keystoneRankSource is { } origin)
                    PresentKeystoneHit(target, AccentForHit(origin.Branch, KeystoneTechniques[origin.Branch, origin.Node - 18], type),
                        periodic, critical > 1f, WorldrootGameplay.IsDruid(GameData.PlayerStats)
                            ? (KeystoneSpellEffects.Family?)null : KeystoneSpellEffects.DruidFamily(origin.Branch, origin.Node));
                else if (owner != null && GroveState(source) is GroveSummon companion)
                    PresentKeystoneHit(target, AccentForHit(18, companion.Guardian ? Technique.Guardian : Technique.SpiritMage, type), periodic, critical > 1f);
            }
            if (dealt > 0 && !string.IsNullOrEmpty(name))
            {
                if (engagement == GameData.PlayerStats?.Myself) RegisterKeystoneDps(engagement);
                string label = critical > 1f ? (periodic ? " [Critical Tick]" : " [Critical Blast]") : periodic ? " [Tick]" : "";
                string damageLabel = damageLabelOverride ?? (keystoneRankSource is { } hitOrigin
                    ? AtlasSpellSchools.KeystoneDamageLabel(hitOrigin.Branch, hitOrigin.Node, type) : type.ToString());
                ReportSpellResult(name, $"hits {target.MyStats.MyName} for {dealt} {damageLabel.ToLowerInvariant()} damage.{label}", damage: true);
            }
            if (dealt > 0 && mastery != BloodPactKey && spellName != BloodPactBurstName
                && (keystoneRankSource.HasValue || !string.IsNullOrEmpty(spellName)))
                ApplyBloodPactSpellLifesteal(source, target, dealt);
            if (masteryScaled)
            {
                if (dealt > 0)
                {
                    if (ActiveDefensiveKeystoneKey() == null)
                        AddMasteryExperience(engagement, mastery);
                    if (mastery != BloodPactKey && keystoneRankSource.HasValue && source == GameData.PlayerStats?.Myself)
                    {
                        if (!periodic && (CanOpenAgainst(target, source) || target.MyStats.CurrentHP <= 0 && IsCombatNpc(target)))
                            SpendBloodPact(source, dealt);
                    }
                }
                ObserveKeystoneRankHit(source, target, dealt);
            }
            return dealt;
        }

        private static bool IsCombatNpc(Character target) => target != null && target.MyNPC != null && target.Master == null
            && !target.MyNPC.SimPlayer && !target.MyNPC.NeverAggro && !target.MyNPC.MiningNode && !target.MyNPC.TreasureChest;

        private static bool Engaged(Character target, Character source) => IsCombatNpc(target) && target.Alive
            && Friendly(target.MyNPC.CurrentAggroTarget, source);

        private static bool CanOpenAgainst(Character target, Character source) => Engaged(target, source)
            || (IsCombatNpc(target) && target.Alive && !target.Invulnerable
                && target.MyFaction != Character.Faction.Villager && target.MyFaction != Character.Faction.GoodGuard
                && target.MyFaction != Character.Faction.GoodHuman && target.MyFaction != Character.Faction.OtherGood && !Friendly(target, source));

        private static bool Near(Character a, Character b, float distance) => a != null && b != null
            && (a.transform.position - b.transform.position).sqrMagnitude <= distance * distance;

        private static bool Visible(Character target) => target != null && GameData.PlayerControl != null
            && GameData.PlayerControl.CheckLOS(target);

        private static Character AsCharacter(object member)
        {
            if (member is Character character) return character;
            if (member is Component component && component != null) return component.GetComponent<Character>();
            return member is GameObject go && go != null ? go.GetComponent<Character>() : null;
        }

        private static IEnumerable<Character> Allies(Character player)
        {
            if (player == null) yield break;
            yield return player;
            foreach (var pet in ActiveCompanions(player)) yield return pet;
            if (player != GameData.PlayerStats?.Myself || GameData.GroupMembers == null) yield break;
            foreach (var member in GameData.GroupMembers)
            {
                var ally = AsCharacter(member?.MyAvatar);
                if (ally == null || !ally.gameObject.activeInHierarchy) continue;
                yield return ally;
                var companion = ActiveCompanion(ally);
                if (companion != null) yield return companion;
            }
            // Other human players in a co-op session: heals and aura effects reach them (and are sent to their game).
            foreach (var friend in CoopRoster.Remote())
                if (friend != null && friend != player && friend.Alive) yield return friend;
        }

        internal static Character ActiveCompanion(Character owner)
        {
            if (owner == null || !owner.Alive) return null;
            var companion = AsCharacter(owner.MyCharmedNPC);
            return companion != null && companion.Alive && companion.MyStats != null
                && companion.gameObject.activeInHierarchy && companion.Master == owner ? companion : null;
        }

        internal static IEnumerable<Character> ActiveCompanions(Character owner)
        {
            var primary = ActiveCompanion(owner);
            if (primary != null) yield return primary;
            var bonus = active?.ActiveBonusSummon(owner);
            if (bonus != null && bonus != primary) yield return bonus;
        }

        internal static bool Friendly(Character target, Character player) => player != null && target != null
            && target.Alive && target.MyStats != null
            && (target == player || target.Master == player || Allies(player).Contains(target));

        private static Character LowestAlly(Character player, Vector3 center, Character skip, float radius = 8f) => Allies(player).Distinct()
            .Where(ally => ally != null && ally != skip && ally.Alive && ally.MyStats != null && (ally.transform.position - center).sqrMagnitude <= radius * radius)
            .OrderBy(ally => ally.MyStats.CurrentHP / (float)Math.Max(1, ally.MyStats.CurrentMaxHP)).FirstOrDefault();

        public void Dispose()
        {
            ClearPendingKeystoneCast();
            EndSummonZoneTravel();
            ClearBonusSummon(dismiss: true);
            if (rebirthScroll != null) UnityEngine.Object.Destroy(rebirthScroll);
            foreach (var scroll in statScrolls)
                if (scroll != null) UnityEngine.Object.Destroy(scroll);
            foreach (var scroll in spellExperienceScrolls)
                if (scroll != null) UnityEngine.Object.Destroy(scroll);
            DisposeNativeFusionScrolls();
            RestoreNativeCastBar();
            CloseSpellHover();
            FlushMastery();
            ClearKeystoneRoots();
            ClearKeystoneStuns();
            ClearAncientTotems();
            ClearMountainCover();
            KeystoneVisuals.Dispose();
            ClearWardBubbles();
            ClearWardHud();
            WardBubble.DisposeShared();
            EquipmentEnchantments.Dispose();
            DisposeKeystoneAssets();
            DisposePaladinIcons();
            DisposeConvictionIcons();
            DisposeAscensionIcons();
            DisposeKeystoneAudio();
            DisposeAutoImpactAudio();
            if (masteryChime != null) UnityEngine.Object.Destroy(masteryChime);
            if (active == this) active = null;
            harmony.UnpatchSelf();
        }
    }
}
