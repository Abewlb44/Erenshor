using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace AscendantRealms
{
    // Combat stances earn skill mastery while you fight in them. Every 10 mastery levels is a tier that strengthens what the
    // stance is for and eases its drawback; at level 50 it no longer stops natural regeneration. The game's stance assets are
    // shared by everyone, so the player holds a mastered copy of theirs; the two places that compare stances see the shared one.
    internal sealed partial class FusionGameplay
    {
        private readonly Dictionary<(Stance Stance, int Tier), Stance> masteredStances = new Dictionary<(Stance, int), Stance>();
        private readonly Dictionary<Stance, Stance> masteredCopies = new Dictionary<Stance, Stance>();

        internal static bool IsCombatStance(Stance stance) => stance != null && !(Mathf.Approximately(stance.DamageMod, 1f)
            && Mathf.Approximately(stance.DamageTakenMod, 1f) && Mathf.Approximately(stance.SpellDamageMod, 1f)
            && Mathf.Approximately(stance.ProcRateMod, 1f) && Mathf.Approximately(stance.AggroGenMod, 1f)
            && Mathf.Approximately(stance.MaxHPMod, 1f) && !stance.StopRegen);

        internal static bool IsStanceSkill(Skill skill) => skill != null && !string.IsNullOrEmpty(skill.Id) && IsCombatStance(skill.StanceToUse);

        private static Skill StanceSkillOf(Stats player, Stance stance) => stance == null ? null
            : player?.Myself?.MySkills?.KnownSkills?.FirstOrDefault(skill => skill != null && skill.StanceToUse == stance && IsStanceSkill(skill));

        private int StanceTier(Skill skill) => skill == null ? 0 : Math.Min(5, MasteryLevel(PaladinNativeSkillKey(skill)) / 10);

        internal readonly struct StanceBonus
        {
            internal readonly float Damage, SpellDamage, Taken, Proc, Health;
            internal readonly int Aggro;
            internal readonly bool Regenerates;
            internal StanceBonus(float damage, float spell, float taken, float proc, float health, int aggro, bool regenerates)
            {
                (Damage, SpellDamage, Taken, Proc, Health, Aggro, Regenerates) = (damage, spell, taken, proc, health, aggro, regenerates);
            }
        }

        // What each tier adds to a stance, by what the stance does.
        internal static StanceBonus StanceBonusFor(Stance stance, int tier)
        {
            bool offensive = stance.DamageMod > 1.001f || stance.SpellDamageMod > 1.001f;
            bool guarding = stance.DamageTakenMod < .999f || stance.AggroGenMod > 1.001f;
            return new StanceBonus(
                damage: stance.DamageMod > 1.001f ? .03f * tier : 0f,
                spell: stance.SpellDamageMod > 1.001f ? .03f * tier : 0f,
                // A damage-taken penalty shrinks quickly; otherwise damage taken falls a little each tier.
                taken: stance.DamageTakenMod > 1.001f ? Mathf.Min(stance.DamageTakenMod - 1f, .05f * tier) : (offensive || guarding ? .02f * tier : 0f),
                proc: stance.ProcRateMod > 1.001f ? .005f * tier : 0f,
                health: guarding ? .02f * tier : 0f,
                aggro: stance.AggroGenMod > 1.001f ? tier : 0,
                regenerates: tier >= 5 && stance.StopRegen);
        }

        private Stance MasteredStance(Stance stance, int tier)
        {
            if (tier <= 0) return stance;
            if (masteredStances.TryGetValue((stance, tier), out var copy) && copy != null) return copy;
            var bonus = StanceBonusFor(stance, tier);
            copy = UnityEngine.Object.Instantiate(stance);
            copy.hideFlags = HideFlags.HideAndDontSave;
            copy.name = stance.name;
            copy.DamageMod += bonus.Damage;
            copy.SpellDamageMod += bonus.SpellDamage;
            copy.DamageTakenMod = Mathf.Max(.3f, copy.DamageTakenMod - bonus.Taken);
            copy.ProcRateMod += bonus.Proc;
            copy.MaxHPMod += bonus.Health;
            copy.AggroGenMod += bonus.Aggro;
            if (bonus.Regenerates) copy.StopRegen = false;
            masteredStances[(stance, tier)] = copy;
            masteredCopies[copy] = stance;
            return copy;
        }

        // The shared asset behind the player's stance (the player may be holding a mastered copy of it).
        private Stance SharedStance(Stance stance) => stance != null && masteredCopies.TryGetValue(stance, out var shared) ? shared : stance;

        // Toggling a stance compares it with the current one: let the game see the shared asset.
        private static void BeforeChangeStance(Stats __instance)
        {
            if (active != null && __instance != null) __instance.CombatStance = active.SharedStance(__instance.CombatStance);
        }

        // The hotbar lights the active stance by comparing assets: the shared one for that check, then the copy again.
        private static void BeforeHotkeyUpdate(out Stance __state)
        {
            __state = null;
            var player = GameData.PlayerStats;
            if (active == null || player?.CombatStance == null || !active.masteredCopies.ContainsKey(player.CombatStance)) return;
            __state = player.CombatStance;
            player.CombatStance = active.SharedStance(__state);
        }

        private static void AfterHotkeyUpdate(Stance __state)
        {
            var player = GameData.PlayerStats;
            if (__state != null && player != null && active != null && player.CombatStance == active.SharedStance(__state)) player.CombatStance = __state;
        }

        private void InstallStanceMastery()
        {
            var change = AccessTools.DeclaredMethod(typeof(Stats), nameof(Stats.ChangeStance));
            if (change != null) harmony.Patch(change, prefix: PatchMethod(nameof(BeforeChangeStance)));
            var hotkey = AccessTools.DeclaredMethod(typeof(Hotkeys), "Update", Type.EmptyTypes);
            if (hotkey != null) harmony.Patch(hotkey, prefix: PatchMethod(nameof(BeforeHotkeyUpdate)), postfix: PatchMethod(nameof(AfterHotkeyUpdate)));
        }

        // Each frame: the player fights with the mastered copy of their stance (the game reads its modifiers everywhere), and
        // fighting in it trains it at the pace of a spell cast every 6 seconds.
        private void UpdateStanceMastery(Stats player)
        {
            if (player?.Myself == null || player.CombatStance == null) return;
            var shared = SharedStance(player.CombatStance);
            bool live = player.Myself.Alive && FusionTestSession.IsActive(player) && currentMastery != null;
            var skill = live ? StanceSkillOf(player, shared) : null;
            if (skill != null && GameData.InCombat) AddMasteryExperience(player.Myself, PaladinNativeSkillKey(skill));
            var wanted = skill == null ? shared : MasteredStance(shared, StanceTier(skill));
            if (player.CombatStance == wanted) return;
            player.CombatStance = wanted;
            player.CalcStats();
        }
        internal string StanceMasteryText(Skill skill)
        {
            string key = PaladinNativeSkillKey(skill);
            var progress = currentMastery?.Progress(key);
            int level = progress?.Level ?? 0, tier = Math.Min(5, level / 10);
            string xp = progress.HasValue && level < SpellMasteryBook.MaxLevel ? $" · {progress.Value.Progress:N0}/{progress.Value.Next:N0} XP" : "";
            var stance = skill.StanceToUse;
            var lines = new List<string> { $"Level {level}/{SpellMasteryBook.MaxLevel}{xp}", "Earned while you fight in this stance." };
            for (int i = 1; i <= 5; i++)
                lines.Add($"Level {i * 10} · {(tier >= i ? "Unlocked" : "Locked")} · {DescribeStanceTier(stance, i)}");
            return AtlasTextSection.Rich(new[] { new AtlasTextSection("Stance mastery", lines.ToArray()) });
        }

        internal static string DescribeStanceTier(Stance stance, int tier)
        {
            var bonus = StanceBonusFor(stance, tier);
            var parts = new List<string>();
            if (bonus.Damage > 0f) parts.Add($"+{bonus.Damage * 100f:0}% physical damage");
            if (bonus.SpellDamage > 0f) parts.Add($"+{bonus.SpellDamage * 100f:0}% spell damage");
            if (bonus.Taken > 0f) parts.Add($"{bonus.Taken * 100f:0}% less damage taken");
            if (bonus.Proc > 0f) parts.Add($"+{bonus.Proc * 100f:0.#}% proc rate");
            if (bonus.Health > 0f) parts.Add($"+{bonus.Health * 100f:0}% maximum health");
            if (bonus.Aggro > 0) parts.Add($"+{bonus.Aggro}× threat");
            if (bonus.Regenerates) parts.Add("natural regeneration no longer stops");
            return parts.Count == 0 ? "No change." : string.Join(", ", parts) + ".";
        }
    }
}
