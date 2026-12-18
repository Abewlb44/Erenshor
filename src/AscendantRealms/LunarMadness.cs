using System;
using System.Collections.Generic;
using UnityEngine;

namespace AscendantRealms
{
    // Lunar Madness (the native Paladin taunt) also weakens its target: -1 AC per mastery level
    // and -1 attack roll per 5 mastery levels (rounded up), for 16 seconds.
    internal sealed partial class FusionGameplay
    {
        internal const string LunarMadnessId = "5299099";
        internal const float LunarMadnessSeconds = 16f;
        internal const int LunarMadnessLevelsPerAttack = 5;

        private readonly Dictionary<Stats, (float Ends, int Armor, int Attack)> lunarMadness =
            new Dictionary<Stats, (float Ends, int Armor, int Attack)>();

        internal static bool IsLunarMadness(Spell spell) => spell != null
            && (spell.Id == LunarMadnessId || spell.SpellName == "Lunar Madness" && !DecodePaladin(spell.Id, PaladinSpellPrefix, out _));

        internal static (int Armor, int Attack) LunarMadnessDebuff(int masteryLevel)
        {
            int level = Math.Max(1, masteryLevel);
            return (level, Mathf.CeilToInt(level / (float)LunarMadnessLevelsPerAttack));
        }

        internal static string LunarMadnessMasteryLine(Spell spell, int masteryLevel)
        {
            if (!IsLunarMadness(spell)) return null;
            var (armor, attack) = LunarMadnessDebuff(masteryLevel);
            return $"Lunar Madness debuff · −{armor} armor · −{attack} attack for {LunarMadnessSeconds:0}s";
        }

        // Returns true when the debuff landed, which also earns the spell mastery XP.
        private bool ApplyLunarMadness(ResolveFrame frame)
        {
            var target = frame.Target;
            if (!IsLunarMadness(frame.Spell) || target?.Myself == null || !target.Myself.Alive
                || Friendly(target.Myself, frame.Caster)) return false;
            var (armor, attack) = LunarMadnessDebuff(MasteryLevel(MasteryKey(frame.Spell)));
            lunarMadness[target] = (Time.time + LunarMadnessSeconds, armor, attack);
            MarkEnemyDebuff(target.Myself, EnemyDebuff.LunarMadness, LunarMadnessSeconds, "Lunar Madness", announce: false);
            ReportSpellResult("Lunar Madness", $"lowers {target.MyName}'s armor by {armor} and attack by {attack} for {LunarMadnessSeconds:0}s.");
            target.CalcStats();
            return true;
        }

        // Called after Stats.CalcStats for every character, so the reduction drops off on its own once it expires.
        internal static void ApplyLunarMadnessStats(Stats stats, ref int armor, ref int attackRoll)
        {
            var game = active;
            if (game == null || stats == null || !game.lunarMadness.TryGetValue(stats, out var entry)) return;
            if (entry.Ends <= Time.time || stats.Myself == null || !stats.Myself.Alive)
            {
                game.lunarMadness.Remove(stats);
                return;
            }
            armor = Math.Max(0, armor - entry.Armor);
            attackRoll -= entry.Attack;
        }
    }
}
