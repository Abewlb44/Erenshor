using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace AscendantRealms
{
    internal static class CompanionSpellSupport
    {
        private sealed class GroupCast
        {
            internal GroupCast Parent;
            internal Spell Spell;
            internal Character Caster;
            internal readonly HashSet<(Stats, Spell)> Heals = new HashSet<(Stats, Spell)>();
            internal readonly HashSet<(Stats, Spell)> Buffs = new HashSet<(Stats, Spell)>();
            internal readonly List<Action> Missing = new List<Action>();
        }

        private static GroupCast current;

        internal static void Install()
        {
            var harmony = new Harmony("com.abewlb44.ascendantrealms.companion-support");
            try
            {
                var hooks = typeof(CompanionSpellSupport);
                harmony.Patch(AccessTools.DeclaredMethod(typeof(SpellVessel), "ResolveSpell", Type.EmptyTypes),
                    prefix: new HarmonyMethod(hooks, nameof(Begin)),
                    transpiler: new HarmonyMethod(hooks, nameof(TrackRecipients)),
                    finalizer: new HarmonyMethod(hooks, nameof(Finish)));
            }
            catch (Exception exception)
            {
                harmony.UnpatchSelf();
                Debug.LogError("[AscendantRealms] Could not extend group spell support to companions. " + exception);
            }
        }

        private static void Begin(Spell ___spell, CastSpell ___SpellSource, out GroupCast __state)
        {
            __state = null;
            var caster = ___SpellSource?.MyChar;
            var player = GameData.PlayerStats?.Myself;
            if (___spell == null || !___spell.GroupEffect || !FusionGameplay.Friendly(caster, player)) return;
            if (___spell.Type != Spell.SpellType.Heal && ___spell.Type != Spell.SpellType.Beneficial
                && ___spell.Type != Spell.SpellType.SongInspiration) return;
            __state = new GroupCast { Parent = current, Spell = ___spell, Caster = caster };
            current = __state;
        }

        private static Exception Finish(GroupCast __state, Exception __exception)
        {
            if (__state == null) return __exception;
            current = __state.Parent;
            if (__exception == null)
                foreach (var apply in __state.Missing) apply();
            return __exception;
        }

        private static bool Tracks(GroupCast cast, Spell effect, Character source) =>
            cast != null && source == cast.Caster && (effect == cast.Spell || effect == cast.Spell.StatusEffectToApply);

        private static IEnumerable<Stats> CompanionsOfRecipient(GroupCast cast, Stats recipient)
        {
            var owner = recipient?.Myself;
            var player = GameData.PlayerStats?.Myself;
            if (!FusionGameplay.Friendly(owner, player)) yield break;
            foreach (var companion in FusionGameplay.ActiveCompanions(owner))
                if ((companion.transform.position - owner.transform.position).sqrMagnitude <= 40f * 40f
                    && (companion.transform.position - cast.Caster.transform.position).sqrMagnitude <= 60f * 60f)
                    yield return companion.MyStats;
        }

        private static int HealRecipient(Stats target, Spell spell, int amount, bool sourceIsPlayer, bool periodic, Character source)
        {
            var cast = current;
            if (Tracks(cast, spell, source) && cast.Heals.Add((target, spell)) && amount > 0)
            {
                foreach (var pet in CompanionsOfRecipient(cast, target))
                    cast.Missing.Add(() =>
                    {
                        if (pet != null && cast.Heals.Add((pet, spell)))
                            pet.HealMe(spell, amount, sourceIsPlayer, periodic, source);
                    });
            }
            return target.HealMe(spell, amount, sourceIsPlayer, periodic, source);
        }

        private static int BuffRecipient(Stats target, Spell spell, bool sourceIsPlayer, float duration, Character source)
        {
            var cast = current;
            if (Tracks(cast, spell, source) && cast.Buffs.Add((target, spell)))
            {
                foreach (var pet in CompanionsOfRecipient(cast, target))
                    cast.Missing.Add(() =>
                    {
                        if (pet != null && cast.Buffs.Add((pet, spell)))
                            pet.AddStatusEffect(spell, sourceIsPlayer, duration, source);
                    });
            }
            return target.AddStatusEffect(spell, sourceIsPlayer, duration, source);
        }

        private static IEnumerable<CodeInstruction> TrackRecipients(IEnumerable<CodeInstruction> instructions)
        {
            var heal = AccessTools.DeclaredMethod(typeof(Stats), nameof(Stats.HealMe),
                new[] { typeof(Spell), typeof(int), typeof(bool), typeof(bool), typeof(Character) });
            var buff = AccessTools.DeclaredMethod(typeof(Stats), nameof(Stats.AddStatusEffect),
                new[] { typeof(Spell), typeof(bool), typeof(float), typeof(Character) });
            var code = instructions.ToList();
            int foundHeals = 0, foundBuffs = 0;
            foreach (var instruction in code)
            {
                if (instruction.Calls(heal))
                {
                    instruction.opcode = OpCodes.Call;
                    instruction.operand = AccessTools.DeclaredMethod(typeof(CompanionSpellSupport), nameof(HealRecipient));
                    foundHeals++;
                }
                else if (instruction.Calls(buff))
                {
                    instruction.opcode = OpCodes.Call;
                    instruction.operand = AccessTools.DeclaredMethod(typeof(CompanionSpellSupport), nameof(BuffRecipient));
                    foundBuffs++;
                }
            }
            if (foundHeals == 0 || foundBuffs == 0)
                throw new InvalidOperationException("The native group spell application sites could not be located.");
            return code;
        }
    }
}
