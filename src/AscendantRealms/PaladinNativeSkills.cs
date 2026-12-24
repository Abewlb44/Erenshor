using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private const string PaladinSkillPrefix = "skill_";
        private enum PaladinSkillRole { Shield, Control, Smite, Weapon, Support }

        private sealed class PaladinSkillUse
        {
            internal readonly Skill Skill;
            internal readonly Character Caster;
            internal readonly int Tier;
            internal readonly HashSet<Character> RatedTargets = new HashSet<Character>();
            internal bool Credited;

            internal PaladinSkillUse(Skill skill, Character caster, int tier)
            {
                Skill = skill;
                Caster = caster;
                Tier = tier;
            }
        }

        private readonly struct PaladinSkillState
        {
            internal readonly int BeforeHealth;
            internal readonly PaladinSkillUse Previous;
            internal readonly bool Entered;
            internal PaladinSkillState(int beforeHealth, PaladinSkillUse previous, bool entered)
            {
                (BeforeHealth, Previous, Entered) = (beforeHealth, previous, entered);
            }
        }

        private PaladinSkillUse nativePaladinSkill;
        internal static bool IsPaladinSkillKey(string key) => key != null && key.StartsWith(PaladinSkillPrefix, StringComparison.Ordinal)
            && key.Length > PaladinSkillPrefix.Length;
        private static string PaladinNativeSkillKey(Skill skill) => PaladinSkillPrefix + skill.Id;
        private static Skill PaladinNativeSkillFromKey(string key) => IsPaladinSkillKey(key)
            ? GameData.SkillDatabase?.GetSkillByID(key.Substring(PaladinSkillPrefix.Length)) : null;

        internal static Skill[] KnownPaladinSkills(Stats player) => !IsPaladin(player) || player.Myself?.MySkills?.KnownSkills == null
            ? Array.Empty<Skill>() : player.Myself.MySkills.KnownSkills.Where(skill => skill != null && !string.IsNullOrEmpty(skill.Id)
                && skill.TypeOfSkill != Skill.SkillType.Innate && !skill.BardSong && !skill.Hum).Distinct()
                .OrderBy(skill => skill.PaladinRequiredLevel).ThenBy(skill => skill.SkillName).ToArray();

        // Every class: the damaging skills you know, which earn skill mastery and can be rebirthed. Paladins also get
        // their support skills and tier perks through KnownPaladinSkills.
        internal static Skill[] KnownDamagingSkills(Stats player) => player?.Myself?.MySkills?.KnownSkills == null
            ? Array.Empty<Skill>() : player.Myself.MySkills.KnownSkills.Where(skill => skill != null && !string.IsNullOrEmpty(skill.Id)
                && !skill.BardSong && !skill.Hum && RebirthableSkill(skill)).Distinct().OrderBy(skill => skill.SkillName).ToArray();

        private static PaladinSkillRole PaladinNativeSkillRole(Skill skill)
        {
            if (skill.TypeOfSkill != Skill.SkillType.Attack && skill.TypeOfSkill != Skill.SkillType.Ranged) return PaladinSkillRole.Support;
            if (skill.RequireShield || skill.SkillName.IndexOf("shield", StringComparison.OrdinalIgnoreCase) >= 0) return PaladinSkillRole.Shield;
            if (skill.Interrupt || skill.SkillName.IndexOf("stun", StringComparison.OrdinalIgnoreCase) >= 0) return PaladinSkillRole.Control;
            return skill.DmgType is GameData.DamageType.Magic or GameData.DamageType.Elemental
                || skill.SkillName.IndexOf("smite", StringComparison.OrdinalIgnoreCase) >= 0 ? PaladinSkillRole.Smite : PaladinSkillRole.Weapon;
        }

        private static PaladinSkillState BeginPaladinNativeSkill(UseSkill user, Skill skill, int beforeHealth)
        {
            var game = active;
            var owner = GameData.PlayerStats?.Myself;
            if (game == null || !FusionTestSession.IsActive(GameData.PlayerStats) || user != owner?.MySkills || skill == null
                || !PaladinPrototypeActive && !RebirthableSkill(skill)
                || skill.TypeOfSkill == Skill.SkillType.Innate || skill.BardSong || skill.Hum || string.IsNullOrEmpty(skill.Id)
                || user.KnownSkills?.Contains(skill) != true) return new PaladinSkillState(beforeHealth, null, false);
            var previous = game.nativePaladinSkill;
            game.nativePaladinSkill = new PaladinSkillUse(skill, owner, game.MasteryLevel(PaladinNativeSkillKey(skill)) / 10);
            return new PaladinSkillState(beforeHealth, previous, true);
        }

        private static Exception FinishPaladinNativeSkill(Character __1, bool __result,
            PaladinSkillState __state, Exception __exception)
        {
            var game = active;
            if (!__state.Entered || game == null) return __exception;
            var use = game?.nativePaladinSkill;
            game.nativePaladinSkill = __state.Previous;
            if (use == null || __exception != null || !__result || use.Credited || !GameData.InCombat
                || PaladinNativeSkillRole(use.Skill) != PaladinSkillRole.Support) return __exception;
            if (PaladinPrototypeActive && !IsStanceSkill(use.Skill))
            {
                game.GainConviction(use.Caster, inCombat: true);
                game.GuardianPayoff(use.Tier, use.Skill.SkillName);
            }
            var recipient = Friendly(__1, use.Caster) ? __1 : use.Caster;
            string key = PaladinNativeSkillKey(use.Skill);
            AddMasteryExperience(use.Caster, key);
            game.GrantPaladinUtilitySkillPerks(use, recipient);
            return __exception;
        }

        private static void ScalePaladinNativeSkillDamage(Character __instance, ref int __0, GameData.DamageType __2, Character __3)
        {
            var game = active;
            var use = game?.nativePaladinSkill;
            if (use == null || game.addedDamage || game.resolver != null || game.periodicHitDepth != 0
                || __3 != use.Caster || __0 <= 0 || !IsCombatNpc(__instance)) return;
            bool firstHit = use.RatedTargets.Add(__instance);
            bool paladin = PaladinPrototypeActive;
            int flat = firstHit ? (int)MasteryBonus(game.MasteryPower(PaladinNativeSkillKey(use.Skill)), healing: false, periodic: false)
                + (paladin ? Mathf.RoundToInt(PaladinIntelligenceDamage(use.Caster.MyStats, __2)) : 0)
                + (use.Skill.TypeOfSkill == Skill.SkillType.Attack ? FlatMeleeBonus(use.Caster.MyStats.Level) : 0) : 0;
            if (!paladin) { __0 += flat; return; }
            int tierDamage = 2 * use.Tier;
            if (PaladinNativeSkillRole(use.Skill) == PaladinSkillRole.Smite && use.Tier >= 3 && __instance.MyStats != null
                && __instance.MyStats.CurrentHP * 100L <= __instance.MyStats.CurrentMaxHP * 35L) tierDamage += 8;
            __0 = Scale(__0 + flat, tierDamage);
        }

        private bool TryRecordPaladinSkillHit(Character source, Character enemy, int dealt)
        {
            var use = nativePaladinSkill;
            if (use == null || use.Caster != source || dealt <= 0 || addedDamage || resolver != null || periodicHitDepth != 0
                || !IsCombatNpc(enemy)) return false;
            string key = PaladinNativeSkillKey(use.Skill);
            RecordMeter(key, use.Skill.SkillName, dealt, false, fallbackIcon: use.Skill.SkillIcon);
            if (use.Credited) return true;
            use.Credited = true;
            AddMasteryExperience(source, key);
            if (PaladinPrototypeActive) GrantPaladinAttackSkillPerks(use, enemy, dealt);
            return true;
        }

        private void GrantPaladinAttackSkillPerks(PaladinSkillUse use, Character target, int dealt)
        {
            if (use.Tier == 0) return;
            var player = use.Caster.MyStats;
            bool survived = PaladinTargetSurvives(target);
            string key = PaladinNativeSkillKey(use.Skill), name = use.Skill.SkillName;
            switch (PaladinNativeSkillRole(use.Skill))
            {
                case PaladinSkillRole.Shield:
                    if (survived) ArmorCrack(target, 4, 5f);
                    if (use.Tier >= 2) FortifyRank(use.Caster, 0, 5f, 10, armorMasteryKey: key);
                    if (use.Tier >= 3 && survived) TryTierInterrupt(use.Caster, target);
                    if (use.Tier >= 4 && survived) target.MyNPC?.ManageAggro(Pct(dealt, 25), use.Caster);
                    if (use.Tier >= 5) Ward(use.Caster, Pct(player.CurrentMaxHP, 4), 5f, spellName: name);
                    break;
                case PaladinSkillRole.Control:
                    if (!survived) break;
                    ApplyShortSlow(target, use.Tier >= 4 ? 18 : 10, 4f);
                    if (use.Tier >= 2) ArmorCrack(target, 4, 5f);
                    if (use.Tier >= 3) ApplyPaladinSunder(target, 7f, name);
                    if (use.Tier >= 5) MarkTierExposure(target, 6);
                    break;
                case PaladinSkillRole.Smite:
                    if (survived && HasSunder(target))
                        PaladinSkillEcho(use, target, Math.Max(1, Pct(dealt, 10)));
                    survived = PaladinTargetSurvives(target);
                    if (use.Tier >= 2 && survived) MarkTierExposure(target, 4);
                    if (use.Tier >= 4 && !survived) RestoreMana(player, Math.Min(Pct(player.GetCurrentMaxMana(), 2), 3 * player.Level), name);
                    if (use.Tier >= 5) EchoNeighbor(use, target, Math.Max(1, Pct(dealt, 18)));
                    break;
                case PaladinSkillRole.Weapon:
                    if (survived) ArmorCrack(target, use.Tier >= 3 ? 6 : 3, 5f);
                    if (use.Tier >= 2 && survived) ApplyShortSlow(target, 12, 4f);
                    if (use.Tier >= 4 && survived) MarkTierExposure(target, 6);
                    if (use.Tier >= 5) EchoNeighbor(use, target, Math.Max(1, Pct(dealt, 20)));
                    break;
            }
        }

        private void EchoNeighbor(PaladinSkillUse use, Character origin, int amount)
        {
            var neighbor = TierEnemies(use.Caster, origin.transform.position, origin, 1, 5f).FirstOrDefault();
            if (neighbor != null) PaladinSkillEcho(use, neighbor, amount);
        }

        private void PaladinSkillEcho(PaladinSkillUse use, Character enemy, int amount)
        {
            string name = use.Skill.SkillName;
            int dealt = Hit(use.Caster, enemy, amount, type: use.Skill.DmgType, spellName: name, masteryScaled: false);
            if (dealt > 0) RecordMeter(PaladinNativeSkillKey(use.Skill), name, dealt, false, fallbackIcon: use.Skill.SkillIcon);
        }

        private void GrantPaladinUtilitySkillPerks(PaladinSkillUse use, Character recipient)
        {
            if (use.Tier == 0) return;
            var stats = recipient.MyStats;
            string name = use.Skill.SkillName;
            GrantRankResists(recipient, 6, 6, 0, 6f, name);
            if (use.Tier >= 2) Ward(recipient, Pct(stats.CurrentMaxHP, 4), 6f, spellName: name);
            if (use.Tier >= 3) FortifyRank(recipient, 0, 6f, 10, armorMasteryKey: PaladinNativeSkillKey(use.Skill));
            if (use.Tier >= 4 && LowestInjuredAlly(use.Caster, 8f, recipient) is Character ally)
                Ward(ally, Pct(ally.MyStats.CurrentMaxHP, 3), 5f, spellName: name);
            if (use.Tier >= 5) RestoreMana(stats, Math.Min(Pct(stats.GetCurrentMaxMana(), 2), 3 * use.Caster.MyStats.Level), name);
        }

        private static readonly System.Reflection.FieldInfo SkillbookDesc = AccessTools.Field(typeof(SkillbookSlot), "Desc");

        private static bool HasSkillMastery(Skill skill)
        {
            var player = GameData.PlayerStats;
            return skill != null && active?.GetLedger(player) != null && active.currentMastery != null
                && (KnownPaladinSkills(player).Contains(skill) || KnownDamagingSkills(player).Contains(skill)
                    || IsStanceSkill(skill) && player.Myself?.MySkills?.KnownSkills?.Contains(skill) == true);
        }

        private string PaladinSkillMasteryText(Skill skill)
        {
            if (IsStanceSkill(skill)) return StanceMasteryText(skill);
            if (!PaladinPrototypeActive) return GeneralSkillMasteryText(skill);
            return AtlasTextSection.Rich(PaladinNativeSkillSections(skill).Where(section => section.Title != "Effects"))
                + "\n\n" + NativeSkillRotationLine(skill);
        }

        // Other classes: damaging skills earn mastery that adds flat damage to the skill's first target, and can be rebirthed.
        private string GeneralSkillMasteryText(Skill skill)
        {
            string key = PaladinNativeSkillKey(skill);
            var progress = currentMastery?.Progress(key);
            int level = progress?.Level ?? 0;
            int damage = (int)MasteryBonus(MasteryPower(key), healing: false, periodic: false);
            string xp = progress.HasValue && level < SpellMasteryBook.MaxLevel
                ? $" · {progress.Value.Progress:N0}/{progress.Value.Next:N0} XP" : "";
            return AtlasTextSection.Rich(new[]
            {
                new AtlasTextSection("Skill mastery", $"Level {level}/{SpellMasteryBook.MaxLevel}{xp}",
                    $"+{damage} damage on the first target hit. Rebirth it in the Atlas Skill Rebirth panel.")
            });
        }

        // Hotbar hover on a combat skill: the game shows only the skill's description, so add its mastery and tiers.
        private static void ShowPaladinSkillHover(Skill skill)
        {
            if (!HasSkillMastery(skill) || GameData.Misc?.SpellDesc == null) return;
            GameData.Misc.SpellDesc.text = SkillText(skill);
            FitSpellHover();
        }

        private static string SkillText(Skill skill)
        {
            string damage = SkillDamageLine(skill, GameData.PlayerStats);
            return skill.SkillDesc + (damage.Length > 0 ? "\n" + damage : "") + "\n\n" + active.PaladinSkillMasteryText(skill);
        }

        // Selecting a skill in the skill book shows its description; add its mastery and tiers underneath.
        private static void AfterSkillbookSelect(SkillbookSlot __instance, Skill ___AssignedSkill)
        {
            if (!HasSkillMastery(___AssignedSkill) || !(SkillbookDesc?.GetValue(__instance) is TMPro.TMP_Text desc)
                || desc.text != ___AssignedSkill.SkillDesc) return;
            desc.text = SkillText(___AssignedSkill);
        }

        private void InstallSkillMasteryTooltips()
        {
            var select = AccessTools.DeclaredMethod(typeof(SkillbookSlot), "ToggleSelect");
            if (select != null && SkillbookDesc != null) harmony.Patch(select, postfix: PatchMethod(nameof(AfterSkillbookSelect)));
        }

        internal AtlasTextSection[] PaladinNativeSkillSections(Skill skill)
        {
            string key = PaladinNativeSkillKey(skill);
            var progress = currentMastery?.Progress(key);
            int level = progress?.Level ?? 0;
            int damage = (int)MasteryBonus(MasteryPower(key), healing: false, periodic: false);
            string xp = progress.HasValue && level < SpellMasteryBook.MaxLevel
                ? $" · {progress.Value.Progress:N0}/{progress.Value.Next:N0} XP" : "";
            var role = PaladinNativeSkillRole(skill);
            string[] milestones = role switch
            {
                PaladinSkillRole.Shield => new[] { "Reduce armor by 4% for 5s.", "Gain 10 AC for 5s.", "Interrupt an eligible cast.", "Generate 25% additional threat.", "Gain a 4% maximum HP ward for 5s." },
                PaladinSkillRole.Control => new[] { "Slow by 10% for 4s.", "Reduce armor by 4% for 5s.", "Add a Sunder stack for 7s when the hit lands.", "Slow reaches 18%.", "Expose the enemy to 6% more damage on the next group hit." },
                PaladinSkillRole.Smite => new[] { "A Sundered enemy takes a 10% echo.", "Expose an enemy to 4% more damage on the next group hit.", "Deal 8% more to enemies at or below 35% health.", "Finishing blows refund up to 2% of maximum mana.", "Splash 18% of the landed hit to one nearby engaged enemy." },
                PaladinSkillRole.Weapon => new[] { "Reduce armor by 3% for 5s.", "Slow by 12% for 4s.", "Armor break reaches 6%.", "Expose the enemy to 6% more damage on the next group hit.", "Cleave one nearby engaged enemy for 20% of the landed hit." },
                _ => new[] { "Grant +6 Magic and Elemental resistance for 6s.", "Ward the recipient for 4% maximum HP.", "Grant 10 AC for 6s.", "Ward a second injured ally nearby for 3% maximum HP.", "Restore up to 2% of the recipient’s maximum mana." }
            };
            return new[]
            {
                new AtlasTextSection("Skill mastery", $"Level {level}/{SpellMasteryBook.MaxLevel}{xp}",
                    role == PaladinSkillRole.Support ? "Awarded on successful support use in combat."
                    : $"+{damage} mastery damage on the first hit per enemy, before +{2 * (level / 10)}% tier damage."),
                new AtlasTextSection("Effects", skill.SkillDesc),
                new AtlasTextSection("Mastery tiers", milestones.Select((line, index) =>
                    $"Level {(index + 1) * 10} · {(level >= (index + 1) * 10 ? "Unlocked" : "Locked")} · {line}").ToArray())
            };
        }
    }
}
