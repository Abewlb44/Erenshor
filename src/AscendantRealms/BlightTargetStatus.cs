using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using TMPro;
using UnityEngine;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private readonly Dictionary<Character, (StatusEffect Effect, float Ends)> blightDebuffs
            = new Dictionary<Character, (StatusEffect, float)>();

        private enum EnemyDebuff { Chill, Freeze, Ignition, Venom, Bleed, SerpentVenom, Root, Stun, ArmorCrack, Scorch, Slow, Airborne, BramblePoison, FlameCrown, ThunderMark, DreamPrison, DreamPrisonSlow, PaladinSunder, SpreadingPoison, DreamBond, ConvergenceBind, StarlightPin, BrambleResistance, TangleResistance, ToxicityResistance, MeltingBonesResistance, JudgmentOfDawn, JudgmentOfTheChalice, MercyJudgment, JudgmentOfTheWellspring, LunarMadness, MoonlitOath }
        private readonly Dictionary<(Character Target, EnemyDebuff Kind), (StatusEffect Effect, float Ends)> enemyDebuffs
            = new Dictionary<(Character, EnemyDebuff), (StatusEffect, float)>();
        private readonly Dictionary<EnemyDebuff, Spell> enemyDebuffSpells = new Dictionary<EnemyDebuff, Spell>();
        private static readonly System.Reflection.FieldInfo TargetDebuffTitle = AccessTools.Field(typeof(TargetStatusIcon), "MyName");
        private static TargetStatusIcon hoveredTargetStatus;

        private static void HoverTargetStatus(TargetStatusIcon __instance) => hoveredTargetStatus = __instance;

        private static void ExitTargetStatus(TargetStatusIcon __instance)
        {
            if (hoveredTargetStatus == __instance) hoveredTargetStatus = null;
        }

        private static void ShowBlightDebuff(ShowTargetEffects __instance, StatusEffect[] __0, List<TargetStatusIcon> ___AllIcons)
        {
            var target = GameData.PlayerControl?.CurrentTarget;
            if (target != null && target.MyStats != null && ReferenceEquals(__0, target.MyStats.StatusEffects))
                KeepBlightDebuff(__instance, ___AllIcons);
        }

        private static void KeepBlightDebuff(ShowTargetEffects __instance, List<TargetStatusIcon> ___AllIcons)
        {
            var target = GameData.PlayerControl?.CurrentTarget;
            if (__instance != GameData.NPCEffects || active == null || target == null || !target.Alive || target.MyStats == null) return;
            if (active.blightDebuffs.TryGetValue(target, out var blight))
                ShowEnemyDebuffIcon(___AllIcons, blight);
            foreach (var entry in active.enemyDebuffs)
                if (entry.Key.Target == target)
                    ShowEnemyDebuffIcon(___AllIcons, entry.Value);
            ShowReaverTargetMarkers(___AllIcons, target);
        }

        private static void ShowEnemyDebuffIcon(List<TargetStatusIcon> icons, (StatusEffect Effect, float Ends) marker)
        {
            float remaining = marker.Ends - Time.time;
            if (remaining <= 0f) return;
            var icon = icons.FirstOrDefault(candidate => candidate != null && !candidate.IsEmpty() && candidate.Effect == marker.Effect.Effect)
                ?? icons.FirstOrDefault(candidate => candidate != null && candidate.IsEmpty());
            if (icon == null) return;
            marker.Effect.Duration = remaining;
            if (icon.IsEmpty()) icon.PopulateData(marker.Effect);
            else icon.Duration = remaining;
            if (icon == hoveredTargetStatus && TargetDebuffTitle?.GetValue(icon) is TMP_Text title && !string.IsNullOrEmpty(title.text))
                title.text = $"{marker.Effect.Effect.SpellName} · {Mathf.CeilToInt(remaining)}s";
        }

        private void MarkEnemyDebuff(Character target, EnemyDebuff kind, float seconds, string sourceSpell = null, bool announce = true)
        {
            if (target == null || !target.Alive || seconds <= 0f) return;
            if (!enemyDebuffSpells.TryGetValue(kind, out var spell))
            {
                var (name, branch, node) = kind switch
                {
                    EnemyDebuff.Chill => ("Chilled", 12, 19),
                    EnemyDebuff.Freeze => ("Frozen · Armor reduced", 12, 18),
                    EnemyDebuff.Ignition => ("Ignition", 16, 19),
                    EnemyDebuff.Venom => ("Twin Venom", 17, 18),
                    EnemyDebuff.Bleed => ("Crimson Harvest · Bleeding", 13, 18),
                    EnemyDebuff.SerpentVenom => ("Serpent Crown · Venom", 17, 19),
                    EnemyDebuff.Root => ("Rooted", 3, 19),
                    EnemyDebuff.Stun => ("Stunned", 15, 18),
                    EnemyDebuff.ArmorCrack => ("Armor reduced", 14, 19),
                    EnemyDebuff.Slow => ("Slowed", 1, 18),
                    EnemyDebuff.Airborne => ("Airborne", 14, 19),
                    EnemyDebuff.BramblePoison => ("Bramble Poison", 3, 19),
                    EnemyDebuff.BrambleResistance => ("Poison Resistance Reduced", 3, 19),
                    EnemyDebuff.TangleResistance => ("Tangle · Poison Resistance Reduced", 3, 19),
                    EnemyDebuff.ToxicityResistance => ("Toxicity · Poison Resistance Reduced", 3, 19),
                    EnemyDebuff.MeltingBonesResistance => ("Melting Bones · Poison Resistance Reduced", 3, 19),
                    EnemyDebuff.SpreadingPoison => ("Spreading Poison", 3, 18),
                    EnemyDebuff.FlameCrown => ("Flame Crown", 5, 19),
                    EnemyDebuff.ThunderMark => ("Thunder Mark", 1, 19),
                    EnemyDebuff.DreamPrison => ("Dream Prison", 15, 18),
                    EnemyDebuff.DreamPrisonSlow => ("Dream Prison · Slowed", 15, 18),
                    EnemyDebuff.DreamBond => ("Dream Prison · Bonded", 15, 18),
                    EnemyDebuff.ConvergenceBind => ("Grand Convergence · Bound", 8, 18),
                    EnemyDebuff.StarlightPin => ("Starlight Arrow · Pinned", 8, 19),
                    EnemyDebuff.PaladinSunder => ($"Sundered · takes {SunderStackPercent}% more damage from you per stack, up to {MaxSunderStacks}", 14, 19),
                    EnemyDebuff.JudgmentOfDawn => ("Judgment of Dawn", 5, 18),
                    EnemyDebuff.JudgmentOfTheWellspring => ("Judgment of the Wellspring", 6, 18),
                    EnemyDebuff.JudgmentOfTheChalice => ("Judgment of the Chalice", 6, 18),
                    EnemyDebuff.MercyJudgment => ("Judgment of Mercy", 6, 18),
                    EnemyDebuff.MoonlitOath => ("Moonlit Oath", 8, 19),
                    EnemyDebuff.LunarMadness => ("Lunar Madness · Armor and attack reduced", 8, 19),
                    _ => ("Scorched", 5, 19)
                };
                var iconSource = (kind switch
                    {
                        EnemyDebuff.TangleResistance => GameData.SpellDatabase?.GetSpellByID(TangleId),
                        EnemyDebuff.JudgmentOfDawn => PaladinSpell(PaladinArt.SealOfDawn),
                        EnemyDebuff.JudgmentOfTheWellspring => PaladinSpell(PaladinArt.SealOfTheWellspring),
                        EnemyDebuff.JudgmentOfTheChalice => PaladinSpell(PaladinArt.HallowedChalice),
                        EnemyDebuff.MercyJudgment => PaladinSpell(PaladinArt.MeasuredMercy),
                        EnemyDebuff.MoonlitOath => PaladinSpell(PaladinArt.MoonlitOath),
                        EnemyDebuff.LunarMadness => GameData.SpellDatabase?.GetSpellByID(LunarMadnessId),
                        _ => null
                    })
                    ?? KeystoneSpell(branch, node);
                spell = ScriptableObject.CreateInstance<Spell>();
                spell.hideFlags = HideFlags.HideAndDontSave;
                spell.Id = "atlas_target_debuff_" + kind;
                spell.name = spell.SpellName = name;
                spell.SpellDesc = kind switch
                {
                    EnemyDebuff.FlameCrown => "The caster has armed a follow-up fire flare.",
                    EnemyDebuff.Ignition => "Burning for elemental damage over time.",
                    EnemyDebuff.BrambleResistance => $"Poison resistance reduced by up to {BrambleResistanceLoss} points.",
                    EnemyDebuff.TangleResistance => $"Poison resistance reduced by up to {TangleResistanceLoss} points.",
                    EnemyDebuff.ToxicityResistance => $"Poison resistance reduced by up to {ToxicityResistanceLoss} points.",
                    EnemyDebuff.MeltingBonesResistance => $"Poison resistance reduced by up to {MeltingBonesResistanceLoss} points.",
                    EnemyDebuff.ThunderMark => $"Takes {ThunderVulnerability}% more lightning spell damage.",
                    EnemyDebuff.DreamPrison => "The next spell cast or active combat skill is interrupted and triggers Void damage.",
                    EnemyDebuff.DreamPrisonSlow => $"Attacks {DreamPrisonSlow}% less often. New spell casts take {DreamPrisonSlow}% longer.",
                    EnemyDebuff.DreamBond => DreamBondDescription,
                    EnemyDebuff.ConvergenceBind => "Starting Starlight Arrow on this target triggers its pin and bonus mana drain.",
                    EnemyDebuff.StarlightPin => "Pinned in place by Starlight Arrow.",
                    EnemyDebuff.JudgmentOfDawn => "The judging Paladin’s next melee hit detonates this mark.",
                    EnemyDebuff.JudgmentOfTheWellspring => "Your landed melee strikes restore mana while this mark has uses remaining.",
                    EnemyDebuff.JudgmentOfTheChalice => "Direct hits from injured allies heal them while this mark has uses remaining.",
                    EnemyDebuff.MercyJudgment => "Injured allies recover health on direct hits while this mark has uses remaining.",
                    EnemyDebuff.MoonlitOath => "Your next weapon hits on this enemy deal extra Moon damage. The third builds a Moon orb.",
                    EnemyDebuff.LunarMadness => "Armor and attack roll reduced. Stronger with the caster's Lunar Madness mastery.",
                    _ => name
                };
                spell.SpellIcon = iconSource.SpellIcon;
                spell.MyDamageType = iconSource.MyDamageType;
                enemyDebuffSpells[kind] = spell;
            }
            var key = (target, kind);
            bool alreadyActive = enemyDebuffs.TryGetValue(key, out var existing) && existing.Ends > Time.time;
            enemyDebuffs[key] = (new StatusEffect(spell, true, true, GameData.PlayerStats?.Myself), Time.time + seconds);
            if (announce && !alreadyActive) ReportSpellResult(sourceSpell ?? CombatSpellName(),
                $"applies {spell.SpellName} to {target.MyStats.MyName} for {seconds:0.##}s.");
            RefreshBlightDebuff(target);
        }

        private void ClearEnemyDebuff(Character target, EnemyDebuff kind)
        {
            if (enemyDebuffs.Remove((target, kind))) RefreshBlightDebuff(target);
        }

        private static void RefreshBlightDebuff(Character target)
        {
            if (target != null && target == GameData.PlayerControl?.CurrentTarget && target.MyStats != null)
                GameData.NPCEffects?.UpdateTargetEffects(target.MyStats.StatusEffects);
        }

        private void TrimBlightDebuffs()
        {
            foreach (var target in blightDebuffs.Where(entry => entry.Key == null || !entry.Key.Alive
                || entry.Value.Ends < Time.time).Select(entry => entry.Key).ToArray())
            {
                blightDebuffs.Remove(target);
                RefreshBlightDebuff(target);
            }
            foreach (var marker in enemyDebuffs.Where(entry => entry.Key.Target == null || !entry.Key.Target.Alive
                || entry.Value.Ends <= Time.time).Select(entry => entry.Key).ToArray())
            {
                enemyDebuffs.Remove(marker);
                RefreshBlightDebuff(marker.Target);
            }
        }
    }
}
