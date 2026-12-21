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
    // Live drop test. Runs only in an isolated test install (ErenTest app.info plus ASCENDANT_REALMS_TEST_PROFILE) and only
    // while "ascendant-live-test.txt" sits in its folder (lines: scene=..., tier=..., class=Paladin). It loads that class's
    // character into the dungeon, sets the Heroic Tier, kills every boss and monster through the game's own damage and
    // death code, checks what each corpse holds, then equips an Empowered weapon, checks its glow and bonuses, takes a
    // screenshot, writes "ascendant-live-test-result.txt" and closes the game.
    internal static class LiveDropTest
    {
        private const BindingFlags Members = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        private static Character watched;
        private static Item[] watchedLoot;

        internal static IEnumerator Run()
        {
            if (!FusionTestSession.IsIsolatedProfile) yield break;
            string home = Directory.GetParent(Application.dataPath).FullName;
            string config = Path.Combine(home, "ascendant-live-test.txt");
            if (!File.Exists(config)) yield break;
            var settings = File.ReadAllLines(config).Select(line => line.Split(new[] { '=' }, 2)).Where(parts => parts.Length == 2)
                .ToDictionary(parts => parts[0].Trim(), parts => parts[1].Trim(), StringComparer.OrdinalIgnoreCase);
            string output = Path.Combine(home, "ascendant-live-test-result.txt");
            File.WriteAllText(output, $"Live drop test · {DateTime.Now:u}{Environment.NewLine}");
            void Log(string line) => File.AppendAllText(output, line + Environment.NewLine);
            Application.runInBackground = true;
            AudioListener.volume = 0f;
            var harmony = new Harmony("ascendant.live-drop-test");
            using (var steps = Steps(settings, home, Log, harmony))
            {
                while (true)
                {
                    bool next;
                    try { next = steps.MoveNext(); }
                    catch (Exception exception) { Log("CRASH " + exception); break; }
                    if (!next) break;
                    yield return steps.Current;
                }
            }
            harmony.UnpatchSelf();
            File.Delete(config);
            yield return new WaitForSecondsRealtime(1f);
            Application.Quit();
        }

        private static void AfterDrop(LootTable loot, Character defeated)
        {
            if (defeated != null && defeated == watched) watchedLoot = loot.ActualDrops.ToArray();
        }

        private static IEnumerator<object> Steps(Dictionary<string, string> settings, string home, Action<string> log, Harmony harmony)
        {
            string scene = settings.TryGetValue("scene", out var s) ? s : "Glowmere";
            int tier = settings.TryGetValue("tier", out var t) ? int.Parse(t) : 5;
            string wantedClass = settings.TryGetValue("class", out var c) ? c : "Paladin";
            int pass = 0, fail = 0;
            void Check(bool ok, string what) { if (ok) pass++; else { fail++; log("FAIL: " + what); } }

            // Main menu, then character selection.
            float deadline = Time.realtimeSinceStartup + 60;
            MainMenu menu;
            while ((menu = UnityEngine.Object.FindObjectOfType<MainMenu>()) == null && Time.realtimeSinceStartup < deadline) yield return null;
            if (menu == null) throw new InvalidOperationException("No main menu.");
            typeof(MainMenu).GetMethod("LaunchGame", Members).Invoke(menu, null);
            CharSelectManager select;
            deadline = Time.realtimeSinceStartup + 60;
            while (((select = UnityEngine.Object.FindObjectOfType<CharSelectManager>()) == null || GameData.SaveSlots == null
                || GameData.SaveSlots.Count == 0) && Time.realtimeSinceStartup < deadline) yield return null;
            if (select == null) throw new InvalidOperationException("No character selection.");
            // Slots fill in over a few seconds; wait until one of the wanted class appears.
            deadline = Time.realtimeSinceStartup + 20f;
            do yield return new WaitForSecondsRealtime(1f);
            while (Time.realtimeSinceStartup < deadline && !GameData.SaveSlots.Any(saved => saved != null
                && string.Equals(saved.CharClass, wantedClass, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(saved.CharName)));
            int slotIndex = Enumerable.Range(0, GameData.SaveSlots.Count)
                .Where(i => GameData.SaveSlots[i] != null && !string.IsNullOrEmpty(GameData.SaveSlots[i].CharName)
                    && string.Equals(GameData.SaveSlots[i].CharClass, wantedClass, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(i => GameData.SaveSlots[i].CharLevel).DefaultIfEmpty(-1).First();
            if (slotIndex < 0) throw new InvalidOperationException("No " + wantedClass + " character in the test profile. Slots: "
                + string.Join("; ", GameData.SaveSlots.Select((saved, i) => saved == null ? $"{i}: empty" : $"{i}: {saved.CharName} {saved.CharClass} {saved.CharLevel}")));
            var area = TravelZones.Find(scene) ?? throw new InvalidOperationException("Unknown zone " + scene);
            var slot = GameData.SaveSlots[slotIndex];
            log($"Character: {slot.CharName} ({slot.CharClass} level {slot.CharLevel}) · {area.Name} · Heroic Tier {tier}");
            slot.CurScene = slot.SceneName = scene;
            slot.currentPos = area.Entrance;
            GameData.SaveSlots[slotIndex] = slot;
            typeof(CharSelectManager).GetMethod("SelectSlot", Members).Invoke(select, new object[] { slotIndex });
            typeof(CharSelectManager).GetMethod("Play", Members).Invoke(select, null);
            deadline = Time.realtimeSinceStartup + 90;
            while ((GameData.PlayerStats?.Myself == null || GameData.InCharSelect || GameData.Zoning || SceneManager.GetActiveScene().name != scene)
                && Time.realtimeSinceStartup < deadline) yield return null;
            if (SceneManager.GetActiveScene().name != scene) throw new InvalidOperationException(scene + " did not load.");
            var player = GameData.PlayerStats;
            var caster = player.Myself;
            caster.Invulnerable = true;
            yield return new WaitForSecondsRealtime(4f);

            // guide=1: screenshots of the Grand Atlas toolbar and every class guide page, then stop.
            if (settings.TryGetValue("guide", out var guideSetting) && guideSetting == "1")
            {
                var plugin = UnityEngine.Object.FindObjectOfType<AscendantRealmsPlugin>();
                var type = typeof(AscendantRealmsPlugin);
                AccessTools.Field(type, "open").SetValue(plugin, true);
                yield return new WaitForSecondsRealtime(2f);
                ScreenCapture.CaptureScreenshot(Path.Combine(home, $"ascendant-guide-{wantedClass}-map.png"));
                yield return new WaitForSecondsRealtime(1f);
                AccessTools.Method(type, "OpenClassGuide").Invoke(plugin, null);
                var which = AccessTools.Field(type, "guideClass");
                foreach (var value in Enum.GetValues(which.FieldType))
                {
                    which.SetValue(plugin, value);
                    AccessTools.Field(type, "classGuideScroll").SetValue(plugin, Vector2.zero);
                    yield return new WaitForSecondsRealtime(1f);
                    ScreenCapture.CaptureScreenshot(Path.Combine(home, $"ascendant-guide-{wantedClass}-{value}.png"));
                    yield return new WaitForSecondsRealtime(1f);
                    AccessTools.Field(type, "classGuideScroll").SetValue(plugin, new Vector2(0, 600));
                    yield return new WaitForSecondsRealtime(1f);
                    ScreenCapture.CaptureScreenshot(Path.Combine(home, $"ascendant-guide-{wantedClass}-{value}-2.png"));
                    yield return new WaitForSecondsRealtime(1f);
                }
                log("RESULT: 0 passed, 0 failed");
                yield break;
            }

            // Heroic Tier.
            var progression = HeroicProgression.Connect(out string status);
            if (progression == null || !progression.EnsureProfile(player)) throw new InvalidOperationException("Heroic progression unavailable: " + status);
            if (progression.Difficulty != tier && !progression.ChangeTier(player, tier) || HeroicRewards.ActiveTier != tier)
                throw new InvalidOperationException("Could not set Heroic Tier " + tier);
            log($"Heroic Tier {HeroicRewards.ActiveTier} active");
            yield return new WaitForSecondsRealtime(2f);

            // Watch every death roll after the mod has prepared it.
            harmony.Patch(AccessTools.DeclaredMethod(typeof(FusionGameplay), "PrepareKeystoneDrop"),
                postfix: new HarmonyMethod(typeof(LiveDropTest), nameof(AfterDrop)));
            var savedCorpse = AccessTools.Field(typeof(Character), "savedCorpse");
            var enemies = UnityEngine.Object.FindObjectsOfType<NPC>()
                .Where(npc => npc.gameObject.scene.name == scene && DungeonClear.Combatant(npc) && npc.GetComponent<Character>() is Character alive
                    && alive.Alive && alive.MyStats != null && alive.MyStats.CurrentHP > 0)
                .OrderByDescending(npc => DungeonClear.Boss(npc, scene)).ThenBy(npc => Vector3.Distance(npc.transform.position, caster.transform.position))
                .ToArray();
            log($"Roster: {enemies.Length} monsters, {enemies.Count(npc => DungeonClear.Boss(npc, scene))} bosses ("
                + string.Join(", ", enemies.Where(npc => DungeonClear.Boss(npc, scene)).GroupBy(DungeonClear.BossName).Select(group => $"{group.Key} ×{group.Count()}"))
                + $"); trash with vanilla gear in their pools: {enemies.Count(npc => !DungeonClear.Boss(npc, scene) && DungeonLoot.Sources(npc.GetComponent<LootTable>()).Length > 0)}");
            // Enemies with boss experience, with how many spawn points or placements can produce each.
            log("Boss experience: " + string.Join(", ", enemies.Where(npc => npc.GetComponent<Character>().BossXp > 1f).GroupBy(DungeonClear.BossName)
                .Select(group => $"{group.Key} ×{group.Count()} ({DungeonClear.Placements(group.First(), scene)} placements, {(DungeonClear.Boss(group.First(), scene) ? "boss" : "trash")})")));
            if (settings.TryGetValue("discover", out var discover) && discover == "1")
            {
                // What drives this scene: its scripted components, trigger volumes and the enemies present.
                var behaviours = UnityEngine.Object.FindObjectsOfType<MonoBehaviour>(true).Where(b => b != null && b.gameObject.scene.name == scene
                    && b.GetType().Assembly.GetName().Name == "Assembly-CSharp").ToArray();
                log("Scene scripts: " + string.Join(", ", behaviours.GroupBy(b => b.GetType().Name).OrderBy(g => g.Key)
                    .Where(g => g.Key.IndexOf("Spawn", StringComparison.Ordinal) >= 0 || g.Key.IndexOf("Event", StringComparison.Ordinal) >= 0
                        || g.Key.IndexOf("Portal", StringComparison.Ordinal) >= 0 || g.Key.IndexOf("Trigger", StringComparison.Ordinal) >= 0
                        || g.Key.IndexOf("Fight", StringComparison.Ordinal) >= 0 || g.Key.IndexOf("Statue", StringComparison.Ordinal) >= 0
                        || g.Key.IndexOf("Boss", StringComparison.Ordinal) >= 0 || g.Key.IndexOf("Quest", StringComparison.Ordinal) >= 0)
                    .Select(g => $"{g.Key} ×{g.Count()} ({g.Count(b => b.isActiveAndEnabled)} active)")));
                foreach (var trigger in UnityEngine.Object.FindObjectsOfType<Collider>(true).Where(col => col.isTrigger && col.gameObject.scene.name == scene))
                {
                    var kinds = trigger.GetComponents<MonoBehaviour>().Where(b => b != null).Select(b => b.GetType().Name).ToArray();
                    if (kinds.Length == 0 || kinds.All(k => k == "NPC" || k == "Character" || k == "Stats" || k.StartsWith("Sim", StringComparison.Ordinal))) continue;
                    log($"  trigger {trigger.name} [{string.Join(",", kinds)}] active={trigger.gameObject.activeInHierarchy} at {trigger.bounds.center}");
                }
                foreach (var npc in UnityEngine.Object.FindObjectsOfType<NPC>(true).Where(n => n.gameObject.scene.name == scene))
                {
                    var who = npc.GetComponent<Character>();
                    log($"  npc {DungeonClear.BossName(npc)} active={npc.gameObject.activeInHierarchy} combatant={DungeonClear.Combatant(npc)} faction={who?.MyFaction} "
                        + $"invulnerable={who?.Invulnerable} [{string.Join(",", npc.GetComponents<MonoBehaviour>().Where(b => b != null).Select(b => b.GetType().Name))}]");
                }
                foreach (var spawn in SpawnPointManager.SpawnPointsInScene.Where(sp => sp != null && sp.gameObject.scene.name == scene))
                    log($"  spawn {spawn.name} enabled={spawn.isActiveAndEnabled} canSpawn={spawn.canSpawn} quest={(spawn.SpawnUponQuestComplete != null ? spawn.SpawnUponQuestComplete.DBName : "-")} "
                        + "spawns=" + string.Join("/", (spawn.CommonSpawns ?? new List<GameObject>()).Concat(spawn.RareSpawns ?? new List<GameObject>()).Where(p => p != null).Select(p => p.name).Distinct()));
                log($"RESULT: {pass} passed, {fail} failed");
                yield break;
            }
            if (settings.TryGetValue("scan", out var scanOnly) && scanOnly == "1") { log($"RESULT: {pass} passed, {fail} failed"); yield break; }
            int kills = 0, bossKills = 0, attunedDrops = 0, trashKills = 0, trashTiered = 0;
            // events=1: start the scene's scripted events (quest-gated spawns, spawn triggers, waves) and keep killing what they bring.
            bool events = settings.TryGetValue("events", out var eventSetting) && eventSetting == "1";
            if (events) foreach (var step in StartEvents(scene, caster, log)) yield return step;
            var seen = new HashSet<NPC>();
            var allBosses = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            float eventEnd = Time.realtimeSinceStartup + 600f, quietSince = Time.realtimeSinceStartup;
            NPC[] Fresh() => LivingEnemies(scene, caster).Where(found => !seen.Contains(found)).ToArray();
            var wave = events ? Fresh() : enemies;
            while (true)
            {
                if (wave.Length == 0)
                {
                    bool waiting = events && Time.realtimeSinceStartup < eventEnd
                        && (Time.realtimeSinceStartup - quietSince < 40f || WavesRunning(scene) && Time.realtimeSinceStartup - quietSince < 240f);
                    if (!waiting) break;
                    yield return new WaitForSecondsRealtime(1f);
                    wave = Fresh();
                    if (wave.Length > 0) log($"  {wave.Length} more enemies appeared");
                    continue;
                }
            foreach (var npc in wave)
            {
                seen.Add(npc);
                if (npc != null && DungeonClear.Boss(npc, scene)) allBosses.Add(DungeonClear.BossName(npc));
                var enemy = npc != null ? npc.GetComponent<Character>() : null;
                if (enemy == null || !enemy.Alive) continue;
                bool boss = DungeonClear.Boss(npc, scene);
                string name = DungeonClear.BossName(npc);
                if (NavMesh.SamplePosition(enemy.transform.position + 3f * Vector3.forward, out var stand, 6f, NavMesh.AllAreas))
                    caster.transform.position = stand.position + .2f * Vector3.up;
                Physics.SyncTransforms();
                GameData.PlayerControl.CurrentTarget = enemy;
                watched = enemy;
                watchedLoot = null;
                // Magic first; physical and poison for enemies that ward themselves against one kind. Wards can last a few seconds.
                var kinds = new[] { GameData.DamageType.Magic, GameData.DamageType.Physical, GameData.DamageType.Poison };
                deadline = Time.realtimeSinceStartup + 12f;
                for (int attempt = 0; enemy.Alive && Time.realtimeSinceStartup < deadline; attempt++)
                {
                    var kind = kinds[attempt % kinds.Length];
                    int amount = enemy.MyStats.CurrentMaxHP * 10;
                    try
                    {
                        if (kind == GameData.DamageType.Physical) enemy.DamageMe(amount, true, kind, caster, false, false, 0);
                        else enemy.MagicDamageMe(amount, true, kind, caster, 0f, 0);
                    }
                    catch (Exception exception)
                    {
                        log($"  {name}: {kind} damage threw {exception.GetType().Name}: {exception.Message}");
                        if (attempt >= 2) break;
                    }
                    yield return attempt < 6 ? null : (object)new WaitForSecondsRealtime(.5f);
                }
                if (enemy.Alive) log($"  {name} still alive at {enemy.MyStats.CurrentHP}/{enemy.MyStats.CurrentMaxHP} HP, invulnerable={enemy.Invulnerable}");
                deadline = Time.realtimeSinceStartup + 4f;
                while (watchedLoot == null && Time.realtimeSinceStartup < deadline) yield return null;
                if (enemy.Alive || watchedLoot == null)
                {
                    log($"  skipped {name}: {(enemy.Alive ? "did not die" : "no death roll seen")}");
                    continue;
                }
                kills++;
                if (!DungeonLoot.InLootGroup(npc.GetComponent<LootTable>()))
                {
                    log($"  {name}: not part of this dungeon's loot tables (keeps its vanilla loot)");
                    yield return null;
                    continue;
                }
                var corpse = savedCorpse.GetValue(enemy);
                var onCorpse = corpse == null ? watchedLoot
                    : ((IEnumerable<Item>)AccessTools.Field(corpse.GetType(), "Loot").GetValue(corpse)).Where(item => item != null).ToArray();
                var result = DungeonLoot.LiveCheck(npc.GetComponent<LootTable>(), onCorpse, tier, boss, Check);
                if (boss) { bossKills++; attunedDrops += result.Attuned; }
                else { trashKills++; trashTiered += result.Tiered; }
                log($"  {(boss ? "BOSS " : "")}{name}: " + (onCorpse.Length == 0 ? "nothing" : string.Join(", ", onCorpse.Select(item => item.ItemName))));
                yield return null;
            }
                quietSince = Time.realtimeSinceStartup;
                wave = Fresh();
            }
            watched = null;
            if (events) log("Bosses met: " + string.Join(", ", allBosses));
            log($"Kills: {kills} ({bossKills} bosses, {trashKills} trash) · attuned pieces from bosses: {attunedDrops} · tiered trash drops: {trashTiered}");
            int rosterBosses = allBosses.Count;
            if (seen.Count == 0) log("No monsters were present.");
            Check(rosterBosses == 0 || bossKills > 0, "killed at least one boss");
            Check(trashKills < 40 || trashTiered > 0, $"trash dropped tiered loot ({trashTiered} of {trashKills} kills)");

            // Empowered weapon: equip one, check the glow and bonuses, take a screenshot.
            foreach (var step in CheckGlow(scene, caster, home, log, Check)) yield return step;
            log($"RESULT: {pass} passed, {fail} failed");
        }

        private static NPC[] LivingEnemies(string scene, Character caster) => UnityEngine.Object.FindObjectsOfType<NPC>()
            .Where(npc => npc.gameObject.scene.name == scene && DungeonClear.Combatant(npc) && npc.GetComponent<Character>() is Character alive
                && alive.Alive && alive.MyStats != null && alive.MyStats.CurrentHP > 0)
            .OrderByDescending(npc => DungeonClear.Boss(npc, scene)).ThenBy(npc => Vector3.Distance(npc.transform.position, caster.transform.position))
            .ToArray();

        private static bool WavesRunning(string scene) => UnityEngine.Object.FindObjectsOfType<WaveEvent>()
            .Any(wave => wave.gameObject.scene.name == scene && wave.IntroDone && !wave.Done);

        // Starts what a player would: completes the quests that gate spawns, walks into spawn and wave triggers, and wakes
        // every spawn point that is now on.
        private static IEnumerable<object> StartEvents(string scene, Character caster, Action<string> log)
        {
            foreach (var listener in UnityEngine.Object.FindObjectsOfType<QuestSpawnListener>(true).Where(found => found.gameObject.scene.name == scene))
            {
                var enable = (listener.EnableOnQuestComplete ?? new List<GameObject>()).Where(target => target != null).ToArray();
                foreach (var target in enable) target.SetActive(true);
                log($"Event: quest {(listener.Quest != null ? listener.Quest.QuestName : "?")} treated as complete, {enable.Length} objects enabled");
            }
            yield return new WaitForSecondsRealtime(1f);
            // Morph triggers open the next part of a zone and can switch on further triggers, so follow the chain.
            var entered = new HashSet<Collider>();
            for (int round = 0; round < 8; round++)
            {
            var triggers = UnityEngine.Object.FindObjectsOfType<Collider>().Where(col => col != null && col.isTrigger && col.gameObject.scene.name == scene
                && !entered.Contains(col) && (col.GetComponent<WaveEventTrigger>() != null || col.GetComponent<SpawnPointTrigger>() != null
                    || col.GetComponent<MorphTrigger>() != null)).ToArray();
            if (triggers.Length == 0) break;
            foreach (var trigger in triggers)
            {
                if (trigger == null) continue;
                entered.Add(trigger);
                string label = $"{trigger.name} [{string.Join(",", trigger.GetComponents<MonoBehaviour>().Select(script => script.GetType().Name))}]";
                var scripts = trigger.GetComponents<MonoBehaviour>();
                var spot = trigger.bounds.center;
                caster.transform.position = NavMesh.SamplePosition(spot, out var hit, 8f, NavMesh.AllAreas) ? hit.position + .2f * Vector3.up : spot;
                Physics.SyncTransforms();
                for (int frame = 0; frame < 10; frame++) yield return new WaitForFixedUpdate();
                // A teleport can skip the physics enter event; call it as the player's collider would.
                var playerCollider = caster.GetComponent<Collider>();
                if (playerCollider != null)
                    foreach (var script in scripts.Where(script => script != null))
                        AccessTools.Method(script.GetType(), "OnTriggerEnter")?.Invoke(script, new object[] { playerCollider });
                log($"Event: entered {label}");
                yield return new WaitForSecondsRealtime(2f);
            }
            }
            var spawnNow = AccessTools.Method(typeof(SpawnPoint), "SpawnNPC");
            int woken = 0;
            foreach (var spawn in SpawnPointManager.SpawnPointsInScene.Where(found => found != null && found.gameObject.scene.name == scene
                && found.isActiveAndEnabled && found.canSpawn && (found.SpawnedNPC == null || !found.MyNPCAlive)).ToList())
            {
                try { spawnNow.Invoke(spawn, new object[] { false }); woken++; }
                catch (Exception exception) { log($"Event: {spawn.name} could not spawn: {exception.InnerException?.Message ?? exception.Message}"); }
            }
            log($"Event: woke {woken} spawn points");
            yield return new WaitForSecondsRealtime(3f);
        }

        private static IEnumerable<object> CheckGlow(string scene, Character caster, string home, Action<string> log, Action<bool, string> check)
        {
            var inventory = GameData.PlayerStats.MyInv;
            var mainHand = inventory.EquipmentSlots.First(slot => AccessTools.FieldRefAccess<ItemIcon, Item.SlotType>("ThisSlotType")(slot) == Item.SlotType.Primary);
            var weapon = DungeonLoot.EmpoweredSample(scene, 10, out var stat, out int bonus);
            check(weapon != null, "built an Exalted weapon");
            if (weapon == null) yield break;
            int before = DungeonLoot.AttunedBonus(stat);
            mainHand.MyItem = weapon;
            mainHand.UpdateSlotImage();
            var parts = UnityEngine.Object.FindObjectsOfType<ModularParts>().FirstOrDefault(found => !found.isSimPlayer);
            parts?.UpdatePlayerVisuals(inventory.EquipmentSlots);
            yield return new WaitForSecondsRealtime(1.5f);
            int after = DungeonLoot.AttunedBonus(stat);
            log($"Equipped {weapon.ItemName}: {stat} bonus {before} -> {after} (expected +{bonus})");
            check(after - before == bonus, "equipped weapon adds its attunement bonus");
            var glow = parts == null ? null : parts.WeaponR.GetComponentsInChildren<Transform>(true).FirstOrDefault(found => found.name == "AscendantRealms Weapon Glow");
            check(glow != null, "glow attached to the main-hand weapon");
            var light = glow == null ? null : glow.GetComponent<Light>();
            check(light != null && light.enabled && light.intensity > 0f, "glow light is on");
            if (light != null) log($"Glow colour #{ColorUtility.ToHtmlStringRGB(light.color)}, range {light.range:0.0}, intensity {light.intensity:0.00}");
            var camera = Camera.main;
            if (camera != null && glow != null)
            {
                // Frame the weapon for the screenshot.
                camera.transform.position = glow.position + caster.transform.forward * 1.6f + Vector3.up * .4f;
                camera.transform.LookAt(glow.position);
            }
            yield return new WaitForEndOfFrame();
            ScreenCapture.CaptureScreenshot(Path.Combine(home, "ascendant-live-glow.png"));
            yield return new WaitForSecondsRealtime(1f);
            mainHand.MyItem = GameData.PlayerInv.Empty;
            mainHand.UpdateSlotImage();
            parts?.UpdatePlayerVisuals(inventory.EquipmentSlots);
            yield return new WaitForSecondsRealtime(1f);
            check(parts == null || parts.WeaponR.GetComponentsInChildren<Transform>(true).All(found => found.name != "AscendantRealms Weapon Glow"),
                "glow goes when the weapon is unequipped");
        }
    }

    internal static partial class DungeonLoot
    {
        internal static bool InLootGroup(LootTable loot) => Find(loot).Family >= 0;

        // Checks a real corpse against the dungeon's rules. Returns how many tiered and attuned pieces it held.
        internal static (int Tiered, int Attuned) LiveCheck(LootTable loot, Item[] corpse, int tier, bool boss, Action<bool, string> check)
        {
            var (table, family) = Find(loot);
            string who = loot.GetComponent<NPC>()?.NPCName;
            check(table != null && family >= 0, who + " belongs to a loot group");
            if (table == null || family < 0) return (0, 0);
            check(table.Families[family].Boss == boss, who + " boss status matches its loot group");
            check(!corpse.Any(item => Gear(item) && !GeneratedId(item.Id)), who + " corpse holds no vanilla gear");
            var tiered = corpse.Where(item => GeneratedId(item.Id)).ToArray();
            int attuned = 0;
            foreach (var item in tiered)
            {
                bool decoded = Decode(EquipmentEnchantments.OriginalId(item), out var t2, out int f2, out int tier2, out int entry, out _);
                check(decoded && t2 == table && tier2 == tier, $"{who}: {item.ItemName} is this dungeon's Tier {tier} loot");
                if (!decoded) continue;
                if (boss)
                {
                    check(f2 == family && item.RareItem, $"{who}: {item.ItemName} is this boss's gear");
                    if (IsAttuned(entry))
                    {
                        attuned++;
                        check(AttunedEntries(table, family, tier).Contains(entry), $"{who}: {item.ItemName} is one of its three attuned pieces");
                        check((GlowOf(item) != null) == (EmpowerGrade(entry, tier) > 0), $"{who}: {item.ItemName} glows only if Empowered");
                    }
                }
                else check(!table.Families[f2].Boss && !item.RareItem && !IsAttuned(entry), $"{who}: {item.ItemName} is trash loot, not boss gear");
            }
            check(attuned <= 1, who + " dropped at most one attuned piece");
            if (!boss) check(tiered.Length <= 1, who + " dropped at most one tiered piece");
            return (tiered.Length, attuned);
        }

        // An Empowered weapon from this dungeon's first boss at a tier, with its main attunement stat and bonus.
        internal static Item EmpoweredSample(string scene, int tier, out AtlasStat stat, out int bonus)
        {
            stat = AtlasStat.Health;
            bonus = 0;
            var table = Array.Find(Tables, candidate => candidate.Scene == scene);
            if (table == null) return null;
            int family = Array.FindIndex(table.Families, candidate => candidate.Boss);
            int entry = AttunedEntries(table, family, tier)[0];
            stat = AttunementOf(entry).Primary;
            bonus = PrimaryAmount(entry, tier);
            return Drop(table, family, tier, entry);
        }
    }
}
