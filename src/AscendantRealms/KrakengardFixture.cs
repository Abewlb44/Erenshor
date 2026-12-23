#if KRAKENGARD_FIXTURE
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;

namespace AscendantRealms
{
    internal static partial class KrakengardFixture
    {
        private const BindingFlags Methods = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        internal static IEnumerator Run()
        {
            if (!FusionTestSession.IsIsolatedProfile) yield break;
            Application.runInBackground = true;
            AudioListener.volume = 0f;
            string path = Path.Combine(Directory.GetParent(Application.dataPath).FullName, "krakengard-fixture.txt");
            File.WriteAllText(path, "Krakengard test" + Environment.NewLine);
            using (var steps = Steps(path))
            {
                while (true)
                {
                    bool next;
                    try { next = steps.MoveNext(); }
                    catch (Exception ex) { File.AppendAllText(path, "FAIL " + ex); Application.Quit(1); yield break; }
                    if (!next) break;
                    yield return steps.Current;
                }
            }
            Application.Quit();
        }

        private static IEnumerator<object> Steps(string path)
        {
            float deadline = Time.realtimeSinceStartup + 45;
            MainMenu menu;
            while ((menu = UnityEngine.Object.FindObjectOfType<MainMenu>()) == null && Time.realtimeSinceStartup < deadline)
                yield return null;
            typeof(MainMenu).GetMethod("LaunchGame", Methods).Invoke(menu, null);
            File.AppendAllText(path, "Opened native character selection" + Environment.NewLine);
            CharSelectManager select;
            deadline = Time.realtimeSinceStartup + 45;
            while (((select = UnityEngine.Object.FindObjectOfType<CharSelectManager>()) == null
                || GameData.SaveSlots?.Count <= 3 || GameData.SaveSlots[3]?.CharName != "test")
                && Time.realtimeSinceStartup < deadline)
                yield return null;
            if (select == null || GameData.SaveSlots?.Count <= 3 || GameData.SaveSlots[3]?.CharName != "test")
                throw new InvalidOperationException("The isolated Druid selection was unavailable.");
            typeof(CharSelectManager).GetMethod("SelectSlot", Methods).Invoke(select, new object[] { 3 });
            bool tomb = Environment.GetEnvironmentVariable("AR_ISLAND_TOMB") == "1";
            bool bonepits = Environment.GetEnvironmentVariable("AR_BONEPITS") == "1";
            bool worldClear = Environment.GetEnvironmentVariable("AR_WORLD_CLEAR") == "1";
            bool travelFinder = Environment.GetEnvironmentVariable("AR_TRAVEL_FINDER") == "1";
            string worldScene = Environment.GetEnvironmentVariable("AR_WORLD_CLEAR_SCENE") ?? "Silkengrass";
            string scene = travelFinder ? "Silkengrass" : worldClear ? "Reliquary" : bonepits ? "Bonepits" : tomb ? "Tutorial" : "Krakengard";
            var slot = GameData.SaveSlots[3];
            slot.CurScene = slot.SceneName = scene;
            slot.currentPos = travelFinder ? TravelZones.Find(scene).Entrance : worldClear ? new Vector3(275f, 1.82f, 309f)
                : tomb ? new Vector3(62.3f, -2.8f, -50.9f) : new Vector3(350f, 10.1f, 302f);
            GameData.SaveSlots[3] = slot;
            typeof(CharSelectManager).GetMethod("Play", Methods).Invoke(select, null);
            File.AppendAllText(path, $"Loading isolated Druid into {scene}" + Environment.NewLine);
            deadline = Time.realtimeSinceStartup + 65;
            while ((GameData.PlayerStats == null || GameData.InCharSelect || SceneManager.GetActiveScene().name != scene)
                && Time.realtimeSinceStartup < deadline)
            {
                if (GameData.PlayerStats?.MyName == "test" && GameData.PlayerStats.Myself != null)
                    GameData.PlayerStats.Myself.Invulnerable = true;
                yield return null;
            }
            yield return new WaitForSecondsRealtime(3);
            if (GameData.PlayerStats?.MyName != "test" || SceneManager.GetActiveScene().name != scene)
                throw new InvalidOperationException(scene + " did not load on the isolated Druid.");
            File.AppendAllText(path, scene + " loaded" + Environment.NewLine);
            var player = GameData.PlayerStats;
            if (travelFinder)
            {
                var test = Environment.GetEnvironmentVariable("AR_HEROIC_SLOTS") == "1"
                    ? HeroicSlots.VerifySlots(player, line => File.AppendAllText(path, line + Environment.NewLine))
                    : Environment.GetEnvironmentVariable("AR_RAID_CLEAR") == "1"
                    ? CheckRaidClear(player, line => File.AppendAllText(path, line + Environment.NewLine))
                    : Environment.GetEnvironmentVariable("AR_TOTAL_ECLIPSE") == "1"
                    ? CheckTotalEclipse(player, line => File.AppendAllText(path, line + Environment.NewLine))
                    : Environment.GetEnvironmentVariable("AR_TRAVEL_RAID_STATS") == "1"
                    ? CheckRaidTierStats(player, line => File.AppendAllText(path, line + Environment.NewLine))
                    : Environment.GetEnvironmentVariable("AR_TRAVEL_SOLO_RUN") == "1"
                    ? CheckSoloFinderRuns(player, line => File.AppendAllText(path, line + Environment.NewLine))
                    : AscendantRealmsPlugin.CheckTravelFinder(player, line =>
                        File.AppendAllText(path, line + Environment.NewLine));
                foreach (var step in test) yield return step;
                File.AppendAllText(path, "COMPLETE" + Environment.NewLine);
                yield break;
            }
            var progression = HeroicProgression.Connect(out string status);
            if (progression == null || !progression.EnsureProfile(player))
                throw new InvalidOperationException("Heroic progression unavailable " + status);
            var enemies = Resources.FindObjectsOfTypeAll<NPC>().Where(n => n && n.gameObject.scene.name == scene
                && n.GetComponent<LootTable>() != null && !n.SimPlayer).ToArray();
            var byFamily = enemies.Where(n => DungeonLoot.Handles(n.GetComponent<LootTable>(), 1))
                .GroupBy(n => n.NPCName).Select(group => group.First()).ToArray();
            var initLoot = AccessTools.Method(typeof(LootTable), "InitLootTable");
            void SetTier(int tier)
            {
                if (progression.Difficulty != tier && !progression.ChangeTier(player, tier) || HeroicRewards.ActiveTier != tier)
                    throw new InvalidOperationException("Could not activate Tier " + tier);
            }
            void Log(string message) => File.AppendAllText(path, message + Environment.NewLine);
            if (Environment.GetEnvironmentVariable("AR_GEAR_BALANCE") == "1")
            {
                if (Environment.GetEnvironmentVariable("AR_SOLO_TRIAL_SCENE") == "PlaneOfFernalla")
                {
                    int originalTier = progression.Difficulty;
                    SetTier(10);
                    var atlas = AccessTools.Field(typeof(AscendantRealmsPlugin), "activeAtlas").GetValue(null);
                    var finder = (DungeonFinder)AccessTools.Field(typeof(AscendantRealmsPlugin), "dungeonFinder").GetValue(atlas);
                    var raid = TravelZones.Find("PlaneOfFernalla");
                    if (!finder.TryEnter(player, raid, out string error))
                        throw new InvalidOperationException(error);
                    foreach (var step in AscendantRealmsPlugin.WaitForTravelFixture(raid.Scene)) yield return step;
                    player = GameData.PlayerStats;
                    yield return new WaitForSecondsRealtime(2.6f);
                    foreach (var step in VerifyGearBalance(player, progression, SetTier, Log)) yield return step;
                    if (!finder.TryReturn(player, out error)) throw new InvalidOperationException(error);
                    foreach (var step in AscendantRealmsPlugin.WaitForTravelFixture(scene)) yield return step;
                    SetTier(originalTier);
                    Log("COMPLETE");
                    yield break;
                }
                foreach (var step in VerifyGearBalance(player, progression, SetTier, Log)) yield return step;
                Log("COMPLETE");
                yield break;
            }
            if (Environment.GetEnvironmentVariable("AR_PROC_MASTERY_CHECK") == "1")
            {
                SetTier(0);
                foreach (var step in FusionGameplay.VerifyItemProcMastery(player, enemies, Log)) yield return step;
                Log("COMPLETE");
                yield break;
            }
            if (Environment.GetEnvironmentVariable("AR_EQUIPMENT_EFFECT_SCALING") == "1")
            {
                SetTier(0);
                foreach (var step in FusionGameplay.VerifyEquipmentStatusMastery(player, enemies, Log)) yield return step;
                foreach (var step in FusionGameplay.VerifyEquipmentEffectScaling(player, enemies, Log)) yield return step;
                Log("COMPLETE");
                yield break;
            }
            if (Environment.GetEnvironmentVariable("AR_HEROIC_CRYSTAL_DROPS") == "1")
            {
                VerifyHeroicCrystalDrops(progression, enemies, SetTier, Log);
                Log("COMPLETE");
                yield break;
            }
            if (Environment.GetEnvironmentVariable("AR_DUNGEON_CLASS_GEAR_CHECK") == "1")
            {
                VerifyDungeonClassGear(player, byFamily, Log);
                Log("COMPLETE");
                yield break;
            }
            if (Environment.GetEnvironmentVariable("AR_TIERED_FUSION_CHECK") == "1")
            {
                SetTier(0);
                VerifyTieredFusionGrowth(player, Log);
                Log("COMPLETE");
                yield break;
            }
            if (Environment.GetEnvironmentVariable("AR_TIERED_GEAR_CHECK") == "1")
            {
                foreach (var step in VerifyTieredGearSources(scene, byFamily, SetTier, Log)) yield return step;
                if (!tomb && !bonepits)
                {
                    SetTier(0);
                    VerifyTieredFusionGrowth(player, Log);
                }
                Log("COMPLETE");
                yield break;
            }
            if (worldClear)
            {
                int clearTier = Environment.GetEnvironmentVariable("AR_WORLD_CLEAR_TIER10") == "1" ? 10 : 0;
                SetTier(clearTier);
                var landing = worldScene == "Silkengrass" ? new Vector3(287.73f, 32.73f, 472.67f)
                    : worldScene == "Stowaway" ? new Vector3(831.25f, 16.46f, 472.7f) : new Vector3(0f, 4f, 0f);
                Log($"Entering {worldScene} with Tier {clearTier} already active");
                GameData.SceneChange.ChangeSceneSafe(worldScene, landing, true, 0f);
                deadline = Time.realtimeSinceStartup + 55;
                while ((GameData.Zoning || SceneManager.GetActiveScene().name != worldScene)
                    && Time.realtimeSinceStartup < deadline) yield return null;
                if (GameData.Zoning || SceneManager.GetActiveScene().name != worldScene)
                    throw new InvalidOperationException($"Could not enter {worldScene}.");
                scene = worldScene;
                player = GameData.PlayerStats;
                foreach (var step in VerifyWorldClear(player, scene, clearTier, SetTier, Log)) yield return step;
                Log("COMPLETE");
                yield break;
            }
            if (Environment.GetEnvironmentVariable("AR_DUNGEON_RESPAWN") == "1")
            {
                foreach (var step in VerifyDungeonRespawn(player, Log)) yield return step;
                Log("COMPLETE");
                yield break;
            }
            if (Environment.GetEnvironmentVariable("AR_DUNGEON_PRESENTATION_TEST") == "1")
            {
                foreach (var step in VerifyDungeonTooltips(player, path, Log)) yield return step;
                SetTier(0);
                foreach (var step in VerifyChest(player, byFamily, Log)) yield return step;
                Log("COMPLETE");
                yield break;
            }
            if (Environment.GetEnvironmentVariable("AR_SPELL_LINES_TEST") == "1")
            {
                SetTier(0);
                var targets = enemies.Where(npc => npc.NPCName == "A Brittle Skeleton")
                    .Select(npc => npc.GetComponent<Character>()).Where(enemy => enemy && enemy.Alive && enemy.isActiveAndEnabled)
                    .OrderBy(enemy => Vector3.Distance(enemy.transform.position, player.transform.position)).Take(1).ToArray();
                if (targets.Length == 0) throw new InvalidOperationException("Could not find a live Bonepits skeleton.");
                foreach (var step in FusionGameplay.VerifySpellLines(player, targets, path, Log)) yield return step;
                Log("COMPLETE");
                yield break;
            }
            if (Environment.GetEnvironmentVariable("AR_KEYSTONE_RESONANCE_TEST") == "1")
            {
                SetTier(0);
                foreach (var step in VerifyResonance(player, enemies, Log)) yield return step;
                Log("COMPLETE");
                yield break;
            }
            if (Environment.GetEnvironmentVariable("AR_ALL_CHEST_TIERS") == "1")
            {
                var previousRandom = UnityEngine.Random.state;
                int previousTier = progression.Difficulty;
                string prefix = bonepits ? "ar_bpt_" : tomb ? "ar_itb_" : "ar_krk_";
                try
                {
                    if (byFamily.Length == 0) throw new InvalidOperationException("No authored dungeon loot families were loaded.");
                    UnityEngine.Random.InitState(761);
                    for (int difficulty = 0; difficulty <= 10; difficulty++)
                    {
                        SetTier(difficulty);
                        int items = 0, gear = 0, authoredBoss = 0, authoredTrash = 0;
                        var nativeGear = new HashSet<string>();
                        foreach (var enemy in byFamily)
                        {
                            var loot = enemy.GetComponent<LootTable>();
                            var originalItems = loot.ActualDrops;
                            var originalQualities = loot.ActualDropsQual;
                            int originalGold = loot.MyGold;
                            var rewards = new List<(Item Item, int Quality)>();
                            bool bossSource = DungeonLoot.Boss(scene, enemy.NPCName);
                            for (int roll = 0; roll < 30; roll++)
                            {
                                int before = rewards.Count;
                                DungeonClear.Reroll(loot, difficulty, rewards);
                                if (!bossSource && rewards.Skip(before).Count(reward => DungeonLoot.IsDungeonGear(reward.Item)) > 1)
                                    throw new InvalidOperationException($"{enemy.NPCName} promoted more than one item on a chest reroll.");
                            }
                            if (!ReferenceEquals(originalItems, loot.ActualDrops) || !ReferenceEquals(originalQualities, loot.ActualDropsQual)
                                || loot.MyGold != originalGold)
                                throw new InvalidOperationException($"Tier {difficulty} reroll changed the loot on {enemy.NPCName}'s corpse.");
                            items += rewards.Count;
                            foreach (var (item, quality) in rewards)
                            {
                                bool generated = DungeonLoot.Rarity(item) > 0;
                                if (!DungeonClear.EligibleReward(item) || generated && (difficulty == 0 || !item.Id.StartsWith(prefix, StringComparison.Ordinal)
                                    || item.Id.Split('_')[3] != difficulty.ToString() || quality != 1)
                                    || EquipmentFusion.CanFuse(item) && EquipmentFusion.RankOf(quality) is < 0 or > 5)
                                    throw new InvalidOperationException($"Unexpected Tier {difficulty} reward {item.ItemName} ({item.Id}, quality {quality}).");
                                if (EquipmentFusion.CanFuse(item))
                                {
                                    gear++;
                                    if (difficulty > 0 && bossSource && !generated)
                                        nativeGear.Add($"{enemy.NPCName} > {item.ItemName} ({item.Id}, item level {item.ItemLevel})");
                                }
                                if (!generated) continue;
                                if (DungeonLoot.Boss(scene, enemy.NPCName)) authoredBoss++;
                                else authoredTrash++;
                            }
                        }
                        if (gear == 0 || difficulty > 0 && (authoredBoss == 0 || authoredTrash == 0))
                            throw new InvalidOperationException($"Tier {difficulty} was missing equipment for one or more loot sources.");
                        Log($"PASS {scene} Tier {difficulty} · {byFamily.Length * 30} rerolls · {items} rewards · {gear} gear · {authoredBoss} authored boss / {authoredTrash} authored trash");
                        if (nativeGear.Count > 0)
                            throw new InvalidOperationException("Unexpected untiered equipment: " + string.Join("; ", nativeGear.OrderBy(name => name)));
                    }
                }
                finally
                {
                    UnityEngine.Random.state = previousRandom;
                    SetTier(previousTier);
                }
                if (!bonepits && !tomb)
                {
                    SetTier(10);
                    foreach (var step in VerifyChest(player, byFamily, Log)) yield return step;
                }
                Log("COMPLETE");
                yield break;
            }
            if (Environment.GetEnvironmentVariable("AR_EQUIPPED_FUSION_TEST") == "1")
            {
                int originalTier = progression.Difficulty;
                var previousRandom = UnityEngine.Random.state;
                try
                {
                    SetTier(0);
                    VerifyChestRingFusion(player.MyInv, byFamily, Log);
                }
                finally
                {
                    SetTier(originalTier);
                    UnityEngine.Random.state = previousRandom;
                }
                Log("COMPLETE");
                yield break;
            }
            if (Environment.GetEnvironmentVariable("AR_CLEARANCE_QUALITY_TEST") == "1")
            {
                if (Environment.GetEnvironmentVariable("AR_INVENTORY_QUALITY_TEST") == "1")
                {
                    var catalog = Resources.FindObjectsOfTypeAll<Item>();
                    Item Named(string name) => catalog.First(item => item.ItemName == name);
                    var inventory = player.MyInv;
                    var slots = inventory.StoredSlots.Where(slot => slot && !slot.TrashSlot).Take(7)
                        .Concat(new[] { inventory.MH }).ToArray();
                    var moloraiAxe = Named("Molorai Axe");
                    var stack = catalog.First(item => item.Stackable && item.RequiredSlot == Item.SlotType.General && item.TeachSpell);
                    var before = slots.Select(slot => (slot.MyItem, slot.Quantity)).ToArray();
                    var sample = new[]
                    {
                        (Named("Whipsword"), 21, 1),
                        (Named("Vinewrapped Vambracers"), 25, 1),
                        (moloraiAxe, EquipmentFusion.StandardQuality(10), EquipmentFusion.StandardQuality(10)),
                        (moloraiAxe, 27, 27), // A valid +7 Ascended encoding can also match an old raw roll.
                        (moloraiAxe, EquipmentFusion.BlessedQuality, EquipmentFusion.BlessedQuality),
                        (moloraiAxe, EquipmentFusion.AscendedQuality, EquipmentFusion.AscendedQuality),
                        (stack, 75, 75),
                        (Named("Hardened Sceptre"), 75, 1)
                    };
                    try
                    {
                        for (int i = 0; i < slots.Length; i++)
                            (slots[i].MyItem, slots[i].Quantity) = (sample[i].Item1, sample[i].Item2);
                        inventory.UpdatePlayerInventory();
                        for (int i = 0; i < slots.Length; i++)
                            if (slots[i].MyItem != sample[i].Item1 || slots[i].Quantity != sample[i].Item3)
                                throw new InvalidOperationException($"Unexpected owned quality for {sample[i].Item1.ItemName}.");
                        Log("PASS Backpack Whipsword +21 and Vinewrapped Vambracers +25 and equipped Hardened Sceptre +75 reverted to base. Valid ranks, native qualities and stack count 75 were preserved.");
                    }
                    finally
                    {
                        for (int i = 0; i < slots.Length; i++)
                            (slots[i].MyItem, slots[i].Quantity) = before[i];
                        inventory.UpdatePlayerInventory();
                    }
                }
                var axe = Item.SlotType.Primary;
                Func<int> unexpectedRoll = () => throw new InvalidOperationException("Unexpected secondary quality roll.");
                if (Enumerable.Range(1, 94).Any(roll => DungeonClear.ResolveRewardQuality(axe, roll, unexpectedRoll) != 1)
                    || DungeonClear.ResolveRewardQuality(axe, 0, unexpectedRoll) != EquipmentFusion.BlessedQuality
                    || DungeonClear.ResolveRewardQuality(Item.SlotType.General, 99, unexpectedRoll) != 1)
                    throw new InvalidOperationException("Ordinary or Blessed quality did not match the native window.");
                var upgrades = new[] { (0, 5), (1, 4), (4, 4), (5, 3), (14, 3), (15, 2), (49, 2), (50, 1), (199, 1) };
                if (upgrades.Any(pair => DungeonClear.ResolveRewardQuality(axe, 95, () => pair.Item1) != EquipmentFusion.StandardQuality(pair.Item2)))
                    throw new InvalidOperationException("A rare upgrade roll did not match the native window.");
                Log("PASS Raw rolls 20 and 27 remain base gear. Native Blessed and +1 to +5 thresholds match the loot window.");
                int originalTier = progression.Difficulty;
                var rand = UnityEngine.Random.state;
                try
                {
                    UnityEngine.Random.InitState(758);
                    foreach (int difficulty in new[] { 0, 1, 10 })
                    {
                        SetTier(difficulty);
                        var rewards = new List<(Item Item, int Quality)>();
                        foreach (var enemy in byFamily)
                        {
                            var loot = enemy.GetComponent<LootTable>();
                            var items = loot.ActualDrops;
                            var qualities = loot.ActualDropsQual;
                            for (int repeat = 0; repeat < 30; repeat++)
                                DungeonClear.Reroll(loot, difficulty, rewards);
                            if (!ReferenceEquals(items, loot.ActualDrops) || !ReferenceEquals(qualities, loot.ActualDropsQual))
                                throw new InvalidOperationException("A chest reroll replaced the original corpse loot.");
                        }
                        var gear = rewards.Where(entry => EquipmentFusion.CanFuse(entry.Item)).ToArray();
                        var tierGear = gear.Where(entry => entry.Item.Id.StartsWith("ar_krk_", StringComparison.Ordinal)).ToArray();
                        if (gear.Length == 0 || gear.Any(entry => EquipmentFusion.RankOf(entry.Quality) is < 0 or > 5)
                            || (difficulty == 0 && tierGear.Length != 0)
                            || (difficulty > 0 && (tierGear.Length == 0 || tierGear.Any(entry =>
                                entry.Item.Id.Split('_')[3] != difficulty.ToString() || entry.Quality != 1))))
                            throw new InvalidOperationException($"Unexpected chest gear for Tier {difficulty}.");
                        Log($"PASS Tier {difficulty} · {byFamily.Length * 30} real loot-table rerolls, {gear.Length} equipment rewards, {tierGear.Length} tier-specific pieces.");
                    }
                }
                finally
                {
                    UnityEngine.Random.state = rand;
                    SetTier(originalTier);
                }
                Log("COMPLETE");
                yield break;
            }
            if (tomb || bonepits)
            {
                if (Environment.GetEnvironmentVariable("AR_IMPACT_MASTERY_TEST") == "1")
                {
                    SetTier(1);
                    foreach (var step in VerifyAutoImpacts(player, enemies, Log)) yield return step;
                    var selection = FusionGameplay.VerifyKeystoneMasteryDisplay(player, path, Log);
                    AscendantRealmsPlugin.ShowMasteryFixture(selection.Branch, selection.Node);
                    yield return new WaitForSecondsRealtime(.6f);
                    ScreenCapture.CaptureScreenshot(Path.Combine(Directory.GetParent(Application.dataPath).FullName, "Keystone-mastery-panel.png"));
                    yield return new WaitForSecondsRealtime(.5f);
                    Log("COMPLETE");
                    yield break;
                }
                if (Environment.GetEnvironmentVariable("AR_CRIT_AURA_TEST") == "1")
                {
                    foreach (var step in VerifyCritAura(player, path, Log)) yield return step;
                    Log("COMPLETE");
                    yield break;
                }
                if (Environment.GetEnvironmentVariable("AR_BONEPITS_WORN_TEST") == "1")
                {
                    foreach (var step in VerifyDungeonWorn(player, Log)) yield return step;
                    Log("COMPLETE");
                    yield break;
                }
                if (Environment.GetEnvironmentVariable("AR_BONEPITS_WORN_AUDIT") == "1")
                {
                    foreach (var group in GameData.ItemDB.ItemDB.Where(item => item && item.WornEffect)
                        .GroupBy(item => item.WornEffect.Id).OrderBy(group => group.First().WornEffect.SpellName))
                    {
                        var effect = group.First().WornEffect;
                        Log($"WORN {effect.Id} {effect.SpellName} · AC {effect.AC}, HP {effect.HP}, mana {effect.Mana}, healing {effect.TargetHealing}, MR {effect.MR}, ER {effect.ER}, PR {effect.PR}, VR {effect.VR}, thorns {effect.DamageShield} · {group.First().ItemName}");
                    }
                    Log("COMPLETE");
                    yield break;
                }
                foreach (var npc in enemies.GroupBy(n => n.NPCName).Select(group => group.First()).OrderBy(n => n.NPCName))
                {
                    var stats = npc.GetComponent<Stats>();
                    var loot = npc.GetComponent<LootTable>();
                    Log($"TOMB {npc.NPCName} Lv{stats?.Level} bossxp {npc.GetComponent<Character>()?.BossXp} guaranteed {loot.GuaranteeOneDrop?.Count} · " +
                        string.Join(", ", new[] { loot.GuaranteeOneDrop, loot.CommonDrop, loot.UncommonDrop, loot.RareDrop, loot.LegendaryDrop, loot.UltraRareDrop }
                            .Where(pool => pool != null).SelectMany(pool => pool).Where(item => item).Distinct().Select(item => item.ItemName)));
                }
                if (tomb) foreach (var step in VerifyIslandTomb(player, enemies, SetTier, Log)) yield return step;
                if (bonepits)
                {
                    if (Environment.GetEnvironmentVariable("AR_BONEPITS_CHEST_ONLY") != "1")
                        foreach (var step in VerifyBonepits(player, enemies, SetTier, Log)) yield return step;
                    SetTier(10);
                    foreach (var step in VerifyChest(player, enemies, Log, bonepits: true)) yield return step;
                }
                Log("COMPLETE");
                yield break;
            }
            if (Environment.GetEnvironmentVariable("AR_DUNGEON_CLEAR") == "1")
            {
                int clearTier = int.TryParse(Environment.GetEnvironmentVariable("AR_DUNGEON_CLEAR_TIER"), out int requested)
                    && requested >= 0 && requested <= 10 ? requested : 4;
                SetTier(clearTier);
                Log($"Controlled clearance and reward check at Heroic Tier {clearTier}");
                foreach (var step in VerifyChest(player, enemies, Log)) yield return step;
                Log("COMPLETE");
                yield break;
            }
            void Roll(LootTable loot, int seed)
            {
                loot.ActualDrops.Clear();
                loot.ActualDropsQual.Clear();
                UnityEngine.Random.InitState(seed);
                initLoot.Invoke(loot, null);
            }
            SetTier(0);
            foreach (var npc in byFamily)
            {
                var loot = npc.GetComponent<LootTable>();
                Log($"ROSTER {npc.NPCName} · {DungeonLoot.Sources(loot).Length} gear entries · {loot.NumberOfGuaranteedDrops} guaranteed");
                if (npc.NPCName == "Molorai Brewmistress" || npc.NPCName == "Molorai Archmage")
                    Log("POOLS " + string.Join(" / ", new[] { loot.GuaranteeOneDrop, loot.CommonDrop, loot.UncommonDrop,
                        loot.RareDrop, loot.LegendaryDrop, loot.UltraRareDrop }.Where(list => list != null)
                        .SelectMany(list => list).Where(item => item).Select(item => $"{item.ItemName}:{item.RequiredSlot}:{item.Id}")));
            }
            var allIds = new HashSet<string>();
            var allIcons = new HashSet<ulong>();
            var allProfiles = new HashSet<string>(StringComparer.Ordinal);
            var gearByTier = new Dictionary<int, Item[]>();
            string manifest = Path.ChangeExtension(path, ".csv");
            File.WriteAllText(manifest, "Tier,Source,Original gear,Heroic gear,Slot,Classes,Level,Damage,AC,HP,Mana,Effect,Chance,ID" + Environment.NewLine);
            string Csv(string value) => "\"" + value.Replace("\"", "\"\"") + "\"";
            var guard = byFamily.First(n => n.NPCName == "Molorai Militia Warrior").GetComponent<Stats>();
            var boss = byFamily.First(n => n.NPCName == "Overseer Orlok").GetComponent<Stats>();
            for (int tier = 1; tier <= 10; tier++)
            {
                SetTier(tier);
                yield return null;
                var drops = new HashSet<Item>();
                foreach (var npc in byFamily)
                {
                    var loot = npc.GetComponent<LootTable>();
                    int seed = 0;
                    var source = DungeonLoot.Sources(loot);
                    foreach (var original in source)
                    {
                        Roll(loot, seed++);
                        int projected = loot.ActualDrops.Count;
                        loot.ActualDrops.Add(original);
                        loot.ActualDropsQual.Add(1);
                        var normal = (Item1: loot.ActualDrops.ToArray(), Item2: loot.ActualDropsQual.ToArray());
                        DungeonLoot.PreviewRolledGearCatalog(loot, tier);
                        if (loot.ActualDrops.Count != normal.Item1.Length || loot.ActualDropsQual.Count != normal.Item2.Length)
                            throw new InvalidOperationException("Krakengard loot changed the roll count.");
                        for (int i = 0; i < loot.ActualDrops.Count; i++)
                        {
                            var item = loot.ActualDrops[i];
                            if (item == normal.Item1[i]) continue;
                            if (!item.Id.Split('_')[3].Equals(tier.ToString()) || loot.ActualDropsQual[i] != 1
                                || GameData.ItemDB.GetItemByID(item.Id) != item || item.ItemIcon == null)
                                throw new InvalidOperationException("Krakengard gear did not resolve with the right tier, icon, or base quality.");
                            drops.Add(item);
                            if (i == projected)
                            {
                                var effect = KrakenEffect(item);
                                File.AppendAllText(manifest, string.Join(",", tier, Csv(npc.NPCName), Csv(original.ItemName), Csv(item.ItemName),
                                    item.RequiredSlot, Csv(string.Join("/", item.Classes.Select(kind => kind.name))), item.ItemLevel,
                                    item.WeaponDmg, item.AC, item.HP, item.Mana, Csv(effect.Spell?.SpellName ?? ""),
                                    FormattableString.Invariant($"{effect.Chance:0.##}"), Csv(item.Id)) + Environment.NewLine);
                            }
                        }
                    }
                }
                foreach (var item in drops)
                {
                    if (!allIds.Add(item.Id)) throw new InvalidOperationException("An item appeared in two tiers.");
                    if (!allIcons.Add(KrakenIconHash(item.ItemIcon)))
                        throw new InvalidOperationException("Repeated icon pixels on " + item.ItemName);
                    if (!allProfiles.Add(KrakenStatProfile(item)))
                        throw new InvalidOperationException("Repeated equipment profile on " + item.ItemName);
                }
                var classes = drops.SelectMany(item => item.Classes).Select(c => c.name).Distinct().OrderBy(c => c).ToArray();
                if (classes.Length != 7) throw new InvalidOperationException("A class has no gear at Tier " + tier);
                var weapons = drops.Where(item => item.WeaponDmg > 0 || item.Instrument)
                    .SelectMany(item => item.Classes).Select(c => c.name).Distinct().OrderBy(c => c).ToArray();
                if (weapons.Length != 7) throw new InvalidOperationException($"Weapon coverage at Tier {tier}: {string.Join(", ", weapons)}");
                gearByTier.Add(tier, drops.ToArray());
                Log($"PASS Tier {tier} · {drops.Count} distinct gear items across {byFamily.Length} live families · {string.Join(", ", classes)} · warrior HP {guard.CurrentMaxHP} · Orlok HP {boss.CurrentMaxHP}");
            }
            bool equipmentAudit = Environment.GetEnvironmentVariable("AR_KRAKENGARD_EQUIP") == "1";
            if (equipmentAudit || Environment.GetEnvironmentVariable("AR_KRAKENGARD_RELICS") == "1")
            {
                VerifyKrakengardShowcase(Log);
                Log($"PASS {allIds.Count} native source entries had distinct icon pixels and combat-stat profiles.");
                SetTier(1);
                if (equipmentAudit)
                    foreach (var step in VerifyDungeonEquipment(player, enemies, KrakenEquipmentCatalog(gearByTier, Log),
                        Log, tomb: false)) yield return step;
                foreach (var step in VerifyKrakengardProc(player, enemies, Log)) yield return step;
                Log("COMPLETE");
                yield break;
            }
            if (Environment.GetEnvironmentVariable("AR_KRAKENGARD_COMBAT") == "1")
            {
                gearByTier[0] = byFamily.SelectMany(npc => DungeonLoot.Sources(npc.GetComponent<LootTable>())).Distinct().ToArray();
                int firstCombatTier = Environment.GetEnvironmentVariable("AR_KRAKENGARD_T10_ONLY") == "1" ? 10 : 1;
                for (int tier = firstCombatTier; tier <= 10; tier++)
                {
                    SetTier(tier);
                    using (FusionGameplay.KrakengardBenchmarkProfile(player, progression, tier, path, Log))
                        foreach (var step in Fight(player, enemies, gearByTier[tier - 1], tier, Log)) yield return step;
                }
                Log("COMPLETE");
                yield break;
            }
            if (int.TryParse(Environment.GetEnvironmentVariable("AR_KRAKENGARD_PARTY"), out int partyTier)
                && partyTier >= 6 && partyTier <= 10)
            {
                SetTier(partyTier);
                using (FusionGameplay.KrakengardBenchmarkProfile(player, progression, partyTier, path, Log))
                    foreach (var step in PartyRun(player, gearByTier[partyTier - 1], partyTier, Log)) yield return step;
                Log("COMPLETE");
                yield break;
            }
            var caster = player.Myself;
            caster.Invulnerable = true;
            SetTier(1);
            var overseer = boss.Myself;
            var bossLoot = overseer.GetComponent<LootTable>();
            Roll(bossLoot, 46);
            var originalBossLoot = bossLoot.ActualDrops.ToArray();
            overseer.MagicDamageMe(boss.CurrentMaxHP * 10, true, GameData.DamageType.Magic, caster, 0f, 0);
            yield return null;
            if (overseer.Alive || !bossLoot.ActualDrops.Any(item => item && item.Id.StartsWith("ar_krk_")))
                throw new InvalidOperationException("Natural Orlok kill failed to produce Heroic gear.");
            Log($"PASS natural Tier 1 Orlok kill · {string.Join(", ", originalBossLoot.Select(item => item.ItemName))} => {string.Join(", ", bossLoot.ActualDrops.Select(item => item.ItemName))}");
            for (int tier = 1; tier <= 10; tier++)
            {
                SetTier(tier);
                var enemy = enemies.Where(n => n.NPCName == "Molorai Militia Warrior")
                    .Select(n => n.GetComponent<Character>()).First(character => character != null && character.Alive
                        && character.isActiveAndEnabled && character.MyStats.CurrentHP > 0);
                var loot = enemy.GetComponent<LootTable>();
                Roll(loot, tier);
                if (!loot.ActualDrops.Any(EquipmentFusion.CanFuse))
                {
                    loot.ActualDrops.Add(DungeonLoot.Sources(loot).First());
                    loot.ActualDropsQual.Add(1);
                }
                for (int attempt = 0; attempt < 4 && enemy.Alive; attempt++)
                {
                    enemy.MagicDamageMe(enemy.MyStats.CurrentMaxHP * 10, true, GameData.DamageType.Magic, caster, 0f, 0);
                    yield return null;
                }
                yield return null;
                if (enemy.Alive || !loot.ActualDrops.Any(item => item && item.Id.StartsWith("ar_krk_")))
                    throw new InvalidOperationException($"Live credited corpse failed at Tier {tier}. Alive {enemy.Alive}, last hit {enemy.LastHitBy == caster}, loot {string.Join(", ", loot.ActualDrops.Select(item => item.ItemName))}");
                Log($"PASS live credited kill Tier {tier} · {string.Join(", ", loot.ActualDrops.Select(item => item.ItemName))}");
            }
            Log("COMPLETE");
        }

        private static IEnumerable<object> VerifyDungeonRespawn(Stats player, Action<string> log)
        {
            var scene = SceneManager.GetActiveScene();
            var actor = player.Myself;
            var exit = UnityEngine.Object.FindObjectsOfType<Zoneline>()
                .Where(line => line.gameObject.scene == scene && line.isActiveAndEnabled && DungeonClear.IsOutdoor(line.DestinationZone))
                .OrderBy(line => (line.transform.position - actor.transform.position).sqrMagnitude).FirstOrDefault();
            if (exit == null) throw new InvalidOperationException("The native Krakengard exterior entrance was not found.");
            string outside = exit.DestinationZone;
            Vector3 landing = exit.LandingPosition;
            GameData.BindZone = "Stowaway";
            GameData.BindLoc = new Vector3(831.25f, 16.46f, 472.7f);
            Vector3 bind = GameData.BindLoc;
            yield return new WaitForSecondsRealtime(1);
            foreach (var step in DieAndRespawn(outside, landing)) yield return step;
            if (GameData.BindZone != "Stowaway" || GameData.BindLoc != bind)
                throw new InvalidOperationException("Dungeon death modified the player's saved bind.");
            log($"PASS The native respawn button landed outside Krakengard in {outside}; the Stowaway bind stayed intact.");

            foreach (var step in DieAndRespawn("Stowaway", bind)) yield return step;
            log("PASS A subsequent outdoor death used the ordinary Stowaway bind.");

            IEnumerable<object> DieAndRespawn(string expectedScene, Vector3 expectedLanding)
            {
                string from = SceneManager.GetActiveScene().name;
                var character = GameData.PlayerStats.Myself;
                character.Invulnerable = false;
                GameData.PlayerStats.CurrentHP = 0;
                float deadline = Time.realtimeSinceStartup + 8;
                while (character.Alive && Time.realtimeSinceStartup < deadline) yield return null;
                if (character.Alive) throw new InvalidOperationException($"The Druid did not die in {from}.");
                var button = GameData.RespawnWindow.GetComponentInChildren<Respawn>(true);
                if (button == null) throw new InvalidOperationException("The native respawn button was not found.");
                button.RespawnPlayer();
                deadline = Time.realtimeSinceStartup + 45;
                while ((GameData.Zoning || SceneManager.GetActiveScene().name == from)
                    && Time.realtimeSinceStartup < deadline) yield return null;
                var revived = GameData.PlayerStats.Myself;
                if (SceneManager.GetActiveScene().name != expectedScene || !revived.Alive || GameData.PlayerStats.CurrentHP <= 0
                    || Vector3.Distance(revived.transform.position, expectedLanding) > 10f)
                    throw new InvalidOperationException($"Respawn from {from} landed in {SceneManager.GetActiveScene().name} "
                        + $"at {revived.transform.position}, expected {expectedScene} at {expectedLanding}.");
            }
        }

        private static IEnumerable<object> VerifyWorldClear(Stats player, string scene, int tier, Action<int> setTier, Action<string> log)
        {
            void Check(bool success, string message)
            {
                if (!success) throw new InvalidOperationException(message);
                log("PASS " + message);
            }

            var clear = typeof(DungeonClear);
            var runField = AccessTools.Field(clear, "run");
            var chestField = AccessTools.Field(clear, "chest");
            var combatant = AccessTools.Method(clear, "Combatant");
            var boss = AccessTools.Method(clear, "Boss");
            var death = AccessTools.Method(typeof(Character), "DoDeath");
            var resetArea = AccessTools.Method(clear, "ResetArea");
            bool testReset = Environment.GetEnvironmentVariable("AR_CLEAR_RESET") == "1";
            var caster = player.Myself;
            caster.Invulnerable = true;
            yield return new WaitForSecondsRealtime(4f);
            var run = (DungeonClearRun)runField.GetValue(null);
            Check(run != null && run.TrashNeeded > 0 && (bool)AccessTools.Field(clear, "outdoor").GetValue(null),
                $"The outdoor {scene} roster is tracked");
            if (testReset)
            {
                var previousNpc = UnityEngine.Object.FindObjectsOfType<NPC>().First(npc => npc.gameObject.scene.name == scene
                    && (bool)combatant.Invoke(null, new object[] { npc }) && !(bool)boss.Invoke(null, new object[] { npc, scene })
                    && npc.GetSpawnPoint() != null && run.Contains(npc.GetSpawnPoint().GetInstanceID()) && npc.GetChar().Alive);
                var spawn = previousNpc.GetSpawnPoint();
                var enemy = previousNpc.GetChar();
                var rosterBuilder = AccessTools.Method(clear, "BuildRoster");
                var beforeDeath = (DungeonClearRun)rosterBuilder.Invoke(null,
                    new object[] { SceneManager.GetActiveScene(), null });
                enemy.MyStats.CurrentHP = 0;
                enemy.LastHitBy = caster;
                death.Invoke(enemy, null);
                Check(!enemy.Alive && run.TrashKills == 1, "The original run credits the first enemy death");
                var rebuild = (DungeonClearRun)rosterBuilder.Invoke(null,
                    new object[] { SceneManager.GetActiveScene(), null });
                Check(rebuild.TrashNeeded == beforeDeath.TrashNeeded && rebuild.Contains(spawn.GetInstanceID()),
                    "A dead enemy still belongs to the clearance roster, with the same required kill count");
                GameData.InCombat = true;
                Check(!(bool)resetArea.Invoke(null, null) && ReferenceEquals(run, runField.GetValue(null)),
                    "Reset is blocked in combat and keeps the existing progress");
                GameData.InCombat = false;
                Check((bool)resetArea.Invoke(null, null), "The area accepts the reset outside combat");
                run = (DungeonClearRun)runField.GetValue(null);
                Check(run.Percent == 0 && run.BossKills == 0 && run.GoldRemaining == 0 && chestField.GetValue(null) == null,
                    "Reset returns the run to 0% without carrying gold or a reward chest across");
                yield return new WaitForSecondsRealtime(1.2f);
                Check(spawn.SpawnedNPC != null && spawn.SpawnedNPC != previousNpc && spawn.SpawnedNPC.GetChar().Alive,
                    "The dead enemy respawns through its native spawn point");
                Check(previousNpc != null && !previousNpc.GetChar().Alive, "The original corpse stays available for ordinary loot");
                run = (DungeonClearRun)runField.GetValue(null);
            }
            var targets = UnityEngine.Object.FindObjectsOfType<NPC>()
                .Where(npc => npc.gameObject.scene.name == scene && (bool)combatant.Invoke(null, new object[] { npc }))
                .OrderBy(npc => (bool)boss.Invoke(null, new object[] { npc, scene }))
                .Select(npc => npc.GetComponent<Character>()).Where(enemy => enemy != null && enemy.Alive).ToArray();
            log($"ROSTER {run.Bosses} bosses, {run.TrashNeeded} regular kills required");
            Check(HeroicRewards.ActiveTier == tier && (int)AccessTools.Field(clear, "tier").GetValue(null) == tier,
                $"The player and the clearance run are both at Tier {tier}");
            Check(new[] { 21, 25, 75 }.All(roll => DungeonClear.ResolveRewardQuality(Item.SlotType.Primary, roll,
                () => throw new InvalidOperationException("An ordinary loot roll asked for another random roll.")) == 1),
                "The old raw rolls 21, 25 and 75 all resolve to base equipment");
            var rewards = (List<(Item Item, int Quality)>)AccessTools.Field(clear, "Rewards").GetValue(null);
            var lootSamples = targets.GroupBy(enemy => enemy.MyNPC.NPCName)
                .Select(group => group.First().GetComponent<LootTable>()).ToArray();
            if (tier == 10)
            {
                var previousRandom = UnityEngine.Random.state;
                int[] RareCount(int sampleTier)
                {
                    setTier(sampleTier);
                    var counts = new int[2];
                    var rolled = new List<(Item Item, int Quality)>();
                    foreach (var loot in lootSamples)
                    {
                        var rare = new HashSet<Item>((loot.RareDrop ?? new List<Item>())
                            .Concat(loot.LegendaryDrop ?? new List<Item>()).Concat(loot.UltraRareDrop ?? new List<Item>()));
                        for (int seed = 0; seed < 100; seed++)
                        {
                            UnityEngine.Random.InitState(seed);
                            rolled.Clear();
                            DungeonClear.Reroll(loot, sampleTier, rolled);
                            if (rolled.Any(entry => EquipmentFusion.CanFuse(entry.Item)
                                && EquipmentFusion.RankOf(entry.Quality) is < 0 or > 5))
                                throw new InvalidOperationException($"Tier {sampleTier} produced an invalid chest equipment rank.");
                            counts[0] += rolled.Count;
                            counts[1] += rolled.Count(entry => rare.Contains(entry.Item));
                        }
                    }
                    return counts;
                }
                try
                {
                    var normal = RareCount(0);
                    var heroic = RareCount(10);
                    Check(heroic[1] > normal[1], $"{lootSamples.Length * 100} paired rerolls per difficulty: "
                        + $"Normal {normal[0]} items / {normal[1]} rare-table entries, Tier 10 {heroic[0]} items / {heroic[1]} rare-table entries");
                }
                finally
                {
                    setTier(tier);
                    UnityEngine.Random.state = previousRandom;
                }
            }
            long corpseGold = 0;
            int sources = 0;
            int sharedDrops = 0;
            var sharedPool = new HashSet<Item>();
            void IncludeShared(object owner, params string[] fields)
            {
                foreach (string field in fields)
                {
                    object value = AccessTools.Field(owner.GetType(), field).GetValue(owner);
                    if (value is Item item) sharedPool.Add(item);
                    if (value is IEnumerable<Item> pool) sharedPool.UnionWith(pool);
                }
            }
            IncludeShared(GameData.GM, "CommonWorldItems", "Sivak", "WorldDropMolds", "Maps", "XPPot",
                "InertDiamond", "PlanarShard", "Empty2", "CrystallizedBalance", "Planar");
            IncludeShared(GameData.Misc, "EssenceOfAmarion", "Masks", "MoloraiMask");
            UnityEngine.Random.InitState(758);
            foreach (var enemy in targets)
            {
                bool isBoss = (bool)boss.Invoke(null, new object[] { enemy.MyNPC, scene });
                if (run.Complete) break;
                if (!isBoss && run.ClearanceKills >= run.TrashNeeded) continue;
                var loot = enemy.GetComponent<LootTable>();
                int before = rewards.Count;
                enemy.MyStats.CurrentHP = 0;
                enemy.LastHitBy = caster;
                death.Invoke(enemy, null);
                if (!enemy.Alive) corpseGold += Math.Max(0, loot.MyGold);
                if (rewards.Count == before) continue;
                sources++;
                var nativePool = new[] { loot.GuaranteeOneDrop, loot.CommonDrop, loot.UncommonDrop,
                    loot.RareDrop, loot.LegendaryDrop, loot.UltraRareDrop }.Where(pool => pool != null).SelectMany(pool => pool).ToHashSet();
                foreach (var entry in rewards.Skip(before).Where(entry => !nativePool.Contains(entry.Item)))
                {
                    if (!sharedPool.Contains(entry.Item))
                        throw new InvalidOperationException($"{entry.Item.ItemName} was outside the native and shared pools for {enemy.MyNPC.NPCName}.");
                    sharedDrops++;
                }
            }
            var chest = chestField.GetValue(null) as GameObject;
            Check(run.Complete && run.Percent == 100 && chest && chest.GetComponent<ClearanceCoffer>() != null,
                "Actual NPC deaths reach 100% and spawn a world chest");
            Check(rewards.Count > 0 && rewards.All(entry => DungeonClear.EligibleReward(entry.Item)),
                $"All {rewards.Count} chest items came from the correct native loot tables across {sources} kills "
                + $"that yielded items, including {sharedDrops} native shared-world drops");
            var gear = rewards.Where(entry => EquipmentFusion.CanFuse(entry.Item)).ToArray();
            Check(gear.All(entry => EquipmentFusion.RankOf(entry.Quality) is >= 0 and <= 5),
                $"All {gear.Length} equipment rewards have valid rank encodings from Base through +5");
            var window = GameData.ItemInfoWindow;
            var close = AccessTools.DeclaredMethod(typeof(ItemInfoWindow), "CloseItemWindow");
            var title = (TMPro.TMP_Text)AccessTools.Field(typeof(ItemInfoWindow), "ItemName").GetValue(window);
            void CheckTitle(Item item, int quality)
            {
                close.Invoke(window, null);
                window.DisplayItem(item, new Vector2(Screen.width * .4f, Screen.height * .6f), quality, player.MyInv);
                var match = System.Text.RegularExpressions.Regex.Match(title.text, @" \+(\d+)(?: Blessed| Ascended)?$");
                int shown = match.Success ? int.Parse(match.Groups[1].Value) : 0;
                if (!title.text.StartsWith(item.ItemName, StringComparison.Ordinal) || shown != EquipmentFusion.RankOf(quality))
                    throw new InvalidOperationException($"Unexpected tooltip for {item.ItemName}: {title.text} (quality {quality}).");
            }
            foreach (var entry in gear) CheckTitle(entry.Item, entry.Quality);
            close.Invoke(window, null);
            log($"PASS All {gear.Length} native tooltips show their actual equipment rank");
            Check(corpseGold > 0 && run.GoldRemaining == corpseGold / 2,
                $"The chest grants {run.GoldRemaining} of {corpseGold} corpse gold");
            caster.transform.position = chest.transform.position + Vector3.up;
            Physics.SyncTransforms();
            GameData.InCombat = false;
            Check((bool)AccessTools.Method(clear, "Open").Invoke(null, null), "The Druid can open the outdoor chest");
            int wallet = player.MyInv.Gold;
            var takeGold = AccessTools.Method(clear, "TakeGold");
            Check((bool)takeGold.Invoke(null, null)
                && player.MyInv.Gold == wallet + corpseGold / 2 && run.GoldRemaining == 0,
                $"The wallet credited exactly {player.MyInv.Gold - wallet} gold");
            Check(!(bool)takeGold.Invoke(null, null) && player.MyInv.Gold == wallet + corpseGold / 2,
                "A second claim cannot pay the same gold twice");
            int start = rewards.Count;
            var reward = gear.Length > 0 ? gear.OrderByDescending(entry => EquipmentFusion.RankOf(entry.Quality)).First() : rewards[0];
            int index = rewards.IndexOf(reward);
            var existing = player.MyInv.StoredSlots.Where(slot => slot.MyItem == reward.Item).ToHashSet();
            Check((bool)AccessTools.Method(clear, "Take").Invoke(null, new object[] { index }) && rewards.Count == start - 1,
                "A rerolled item transfers to the real inventory");
            if (gear.Length > 0)
            {
                var added = player.MyInv.StoredSlots.FirstOrDefault(slot => slot.MyItem == reward.Item && !existing.Contains(slot));
                Check(added != null && added.Quantity == reward.Quality, "The backpack preserves the chest item's equipment rank");
                CheckTitle(added.MyItem, added.Quantity);
                log($"PASS Looted backpack tooltip: {title.text}");
                close.Invoke(window, null);
            }
            if (testReset)
            {
                Check((bool)resetArea.Invoke(null, null), "A completed area can restart with unclaimed chest loot");
                var fresh = (DungeonClearRun)runField.GetValue(null);
                Check(fresh.Percent == 0 && fresh.GoldRemaining == 0 && rewards.Count == 0,
                    "Restarting a complete run discards unclaimed chest rewards and resets the meter");
                yield return null;
                Check(!chest, "The previous clearance chest is removed");
                yield break;
            }
            DungeonClear.Reset();
            yield return null;
            Check(!chest && runField.GetValue(null) == null, "Run reset removes the outdoor chest and its progress");
        }

        private static IEnumerable<object> VerifyChest(Stats player, NPC[] enemies, Action<string> log,
            bool tomb = false, bool bonepits = false)
        {
            void Check(bool success, string text)
            {
                if (!success) throw new InvalidOperationException(text);
                log("PASS " + text);
            }
            var model = new DungeonClearRun();
            model.Register(1, "First boss");
            model.Register(2, "Second boss");
            for (int key = 3; key <= 12; key++) model.Register(key, null);
            for (int key = 3; key <= 9; key++) model.Kill(key, 1, key, null);
            Check(model.TrashNeeded == 8 && !model.Complete && model.Percent == 70, "Only credited kills move the progress bar");
            model.Kill(1, 1, 101, "First boss");
            Check(model.ClearanceKills == 7 && model.BossKills == 1 && model.Percent == 80,
                "The first boss kill counts toward the boss requirement");
            Check(!model.Kill(1, 1, 101, "First boss") && model.Kill(1, 2, 102, "First boss")
                && model.BossRerolls == 2 && model.ClearanceKills == 8 && model.TrashKills == 7 && !model.Complete && model.Percent == 90,
                "A repeat boss kill replaces one regular kill, earns a reroll and cannot replace a missing boss");
            model.Register(13, "FIRST BOSS");
            model.Kill(13, 1, 104, "FIRST BOSS");
            Check(model.BossRerolls == 3 && model.BossKills == 1 && model.Bosses == 2 && model.Percent == 90 && !model.Complete,
                "A boss respawned at a different spawn point earns a reroll without adding another required boss");
            model.Kill(2, 1, 103, "Second boss");
            Check(model.Complete && model.Percent == 100, "All required bosses and enough clearance kills reach 100%");
            model.Register(14, "Second boss");
            model.Kill(14, 1, 105, "Second boss");
            Check(model.Complete && model.BossKills == 2 && model.Bosses == 2 && model.BossRerolls == 5,
                "Another boss kill after completion leaves the boss count and percentage unchanged");

            var runField = AccessTools.Field(typeof(DungeonClear), "run");
            var chestField = AccessTools.Field(typeof(DungeonClear), "chest");
            var rewardsField = AccessTools.Field(typeof(DungeonClear), "Rewards");
            var bossMethod = AccessTools.Method(typeof(DungeonClear), "Boss");
            var combatant = AccessTools.Method(typeof(DungeonClear), "Combatant");
            var openMethod = AccessTools.Method(typeof(DungeonClear), "Open");
            var takeMethod = AccessTools.Method(typeof(DungeonClear), "Take");
            var closeMethod = AccessTools.Method(typeof(DungeonClear), "Close");
            var deathMethod = AccessTools.Method(typeof(Character), "DoDeath");
            var caster = player.Myself;
            caster.Invulnerable = true;
            string scene = bonepits ? DungeonLoot.BonepitsScene : tomb ? DungeonLoot.IslandTombScene : "Krakengard";
            if (!tomb && !bonepits) VerifyKrakengardRarity(log);
            yield return new WaitForSecondsRealtime(4f);
            var live = (DungeonClearRun)runField.GetValue(null);
            Check(live != null && live.Bosses >= (bonepits ? 2 : 3) && live.TrashNeeded > 10,
                "Native dungeon roster includes bosses and trash");
            if (bonepits) Check(live.Bosses == 2, "Both Bonepits bosses count toward clearance");
            if (tomb) Check(live.Bosses == 4, "The four story bosses count toward Island Tomb clearance");
            log($"ROSTER {live.Bosses} bosses · {live.TrashNeeded} trash required");
            var targets = UnityEngine.Object.FindObjectsOfType<NPC>().Where(npc => npc.gameObject.scene.name == scene
                && (bool)combatant.Invoke(null, new object[] { npc }))
                .OrderBy(npc => (bool)bossMethod.Invoke(null, new object[] { npc, scene }))
                .ThenBy(npc => npc.NPCName == (tomb ? "Ghost of Wyland Sercher" : "Molorai Captain Sigrid"))
                .Select(npc => npc.GetComponent<Character>()).Where(enemy => enemy != null && enemy.Alive && enemy.MyStats.CurrentHP > 0).ToArray();
            var native = targets[0].GetComponent<LootTable>();
            var originalLoot = native.ActualDrops.ToArray();
            var originalQualities = native.ActualDropsQual.ToArray();
            int originalGold = native.MyGold;
            var rerolled = new List<(Item Item, int Quality)>();
            DungeonClear.Reroll(native, HeroicRewards.ActiveTier, rerolled);
            Check(originalLoot.SequenceEqual(native.ActualDrops) && originalQualities.SequenceEqual(native.ActualDropsQual)
                && native.MyGold == originalGold, "Native reroll preserves corpse items, quality, and gold");
            long totalCorpseGold = 0;
            void Defeat(Character enemy)
            {
                for (int attempt = 0; attempt < 3 && enemy.Alive; attempt++)
                {
                    enemy.MyStats.CurrentHP = 0;
                    enemy.LastHitBy = caster;
                    deathMethod.Invoke(enemy, null);
                }
                if (!enemy.Alive) totalCorpseGold += Math.Max(0, enemy.GetComponent<LootTable>().MyGold);
            }
            string repeatName = bonepits ? "Zashlyn Bloodbane" : tomb ? "Mourning" : "Overseer Orlok";
            var bossToRepeat = targets.First(enemy => enemy.MyNPC.NPCName == repeatName);
            var bossSpawn = (SpawnPoint)AccessTools.Field(typeof(NPC), "MySpawnPoint").GetValue(bossToRepeat.MyNPC);
            var bossLoot = bossToRepeat.GetComponent<LootTable>();
            AccessTools.Method(typeof(LootTable), "InitLootTable").Invoke(bossLoot, null);
            Defeat(bossToRepeat);
            int beforeRespawn = live.BossRerolls, distinctBosses = live.BossKills, previousClearance = live.ClearanceKills;
            Check(beforeRespawn == 1 && distinctBosses == 1, $"{repeatName}'s first kill earned one chest reroll");
            AccessTools.Method(typeof(SpawnPoint), "SpawnNPC").Invoke(bossSpawn, new object[] { true });
            yield return null;
            var rebornBoss = bossSpawn.SpawnedNPC?.GetComponent<Character>();
            Check(rebornBoss != null && rebornBoss != bossToRepeat && rebornBoss.Alive
                && rebornBoss.MyNPC.NPCName == repeatName, $"The native spawn point respawned {repeatName} in the same visit");
            Defeat(rebornBoss);
            Check(live.BossRerolls == beforeRespawn + 1 && live.BossKills == distinctBosses && live.ClearanceKills == previousClearance + 1,
                "The second boss kill advanced clearance and earned another reroll while the distinct boss count stayed at one");
            if (Environment.GetEnvironmentVariable("AR_DUNGEON_METER_CAPTURE") == "1")
            {
                if (NavMesh.SamplePosition(rebornBoss.transform.position + 3f * Vector3.forward, out var stand, 6f, NavMesh.AllAreas))
                    caster.transform.position = stand.position + .2f * Vector3.up;
                Physics.SyncTransforms();
                yield return new WaitForSecondsRealtime(.8f);
                string path = Path.Combine(Directory.GetParent(Application.dataPath).FullName, "Dungeon-clear-meter.png");
                ScreenCapture.CaptureScreenshot(path);
                yield return new WaitForSecondsRealtime(.5f);
            }
            foreach (var step in VerifyGearBeam(rebornBoss, log, tomb, bonepits)) yield return step;
            bool capture = Environment.GetEnvironmentVariable("AR_KRAKENGARD_CAPTURE") == "1";
            foreach (var enemy in targets)
            {
                if (live.Complete) break;
                if (!enemy.Alive) continue;
                bool boss = (bool)bossMethod.Invoke(null, new object[] { enemy.MyNPC, scene });
                if (!boss && live.ClearanceKills >= live.TrashNeeded) continue;
                if (NavMesh.SamplePosition(enemy.transform.position + 3f * Vector3.forward, out var stand, 6f, NavMesh.AllAreas))
                    caster.transform.position = stand.position + .2f * Vector3.up;
                Physics.SyncTransforms();
                GameData.PlayerControl.CurrentTarget = enemy;
                bool finalKill = boss && live.BossKills == live.Bosses - 1 && live.ClearanceKills >= live.TrashNeeded;
                if (capture && finalKill)
                    CaptureChestViews(DungeonClear.ChestPosition(enemy.transform.position, caster.transform.position), caster,
                        "Before-clearance-chest");
                Defeat(enemy);
                if (tomb && enemy.MyNPC.NPCName == "Ghost of Wyland Sercher")
                {
                    var corpse = enemy.GetComponent<LootTable>();
                    Check(corpse.ActualDrops.Count(item => item && item.Id.StartsWith("ar_itb_", StringComparison.Ordinal)) == 1,
                        "Wyland's native Heroic corpse has exactly one authored boss relic");
                }
                if (capture && finalKill && chestField.GetValue(null) is GameObject spawned)
                    CaptureChestViews(spawned.transform.position, caster, "Clearance-chest-spawned");
            }
            Check(live.Complete && chestField.GetValue(null) is GameObject && live.TrashKills == live.TrashNeeded - 1,
                $"Native deaths unlocked the chest at {live.BossKills}/{live.Bosses} bosses with {live.TrashKills} regular kills and {live.RepeatBossKills} repeat boss kill");
            Check(totalCorpseGold > 0 && live.GoldRemaining == totalCorpseGold / 2,
                $"Chest gold is {live.GoldRemaining:N0}, half of {totalCorpseGold:N0} original corpse gold rounded down across the run");
            var chest = (GameObject)chestField.GetValue(null);
            Check(chest.GetComponent<ClearanceCoffer>() != null && chest.GetComponentsInChildren<MeshRenderer>().Length == 3,
                "The clearance coffer uses a three-dimensional body and hinged lid");
            var rewards = (List<(Item Item, int Quality)>)rewardsField.GetValue(null);
            Check(rewards.Count > 0 && rewards.All(entry => DungeonClear.EligibleReward(entry.Item)), $"Rolled {rewards.Count} eligible items into the chest");
            caster.transform.position = chest.transform.position + Vector3.up;
            Physics.SyncTransforms();
            bool originalCombat = GameData.InCombat;
            try
            {
                GameData.InCombat = true;
                Check(!(bool)openMethod.Invoke(null, null), "In-combat Druid cannot open the chest");
                GameData.InCombat = false;
                Check((bool)openMethod.Invoke(null, null), "Nearby out-of-combat interaction opens the chest");
                yield return new WaitForSecondsRealtime(.55f);
                Check(Mathf.Abs(Mathf.DeltaAngle(0f, chest.transform.Find("Hinged lid").localEulerAngles.x)) >= 60f,
                    "Opening the coffer rotates its lid in the dungeon");
                if (capture)
                {
                    if (NavMesh.SamplePosition(chest.transform.position - chest.transform.forward * 3f, out var stand, 1f, NavMesh.AllAreas))
                        caster.transform.position = stand.position + .2f * Vector3.up;
                    CaptureChestViews(chest.transform.position, caster, "Clearance-coffer-open");
                }
                int initial = rewards.Count;
                if (bonepits)
                {
                    // The nearby uncleared trash can re-enter combat while the lid animates.
                    caster.transform.position = chest.transform.position + .2f * Vector3.up;
                    Physics.SyncTransforms();
                    GameData.InCombat = false;
                    Check((bool)openMethod.Invoke(null, null), "The Druid can open the chest once clear of renewed combat");
                }
                var claimed = rewards[0].Item;
                bool taken = (bool)takeMethod.Invoke(null, new object[] { 0 });
                if (!taken) log($"CLAIM {claimed.ItemName} · combat {GameData.InCombat} · zoning {GameData.Zoning} · distance "
                    + $"{Vector3.Distance(caster.transform.position, chest.transform.position):F2} m · backpack slots "
                    + $"{GameData.PlayerInv.StoredSlots.Count(slot => slot.MyItem == GameData.PlayerInv.Empty)}");
                Check(taken && rewards.Count == initial - 1, "The chest transfers an item through the native inventory");
                closeMethod.Invoke(null, null);
                Check(!(bool)takeMethod.Invoke(null, new object[] { 0 }), "Closed chest cannot transfer rewards");
                Check((bool)openMethod.Invoke(null, null), "The nearby Druid can reopen the chest");
                rewards.RemoveRange(1, rewards.Count - 1);
                Check((bool)takeMethod.Invoke(null, new object[] { 0 }) && rewards.Count == 0,
                    "Taking the final item leaves only the gold");
                closeMethod.Invoke(null, null);
                Check((bool)openMethod.Invoke(null, null), "Unclaimed gold keeps the chest available after the last item is taken");
                var takeGold = AccessTools.DeclaredMethod(typeof(DungeonClear), "TakeGold");
                int wallet = GameData.PlayerInv.Gold;
                long payout = live.GoldRemaining;
                try
                {
                    Check((bool)takeGold.Invoke(null, null) && GameData.PlayerInv.Gold == wallet + payout && live.GoldRemaining == 0,
                        $"The chest paid exactly {payout:N0} gold into the inventory");
                    Check(!(bool)takeGold.Invoke(null, null) && GameData.PlayerInv.Gold == wallet + payout,
                        "A second claim cannot pay the same gold twice");
                }
                finally { GameData.PlayerInv.Gold = wallet; }
                closeMethod.Invoke(null, null);
                yield return null;
                beforeRespawn = live.BossRerolls;
                AccessTools.Method(typeof(SpawnPoint), "SpawnNPC").Invoke(bossSpawn, new object[] { true });
                yield return null;
                var nextBoss = bossSpawn.SpawnedNPC?.GetComponent<Character>();
                Check(nextBoss != null && nextBoss != rebornBoss && nextBoss.Alive,
                    $"{repeatName} respawned again after the chest was emptied");
                Defeat(nextBoss);
                Check(live.BossRerolls == beforeRespawn + 1 && live.Complete && rewards.Count > 0
                    && chestField.GetValue(null) is GameObject refreshed && refreshed,
                    "A later boss kill rolls new rewards and respawns the emptied chest");
            }
            finally { GameData.InCombat = originalCombat; }
        }

        private static IEnumerable<object> Fight(Stats player, NPC[] enemies, Item[] gear, int targetTier, Action<string> log)
        {
            var inventory = GameData.PlayerInv;
            var saved = inventory.EquipmentSlots.Select(slot => (Slot: slot, Item: slot.MyItem, Rank: slot.Quantity)).ToArray();
            var slotType = AccessTools.FieldRefAccess<ItemIcon, Item.SlotType>("ThisSlotType");
            var caster = player.Myself;
            bool originalAlive = caster.Alive;
            int originalHealth = player.CurrentHP;
            int originalMana = player.CurrentMana;
            var startPosition = caster.transform.position;
            float startSpeed = Time.timeScale;
            var used = new HashSet<Item>();
            var foe = enemies.Where(npc => npc && npc.NPCName == "Molorai Militia Warrior")
                .Select(npc => npc.GetComponent<Character>()).Where(character => character != null && character.Alive
                    && character.isActiveAndEnabled && character.MyStats.CurrentHP > 0)
                .OrderBy(character => enemies.Count(other => other && other.transform != character.transform
                    && Vector3.Distance(other.transform.position, character.transform.position) < 14f)).First();
            var excluded = enemies.Where(npc => npc && npc.enabled && npc != foe.MyNPC).ToArray();
            try
            {
                foreach (var npc in excluded) npc.enabled = false;
                foreach (var entry in saved)
                {
                    Item.SlotType slot = slotType(entry.Slot);
                    if (slot == Item.SlotType.Aura) continue;
                    var item = gear.Where(piece => piece.Classes.Contains(player.CharacterClass) && !used.Contains(piece)
                        && (piece.RequiredSlot == slot || slot == Item.SlotType.Primary && piece.RequiredSlot == Item.SlotType.PrimaryOrSecondary))
                        .OrderByDescending(piece => piece.HP + piece.Mana + 3 * piece.AC + 5 * piece.WeaponDmg).FirstOrDefault();
                    entry.Slot.MyItem = item ?? inventory.Empty;
                    entry.Slot.Quantity = 1;
                    if (item != null) used.Add(item);
                }
                inventory.UpdatePlayerInventory();
                player.CalcStats();
                caster.Alive = true;
                player.CurrentHP = player.CurrentMaxHP;
                player.CurrentMana = player.GetCurrentMaxMana();
                int initialHp = player.CurrentHP, initialMana = player.CurrentMana;
                caster.transform.position = foe.transform.position;
                for (int angle = 0; angle < 360; angle += 30)
                {
                    Vector3 trial = foe.transform.position + Quaternion.Euler(0, angle, 0) * Vector3.forward * 3f;
                    if (!NavMesh.SamplePosition(trial, out var stand, 1f, NavMesh.AllAreas)) continue;
                    caster.transform.position = stand.position + .2f * Vector3.up;
                    Physics.SyncTransforms();
                    if (GameData.PlayerControl.CheckLOS(foe)) break;
                }
                caster.transform.rotation = Quaternion.LookRotation(Vector3.ProjectOnPlane(foe.transform.position - caster.transform.position, Vector3.up));
                Physics.SyncTransforms();
                Character tank = null;
                var tankEntry = GameData.SimMngr.Sims.FirstOrDefault(entry => entry != null && entry.simIndex >= 0
                    && !entry.InTutorial && entry.MyAvatar?.GetComponent<Character>() is Character avatar
                    && avatar.Alive && avatar.MyStats.Level >= 9 && avatar.MyStats.CharacterClass.name == "Paladin");
                if (tankEntry == null)
                {
                    var instances = GameData.SimMngr.Sims.Where(entry => entry != null && entry.simIndex >= 0
                        && !entry.InTutorial).ToArray();
                    var classField = typeof(SimPlayerTracking).GetFields(Methods)
                        .FirstOrDefault(field => field.FieldType == typeof(Class));
                    tankEntry = instances.FirstOrDefault(entry => classField?.GetValue(entry) is Class kind && kind.name == "Paladin");
                    if (tankEntry?.MyAvatar == null && tankEntry != null)
                    {
                        GameData.SimMngr.SpawnMeInPlayerZone(tankEntry, "Krakengard", caster.transform.position + Vector3.right * 2f, true);
                        yield return new WaitForSecondsRealtime(1.5f);
                        if (tankEntry.MyAvatar == null) tankEntry.SpawnMeInGame(caster.transform.position + Vector3.right * 2f, tankEntry);
                        yield return new WaitForSecondsRealtime(.8f);
                    }
                }
                if (tankEntry?.MyAvatar != null)
                {
                    if (!GameData.GroupMembers.Contains(tankEntry))
                    {
                        AccessTools.Field(typeof(SimPlayerTracking), "PersonalInvite").SetValue(tankEntry, true);
                        typeof(SimPlayer).GetMethod("AutoAddToGroup", Methods).Invoke(tankEntry.MyAvatar, null);
                        yield return new WaitForSecondsRealtime(.25f);
                    }
                    if (GameData.GroupMembers.Contains(tankEntry))
                    {
                        tank = tankEntry.MyAvatar.GetComponent<Character>();
                        tank.transform.position = caster.transform.position;
                        tank.MyStats.CurrentHP = tank.MyStats.CurrentMaxHP;
                        foe.MyNPC.CurrentAggroTarget = tank;
                        tank.MyNPC.CurrentAggroTarget = foe;
                    }
                }
                bool enabled = foe.MyNPC.enabled;
                foe.MyNPC.enabled = false;
                player.Stunned = false;
                AccessTools.Field(typeof(CastSpell), "CurrentlyCasting")?.SetValue(caster.MySpells, null);
                GameData.PlayerControl.CurrentTarget = caster;
                var spells = caster.MySpells.KnownSpells.Where(spell => spell != null).ToArray();
                var bolt = spells.FirstOrDefault(spell => spell.SpellName == "Magic Bolt");
                var poison = spells.FirstOrDefault(spell => spell.SpellName == "Weak Poison");
                var heal = spells.FirstOrDefault(spell => spell.SpellName == "Major Healing")
                    ?? spells.FirstOrDefault(spell => spell.SpellName == "Healing Light")
                    ?? spells.FirstOrDefault(spell => spell.SpellName == "Minor Healing");
                var lifetap = spells.FirstOrDefault(spell => spell.SpellName == "Theft of Life");
                var preparation = spells.Where(spell => spell.SpellName is "Minor Protection" or "Minor Regeneration").ToArray();
                if (bolt == null || poison == null) throw new InvalidOperationException("The isolated Druid is missing benchmark spells.");
                var vines = spells.FirstOrDefault(spell => spell.SpellName == "Biting Vines");
                Time.timeScale = 6;
                var summon = spells.FirstOrDefault(spell => spell.SpellName == "Summon Cursed Fawn");
                if (summon != null && caster.MySpells.StartSpell(summon, player))
                    yield return new WaitForSeconds(5f);
                foreach (var buff in preparation)
                {
                    if (caster.MySpells.StartSpell(buff, player))
                        yield return new WaitForSeconds(3f);
                }
                var pet = caster.MyCharmedNPC?.GetComponent<Character>();
                foe.MyNPC.enabled = enabled;
                if (pet != null && pet.Alive)
                {
                    if (NavMesh.SamplePosition(foe.transform.position - caster.transform.forward * 2f, out var petFloor, 3f, NavMesh.AllAreas))
                        pet.transform.position = petFloor.position + .15f * Vector3.up;
                    pet.MyNPC.CurrentAggroTarget = foe;
                    if (tank == null) foe.MyNPC.CurrentAggroTarget = pet;
                }
                float start = Time.time;
                int starts = 0, minimumHp = player.CurrentHP, minimumMana = player.CurrentMana;
                while (Time.time - start < 90f && caster.Alive && foe.Alive && player.CurrentMana > 0)
                {
                    GameData.PlayerControl.CurrentTarget = foe;
                    var healTarget = player.CurrentHP < .52f * initialHp ? player
                        : tank != null && tank.Alive && tank.MyStats.CurrentHP < .55f * tank.MyStats.CurrentMaxHP ? tank.MyStats
                        : pet != null && pet.Alive && pet.MyStats.CurrentHP < .55f * pet.MyStats.CurrentMaxHP ? pet.MyStats : null;
                    if (healTarget == player && FusionGameplay.KrakengardCast(6, 19)) starts++;
                    else if (healTarget == player && lifetap != null && caster.MySpells.StartSpell(lifetap, foe.MyStats)) starts++;
                    else if (healTarget != null && heal != null && caster.MySpells.StartSpell(heal, healTarget)) starts++;
                    else if (FusionGameplay.KrakengardCast(8, 19) || FusionGameplay.KrakengardCast(8, 18)
                        || FusionGameplay.KrakengardCast(19, 18)) starts++;
                    else if (starts == 1 && vines != null && caster.MySpells.StartSpell(vines, foe.MyStats)) starts++;
                    else if ((starts == 0 || starts % 7 == 0) && caster.MySpells.StartSpell(poison, foe.MyStats)) starts++;
                    else if (caster.MySpells.StartSpell(bolt, foe.MyStats)) starts++;
                    minimumHp = Math.Min(minimumHp, player.CurrentHP);
                    minimumMana = Math.Min(minimumMana, player.CurrentMana);
                    yield return new WaitForSeconds(.40f);
                }
                minimumHp = Math.Min(minimumHp, player.CurrentHP);
                minimumMana = Math.Min(minimumMana, player.CurrentMana);
                log($"COMBAT T{targetTier - 1} gear into T{targetTier} · {used.Count} pieces · {starts} casts started · " +
                    $"enemy {foe.MyStats.CurrentHP}/{foe.MyStats.CurrentMaxHP} HP · low HP {minimumHp}/{initialHp} · low mana {minimumMana}/{initialMana} · " +
                    $"{(Time.time - start):F1}s · player alive {caster.Alive} · tank {(tank == null ? "unavailable" : $"{tank.MyStats.MyName} {tank.MyStats.CurrentHP}/{tank.MyStats.CurrentMaxHP} HP")} · pet {(pet == null ? "unavailable" : $"{pet.MyStats.MyName} {pet.MyStats.CurrentHP}/{pet.MyStats.CurrentMaxHP} HP")}");
            }
            finally
            {
                Time.timeScale = startSpeed;
                caster.transform.position = startPosition;
                foreach (var npc in excluded) if (npc) npc.enabled = true;
                foreach (var entry in saved)
                {
                    entry.Slot.MyItem = entry.Item;
                    entry.Slot.Quantity = entry.Rank;
                }
                inventory.UpdatePlayerInventory();
                player.CalcStats();
                caster.Alive = originalAlive;
                player.CurrentHP = Math.Min(player.CurrentMaxHP, originalHealth);
                player.CurrentMana = Math.Min(player.GetCurrentMaxMana(), originalMana);
            }
        }
    }
}
#endif
