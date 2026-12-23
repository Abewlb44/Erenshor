using HarmonyLib;
using UnityEngine;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private Hotkeys hoveredHotkey;
        private float nextHotbarRefresh;
        private static readonly AccessTools.FieldRef<Hotkeys, Spell> HotbarSpell = AccessTools.FieldRefAccess<Hotkeys, Spell>("AssignedSpell");
        private static readonly AccessTools.FieldRef<Hotkeys, Hotkeys.HKType> HotbarType = AccessTools.FieldRefAccess<Hotkeys, Hotkeys.HKType>("thisHK");
        private static readonly AccessTools.FieldRef<Hotkeys, Skill> HotbarSkill = AccessTools.FieldRefAccess<Hotkeys, Skill>("AssignedSkill");
        private static readonly AccessTools.FieldRef<Hotkeys, string> HotbarName = AccessTools.FieldRefAccess<Hotkeys, string>("HKName");
        private static readonly AccessTools.FieldRef<Stats, float> SpellFocus = AccessTools.FieldRefAccess<Stats, float>("seSpellFocus");

        private static void TrackHotbarHover(Hotkeys __instance, Spell ___AssignedSpell, Hotkeys.HKType ___thisHK, string ___HKName)
        {
            if (active != null && ___thisHK == Hotkeys.HKType.Skill)
            {
                // Kept up to date like a spell: its damage depends on the selected enemy.
                if (!HasSkillMastery(HotbarSkill(__instance))) return;
                active.hoveredHotkey = __instance;
                active.nextHotbarRefresh = Time.unscaledTime + .15f;
                ShowPaladinSkillHover(HotbarSkill(__instance));
                return;
            }
            if (active == null || ___thisHK != Hotkeys.HKType.Spell || ___AssignedSpell == null || string.IsNullOrEmpty(___HKName)) return;
            active.hoveredHotkey = __instance;
            active.nextHotbarRefresh = Time.unscaledTime + .15f;
            AfterHotbarHover(___AssignedSpell, ___thisHK, ___HKName);
        }

        private static void EndHotbarHover(Hotkeys __instance)
        {
            if (active != null && active.hoveredHotkey == __instance) ResetSpellHover();
        }

        private void RefreshHotbarHover()
        {
            if (hoveredHotkey == null || Time.unscaledTime < nextHotbarRefresh) return;
            if (!hoveredHotkey.isActiveAndEnabled || !FusionTestSession.IsActive(GameData.PlayerStats)
                || GameData.Misc?.SpellTT == null || !GameData.Misc.SpellTT.activeInHierarchy
                || HotbarType(hoveredHotkey) != Hotkeys.HKType.Spell && HotbarType(hoveredHotkey) != Hotkeys.HKType.Skill)
            {
                ResetSpellHover();
                return;
            }
            nextHotbarRefresh = Time.unscaledTime + .15f;
            if (HotbarType(hoveredHotkey) == Hotkeys.HKType.Skill) ShowPaladinSkillHover(HotbarSkill(hoveredHotkey));
            else AfterHotbarHover(HotbarSpell(hoveredHotkey), HotbarType(hoveredHotkey), HotbarName(hoveredHotkey));
        }

        // The native resolver has different stat formulas for blasts, attached effects, and area spells.
        // This is the ordinary cast at full strength, before critical strikes and target-side mitigation.
        private static int NativeDamageBeforeAtlas(Spell spell, Stats caster, float critical = 1f, bool includeSpellFocus = true,
            bool itemProc = false, int heroicBonusRolls = 0)
        {
            int baseDamage = spell.TargetDamage;
            if (baseDamage <= 0) return 0;
            if (caster == null) return spell.Type == Spell.SpellType.StatusEffect ? 0 : baseDamage;
            float stance = (caster.CombatStance ?? GameData.SkillDatabase?.NormalStance)?.SpellDamageMod ?? 1f;
            float intelligenceScale = caster.IntScaleMod / 100f;
            int intelligence = caster.GetCurrentInt();
            if (spell.Type == Spell.SpellType.Damage)
            {
                int stancedDamage = Mathf.RoundToInt(baseDamage + baseDamage * (stance - 1f));
                int bonus = Mathf.RoundToInt(caster.Level / 8f * (intelligenceScale * (Mathf.RoundToInt(3f * intelligence) + stancedDamage)));
                int amount = stancedDamage + bonus;
                if (itemProc)
                {
                    amount = Mathf.RoundToInt(amount * HeroicCombatCaps.ArcaneMightMultiplier(caster.Myself));
                    for (int roll = 0; roll < heroicBonusRolls; roll++)
                        amount = Mathf.RoundToInt(amount * 1.5f);
                }
                if (spell.BardSong) amount = Mathf.RoundToInt(amount * .75f);
                if (critical > 1f) amount = Mathf.RoundToInt(amount * critical);
                amount = Mathf.Min(amount, DamageCeiling(baseDamage * 15, caster.Myself));
                int ascension = caster.Myself?.MySkills?.GetAscensionRank("71342250") ?? 0;
                amount += Mathf.RoundToInt(amount * (ascension * .05f));
                return includeSpellFocus ? Mathf.RoundToInt(amount * SpellFocus(caster)) : amount;
            }

            float statBonus = caster.Level / 4 * (intelligenceScale * intelligence);
            if (spell.Type == Spell.SpellType.StatusEffect)
            {
                int snapshot = Mathf.RoundToInt(statBonus + baseDamage * (stance - 1f));
                return spell.BardSong ? Mathf.RoundToInt(snapshot * .75f) : snapshot;
            }
            if (IsNativeAreaDamage(spell))
            {
                int bonus = Mathf.RoundToInt(statBonus * stance);
                return baseDamage + (spell.BardSong ? Mathf.RoundToInt(bonus * .75f) : bonus);
            }
            return baseDamage;
        }
    }
}
