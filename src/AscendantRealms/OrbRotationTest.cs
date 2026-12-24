using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace AscendantRealms
{
    // orbs=rotation: a one-handed and a two-handed Paladin fight one enemy with keystones, skills and spells, at keystone rank 0 and 10.
    // It logs damage, healing and mana per second, so two builds of the mod can be compared.
    internal sealed partial class FusionGameplay
    {
        private static readonly PaladinArt[] OneHandArts =
        {
            PaladinArt.IronVigil, PaladinArt.CrescentRiposte, PaladinArt.AstralOrder, PaladinArt.SlashAndBash, PaladinArt.MoonlitReach,
            PaladinArt.PatientOrbit, PaladinArt.ShelterOfSoluna, PaladinArt.Syzygy, PaladinArt.FaithAegis, PaladinArt.EnduringWard
        };
        private static readonly PaladinArt[] TwoHandArts =
        {
            PaladinArt.Judgment, PaladinArt.Consecration, PaladinArt.CrescentRiposte, PaladinArt.MoonlitReach, PaladinArt.PatientOrbit,
            PaladinArt.RadiantArsenal, PaladinArt.Verdict, PaladinArt.MoonfallCleave, PaladinArt.Daybreak, PaladinArt.UnyieldingSentence, PaladinArt.EnduringWard
        };

        private void SetKeystonesForTest(IEnumerable<PaladinArt> arts, int rank)
        {
            var entries = (Dictionary<string, (int Rank, int Copies)>)AccessTools.Field(typeof(FusionLedger), "entries").GetValue(ledger);
            foreach (var art in PaladinAvailableArts)
            {
                bool wanted = arts.Contains(art);
                worldroot.CurrentAtlas.Owned[PaladinConstellations.ArtBranch(art), PaladinConstellations.ArtNodeOf(art)] = wanted;
                if (wanted) entries[PaladinKey(art)] = (rank, 0);
                abilityCooldown.Remove(PaladinKey(art));
            }
            nextAbility = 0f;
        }

        private static Item TestWeapon(Item.WeaponType type) => GameData.ItemDB.ItemDB.Where(item => item != null && item.RequiredSlot is Item.SlotType.Primary or Item.SlotType.PrimaryOrSecondary
                && item.ThisWeaponType == type && item.WeaponDmg > 0 && item.Classes != null && item.Classes.Contains(GameData.ClassDB.Paladin) && item.WeaponProcOnHit == null)
            .OrderByDescending(item => item.ItemLevel <= 35 ? item.WeaponDmg : 0).ThenBy(item => item.Id, StringComparer.Ordinal).First();

        private static Item TestShield() => GameData.ItemDB.ItemDB.Where(item => item != null && item.Shield && item.Classes != null
                && item.Classes.Contains(GameData.ClassDB.Paladin) && item.WeaponProcOnHit == null && item.ItemLevel <= 35)
            .OrderByDescending(item => item.AC).ThenBy(item => item.Id, StringComparer.Ordinal).First();

        private static void ArmForTest(Stats player, bool twoHanded)
        {
            var slots = GameData.PlayerInv.EquipmentSlots;
            var main = slots.First(slot => slot != null && EquipmentSlotType(slot) == Item.SlotType.Primary);
            var off = slots.First(slot => slot != null && EquipmentSlotType(slot) == Item.SlotType.Secondary);
            main.MyItem = TestWeapon(twoHanded ? Item.WeaponType.TwoHandMelee : Item.WeaponType.OneHandMelee);
            main.Quantity = 1;
            off.MyItem = twoHanded ? GameData.PlayerInv.Empty : TestShield();
            off.Quantity = 1;
            GameData.PlayerInv.UpdatePlayerInventory();
            player.CalcStats();
        }

        private static void GearedPool(Stats __instance)
        {
            if (__instance != GameData.PlayerStats) return;
            AccessTools.Field(typeof(Stats), "CurrentMaxMana").SetValue(__instance, 4000);
            __instance.CurrentMaxHP = 4000;
        }

        internal static IEnumerable<object> OrbRotationSteps(Stats player, string scene, Harmony harmony, Action<string> log, Action<bool, string> Check)
        {
            var game = active;
            var caster = player.Myself;
            Check(game != null && PaladinPrototypeActive, "the Paladin keystones are active");
            var foe = UnityEngine.Object.FindObjectsOfType<NPC>().Where(npc => npc.gameObject.scene.name == scene && DungeonClear.Combatant(npc))
                .Select(npc => npc.GetComponent<Character>()).Where(one => one.Alive && one.MyStats.CurrentMaxHP > 0 && !one.Invulnerable && one.BossXp < 1f)
                .OrderBy(one => Vector3.Distance(one.transform.position, caster.transform.position)).First();
            var resists = typeof(Stats).GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic)
                .Where(field => (field.FieldType == typeof(int) || field.FieldType == typeof(float))
                    && System.Text.RegularExpressions.Regex.IsMatch(field.Name, "^(Current|Base)(MR|ER|PR|VR)$")).ToArray();
            player.Level = 35;
            caster.Invulnerable = false;
            // Nobody else's hits reach the character, and it has the mana of a geared level 35 Paladin.
            foreach (string hit in new[] { "DamageMe", "MagicDamageMe" })
                harmony.Patch(AccessTools.DeclaredMethod(typeof(Character), hit),
                    prefix: new HarmonyMethod(typeof(FusionGameplay), nameof(OnlyOwnHits)) { priority = Priority.First });
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Stats), "CalcStats"), postfix: new HarmonyMethod(typeof(FusionGameplay), nameof(GearedPool)));
            float pace = Time.timeScale;
            const int big = 100000000;
            long damage = 0, healed = 0, manaIn = 0, manaOut = 0;
            int lastMana = 0, lost = 0;
            var lookup = new[] { "Shield Bash", "Stunning Strike", "Celestial Smite III" };
            var skills = lookup.Select(name => GameData.SkillDatabase.SkillDatabase.FirstOrDefault(skill => skill != null && skill.SkillName == name)).Where(skill => skill != null).ToArray();
            foreach (var skill in skills) if (!caster.MySkills.KnownSkills.Contains(skill)) caster.MySkills.KnownSkills.Add(skill);
            var spells = new[] { "19869075", "9311575", "5299099" }.Select(id => GameData.SpellDatabase.GetSpellByID(id)).Where(spell => spell != null).ToArray();
            void Hold(bool count)
            {
                var agent = foe.GetComponent<UnityEngine.AI.NavMeshAgent>();
                var at = caster.transform.position + caster.transform.forward * 1.8f;
                if (Vector3.Distance(foe.transform.position, at) > .7f && (agent == null || !agent.enabled || !agent.Warp(at))) foe.transform.position = at;
                if (count)
                {
                    // Recalculated stats bring back the enemy's own, far smaller health.
                    if (foe.MyStats.CurrentHP > big / 2) damage += big - foe.MyStats.CurrentHP; else lost++;
                    healed += Math.Max(0, player.CurrentHP - player.CurrentMaxHP / 2);
                    int moved = player.CurrentMana - lastMana;
                    if (moved > 0) manaIn += moved; else manaOut -= moved;
                }
                foreach (var field in resists) field.SetValue(foe.MyStats, Convert.ChangeType(0, field.FieldType));
                foe.MyStats.CurrentMaxHP = foe.MyStats.CurrentHP = big;
                player.CurrentHP = player.CurrentMaxHP / 2;
                player.CurrentMana = Mathf.RoundToInt(player.GetCurrentMaxMana() * .7f);
                lastMana = player.CurrentMana;
                GameData.PlayerControl.CurrentTarget = foe;
            }
            // How many orbs to hold before a finisher; 0 uses finishers as soon as they are ready.
            int wanted = int.TryParse(Environment.GetEnvironmentVariable("ASCENDANT_REALMS_TEST_MIN"), out int least) ? least : 5;
            string only = Environment.GetEnvironmentVariable("ASCENDANT_REALMS_TEST_ORBS");
            foreach (bool twoHanded in new[] { false, true })
                foreach (int rank in new[] { 0, 10 })
                {
                    if (!string.IsNullOrEmpty(only) && only != (twoHanded ? "2" : "1") + "h" + rank) continue;
                    var arts = twoHanded ? TwoHandArts : OneHandArts;
                    ArmForTest(player, twoHanded);
                    game.SetKeystonesForTest(arts, rank);
                    var usable = arts.Where(HasPaladinWeaponFor).ToArray();
                    log($"  {(twoHanded ? "two-handed" : "one-handed")} rank {rank}: {PaladinPrimary?.ItemName} ({PaladinPrimary?.WeaponDmg} damage), {usable.Length}/{arts.Length} keystones usable, {player.GetCurrentMaxMana()} mana, {player.CurrentMaxHP} HP");
                    Hold(false);
                    Physics.SyncTransforms();
                    yield return new WaitForSecondsRealtime(.5f);
                    UnityEngine.Random.InitState(1234 + rank);
                    damage = healed = manaIn = manaOut = 0;
                    var ready = new Dictionary<string, float>();
                    var casts = new Dictionary<string, int>();
                    int empty = 0;
                    lost = 0;
                    GameData.PlayerCombat.ForceAttackOn();
                    Time.timeScale = 3f;
                    float start = Time.time, end = start + 80f;
                    int spentAt = 0, finishers = 0;
                    while (Time.time < end)
                    {
                        Hold(true);
                        yield return null;
                        if (!foe.Alive || !caster.Alive) { Check(false, "both stay alive during the rotation"); break; }
                        if (game.paladinCast.HasValue || caster.MySpells.isCasting() || !CanCastKeystone(player)) continue;
                        int orbs = game.ConvictionStacks;
                        bool Finishes(PaladinArt art) => KeystoneJobs[(int)art].Role == PaladinRole.Finisher;
                        bool Try(PaladinArt art)
                        {
                            if (game.PaladinCooldownRemaining(art) > 0f || !game.CastPaladinArt(art)) return false;
                            string name = PaladinArtName(art);
                            casts[name] = casts.TryGetValue(name, out int n) ? n + 1 : 1;
                            if (Finishes(art)) { finishers++; spentAt += orbs; if (orbs == 0) empty++; }
                            return true;
                        }
                        bool Free(string name) => !ready.TryGetValue(name, out float at) || at <= Time.time;
                        void Used(string name, float seconds)
                        {
                            ready[name] = Time.time + seconds;
                            casts[name] = casts.TryGetValue(name, out int n) ? n + 1 : 1;
                        }
                        bool Skill(string name)
                        {
                            var skill = skills.FirstOrDefault(one => one.SkillName == name);
                            if (skill == null || !Free(name) || skill.RequireShield && !HasPaladinShield || skill.Require2H && !HasPaladinTwoHander) return false;
                            if (!caster.MySkills.DoSkill(skill, foe)) { ready[name] = Time.time + 1f; return false; }
                            Used(name, Mathf.Max(4f, skill.Cooldown / 60f));
                            return true;
                        }
                        bool Spell(int index)
                        {
                            if (index >= spells.Length || !Free(spells[index].SpellName) || !caster.MySpells.StartSpell(spells[index], foe.MyStats)) return false;
                            Used(spells[index].SpellName, Mathf.Max(6f, spells[index].Cooldown));
                            return true;
                        }
                        if (orbs >= wanted && usable.Where(Finishes).Any(Try)) continue;
                        if (usable.Where(art => !Finishes(art)).Any(Try)) continue;
                        if (Skill("Shield Bash") || Skill("Stunning Strike")) continue;
                        if (Spell(2)) continue;
                        if (orbs >= wanted && (Skill("Celestial Smite III") || Spell(0) || Spell(1))) continue;
                    }
                    float seconds = Time.time - start;
                    Time.timeScale = pace;
                    GameData.PlayerCombat.ForceAttackOff();
                    log($"ROTATION {(twoHanded ? "2H" : "1H")} rank {rank}: {damage / seconds:N0} damage/s, {healed / seconds:N0} healing/s ({100f * healed / seconds / player.CurrentMaxHP:0.0}% HP/s), mana +{manaIn / seconds:N0}/-{manaOut / seconds:N0} per s, {finishers} finishers with {(finishers == 0 ? 0f : (float)spentAt / finishers):0.0} orbs, {empty} empty, {seconds:0} s, {lost} frames lost");
                    log("    " + string.Join(", ", casts.OrderByDescending(pair => pair.Value).Select(pair => $"{pair.Key} {pair.Value}")));
                    Check(damage > 0, "the rotation deals damage");
                    game.ResetPaladinRuntime();
                    yield return new WaitForSecondsRealtime(.5f);
                }
        }
    }
}
