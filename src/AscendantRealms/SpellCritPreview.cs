using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEngine;

namespace AscendantRealms
{
    // What a critical strike of each spell does, for the hotbar and spellbook: the same chance and multiplier the hit itself rolls.
    internal sealed partial class FusionGameplay
    {
        // The damage numbers of the keystone text being written, in the order they appear.
        private readonly List<(int Amount, bool Tick)> shownDamage = new List<(int Amount, bool Tick)>();

        // The numbers a Paladin art's text gives as damage; not its radius, duration, target count or shares.
        private static readonly Regex DamageNumber = new Regex(
            @"(?:\b(?:for|deal|deals|dealing|adds|or|and)|,|\bup to(?= \d+ \w+ damage)) (?<n>\d[\d,]*\d|\d)(?![\d.%×]|[ms]\b| (?:HP|AC|enem|allies|nearby|direct|melee|seconds|times|orbs|Souls|to \d))",
            RegexOptions.Compiled);

        internal static float SpellCritChance(Stats player, bool periodic)
        {
            if (player?.Myself?.MySkills == null) return 0f;
            float gear = Mathf.Clamp(RebirthBonuses.SpellCriticalChance(player), 0f, 100f);
            if (periodic) return Mathf.Min(RebirthBonuses.DotCriticalCap, 33 * Mathf.Clamp(player.Myself.MySkills.GetAscensionRank(CriticalDotsAscensionId), 0, 3) + gear);
            float native = Mathf.Clamp01(NativeDirectCriticalThreshold(player) / 2000f);
            return 100f * (1f - (1f - native) * (1f - gear / 100f));
        }

        private static string CritRange(Stats player, int amount, bool periodic)
        {
            if (periodic) return $"{Mathf.RoundToInt(amount * RebirthBonuses.CriticalMultiplier(CriticalTickMultiplier, player))} / tick";
            int low = Mathf.RoundToInt(amount * RebirthBonuses.CriticalMultiplier(1.1f, player)), high = Mathf.RoundToInt(amount * RebirthBonuses.CriticalMultiplier(1.3f, player));
            return low == high ? low.ToString() : $"{low}–{high}";
        }

        private static string ChanceText(Stats player, bool periodic) => $" ({SpellCritChance(player, periodic):0.#}% chance)";

        // One line for up to three different hits and one tick.
        private static string CritLine(Stats player, IEnumerable<(int Amount, bool Tick)> damage)
        {
            if (player == null) return "";
            var all = damage.Where(one => one.Amount > 0).Distinct().ToArray();
            var hits = all.Where(one => !one.Tick).Take(3).Select(one => CritRange(player, one.Amount, false)).ToArray();
            var ticks = all.Where(one => one.Tick).Take(3).ToArray();
            var parts = new List<string>();
            if (hits.Length > 0) parts.Add("Crit: " + string.Join(" / ", hits) + ChanceText(player, false));
            if (ticks.Length > 0) parts.Add((hits.Length > 0 ? "Tick crit: " : "Crit: ")
                + string.Join(" / ", ticks.Select(one => CritRange(player, one.Amount, true).Replace(" / tick", ""))) + " / tick" + ChanceText(player, true));
            return string.Join(" · ", parts);
        }

        // The first line that gives a damage number, and what a critical strike makes of it.
        private static (string Line, string Critical) PaladinCritLine(PaladinArt art, string description, Stats player)
        {
            string found = AtlasTextSection.LinesOf(description ?? "").FirstOrDefault(line => line.IndexOf("damage", StringComparison.OrdinalIgnoreCase) >= 0 && DamageNumber.IsMatch(line));
            return found == null ? ("", "") : (found, CritLine(player, DamageNumber.Matches(found).Cast<Match>()
                .Select(match => (int.Parse(match.Groups["n"].Value.Replace(",", "")), PaladinTicks(art)))));
        }

        // A Reaver art's damage as it would land now: with the Souls held, weapon style, buffs and the selected enemy's resistance.
        internal string ReaverDamageLine(ReaverArt art, Stats player)
        {
            var info = ReaverArts[(int)art];
            if (info.Power <= 0 || player == null) return "";
            var target = DamagePreviewTarget(player);
            int Now(float power, bool periodic) => PreviewKeystoneDamage(Scale(Mathf.Max(1, Mathf.RoundToInt(ReaverDamage(player, art, power, periodic) * ReaverMultiplier(art, target))),
                RebirthBonuses.DamagePercent(player)), target, info.School);
            bool only = art is ReaverArt.WeaveOfRuin or ReaverArt.MutualTorment, also = art is ReaverArt.HexingStrike or ReaverArt.AtrophyBlade;
            var shown = new List<(int Amount, bool Tick)> { (Now(info.Power, only), only) };
            if (also) shown.Add((Now(info.PerStack, true), true));
            return "Damage now: " + string.Join(" · ", shown.Select(one => one.Amount + (one.Tick ? " / tick" : ""))) + (target != null ? " vs target" : "") + "\n" + CritLine(player, shown);
        }
    }
}
