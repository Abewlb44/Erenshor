using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace AscendantRealms
{
    internal sealed class CombatMeter
    {
        internal sealed class Entry
        {
            internal string Name;
            internal Sprite Icon;
            internal GameData.DamageType Element;
            internal long Total;
            internal int Events;
        }

        private readonly Dictionary<string, Entry> damage = new Dictionary<string, Entry>(StringComparer.Ordinal);
        private readonly Dictionary<string, Entry> healing = new Dictionary<string, Entry>(StringComparer.Ordinal);
        private Entry[] damageRows, healingRows;
        private double previousFrame, elapsed;
        private bool previousCombat, hasEvents, resetPending;
        internal long Damage { get; private set; }
        internal long Healing { get; private set; }
        internal bool ResetBetweenFights { get; set; }
        internal double Seconds => hasEvents ? Math.Max(1d, elapsed) : 0d;

        internal void Advance(double now, bool inCombat)
        {
            if (previousCombat && hasEvents) elapsed += Math.Max(0d, now - previousFrame);
            if (previousCombat && !inCombat) resetPending = hasEvents;
            if (!previousCombat && inCombat)
            {
                if (ResetBetweenFights && resetPending) Clear(now);
                resetPending = false;
            }
            previousFrame = now;
            previousCombat = inCombat;
        }

        internal void Record(string key, string name, Sprite icon, GameData.DamageType element, int actual, bool heal,
            double? combatEventTime = null)
        {
            if (actual <= 0 || string.IsNullOrEmpty(key)) return;
            // An opening hit can arrive before the game's combat flag reaches the next frame.
            if (resetPending && ResetBetweenFights && combatEventTime.HasValue) Clear(combatEventTime.Value);
            hasEvents = true;
            var table = heal ? healing : damage;
            if (!table.TryGetValue(key, out var entry))
                table.Add(key, entry = new Entry { Name = name, Icon = icon, Element = element });
            else if (entry.Icon == null && icon != null) entry.Icon = icon;
            entry.Total += actual;
            entry.Events++;
            if (heal) { Healing += actual; healingRows = null; }
            else { Damage += actual; damageRows = null; }
        }

        internal Entry[] Rows(bool heal) => heal ? (healingRows ??= Sort(healing)) : (damageRows ??= Sort(damage));

        private static Entry[] Sort(Dictionary<string, Entry> entries) => entries.Values
            .OrderByDescending(entry => entry.Total).ThenBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase).ToArray();

        internal void Clear(double now)
        {
            damage.Clear();
            healing.Clear();
            damageRows = healingRows = null;
            Damage = Healing = 0;
            elapsed = 0;
            previousFrame = now;
            hasEvents = false;
            resetPending = false;
        }
    }

    internal sealed partial class FusionGameplay
    {
        internal CombatMeter Meter { get; } = new CombatMeter();
        private Stats meterOwner;
        private string meterProfile;
        private (Character Caster, Spell Spell) meterCast;

        internal void UpdateCombatMeter()
        {
            var player = GameData.PlayerStats;
            if (!FusionTestSession.IsActive(player))
            {
                if (GameData.InCharSelect) meterOwner = null;
                Meter.Advance(Time.timeAsDouble, false);
                return;
            }
            if (meterOwner != player)
            {
                meterOwner = player;
                string profile = currentPlayer == player ? currentPath : player.MyName;
                if (!string.Equals(profile, meterProfile, StringComparison.OrdinalIgnoreCase))
                {
                    Meter.Clear(Time.timeAsDouble);
                    meterProfile = profile;
                }
            }
            Meter.Advance(Time.timeAsDouble, GameData.InCombat && !GameData.Zoning);
        }

        private static bool MeterOwned(Character source)
        {
            var player = GameData.PlayerStats;
            return source != null && FusionTestSession.IsActive(player)
                && (source == player.Myself || source.Master == player.Myself && CurrentCompanion(source, player.Myself));
        }

        private Spell MeterSpell(string key)
        {
            if (key == null) return null;
            if (TryKeystoneMasteryKey(key, out int branch, out int node)) return KeystoneSpell(branch, node);
            if (DecodePaladin(key, "paladin_", out var art)) return PaladinSpell(art);
            return SpellConstellations.FromKey(key);
        }

        private void RecordMeter(string key, string label, int amount, bool healing, Spell sourceSpell = null,
            GameData.DamageType element = GameData.DamageType.Physical, Sprite fallbackIcon = null)
        {
            if (amount <= 0 || key == null && string.IsNullOrEmpty(label)) return;
            var spell = sourceSpell ?? MeterSpell(key);
            string name = spell?.SpellName ?? label;
            if (string.IsNullOrEmpty(name)) return;
            double? combatEventTime = !healing || GameData.InCombat ? Time.timeAsDouble : (double?)null;
            Meter.Record(key ?? "source:" + name, name, spell?.SpellIcon ?? fallbackIcon, spell?.MyDamageType ?? element, amount, healing,
                combatEventTime);
        }

        private void RecordNativeMeterDamage(Character source, Character target, int dealt)
        {
            if (addedDamage || periodicHitDepth != 0 || !MeterOwned(source) || !IsCombatNpc(target) || Friendly(target, source)) return;
            if (meterCast.Caster == source && meterCast.Spell != null)
                RecordMeter(CombatSpellRecordKey(meterCast.Spell), meterCast.Spell.SpellName, dealt, false, meterCast.Spell);
            else if (source != GameData.PlayerStats.Myself)
                RecordMeter(CompanionMasteryKey(source), $"{source.MyStats.MyName} attacks", dealt, false);
            else
                RecordMeter(null, "Weapon attacks", dealt, false, fallbackIcon: PaladinPrimary?.ItemIcon);
        }

        private void RecordKeystoneMeterDamage(Character source, Character target, string key, string label, int amount,
            GameData.DamageType element)
        {
            if (!MeterOwned(source) || !IsCombatNpc(target) || Friendly(target, source) || amount <= 0) return;
            if (key == null && label != null)
                foreach (var art in PaladinAvailableArts)
                    if (PaladinArtName(art) == label) { key = PaladinKey(art); break; }
            RecordMeter(key, label ?? "Weapon attacks", amount, false, element: element);
        }

        private static class MeterResolveScope
        {
            internal static void Enter(Spell ___spell, CastSpell ___SpellSource, out (Character Caster, Spell Spell) __state)
            {
                __state = active?.meterCast ?? default;
                var caster = ___SpellSource?.MyChar;
                if (active != null)
                    active.meterCast = MeterOwned(caster) && ___spell != null ? (caster, ___spell) : default;
            }

            internal static void Leave((Character Caster, Spell Spell) __state)
            {
                if (active != null) active.meterCast = __state;
            }
        }

        private static void ObserveScalarSpellHealing(Stats target, int amount)
        {
            int before = target.CurrentHP;
            target.HealMe(amount);
            var game = active;
            var spell = game?.meterCast.Spell;
            if (spell != null && MeterOwned(game.meterCast.Caster))
                game.RecordMeter(MasteryKey(spell), spell.SpellName, target.CurrentHP - before, true, spell);
        }

        private static IEnumerable<CodeInstruction> PatchScalarSpellHeals(IEnumerable<CodeInstruction> instructions)
        {
            var original = AccessTools.DeclaredMethod(typeof(Stats), nameof(Stats.HealMe), new[] { typeof(int) });
            var observe = AccessTools.DeclaredMethod(typeof(FusionGameplay), nameof(ObserveScalarSpellHealing));
            foreach (var instruction in instructions)
            {
                if (instruction.Calls(original))
                {
                    instruction.opcode = OpCodes.Call;
                    instruction.operand = observe;
                }
                yield return instruction;
            }
        }
    }
}
