#if PALADIN_FIXTURE
using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using UnityEngine.AI;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private IEnumerable<object> VerifyPaladinSolarSpells(Stats player, Character enemy, Action refill, Action<bool, string> check)
        {
            var caster = player.Myself;
            var combat = caster.GetComponent<PlayerCombat>() ?? UnityEngine.Object.FindObjectOfType<PlayerCombat>();
            var swings = AccessTools.DeclaredMethod(typeof(PlayerCombat), "PerformAttacks");
            var innate = GameData.SkillDatabase.GetSkillByID(SolunasTouchSkillId);
            var proc = GameData.SpellDatabase.GetSpellByID(SolunasTouchSpellId);
            var originalSkills = caster.MySkills.KnownSkills.ToArray();
            var known = caster.MySpells.KnownSpells.ToArray();
            var direction = Vector3.ProjectOnPlane(caster.transform.position - enemy.transform.position, Vector3.up).normalized;
            var approach = enemy.transform.position + direction * 1.5f;
            if (NavMesh.SamplePosition(approach, out var surface, 1.5f, NavMesh.AllAreas))
                caster.transform.position = surface.position + Vector3.up * .15f;
            Physics.SyncTransforms();
            yield return null;
            var meleeArea = (PlayerMeleeArea)AccessTools.Field(typeof(PlayerCombat), "MyMeleeRange").GetValue(combat);
            var inRange = meleeArea.GetNPCsInRange();
            bool registered = false;
            try
            {
                check(combat != null && swings != null && innate != null && proc != null && Near(caster, enemy, 3f) && Visible(enemy),
                    $"Native melee and the actual Soluna’s Touch skill are ready against {enemy.MyStats.MyName}.");
                // The paused target may not register in Unity’s melee trigger after fixture positioning.
                if (!inRange.Contains(enemy)) { inRange.Add(enemy); registered = true; }
                caster.MySkills.KnownSkills.Clear();
                caster.MySkills.KnownSkills.Add(innate);
                enemy.MyStats.CurrentHP = enemy.MyStats.CurrentMaxHP = 1000000;
                GameData.PlayerControl.CurrentTarget = enemy;
                ResetPaladinSeals();
                var atlas = worldroot.CurrentAtlas;
                var arts = new[] { PaladinArt.Syzygy, PaladinArt.EclipseFocus, PaladinArt.FaithAegis };
                foreach (var art in arts)
                    atlas.Owned[PaladinConstellations.ArtBranch(art), PaladinConstellations.ArtNodeOf(art)] = false;
                string key = CombatSpellRecordKey(proc);
                foreach (bool markUnlocked in new[] { false, true })
                {
                    if (markUnlocked) atlas.Owned[PaladinConstellations.ArtBranch(PaladinArt.Syzygy), PaladinConstellations.ArtNodeOf(PaladinArt.Syzygy)] = true;
                    check(CanApplyNativePaladinMark() == markUnlocked, $"The Atlas mark unlock is {(markUnlocked ? "active" : "inactive")}.");
                    conviction = default;
                    paladinMarks.Remove(enemy);
                    recentSpellDamage.Remove(key);
                    int attempts = 0;
                    int beforeSwing = enemy.MyStats.CurrentHP;
                    for (; attempts < 50 && (!recentSpellDamage.TryGetValue(key, out var result) || result.Amount <= 0); attempts++)
                    {
                        swings.Invoke(combat, new object[] { enemy, 1, true });
                        yield return new WaitForSecondsRealtime(.65f);
                    }
                    check(recentSpellDamage.TryGetValue(key, out var landed) && landed.Amount > 0,
                        $"A native main-hand swing triggered Soluna’s Touch after {attempts} swings for {landed.Amount:N0} magic damage. Total HP lost from swings and proc {beforeSwing - enemy.MyStats.CurrentHP:N0}.");
                    check(ConvictionOrbs == (1, 0) && (markUnlocked ? HasPaladinMark(enemy) && !paladinMarks[enemy].Lunar : !HasPaladinMark(enemy)),
                        markUnlocked ? $"The melee proc generated exactly one Sun orb and applied Sunlit. Actual orbs {ConvictionOrbs}, active mark {HasPaladinMark(enemy)}."
                            : "The melee proc generated one Sun orb with no mark spender unlocked.");
                }

                foreach (var spell in new[] { GameData.SpellDatabase.GetSpellByID(GlareOfSolunaSpellId),
                    GameData.SpellDatabase.GetSpellByID(SolarWindsSpellId) })
                {
                    caster.MySpells.KnownSpells.Add(spell);
                    StatusEffect status = null;
                    string spellKey = MasteryKey(spell);
                    recentSpellDamage.Remove(spellKey);
                    for (int attempt = 0; attempt < 8 && (status == null || IsGlareOfSoluna(spell)
                        && !recentSpellDamage.ContainsKey(spellKey)); attempt++)
                    {
                        refill();
                        caster.MySpells.StartSpell(spell, enemy.MyStats);
                        float deadline = Time.realtimeSinceStartup + 5f;
                        while (caster.MySpells.isCasting() && Time.realtimeSinceStartup < deadline) yield return null;
                        yield return new WaitForSecondsRealtime(.2f);
                        status = enemy.MyStats.StatusEffects.FirstOrDefault(effect => effect?.Effect?.Id == spell.Id && effect.Owner == caster && effect.Duration > 0f);
                    }
                    check(status != null && HasPaladinMark(enemy), $"{spell.SpellName} applied its original debuff and Sunlit.");
                    if (IsGlareOfSoluna(spell))
                    {
                        int preview = GlareDamage(spell, player, 0, MasteryPower(MasteryKey(spell)));
                        check(recentSpellDamage.TryGetValue(spellKey, out var hit) && hit.Target == enemy && hit.Amount > 0,
                            $"Glare’s impact was attributed to the spell. Combat record {hit.Amount:N0}; pre-resistance preview {preview:N0}.");
                    }
                    else check(status.Duration > spell.SpellDurationInTicks && !recentSpellDamage.ContainsKey(spellKey),
                        "Solar Winds extended its resistance debuff without dealing impact damage.");
                }
                foreach (int rank in new[] { 0, 10 })
                {
                    player.CurrentMana = 0;
                    ApplyPaladinSeal(caster, PaladinArt.SealOfTheWellspring, rank);
                    TriggerPaladinSeal(caster, enemy, 400);
                    int mana = player.CurrentMana;
                    TriggerPaladinSeal(caster, enemy, 400);
                    check(mana > 0 && player.CurrentMana == mana * 2,
                        $"Wellspring +{rank} restored {mana} mana on each of two immediate landed hits.");

                    player.CurrentMana = 0;
                    player.CurrentHP = Math.Max(1, player.CurrentMaxHP / 5);
                    int injured = player.CurrentHP;
                    ApplyPaladinSeal(caster, PaladinArt.HallowedChalice, rank);
                    TriggerPaladinSeal(caster, enemy, 400);
                    int firstHeal = player.CurrentHP - injured;
                    TriggerPaladinSeal(caster, enemy, 400);
                    check(firstHeal > 0 && player.CurrentHP > injured + firstHeal && player.CurrentMana == 0,
                        $"Hallowed Chalice +{rank} healed on two immediate landed hits and restored no mana.");
                    ReleaseJudgedSeal(caster, enemy);
                    check(!PaladinSealActive(caster) && player.CurrentMana == 0 && paladinJudgment.Art == PaladinArt.HallowedChalice,
                        $"Judgment consumed Hallowed Chalice +{rank}, marked the enemy, and restored no mana.");
                }
                float weapon = PaladinWeaponDamageContribution(player);
                check(weapon > 0 && Mathf.Approximately(PhysicalSpellFlat(player, false), weapon * .6f)
                    && Mathf.Approximately(PhysicalSpellFlat(player, true), weapon * .2f),
                    $"An equipped weapon contributes 60% of a {weapon:0.#} point full-strength swing to direct physical spells.");
            }
            finally
            {
                if (registered) inRange.Remove(enemy);
                caster.MySkills.KnownSkills.Clear();
                caster.MySkills.KnownSkills.AddRange(originalSkills);
                caster.MySpells.KnownSpells.Clear();
                caster.MySpells.KnownSpells.AddRange(known);
            }
        }
    }
}
#endif
