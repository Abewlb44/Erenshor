using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private readonly Dictionary<string, (Character Target, int Amount, int Tick, string Label)> recentSpellDamage =
            new Dictionary<string, (Character, int, int, string)>(StringComparer.Ordinal);
        private readonly Dictionary<string, (int Amount, int Tick)> recentSpellHealing =
            new Dictionary<string, (int, int)>(StringComparer.Ordinal);

        private static Character DamagePreviewTarget(Stats caster)
        {
            var target = GameData.PlayerControl?.CurrentTarget;
            return caster?.Myself != null && target != null && target.Alive && target.MyStats != null
                && IsCombatNpc(target) && !Friendly(target, caster.Myself) ? target : null;
        }

        private static int PreviewResistance(Stats stats, GameData.DamageType element)
        {
            switch (element)
            {
                case GameData.DamageType.Elemental: return stats.GetCurrentER();
                case GameData.DamageType.Void: return stats.GetCurrentVR();
                case GameData.DamageType.Poison: return stats.GetCurrentPR();
                default: return stats.GetCurrentMR();
            }
        }

        private static float NativeDirectPenetration(Spell spell, Stats caster, bool itemProc = false)
        {
            if ((!itemProc && spell.Type != Spell.SpellType.Damage) || caster == null)
                return spell.ResistModifier + RebirthBonuses.SpellPenetration(caster);
            float charisma = Mathf.RoundToInt(caster.GetCurrentCha() * 5 * (caster.ChaScaleMod / 100f)) / 100f;
            float modifier = spell.ResistModifier + charisma;
            int ascension = caster.Myself?.MySkills?.GetAscensionRank("5805602") ?? 0;
            return modifier + modifier * ascension * .1f + RebirthBonuses.SpellPenetration(caster);
        }

        private static bool CanCritNativeBlast(Spell spell, Stats caster)
        {
            if (spell.Type != Spell.SpellType.Damage || caster == null) return false;
            if (RebirthBonuses.SpellCriticalChance(caster) > 0f) return true;
            if (caster.GetCurrentInt() * caster.IntScaleMod <= 0) return false;
            var proficiency = GameData.SkillDatabase?.GetSkillByID(ArcaneProficiencySkillId);
            return proficiency != null && caster.Myself?.MySkills?.KnownSkills?.Contains(proficiency) == true;
        }

        private static readonly Func<Character, float, int, GameData.DamageType, float> NativeResistanceCheck =
            AccessTools.MethodDelegate<Func<Character, float, int, GameData.DamageType, float>>(
                AccessTools.DeclaredMethod(typeof(Character), "CheckResistAmount"));

        private static int PreviewMagicHit(int amount, Character target, GameData.DamageType element, float penetration, int baseDamageCap,
            int? attackerLevel = null)
        {
            if (target == null) return amount;
            if (target.Invulnerable) return 0;
            var stats = target.MyStats;
            float resistance = attackerLevel.HasValue ? NativeResistanceCheck(target, penetration, attackerLevel.Value, element)
                : (PreviewResistance(stats, element) - penetration) * .01f;
            if (resistance >= 1f) return 0;
            float stance = stats.CombatStance?.DamageTakenMod ?? 1f;
            amount = Mathf.RoundToInt(amount * DungeonTwists.Taken(target));
            int afterResistance = Mathf.RoundToInt((amount - amount * resistance) * stance);
            return Mathf.Max(0, Mathf.RoundToInt(Mathf.Min(afterResistance, baseDamageCap) * stats.AmplifyDmg));
        }

        private static int PreviewKeystoneDamage(int amount, Character target, GameData.DamageType element)
        {
            if (target == null) return amount;
            if (target.Invulnerable) return 0;
            return element == GameData.DamageType.Physical ? AfterNativeSpellShield(amount, target)
                : PreviewMagicHit(amount, target, element, 0f, int.MaxValue);
        }

        private static int AfterNativeSpellShield(int amount, Character target) =>
            Mathf.Max(0, Mathf.RoundToInt(amount * DungeonTwists.Taken(target) * target.MyStats.AmplifyDmg) - target.MyStats.SpellShield);

        private int PreviewExposure(Character target, Stats caster, int amount)
        {
            if (target == null || !Engaged(target, caster.Myself) || !exposures.TryGetValue(target, out var exposure)
                || exposure.Expires <= Time.time) return 0;
            return Math.Min(1 + caster.Level / 2, Pct(amount, exposure.Percent));
        }

        private static string PreviewNativeTick(Spell effect, int snapshot, Character target, Func<float, int> scale)
        {
            if (target == null) return scale(snapshot).ToString();
            if (target.Invulnerable) return "0";
            // Vanilla rolls the tick's resistance before adding mastery and then applies target amplification.
            float postResist = 1f - PreviewResistance(target.MyStats, effect.MyDamageType) * .01f;
            float low = Mathf.Clamp01(postResist * .5f);
            float high = target.MyNPC?.SimPlayer == false ? 1f : Mathf.Clamp01(postResist * 1.25f);
            int Forecast(float roll) => snapshot * roll > 0f ? AfterNativeSpellShield(scale(snapshot * roll), target) : 0;
            int first = Forecast(low), last = Forecast(high);
            return first == last ? first.ToString() : $"{first}–{last}";
        }

        private void RecordSpellDamage(string key, Character target, int amount, bool periodic, string label = null)
        {
            if (key == null || amount < 0) return;
            ObserveComboDamage(key, target, amount);
            ObserveRotationDamage(key, target, amount);
            recentSpellDamage.TryGetValue(key, out var previous);
            if (previous.Target != target) previous = (target, -1, -1, null);
            if (periodic) previous.Tick = amount;
            else
            {
                previous.Amount = amount;
                previous.Label = label;
            }
            recentSpellDamage[key] = previous;
        }

        private void RecordSpellHealing(string key, int amount, bool periodic)
        {
            if (key == null || amount <= 0) return;
            if (!recentSpellHealing.TryGetValue(key, out var previous)) previous = (-1, -1);
            if (periodic) previous.Tick = amount;
            else previous.Amount = amount;
            recentSpellHealing[key] = previous;
        }

        private static void RecordNativeSpellHit(Character __instance, Character __3, int __result)
        {
            var game = active;
            var frame = game?.resolver;
            if (frame == null || !frame.IsPlayerCast || frame.Caster != __3 || game.addedDamage
                || game.periodicHitDepth != 0 || !IsDamageSpell(frame.Spell)) return;
            game.RecordSpellDamage(CombatSpellRecordKey(frame.Spell), __instance, __result, false);
        }

        internal static void RecordNativeSpellTick(StatusEffect effect, Character source, Stats recipient, int amount, bool healing)
        {
            var game = active;
            if (game == null || !MeterOwned(source) || effect?.Effect == null || effect.Effect.WornEffect) return;
            var spell = game.ledger == null ? effect.Effect : game.OriginOf(effect, game.ledger) ?? effect.Effect;
            string key = MasteryKey(spell);
            if (healing || IsCombatNpc(recipient.Myself) && !Friendly(recipient.Myself, source))
                game.RecordMeter(key, spell.SpellName, amount, healing, spell);
            if (source != GameData.PlayerStats?.Myself) return;
            if (healing) game.RecordSpellHealing(key, amount, true);
            else game.RecordSpellDamage(key, recipient.Myself, amount, true);
        }

        private string LastSpellResult(Spell spell)
        {
            string key = MasteryKey(spell);
            if (key == null) return "";
            var values = new List<string>(4);
            if (recentSpellDamage.TryGetValue(key, out var damage))
            {
                if (damage.Amount >= 0) values.Add(damage.Amount == 0 ? "resisted" : $"{damage.Amount} {damage.Label ?? "hit"}");
                if (damage.Tick >= 0) values.Add($"{damage.Tick} tick");
                if (values.Count > 0 && damage.Target != null && damage.Target.MyStats != null)
                    values.Add($"vs {damage.Target.MyStats.MyName}");
            }
            if (recentSpellHealing.TryGetValue(key, out var healing))
            {
                if (healing.Amount >= 0) values.Add($"{healing.Amount} healed");
                if (healing.Tick >= 0) values.Add($"{healing.Tick} HoT");
            }
            return values.Count == 0 ? "" : "Last result · " + string.Join(" · ", values);
        }
    }
}
