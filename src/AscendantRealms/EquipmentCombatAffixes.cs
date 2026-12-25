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
    internal sealed partial class FusionGameplay
    {
        private bool weaponHit;
        private Stats siphoningOwner;
        private float siphoningRemainder;
        private readonly Dictionary<Stats, (float End, float Percent)> gearSlows =
            new Dictionary<Stats, (float End, float Percent)>();
        private readonly ConditionalWeakTable<StatusEffect, Spell> resistedStuns =
            new ConditionalWeakTable<StatusEffect, Spell>();
        private StunAttempt stunAttempt;

        private void InstallGearCombatHooks()
        {
            InstallAutoAttackFeedback();
            DungeonLoot.PatchLooks(harmony);
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Inventory), "UpdateInvStats"),
                prefix: new HarmonyMethod(AccessTools.DeclaredMethod(typeof(EquipmentEnchantments), nameof(EquipmentEnchantments.Invalidate))));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(PlayerCombat), "HandleDamageResult"),
                prefix: PatchMethod(nameof(EnterWeaponHit)), finalizer: PatchMethod(nameof(LeaveWeaponHit)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(WandBolt), "DeliverDamage"),
                transpiler: PatchMethod(nameof(ApplyProjectileSustain)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Character), nameof(Character.DamageMe)),
                prefix: PatchMethod(nameof(BoostWeaponCritical)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Stats), "CalcMeleeDamage"), postfix: PatchMethod(nameof(EaseMeleeSwing)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Stats), "CalcBowDamage"), postfix: PatchMethod(nameof(EaseBowShot)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(ItemInfoWindow), "CalcDPSMelee"), postfix: PatchMethod(nameof(EaseMeleeTooltip)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(ItemInfoWindow), "CalcDPSBow"), postfix: PatchMethod(nameof(EaseBowTooltip)));
            // After the easing: flat weapon damage counts in full.
            foreach (string method in new[] { "CalcMeleeDamage", "CalcBowDamage" })
                harmony.Patch(AccessTools.DeclaredMethod(typeof(Stats), method), postfix: PatchMethod(nameof(AddFlatWeaponDamage)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(NPC), nameof(NPC.ManageAggro), new[] { typeof(int), typeof(Character) }), prefix: PatchMethod(nameof(RaiseThreat)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(NPC), "UpdateNav"),
                transpiler: PatchMethod(nameof(ApplyCombatMovementSpeed)));
            foreach (var method in AccessTools.GetDeclaredMethods(typeof(CastSpell)).Where(method =>
                (method.Name == "StartSpell" || method.Name == "StartSpellNoAnim") &&
                method.GetParameters().FirstOrDefault()?.ParameterType == typeof(Spell)))
                harmony.Patch(method, transpiler: PatchMethod(nameof(ApplyEnchantRange)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Hotkeys), "DoHotkeyTask"),
                transpiler: PatchMethod(nameof(ApplyEnchantRange)));
            foreach (var method in AccessTools.GetDeclaredMethods(typeof(Stats)).Where(method =>
                (method.Name == "AddStatusEffect" || method.Name == "AddStatusEffectNoChecks") &&
                method.GetParameters().FirstOrDefault()?.ParameterType == typeof(Spell)))
                harmony.Patch(method, prefix: PatchMethod(nameof(EnterStunAttempt)), finalizer: PatchMethod(nameof(LeaveStunAttempt)),
                    transpiler: PatchMethod(nameof(ApplyEnchantStunResistance)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Stats), "CountStatusEffects"),
                postfix: PatchMethod(nameof(AddEnchantCombatStats)), transpiler: PatchMethod(nameof(ReadEffectiveStuns)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Stats), "CountStatusEffects"),
                transpiler: PatchMethod(nameof(ReplaceHasteClamp)));
        }

        private static void AddFlatWeaponDamage(Stats __instance, ref int __result)
        {
            if (__result > 0) __result += Mathf.RoundToInt(
                EquipmentEnchantments.Bonus(__instance, EquipmentEnchantments.Kind.Striking));
        }

        private static void AddEnchantCombatStats(Stats __instance, ref int ___seAtkMod) =>
            ___seAtkMod += Mathf.RoundToInt(EquipmentEnchantments.Bonus(__instance, EquipmentEnchantments.Kind.Assault));

        internal static float EffectiveHaste(float total) => total <= 45f ? total : AtlasPassives.Taper(total, 45f, 30f);

        private static readonly AccessTools.FieldRef<Stats, float> NativeHaste =
            AccessTools.FieldRefAccess<Stats, float>("seWeapHaste");

        private static bool ApplyPlayerHasteCurve(Stats stats)
        {
            if (!HeroicCombatCaps.UsesCurves(stats.Myself))
            {
                // Group members use the vanilla haste clamp; Silver Vigil's attack haste is added before it.
                NativeHaste(stats) += AuraStatFor(stats, AuraStat.AttackHaste);
                return false;
            }
            ref float haste = ref NativeHaste(stats);
            float progress = RebirthBonuses.Progress(stats);
            haste = RebirthBonuses.Haste(haste + EquipmentEnchantments.RawBonus(stats, EquipmentEnchantments.Kind.Quickstrike)
                + EquipmentEnchantments.RawBonus(stats, EquipmentEnchantments.Kind.Haste)
                + HeroicCombatCaps.Haste(stats) + 2f * progress + AuraStatFor(stats, AuraStat.AttackHaste), progress);
            return true;
        }

        private static IEnumerable<CodeInstruction> ReplaceHasteClamp(IEnumerable<CodeInstruction> instructions)
        {
            var code = instructions.ToList();
            var haste = AccessTools.Field(typeof(Stats), "seWeapHaste");
            var capBonus = AccessTools.Field(typeof(Stats), "seHasteCapIncrease");
            int read = Enumerable.Range(1, code.Count - 2).FirstOrDefault(i =>
                code[i].LoadsField(haste) && code[i + 1].LoadsConstant(60));
            int start = read - 1;
            if (start < 0 || !code[read + 3].LoadsField(capBonus) || !code[start + 14].StoresField(haste)
                || !(code[start + 7].operand is Label afterClamp))
                throw new InvalidOperationException("Could not locate the vanilla weapon haste clamp.");
            var entry = new CodeInstruction(OpCodes.Ldarg_0);
            entry.labels.AddRange(code[start].labels);
            code[start].labels.Clear();
            code.InsertRange(start, new[] { entry,
                new CodeInstruction(OpCodes.Call, AccessTools.DeclaredMethod(typeof(FusionGameplay), nameof(ApplyPlayerHasteCurve))),
                new CodeInstruction(OpCodes.Brtrue, afterClamp) });
            return code;
        }

        private static void RaiseThreat(ref int __0, Character __1)
        {
            var player = GameData.PlayerStats;
            if (__0 > 0 && __1 != null && __1 == player?.Myself) __0 = Scale(__0, EquipmentEnchantments.Bonus(player, EquipmentEnchantments.Kind.Defiant));
        }

        private static void EnterWeaponHit(Stats ___myStats, out bool __state)
        {
            var game = active;
            __state = game?.weaponHit ?? false;
            if (game != null) game.weaponHit = FusionTestSession.IsActive(___myStats);
        }

        private static void LeaveWeaponHit(bool __state)
        {
            if (active != null) active.weaponHit = __state;
        }

        private static void BoostWeaponCritical(Character __instance, ref int __0, Character __3, bool __5)
        {
            var game = active;
            var player = GameData.PlayerStats;
            if (__0 <= 0 || !__5 || game == null || game.resolver != null || game.addedDamage || player == null ||
                __3 == null || __instance == null || Friendly(__instance, __3)) return;
            if (__3 == player.Myself)
            {
                if (game.weaponHit) __0 = Scale(__0, RebirthBonuses.WeaponCriticalDamageBonus(player) + AuraStatFor(player, AuraStat.CritDamage));
                return;
            }
            // Group members' critical hits get Banner of Conviction's critical damage.
            float banner = AuraStatFor(__3.MyStats, AuraStat.CritDamage);
            if (banner > 0f) __0 = Scale(__0, banner);
        }

        private static IEnumerable<CodeInstruction> ApplyProjectileSustain(IEnumerable<CodeInstruction> instructions)
        {
            var physical = AccessTools.DeclaredMethod(typeof(Character), nameof(Character.DamageMe));
            var magic = AccessTools.DeclaredMethod(typeof(Character), nameof(Character.MagicDamageMe));
            var arrow = AccessTools.DeclaredMethod(typeof(FusionGameplay), nameof(DealArrowDamage));
            var wand = AccessTools.DeclaredMethod(typeof(FusionGameplay), nameof(DealWandDamage));
            foreach (var instruction in instructions)
            {
                if (instruction.Calls(physical))
                {
                    instruction.opcode = OpCodes.Call;
                    instruction.operand = arrow;
                }
                else if (instruction.Calls(magic))
                {
                    instruction.opcode = OpCodes.Call;
                    instruction.operand = wand;
                }
                yield return instruction;
            }
        }

        private static int DealArrowDamage(Character target, int amount, bool fromPlayer, GameData.DamageType element,
            Character source, bool animate, bool critical, int bonus)
        {
            var player = GameData.PlayerStats;
            if (fromPlayer && source == player?.Myself && FusionTestSession.IsActive(player) && amount > 0)
            {
                amount = ScaleCombined(amount, WorldrootGameplay.PhysicalDamagePercent(player));
                if (critical && active?.weaponHit != true)
                    amount = Scale(amount, RebirthBonuses.WeaponCriticalDamageBonus(player) + AuraStatFor(player, AuraStat.CritDamage));
            }
            int before = target.MyStats.CurrentHP;
            int result = target.DamageMe(amount, fromPlayer, element, source, animate, critical, bonus);
            PresentAutoProjectile(target, source, before, critical);
            ApplyRangedWeaponSustain(target, source, before, result);
            return result;
        }

        private static int DealWandDamage(Character target, int amount, bool fromPlayer, GameData.DamageType element,
            Character source, float resistMod, int baseDamage)
        {
            if (fromPlayer && amount > 0 && source != null && source == GameData.PlayerStats?.Myself)
                amount = Scale(amount, EquipmentEnchantments.Bonus(GameData.PlayerStats, EquipmentEnchantments.Kind.Focused));
            // Wand bolts never crit in the base game; inside Banner of Conviction they can, for +50% plus the Banner's crit damage.
            float banner = amount > 0 && source != null && !Friendly(target, source) ? AuraStatFor(source.MyStats, AuraStat.CritChance) : 0f;
            bool critical = banner > 0f && UnityEngine.Random.value * 100f < banner;
            if (critical) amount = Scale(amount, 50f + AuraStatFor(source.MyStats, AuraStat.CritDamage));
            int before = target.MyStats.CurrentHP;
            int result = target.MagicDamageMe(amount, fromPlayer, element, source, resistMod, baseDamage);
            if (critical && result > 0 && source == GameData.PlayerStats?.Myself) UpdateSocialLog.LogAdd("Your wand scores a critical hit!", "yellow");
            PresentAutoProjectile(target, source, before);
            ApplyRangedWeaponSustain(target, source, before, result);
            return result;
        }

        private static void ApplyRangedWeaponSustain(Character target, Character source, int before, int result)
        {
            var game = active;
            var player = GameData.PlayerStats;
            if (game == null || result <= 0 || source != player?.Myself || Friendly(target, source)
                || !CanTriggerWeaponEnchants(player, target)) return;
            game.TriggerWeaponSustain(player, before - Math.Max(0, target.MyStats.CurrentHP));
            game.TriggerHolyEnchant(player, target, before - Math.Max(0, target.MyStats.CurrentHP));
        }

        private static bool CanTriggerWeaponEnchants(Stats player, Character enemy) =>
            FusionTestSession.IsActive(player) && player.Myself.Alive && enemy.MyNPC != null
            && !enemy.MyNPC.MiningNode && !enemy.MyNPC.TreasureChest;

        private void TriggerWeaponEnchants(Stats player, Character enemy, int damage)
        {
            if (!CanTriggerWeaponEnchants(player, enemy)) return;
            TriggerWeaponSustain(player, damage);
            TriggerHolyEnchant(player, enemy, damage);
            int health = Mathf.RoundToInt(RebirthBonuses.HealthOnHit(EquipmentEnchantments.RawBonus(player, EquipmentEnchantments.Kind.Restoring),
                RebirthBonuses.Progress(player)));
            if (RebirthBonuses.Progress(player) <= 0f)
                health = Mathf.RoundToInt(EquipmentEnchantments.Bonus(player, EquipmentEnchantments.Kind.Restoring));
            if (health > 0 && player.CurrentHP < player.CurrentMaxHP) player.HealMe(health);

            if (!enemy.Alive || enemy.BossXp >= 1f || enemy.MyStats.Rooted) return;
            float slow = EquipmentEnchantments.Bonus(player, EquipmentEnchantments.Kind.Hamstring);
            if (slow > 0f) ApplyShortSlow(enemy, slow, 3f);
        }

        // Holy enchantment: a share of each landed weapon hit strikes again as holy (magic) damage.
        private void TriggerHolyEnchant(Stats player, Character enemy, int damage)
        {
            if (damage <= 0 || enemy == null || !enemy.Alive || addedDamage) return;
            float holy = EquipmentEnchantments.Bonus(player, EquipmentEnchantments.Kind.Holy);
            int amount = Mathf.RoundToInt(damage * holy / 100f);
            if (amount <= 0) return;
            KeystoneVisuals.HolyShock(enemy.transform);
            Hit(player.Myself, enemy, amount, type: GameData.DamageType.Magic, masteryScaled: false, grantDirectMastery: false,
                requireLineOfSight: false, damageLabelOverride: "Holy");
        }

        private void TriggerWeaponSustain(Stats player, int damage)
        {
            if (damage <= 0) return;
            float progress = RebirthBonuses.Progress(player);
            float mana = progress > 0f ? RebirthBonuses.ManaOnHit(EquipmentEnchantments.RawBonus(player, EquipmentEnchantments.Kind.Siphoning), progress)
                : EquipmentEnchantments.Bonus(player, EquipmentEnchantments.Kind.Siphoning);
            if (siphoningOwner != player || mana <= 0f || player.CurrentMana >= player.GetCurrentMaxMana())
            {
                siphoningOwner = player;
                siphoningRemainder = 0f;
            }
            if (mana > 0f && player.CurrentMana < player.GetCurrentMaxMana())
            {
                float due = mana + siphoningRemainder;
                int restored = Mathf.FloorToInt(due);
                siphoningRemainder = due - restored;
                RestoreMana(player, restored);
            }
            float lifeSteal = progress > 0f ? RebirthBonuses.LifeSteal(EquipmentEnchantments.RawBonus(player, EquipmentEnchantments.Kind.Vampiric), progress)
                : EquipmentEnchantments.Bonus(player, EquipmentEnchantments.Kind.Vampiric);
            int stolen = Mathf.RoundToInt(damage * lifeSteal / 100f);
            if (stolen > 0 && player.CurrentHP < player.CurrentMaxHP) player.HealMe(stolen);
        }

        private static IEnumerable<CodeInstruction> ApplyCombatMovementSpeed(IEnumerable<CodeInstruction> instructions)
        {
            var speed = AccessTools.Field(typeof(Stats), "actualRunSpeed");
            var scale = AccessTools.DeclaredMethod(typeof(FusionGameplay), nameof(ScaleCombatMovementSpeed));
            foreach (var instruction in instructions)
            {
                if (!instruction.LoadsField(speed)) { yield return instruction; continue; }

                var duplicate = new CodeInstruction(OpCodes.Dup);
                duplicate.MoveLabelsFrom(instruction).MoveBlocksFrom(instruction);
                yield return duplicate;
                yield return instruction;
                yield return new CodeInstruction(OpCodes.Call, scale);
            }
        }

        private static float ScaleCombatMovementSpeed(Stats target, float speed)
        {
            var game = active;
            if (game == null || target == null) return speed;
            if (game.gearSlows.TryGetValue(target, out var slow) && slow.End > Time.time)
                speed *= 1f - slow.Percent / 100f;
            if (game.HasBoon(target.Myself, Boon.Veil))
                speed *= 1f + game.veilSpeed / 100f;
            return speed;
        }

        private static IEnumerable<CodeInstruction> ApplyEnchantRange(IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            var range = AccessTools.Field(typeof(Spell), nameof(Spell.SpellRange));
            bool hotkey = original.DeclaringType == typeof(Hotkeys);
            var adjust = AccessTools.DeclaredMethod(typeof(FusionGameplay),
                hotkey ? nameof(EnchantHotkeyRange) : nameof(EnchantCastRange));
            foreach (var instruction in instructions)
            {
                yield return instruction;
                if (!instruction.LoadsField(range)) continue;
                if (!hotkey) yield return new CodeInstruction(OpCodes.Ldarg_0);
                yield return new CodeInstruction(OpCodes.Call, adjust);
            }
        }

        private static float EnchantCastRange(float range, CastSpell caster) => EnchantRange(range, caster?.MyChar?.MyStats);
        private static float EnchantHotkeyRange(float range) => EnchantRange(range, GameData.PlayerStats);
        private static float EnchantRange(float range, Stats player) => range <= 0f ? range :
            range * (1f + (EquipmentEnchantments.Bonus(player, EquipmentEnchantments.Kind.Farcast)
                + RebirthBonuses.RangePercent(player)) / 100f);

        private readonly struct StunAttempt
        {
            internal readonly Stats Target;
            internal readonly Spell Spell;
            internal readonly bool Resisted;
            internal StunAttempt(Stats target, Spell spell, bool resisted)
            { Target = target; Spell = spell; Resisted = resisted; }
        }

        private static void EnterStunAttempt(Stats __instance, Spell __0, out StunAttempt __state)
        {
            var game = active;
            __state = game?.stunAttempt ?? default;
            if (game == null || __0 == null || !__0.StunTarget || !FusionTestSession.IsActive(__instance)) return;
            if (__state.Target == __instance && __state.Spell == __0) return;
            float chance = EquipmentEnchantments.Bonus(__instance, EquipmentEnchantments.Kind.Steadfast);
            game.stunAttempt = new StunAttempt(__instance, __0, chance > 0f && UnityEngine.Random.value * 100f < chance);
        }

        private static void LeaveStunAttempt(StunAttempt __state)
        {
            if (active != null) active.stunAttempt = __state;
        }

        private static bool ResistCurrentStun(bool nativeImmune, Stats target, Spell spell)
        {
            var attempt = active?.stunAttempt ?? default;
            return nativeImmune || (attempt.Resisted && attempt.Target == target && attempt.Spell == spell);
        }

        private static void RecordStunEffect(StatusEffect status, Spell spell, Stats target)
        {
            status.Effect = spell;
            if (active == null || !FusionTestSession.IsActive(target)) return;
            active.resistedStuns.Remove(status);
            if (spell != null && spell.StunTarget && ResistCurrentStun(false, target, spell))
                active.resistedStuns.Add(status, spell);
        }

        private static bool IsEffectiveStun(StatusEffect status) =>
            status.Effect.StunTarget && (active == null || !active.resistedStuns.TryGetValue(status, out var resisted)
                || resisted != status.Effect);

        private static IEnumerable<CodeInstruction> ApplyEnchantStunResistance(IEnumerable<CodeInstruction> instructions)
        {
            var immune = AccessTools.Field(typeof(Stats), "Unstunnable");
            var effect = AccessTools.Field(typeof(StatusEffect), "Effect");
            var resist = AccessTools.DeclaredMethod(typeof(FusionGameplay), nameof(ResistCurrentStun));
            var record = AccessTools.DeclaredMethod(typeof(FusionGameplay), nameof(RecordStunEffect));
            foreach (var instruction in instructions)
            {
                if (instruction.StoresField(effect))
                {
                    instruction.opcode = OpCodes.Ldarg_0;
                    instruction.operand = null;
                    yield return instruction;
                    yield return new CodeInstruction(OpCodes.Call, record);
                    continue;
                }
                yield return instruction;
                if (!instruction.LoadsField(immune)) continue;
                yield return new CodeInstruction(OpCodes.Ldarg_0);
                yield return new CodeInstruction(OpCodes.Ldarg_1);
                yield return new CodeInstruction(OpCodes.Call, resist);
            }
        }

        private static IEnumerable<CodeInstruction> ReadEffectiveStuns(IEnumerable<CodeInstruction> instructions)
        {
            var code = instructions.ToList();
            var effect = AccessTools.Field(typeof(StatusEffect), "Effect");
            var stun = AccessTools.Field(typeof(Spell), nameof(Spell.StunTarget));
            for (int i = 1; i < code.Count; i++)
            {
                if (!code[i].LoadsField(stun) || !code[i - 1].LoadsField(effect)) continue;
                code[i - 1].opcode = OpCodes.Nop;
                code[i - 1].operand = null;
                code[i].opcode = OpCodes.Call;
                code[i].operand = AccessTools.DeclaredMethod(typeof(FusionGameplay), nameof(IsEffectiveStun));
            }
            return code;
        }
    }
}
