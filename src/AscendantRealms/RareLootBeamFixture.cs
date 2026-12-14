#if PALADIN_FIXTURE
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using UnityEngine.AI;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private static Character seededLootBeamEnemy;
        private static (Item Item, int Quality)[] seededLootBeamDrops;

        private static void SeedLootBeamDrops(LootTable loot, Character defeated)
        {
            if (defeated != seededLootBeamEnemy || seededLootBeamDrops == null) return;
            loot.ActualDrops.Clear();
            loot.ActualDropsQual.Clear();
            foreach (var entry in seededLootBeamDrops)
            {
                loot.ActualDrops.Add(entry.Item);
                loot.ActualDropsQual.Add(entry.Quality);
            }
        }

        private IEnumerable<object> VerifyRareLootBeams(Stats player)
        {
            string scratch = PaladinFixtureOutput + ".previous-curve";
            try
            {
                File.WriteAllLines(scratch, new[] { "AscendantRealms spell mastery v15", "0\t0\t0",
                    "spell_test\t114015000\t10\t0\t0\t0\t0\t0", "spell_max\t300225000\t12345\t0\t0\t1\t0\t0" });
                var existing = new SpellMasteryBook(scratch);
                var progress = existing.Progress("spell_test");
                RequirePaladinTest(progress == SpellMasteryBook.ProgressAt(114015) && progress.Level > 45,
                    "An existing spell kept its earned XP and advanced on the new curve");
                RequirePaladinTest(existing.Progress("spell_max").Level == 50 && existing.SkillRebirths("spell_max") == 1
                    && Math.Abs(existing.BankedPower("spell_max") - 12.345f) < .001f,
                    "A capped spell preserved its level and rebirth bonuses");
            }
            finally { File.Delete(scratch); }
            RequirePaladinTest(AscendantRealmsPlugin.VerifyVanillaReadoutFixture(out string initial), initial);
            var gear = Resources.FindObjectsOfTypeAll<Item>().First(EquipmentFusion.CanFuse);
            var stat = StatScroll(0);
            var grandXp = SpellExperienceScroll(5);
            var xpRanks = Enumerable.Range(0, SpellExperienceScrollAwards.Length).Select(i => LootBeamRarity(SpellExperienceScroll(i), 1)).ToArray();
            RequirePaladinTest(xpRanks.SequenceEqual(new[] { 1, 2, 3, 5, 7, 9 })
                && LootBeamRarity(stat, 1) == 6 && LootBeamRarity(gear, EquipmentFusion.StandardQuality(8)) == 8
                && LootBeamRarity(gear, 1) == 0, "Beam classification covers all six XP rarities, stat scrolls and ranked gear");
            var drops = new[]
            {
                new[] { (SpellExperienceScroll(0), 1) },
                new[] { (stat, 1) },
                new[] { (gear, EquipmentFusion.StandardQuality(8)), (grandXp, 1) },
                new[] { (gear, 1) }
            };
            Color[] expected = { new Color32(81, 232, 103, 255), new Color32(255, 226, 103, 255), new Color32(255, 54, 53, 255) };
            var caster = player.Myself;
            caster.Alive = true;
            caster.Invulnerable = true;
            var enemies = UnityEngine.Object.FindObjectsOfType<NPC>().Select(AsCharacter)
                .Where(enemy => enemy != null && enemy.IsAliveForFixture(caster) && enemy.GetComponent<LootTable>() != null)
                .OrderBy(enemy => Vector3.Distance(caster.transform.position, enemy.transform.position)).Take(drops.Length).ToArray();
            RequirePaladinTest(enemies.Length == drops.Length, "Found four live enemies with native loot tables");
            var harmony = new Harmony("atlas.fixture.rare-loot-beams");
            harmony.Patch(AccessTools.DeclaredMethod(typeof(FusionGameplay), nameof(ShowRareLootBeam)), prefix: PatchMethod(nameof(SeedLootBeamDrops)));
            try
            {
                for (int i = 0; i < enemies.Length; i++)
                {
                    var enemy = enemies[i];
                    seededLootBeamEnemy = enemy;
                    seededLootBeamDrops = drops[i];
                    if (NavMesh.SamplePosition(enemy.transform.position + 3f * Vector3.forward, out var stand, 6f, NavMesh.AllAreas))
                        caster.transform.position = stand.position + .2f * Vector3.up;
                    Physics.SyncTransforms();
                    GameData.PlayerControl.CurrentTarget = enemy;
                    var previous = new HashSet<RareLootBeam>(UnityEngine.Object.FindObjectsOfType<RareLootBeam>());
                    enemy.MagicDamageMe(enemy.MyStats.CurrentMaxHP * 10, true, GameData.DamageType.Magic, caster, 0f, 0);
                    float deadline = Time.realtimeSinceStartup + 4f;
                    while (enemy.Alive && Time.realtimeSinceStartup < deadline) yield return null;
                    RequirePaladinTest(!enemy.Alive, $"Native loot corpse created for {enemy.MyStats.MyName}");
                    var beam = UnityEngine.Object.FindObjectsOfType<RareLootBeam>().SingleOrDefault(candidate => !previous.Contains(candidate));
                    if (i == expected.Length)
                    {
                        RequirePaladinTest(beam == null, "Ordinary equipment did not generate a rare beam");
                        continue;
                    }
                    RequirePaladinTest(beam != null && ReadColor(beam).Equals(expected[i]), $"Real corpse {i + 1} used its expected native particle color");
                    var source = enemy.GetComponent<LootTable>();
                    if (i == 0)
                    {
                        source.gameObject.SetActive(false);
                        yield return new WaitForSecondsRealtime(.45f);
                        RequirePaladinTest(beam == null, "The beam disappeared when its corpse despawned with loot still on it");
                        continue;
                    }
                    source.LoadLootTable();
                    var window = GameData.LootWindow;
                    if (i == 1)
                    {
                        window.LootAll();
                        yield return new WaitForSecondsRealtime(.45f);
                        RequirePaladinTest(beam == null, "Loot All cleared the beam through the native loot window");
                        continue;
                    }
                    var lootItem = AccessTools.DeclaredMethod(typeof(ItemIcon), "LootItemFromSlot");
                    lootItem.Invoke(window.LootSlots.Single(slot => slot.MyItem == grandXp), null);
                    yield return new WaitForSecondsRealtime(.45f);
                    Color gearColor = new Color32(255, 66, 153, 255);
                    RequirePaladinTest(beam != null && ReadColor(beam).Equals(gearColor), "The remaining +8 equipment took over the beam color while the loot window stayed open");
                    lootItem.Invoke(window.LootSlots.Single(slot => slot.MyItem == gear), null);
                    yield return new WaitForSecondsRealtime(.45f);
                    RequirePaladinTest(beam == null && window.WindowParent.activeSelf, "The beam disappeared as soon as the last marked item was taken from the open window");
                    window.CloseWindow();
                }
            }
            finally { harmony.UnpatchSelf(); }
            RequirePaladinTest(AscendantRealmsPlugin.VerifyVanillaReadoutFixture(out string afterCombat), $"After combat: {afterCombat}");
        }

        private static Color ReadColor(RareLootBeam beam) => beam.GetComponentInChildren<ParticleSystem>(true).main.startColor.color;
    }
}
#endif
