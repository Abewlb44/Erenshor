using System;
using HarmonyLib;
using UnityEngine;
using Random = UnityEngine.Random;

namespace AscendantRealms
{
    // What a fixed-power skill (Kick, Shield Bash...) or a weapon strike (Stunning Strike...) hits for, for the hotbar and the skill book.
    internal sealed partial class FusionGameplay
    {
        // The game rolls a quarter to all of such a skill's power times your level, and never a critical strike.
        private const float SkillRollLow = .25f, SkillRollHigh = 1f;

        internal static bool FixedPowerSkill(Skill skill) => skill != null && !skill.ScaleOffWeapon && skill.PercentDmg == 0f && skill.SkillPower > 0
            && !skill.BardSong && !skill.Hum && RebirthableSkill(skill);

        // One normal swing of the main hand, times the skill's power. Area swings and Reckless Strike follow rules of their own.
        private const string RecklessStrikeId = "14354340";
        internal static bool WeaponStrikeSkill(Skill skill) => skill != null && skill.ScaleOffWeapon && skill.PercentDmg == 0f && !skill.AESkill
            && skill.TypeOfSkill == Skill.SkillType.Attack && skill.Id != RecklessStrikeId && !skill.BardSong && !skill.Hum;

        private static readonly Func<Stats, int, int, Stats, int, int> NativeMeleeSwing =
            AccessTools.MethodDelegate<Func<Stats, int, int, Stats, int, int>>(AccessTools.DeclaredMethod(typeof(Stats), "CalcMeleeDamage"));

        internal static string SkillDamageLine(Skill skill, Stats player)
        {
            bool strike = WeaponStrikeSkill(skill);
            if (active == null || player == null || !strike && !FixedPowerSkill(skill)) return "";
            if (strike && !((player.MyInv?.MH?.MyItem?.WeaponDmg ?? 0) > 0)) return "Damage: needs a weapon in your main hand";
            var target = DamagePreviewTarget(player);
            var (low, high) = SkillDamageRange(skill, player, target);
            string Range(int from, int to) => from == to ? from.ToString() : $"{from}–{to}";
            string line = $"Damage: {Range(low, high)}{(target != null ? " vs target" : "")} · ";
            if (!strike) return line + "Cannot crit";
            var (critLow, critHigh) = SkillDamageRange(skill, player, target, critical: true);
            return line + $"Crit: {Range(critLow, critHigh)} ({CriticalChanceSheet.Melee(player):0.#}% chance)";
        }

        // The bonuses in the order the hit itself takes them: AddSkillStrength, ApplyIncomingHit, ScalePaladinNativeSkillDamage, BoostAuraDamage, armor.
        internal static (int Low, int High) SkillDamageRange(Skill skill, Stats player, Character target, bool critical = false)
        {
            if (target != null && target.Invulnerable) return (0, 0);
            var game = active;
            var type = skill.DmgType;
            bool physical = type == GameData.DamageType.Physical, paladin = PaladinPrototypeActive;
            string key = PaladinNativeSkillKey(skill);
            int strength = Mathf.RoundToInt(SkillStrengthBonus(player, skill)), signature = physical ? DungeonLoot.SignatureSkillBonus(player, skill) : 0;
            int flat = (int)MasteryBonus(game.MasteryPower(key), healing: false, periodic: false)
                + (paladin ? Mathf.RoundToInt(PaladinIntelligenceDamage(player, type)) : 0)
                + (skill.TypeOfSkill == Skill.SkillType.Attack ? FlatMeleeBonus(player.Level) : 0);
            int tier = game.MasteryLevel(key) / 10, tierDamage = paladin ? 2 * tier : 0;
            if (paladin && tier >= 3 && target != null && PaladinNativeSkillRole(skill) == PaladinSkillRole.Smite
                && target.MyStats.CurrentHP * 100L <= target.MyStats.CurrentMaxHP * 35L) tierDamage += 8;
            float aura = physical || type == GameData.DamageType.Magic || type == GameData.DamageType.Elemental ? AuraStatFor(player, AuraStat.Damage) : 0f;
            var taken = target != null && physical ? ArmorShare(target.MyStats, player) : (Low: 1f, High: 1f);

            var swing = WeaponStrikeSkill(skill) ? WeaponSwing(player, target?.MyStats ?? player) : (Low: 0, High: 0, Missed: false);

            int Swing(int dealt)
            {
                if (critical) dealt = Mathf.RoundToInt(dealt * 1.5f);
                if (skill.SkillPower > 0) dealt *= skill.SkillPower;
                return player.MyInv.TwoHandPrimary ? Mathf.RoundToInt(dealt * 2f) : dealt;
            }
            int Hit(int hit, float share)
            {
                hit += strength;
                if (signature > 0) hit = Mathf.RoundToInt(hit * (1f + signature / 100f));
                if (critical && physical) hit = Scale(hit, RebirthBonuses.CriticalDamagePercent(player));
                hit = Scale(hit, RebirthBonuses.DamagePercent(player));
                if (game.HasBoon(player.Myself, Boon.Lucid)) hit = Scale(hit, LucidDamageBonus);
                if (target != null) hit = game.DreamBondDamage(player.Myself, target, hit);
                hit += game.PreviewExposure(target, player, hit);
                hit = Scale(hit + flat, tierDamage);
                if (aura > 0f) hit = Mathf.RoundToInt(hit * (1f + aura / 100f));
                return target == null ? hit : AfterNativeSpellShield(Mathf.RoundToInt(hit * share), target);
            }
            if (WeaponStrikeSkill(skill))
            {
                int weakest = Swing(swing.Low), strongest = Swing(swing.High);
                if (swing.Missed && (!critical || strongest == 0))
                {
                    // A swing that misses still lands as the weapon's bare damage.
                    int bare = player.MyInv.MHDmg * Mathf.Max(skill.SkillPower, 1);
                    weakest = strongest == 0 ? bare : Mathf.Min(weakest, bare);
                    strongest = Mathf.Max(strongest, bare);
                }
                return (Hit(weakest, taken.Low), Hit(strongest, taken.High));
            }
            float full = skill.SkillPower * player.Level;
            return (Hit(Mathf.RoundToInt(SkillRollLow * full), taken.Low), Hit(Mathf.RoundToInt(SkillRollHigh * full), taken.High));
        }

        // The weakest and strongest swing that lands; like ArmorShare it asks the game's own calculation.
        private static (int Low, int High, bool Missed) WeaponSwing(Stats player, Stats defender)
        {
            const int Rolls = 240;
            var dice = Random.state;
            try
            {
                Random.InitState(7);
                int low = int.MaxValue, high = 0;
                bool missed = false;
                for (int i = 0; i < Rolls; i++)
                {
                    int dealt = NativeMeleeSwing(player, player.MyInv.MHDmg, defender.Level, defender, 0);
                    missed |= dealt <= 0;
                    if (dealt <= 0) continue;
                    low = Mathf.Min(low, dealt);
                    high = Mathf.Max(high, dealt);
                }
                return high > 0 ? (low, high, missed) : (0, 0, missed);
            }
            finally { Random.state = dice; }
        }

        // The share of a physical hit an enemy's armor lets through. The game rolls it, so its own calculation is asked many times,
        // with the same rolls every time (the number must not flicker) and without touching the rolls of the fight.
        private static (float Low, float High) ArmorShare(Stats defender, Stats attacker)
        {
            const int Whole = 100000, Rolls = 48;
            var dice = Random.state;
            try
            {
                Random.InitState(7);
                int low = int.MaxValue, high = 0;
                for (int i = 0; i < Rolls; i++)
                {
                    int left = defender.MitigatePhysical(Whole, attacker.AttackAbility, attacker);
                    low = Mathf.Min(low, left);
                    high = Mathf.Max(high, left);
                }
                return (low / (float)Whole, high / (float)Whole);
            }
            finally { Random.state = dice; }
        }
    }
}
