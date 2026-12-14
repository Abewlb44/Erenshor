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
        private static Character observedScrollEnemy;
        private static Item boundaryLowScroll, boundaryHighScroll;
        private static bool seedKeystoneRoll;
        private static Item[] observedScrollLoot;
        private static Item[] observedPreFilterLoot;

        private static void BeforeLiveScrollLoot(LootTable loot, Character defeated, out UnityEngine.Random.State? __state)
        {
            __state = null;
            if (defeated != observedScrollEnemy) return;
            if (boundaryHighScroll != null)
            {
                AddLoot(loot, boundaryLowScroll);
                AddLoot(loot, boundaryHighScroll);
            }
            if (seedKeystoneRoll && !loot.ActualDrops.Any(IsNativeSpellScroll))
            {
                __state = UnityEngine.Random.state;
                for (int seed = 0; seed < 1000; seed++)
                {
                    UnityEngine.Random.InitState(seed);
                    if (KeystoneScrollRoll(UnityEngine.Random.value) && UnityEngine.Random.value < KeystoneStandaloneScrollBaseChance)
                    {
                        UnityEngine.Random.InitState(seed);
                        break;
                    }
                }
            }
            observedPreFilterLoot = loot.ActualDrops.ToArray();
        }

        private static void AfterLiveScrollLoot(LootTable loot, Character defeated, UnityEngine.Random.State? __state)
        {
            if (defeated != observedScrollEnemy) return;
            if (__state.HasValue) UnityEngine.Random.state = __state.Value;
            active.RequirePaladinTest(loot.ActualDrops.Count == loot.ActualDropsQual.Count, "Corpse items and qualities match");
            observedScrollLoot = loot.ActualDrops.ToArray();
        }

        private IEnumerable<object> LiveBonusScrollLoot(Character caster)
        {
            caster.Invulnerable = true;
            var harmony = new Harmony("atlas.fixture.live-bonus-scrolls");
            harmony.Patch(AccessTools.DeclaredMethod(typeof(FusionGameplay), nameof(PrepareKeystoneDrop)),
                postfix: PatchMethod(nameof(AfterNaturalScrollLoot)));
            var savedCorpse = AccessTools.Field(typeof(Character), "savedCorpse");
            var initLoot = AccessTools.Method(typeof(LootTable), "InitLootTable");
            const int targetKills = 60;
            int kills = 0, statScrolls = 0, xpScrolls = 0;
            try
            {
                var enemies = UnityEngine.Object.FindObjectsOfType<NPC>().Select(npc => npc.GetComponent<Character>())
                    .Where(enemy => enemy != null && enemy.IsAliveForFixture(caster)
                        && enemy.BossXp < 1f && enemy.GetComponent<LootTable>() != null)
                    .OrderBy(enemy => Vector3.Distance(enemy.transform.position, caster.transform.position)).ToArray();
                PaladinLog($"ROSTER {enemies.Length} real hostile mobs in {UnityEngine.SceneManagement.SceneManager.GetActiveScene().name}");
                foreach (var enemy in enemies)
                {
                    if (!enemy.IsAliveForFixture(caster)) continue;
                    if (HeroicRewards.ActiveTier != 10) throw new InvalidOperationException("Heroic Tier changed before the kill.");
                    string name = enemy.MyStats.MyName;
                    int level = enemy.MyStats.Level;
                    if (NavMesh.SamplePosition(enemy.transform.position + 3f * Vector3.forward, out var stand, 6f, NavMesh.AllAreas))
                        caster.transform.position = stand.position + .2f * Vector3.up;
                    Physics.SyncTransforms();
                    GameData.PlayerControl.CurrentTarget = enemy;
                    observedScrollEnemy = enemy;
                    observedScrollLoot = null;
                    var loot = enemy.GetComponent<LootTable>();
                    loot.ActualDrops.Clear();
                    loot.ActualDropsQual.Clear();
                    initLoot.Invoke(loot, null);
                    enemy.MagicDamageMe(enemy.MyStats.CurrentMaxHP * 10, true, GameData.DamageType.Magic, caster, 0f, 0);
                    float deadline = Time.realtimeSinceStartup + 4f;
                    while (observedScrollLoot == null && Time.realtimeSinceStartup < deadline) yield return null;
                    if (enemy.Alive || observedScrollLoot == null || enemy.LastHitBy != caster || HeroicRewards.ActiveTier != 10)
                        throw new InvalidOperationException($"Could not verify the Tier 10 kill and loot for {name}.");
                    kills++;
                    var corpse = savedCorpse.GetValue(enemy);
                    var items = corpse == null ? Array.Empty<Item>()
                        : ((IEnumerable<Item>)AccessTools.Field(corpse.GetType(), "Loot").GetValue(corpse)).ToArray();
                    foreach (var scroll in items.Where(item => item != null))
                    {
                        if (TryStatScroll(scroll.Id, out _)) statScrolls++;
                        else if (TrySpellExperienceScroll(scroll.Id, out _)) xpScrolls++;
                        else continue;
                        if (!observedScrollLoot.Contains(scroll)) throw new InvalidOperationException("The corpse scroll did not come from the death roll.");
                        PaladinLog($"DROP #{kills} · {name} (level {level}) · {scroll.ItemName}");
                    }
                    if (kills >= targetKills && statScrolls > 0 && xpScrolls > 0) break;
                    yield return null;
                }
                PaladinLog($"NATURAL TIER 10 · {kills} credited kills · {statScrolls} permanent stat scrolls · {xpScrolls} spell XP scrolls");
                RequirePaladinTest(kills >= targetKills && statScrolls > 0 && xpScrolls > 0,
                    "Observed both kinds of scroll on real Heroic Tier 10 corpses without seeding or forcing loot rolls");
            }
            finally
            {
                observedScrollEnemy = null;
                observedScrollLoot = null;
                harmony.UnpatchSelf();
            }
        }

        private static void AfterNaturalScrollLoot(LootTable loot, Character defeated)
        {
            if (defeated == observedScrollEnemy) observedScrollLoot = loot.ActualDrops.ToArray();
        }

        private IEnumerable<object> LiveLevelTenScrollLoot(Character caster, int expectedTier = 0)
        {
            RequirePaladinTest(UnityEngine.SceneManagement.SceneManager.GetActiveScene().name == "FernallaField",
                "Loaded Fernalla Field on the isolated Druid");
            Character[] enemies = Array.Empty<Character>();
            float rosterDeadline = Time.realtimeSinceStartup + 20f;
            while (Time.realtimeSinceStartup < rosterDeadline)
            {
                enemies = UnityEngine.Object.FindObjectsOfType<NPC>()
                    .Select(npc => npc.GetComponent<Character>())
                    .Where(enemy => enemy != null && enemy.IsAliveForFixture(caster)
                        && enemy.MyStats.Level == 10 && enemy.BossXp < 1f && enemy.GetComponent<LootTable>() != null)
                    .ToArray();
                if (enemies.Length >= 5) break;
                yield return new WaitForSecondsRealtime(.5f);
            }
            RequirePaladinTest(enemies.Length >= 3, $"Found {enemies.Length} real hostile level-10 mobs");
            caster.Invulnerable = true;
            var harmony = new Harmony("atlas.fixture.live-scroll-loot");
            harmony.Patch(AccessTools.DeclaredMethod(typeof(FusionGameplay), nameof(PrepareKeystoneDrop)),
                prefix: PatchMethod(nameof(BeforeLiveScrollLoot)), postfix: PatchMethod(nameof(AfterLiveScrollLoot)));

            var corpseField = AccessTools.Field(typeof(Character), "savedCorpse");
            var initLoot = AccessTools.Method(typeof(LootTable), "InitLootTable");
            int naturalKills = 0, naturalNative = 0, naturalKeystone = 0;
            int highestNatural = 0;
            bool boundaryPassed = false, keystonePassed = false;
            try
            {
                for (int i = 0; i < enemies.Length; i++)
                {
                    var enemy = enemies[i];
                    string name = enemy.MyStats.MyName;
                    RequirePaladinTest(enemy.Alive && enemy.MyStats.Level == 10, $"Engaged live level-10 {name}");
                    RequirePaladinTest(HeroicRewards.ActiveTier == expectedTier, $"Loot generated at effective Heroic Tier {expectedTier}");
                    if (expectedTier != 0)
                    {
                        var enemyLoot = enemy.GetComponent<LootTable>();
                        enemyLoot.ActualDrops.Clear();
                        enemyLoot.ActualDropsQual.Clear();
                        initLoot.Invoke(enemyLoot, null);
                    }
                    if (NavMesh.SamplePosition(enemy.transform.position + 3f * Vector3.forward, out var stand, 6f, NavMesh.AllAreas))
                        caster.transform.position = stand.position + .2f * Vector3.up;
                    Physics.SyncTransforms();
                    GameData.PlayerControl.CurrentTarget = enemy;
                    observedScrollEnemy = enemy;
                    observedScrollLoot = observedPreFilterLoot = null;
                    if (i == enemies.Length - 2)
                    {
                        boundaryLowScroll = NativeSpellScrolls().First(scroll => scroll.TeachSpell.RequiredLevel == 10);
                        boundaryHighScroll = NativeSpellScrolls().First(scroll => scroll.TeachSpell.RequiredLevel == 11);
                    }
                    seedKeystoneRoll = i == enemies.Length - 1;
                    enemy.MagicDamageMe(enemy.MyStats.CurrentMaxHP * 4, true, GameData.DamageType.Magic, caster, 0f, 0);
                    float deathDeadline = Time.realtimeSinceStartup + 4f;
                    while (observedScrollLoot == null && Time.realtimeSinceStartup < deathDeadline) yield return null;
                    RequirePaladinTest(!enemy.Alive && observedScrollLoot != null && enemy.LastHitBy == caster,
                        $"Druid killed {name} and the native death routine processed its loot");
                    if (HeroicRewards.ActiveTier != expectedTier)
                        throw new InvalidOperationException("The effective Heroic tier changed during the kill.");
                    var corpse = corpseField.GetValue(enemy);
                    var corpseItems = corpse == null ? Array.Empty<Item>()
                        : ((IEnumerable<Item>)AccessTools.Field(corpse.GetType(), "Loot").GetValue(corpse)).ToArray();
                    var regular = corpseItems.Where(IsNativeSpellScroll).ToArray();
                    var keystones = corpseItems.Where(IsKeystoneScroll).ToArray();
                    RequirePaladinTest(regular.All(scroll => scroll.TeachSpell.RequiredLevel <= 10)
                        && observedScrollLoot.Where(scroll => IsNativeSpellScroll(scroll) || IsKeystoneScroll(scroll))
                            .All(corpseItems.Contains), $"Checked final corpse loot for {name}");
                    foreach (var scroll in regular.Concat(keystones))
                        PaladinLog($"DROP {name} level 10 | {scroll.ItemName} | {(IsKeystoneScroll(scroll) ? "keystone" : $"requires level {scroll.TeachSpell.RequiredLevel}")}");

                    if (boundaryHighScroll != null)
                    {
                        boundaryPassed = observedPreFilterLoot.Contains(boundaryHighScroll)
                            && corpseItems.Contains(boundaryLowScroll) && !corpseItems.Contains(boundaryHighScroll);
                        RequirePaladinTest(boundaryPassed, "Live corpse kept the real level-10 scroll and filtered the injected level-11 scroll");
                        boundaryLowScroll = boundaryHighScroll = null;
                    }
                    else if (seedKeystoneRoll)
                    {
                        keystonePassed = keystones.Length > 0;
                        RequirePaladinTest(keystonePassed, "A seeded loot roll awarded a keystone on a real level-10 corpse");
                    }
                    else
                    {
                        naturalKills++;
                        naturalNative += regular.Length;
                        naturalKeystone += keystones.Length;
                        highestNatural = Math.Max(highestNatural, regular.Select(scroll => scroll.TeachSpell.RequiredLevel).DefaultIfEmpty().Max());
                    }
                    yield return null;
                }
                RequirePaladinTest(boundaryPassed && keystonePassed, "Both live corpse controls passed");
                PaladinLog($"NATURAL level-10 kills {naturalKills}, regular scrolls {naturalNative}, keystone scrolls {naturalKeystone}, highest regular requirement {highestNatural}");
            }
            finally
            {
                observedScrollEnemy = null;
                boundaryLowScroll = boundaryHighScroll = null;
                seedKeystoneRoll = false;
                observedScrollLoot = observedPreFilterLoot = null;
                harmony.UnpatchSelf();
            }
        }
    }
}
#endif
