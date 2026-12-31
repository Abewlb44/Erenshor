using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;

namespace AscendantRealms
{
    internal sealed class DungeonClearRun
    {
        internal const int TrashPercent = 80;
        private readonly Dictionary<int, bool> roster = new Dictionary<int, bool>();
        private readonly HashSet<int> defeated = new HashSet<int>();
        private readonly HashSet<string> requiredBosses = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> defeatedBosses = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<(int Spawn, int Life, int Creature)> bossDefeats = new HashSet<(int, int, int)>();
        private readonly HashSet<(int Spawn, int Life, int Creature)> coinDefeats = new HashSet<(int, int, int)>();
        private long droppedGold;
        private long claimedGold;
        private int trash;
        internal int BossKills => defeatedBosses.Count;
        internal int TrashKills { get; private set; }
        internal int RepeatBossKills { get; private set; }
        internal int ClearanceKills => TrashKills + RepeatBossKills;
        internal int BossRerolls => bossDefeats.Count;
        internal int Bosses => requiredBosses.Count;
        internal int Size => roster.Count;
        internal bool Contains(int key) => roster.ContainsKey(key);
        internal void RequireBoss(string name) => requiredBosses.Add(name);
        internal bool HasKills => defeated.Count != 0 || defeatedBosses.Count != 0;
        internal int TrashNeeded => (trash * TrashPercent + 99) / 100;
        internal bool Complete => roster.Count > 0 && BossKills == Bosses && ClearanceKills >= TrashNeeded;
        internal int Percent => (BossKills + Math.Min(ClearanceKills, TrashNeeded)) * 100 / Math.Max(1, Bosses + TrashNeeded);
        internal long GoldRemaining => droppedGold / 2 - claimedGold;

        internal void RecordGold(int key, int life, int creature, int gold)
        {
            if (gold > 0 && coinDefeats.Add((key, life, creature))) droppedGold += gold;
        }

        internal int ClaimGold(int balance)
        {
            int amount = (int)Math.Min(GoldRemaining, int.MaxValue - Math.Max(0, balance));
            claimedGold += amount;
            return amount;
        }

        internal void Register(int key, string bossName)
        {
            bool boss = bossName != null;
            if (boss) requiredBosses.Add(bossName);
            if (roster.ContainsKey(key)) return;
            roster.Add(key, boss);
            if (!boss) trash++;
        }

        internal bool Kill(int key, int life, int creature, string bossName)
        {
            if (!roster.TryGetValue(key, out bool requiredBoss)) return false;
            if (bossName != null)
            {
                if (!requiredBosses.Contains(bossName))
                {
                    if (requiredBoss || !bossDefeats.Add((key, life, creature))) return false;
                    if (defeated.Add(key)) TrashKills++;
                    return true;
                }
                if (!bossDefeats.Add((key, life, creature))) return false;
                if (!defeatedBosses.Add(bossName)) RepeatBossKills++;
                return true;
            }
            if (requiredBoss || !defeated.Add(key)) return false;
            TrashKills++;
            return true;
        }
    }

    internal static class DungeonClear
    {
        internal const float TrashRerollChance = .20f;
        private static readonly HashSet<string> Dungeons = new HashSet<string>(StringComparer.Ordinal)
        {
            "Tutorial", "Bonepits", "Krakengard", "Underspine", "Undercity", "DuskenPortal", "Elderstone",
            "BloomingSepulcher", "ShiveringTomb", "ShiveringTomb2", "FernallaPortal", "Rockshade", "Glowmere",
            "VitheosEnd", "Abyssal", "Braxonia", "PrielPlateau", "RipperPortal", "Jaws", "StowawayPortal", "Detention"
        };
        private static readonly HashSet<string> OutdoorZones = new HashSet<string>(StringComparer.Ordinal)
        {
            "Stowaway", "SaltedStrand", "Vitheo", "FernallaField", "Azure", "Rottenfoot", "Braxonian",
            "Silkengrass", "Loomingwood", "Duskenlight", "Windwashed", "Blight", "Malaroth", "Soluna",
            "Ripper", "Azynthi", "ShiveringStep", "Willowwatch", "Brake"
        };
        internal static bool IsDungeon(string zone) => Dungeons.Contains(zone);
        internal static bool IsOutdoor(string zone) => OutdoorZones.Contains(zone);
        private static readonly Dictionary<string, HashSet<string>> RaidBosses = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal)
        {
            ["PlaneOfFernalla"] = new HashSet<string> { "Fernalla, Goddess of Nature", "Arbor", "Jinx", "Sprinkles", "Xjeris" },
            ["PlaneOfSoluna"] = new HashSet<string> { "Soluna", "Khorso, Soluna's Advisor", "Nadir", "Zenith", "Animation of Faith", "Animation of Grace" },
            ["PlaneOfBrax"] = new HashSet<string> { "Brax, God of Elements", "Elementalist Mizuki", "Frost", "Inferno", "Warder of Flame", "Warder of Ice" },
            ["PlaneOfVitheo"] = new HashSet<string> { "Vitheo the Tactician", "The Skald" }
        };
        internal static IEnumerable<string> RaidBossNames(string zone) => IsRaid(zone) ? RaidBosses[zone] : Enumerable.Empty<string>();
        // Something more for the clear chest.
        internal static void AddReward(Item item, int quality) { if (item != null) Rewards.Add((item, quality)); }
        internal static bool IsRaid(string zone) => zone != null && RaidBosses.ContainsKey(zone);
        private static readonly AccessTools.FieldRef<NPC, SpawnPoint> SpawnOf =
            AccessTools.FieldRefAccess<NPC, SpawnPoint>("MySpawnPoint");
        private static readonly AccessTools.FieldRef<SpawnPoint, int> SpawnLife =
            AccessTools.FieldRefAccess<SpawnPoint, int>("SpawnIteration");
        private static readonly AccessTools.FieldRef<LootTable, int> NonCommon =
            AccessTools.FieldRefAccess<LootTable, int>("nonCommonDropDone");
        private static readonly Action<LootTable> InitLoot =
            (Action<LootTable>)Delegate.CreateDelegate(typeof(Action<LootTable>), AccessTools.DeclaredMethod(typeof(LootTable), "InitLootTable"));
        private static readonly System.Reflection.FieldInfo CompletionQuest = AccessTools.Field(typeof(Item), "CompleteQuestOnRead");
        private static DungeonClearRun run;
        private static Stats owner;
        private static int sceneHandle;
        private static int tier;
        private static float scanAt;
        private static float resetRosterAt;
        private static GameObject chest;
        private static bool open;
        private static bool revealed;
        private static bool exhausted;
        private static bool zoneTransition;
        private static bool outdoor;
        private static bool confirmReset;
        // The extra chest piece of the day's twist was already placed for this run.
        private static bool twistPaid;
        private static Vector2 lootScroll;
        // What the enemies could have dropped besides, and the pieces of gear one of which is kept.
        private static readonly List<(Item Item, int Quality)> Pool = new List<(Item, int)>(), Choices = new List<(Item, int)>();
        private static bool choicesMade, died;
        internal const int ChoiceCount = 3;
        private static readonly List<(Item Item, int Quality)> Rewards = new List<(Item, int)>();
        internal static bool Rerolling { get; private set; }

        // Co-op: the zone owner (host) runs the clear. Everyone else in the zone shows the host's bar and chest state,
        // and only the host can reset, which resets the area for everyone there.
        private sealed class SharedClear
        {
            internal string From, Scene;
            internal int Tier, Percent, BossKills, Bosses, Serial;
            internal bool Complete;
            internal Vector3? Chest;
            internal float Seen;
        }
        private static SharedClear shared;
        private static int resetSerial, followedSerial = -1;
        private static string followedHost;
        private static float broadcastAt, ownerCheckAt;
        private static bool zoneOwner = true;
        private static bool Coop => CoopInvites.Running;
        private static bool Following => Coop && !zoneOwner && run != null && shared != null
            && shared.Scene == SceneManager.GetActiveScene().name && shared.Tier == tier && Time.unscaledTime - shared.Seen < 6f;
        // For dungeon runs.
        internal static bool UnclaimedLoot => HasRewards && chest != null;
        internal static bool Started => run?.HasKills == true;
        internal static int ShownTotalForTest => run?.Size ?? 0;
        internal static int BossKills => run == null ? 0 : ShownBossKills;
        internal static int PercentDone => run?.Percent ?? 0;
        internal static (int Bosses, int Trash) Size => run == null ? (0, 0) : (run.Bosses, run.TrashNeeded);
        internal static bool Ready(Scene scene) => run != null && sceneHandle == scene.handle && owner == GameData.PlayerStats && owner != null && zoneOwner;
        internal static bool BeginRun() => ResetArea();
        internal static void EmptyChestForTest() { Rewards.Clear(); ForgetChoices(); choicesMade = true; run?.ClaimGold(0); }

        // How far the area's clear is, while there is one to do.
        internal static int? PercentHere => Visible && !Paused && !ShownComplete ? ShownPercent : (int?)null;
        private static int ShownPercent => Following ? shared.Percent : run.Percent;
        private static int ShownBossKills => Following ? shared.BossKills : run.BossKills;
        private static int ShownBosses => Following ? shared.Bosses : run.Bosses;
        private static bool ShownComplete => Following ? shared.Complete : run?.Complete == true;
        internal static bool CompletedHere(string scene) => run != null && SceneManager.GetActiveScene().name == scene && ShownComplete;

        internal static bool BossesDone(string scene) => run != null && SceneManager.GetActiveScene().name == scene && ShownBosses > 0 && ShownBossKills >= ShownBosses;

        // For the zone journal: how many enemies the zone has, how many of them are of a common kind, and its bosses and named
        // enemies. Night, quest and rare spawns are left out, so every goal can always be done.
        internal static (int Enemies, int Common, List<string> Named) Survey(Scene scene)
        {
            int enemies = 0, common = 0;
            var named = new SortedSet<string>(StringComparer.Ordinal);
            void Count(NPC npc)
            {
                enemies++;
                string name = BossName(npc);
                bool boss = Boss(npc, scene.name);
                if (boss || Placements(npc, scene.name) == 1 && !name.StartsWith("A ", StringComparison.OrdinalIgnoreCase) && !name.StartsWith("An ", StringComparison.OrdinalIgnoreCase)) named.Add(name);
                else if (Placements(npc, scene.name) > 1) common++;
            }
            if (SpawnPointManager.SpawnPointsInScene != null)
                foreach (var spawn in SpawnPointManager.SpawnPointsInScene)
                {
                    if (!AvailableSpawn(spawn, scene) || spawn.NightSpawn || TierLayout.Extra(spawn)) continue;
                    var choices = CombatSpawnChoices(spawn, scene.name);
                    if (choices.Count > 0) Count(choices[0]);
                }
            foreach (var npc in UnityEngine.Object.FindObjectsOfType<NPC>())
                if (npc.gameObject.scene == scene && !ZoneEvents.Brought(npc) && Combatant(npc) && Living(npc) && !(SpawnOf(npc) is SpawnPoint owner && owner)) Count(npc);
            return (enemies, common, named.ToList());
        }

        // The loot tables of everything that fights in an area, whatever the time of day.
        internal static List<LootTable> DropTables(Scene scene)
        {
            var prefabs = (SpawnPointManager.SpawnPointsInScene ?? new List<SpawnPoint>()).Where(spawn => spawn != null && spawn.gameObject.scene == scene)
                .SelectMany(spawn => (spawn.CommonSpawns ?? new List<GameObject>()).Concat(spawn.RareSpawns ?? new List<GameObject>()))
                .Where(prefab => prefab != null).Distinct().Select(prefab => prefab.GetComponent<NPC>());
            return prefabs.Concat(UnityEngine.Object.FindObjectsOfType<NPC>().Where(npc => npc.gameObject.scene == scene))
                .Where(npc => CombatantInZone(npc, scene.name)).Select(npc => npc.GetComponent<LootTable>()).Distinct().ToList();
        }

        // The ordinary enemies that live in many places of a zone, for contracts on them.
        internal static List<string> Locals(Scene scene)
        {
            if (SpawnPointManager.SpawnPointsInScene == null) return new List<string>();
            return SpawnPointManager.SpawnPointsInScene.Where(spawn => AvailableSpawn(spawn, scene) && !spawn.NightSpawn && !TierLayout.Extra(spawn) && !TierLayout.Invaded(spawn)).Select(spawn => CombatSpawnChoices(spawn, scene.name))
                .Where(choices => choices.Count > 0 && !Boss(choices[0], scene.name)).GroupBy(choices => BossName(choices[0]), StringComparer.Ordinal)
                .Where(group => group.Count() >= 4 && !string.IsNullOrWhiteSpace(group.Key)).Select(group => group.Key).OrderBy(name => name, StringComparer.Ordinal).ToList();
        }

        internal static void Tick()
        {
            var scene = SceneManager.GetActiveScene();
            var player = GameData.PlayerStats;
            bool isOutdoor = IsOutdoor(scene.name);
            bool supported = isOutdoor || IsDungeon(scene.name) || IsRaid(scene.name);
            if (GameData.Zoning || GameData.InCharSelect || player == null || !supported)
            {
                if (GameData.Zoning) zoneTransition = true;
                if (!supported || GameData.InCharSelect || player == null) Reset();
                return;
            }
            int currentTier = HeroicRewards.ActiveTier;
            if (zoneTransition || owner != player || sceneHandle != scene.handle)
            {
                Reset();
                owner = player;
                sceneHandle = scene.handle;
                outdoor = isOutdoor;
                tier = currentTier;
                scanAt = Time.unscaledTime + 3f;
            }
            if (run?.HasKills != true) tier = currentTier;
            if (tier != currentTier)
            {
                open = false;
                ShowChoice(null);
                return;
            }
            if (run == null && Time.unscaledTime >= scanAt)
            {
                Snapshot(scene);
                scanAt = Time.unscaledTime + 1f;
            }
            if (resetRosterAt > 0f && Time.unscaledTime >= resetRosterAt)
            {
                resetRosterAt = 0f;
                if (run?.HasKills != true) Snapshot(scene);
            }
            if (Time.unscaledTime >= ownerCheckAt)
            {
                ownerCheckAt = Time.unscaledTime + 1f;
                zoneOwner = !Coop || CoopDifficulty.CheckZoneOwner();
            }
            if (zoneOwner && Coop && run != null && Time.unscaledTime >= broadcastAt) Broadcast(scene);
            if (Following) FollowHostChest(player);
            if (player.Myself != null && !player.Myself.Alive && !choicesMade) died = true;
            ShowChoice(open ? hovered : null);
            if (open && (!NearChest(player) || GameData.InCombat)) open = false;
            if (GameData.InCombat) confirmReset = false;
        }

        internal static bool Combatant(NPC npc) => CombatantInZone(npc, npc != null ? npc.gameObject.scene.name : null);

        private static bool CombatantInZone(NPC npc, string zone) => npc != null && !npc.SimPlayer && !npc.NeverAggro
            && !npc.TreasureChest && !npc.MiningNode && !npc.SummonedByPlayer && !Champions.IsSplit(npc)
            && !(zone == DungeonLoot.IslandTombScene && npc.NPCName == "Occuphage, Eater of Eyes")
            && npc.GetComponent<LootTable>() != null && npc.GetComponent<Character>() is Character character
            && character.MyFaction != Character.Faction.Player && character.MyFaction != Character.Faction.PC
            && character.MyFaction != Character.Faction.Villager && character.MyFaction != Character.Faction.GoodGuard
            && character.MyFaction != Character.Faction.GoodHuman && character.MyFaction != Character.Faction.OtherGood;

        internal static bool Boss(NPC npc, string zone) => npc != null && (IsRaid(zone)
            ? RaidBosses[zone].Contains(BossName(npc))
            : npc.GetComponent<Character>() is Character character && character.BossXp > 1f && !Crowd(npc, zone)
                || DungeonLoot.Boss(zone, npc.NPCName)
                || AddedBosses.TryGetValue(zone, out var added) && added.Contains(BossName(npc)));

        // Dungeons where vanilla gives no enemy boss experience: the enemy that ends the dungeon is its boss here.
        private static readonly Dictionary<string, HashSet<string>> AddedBosses = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal)
        {
            ["RipperPortal"] = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Hypnic" }
        };

        // Vanilla gives some ordinary monsters boss experience (Glowmere's 48 Skeletal Cutthroats). A name that more than
        // CrowdLimit spawn points or placements in its scene can produce is a regular enemy, not a boss.
        internal const int CrowdLimit = 3;
        private static int crowdScene = -1, crowdSpawns = -1;
        private static readonly Dictionary<string, int> CrowdCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        internal static int Placements(NPC npc, string zone)
        {
            // Spawn choices are prefabs outside any scene, so the zone names the scene to count in.
            var scene = npc.gameObject.scene.IsValid() ? npc.gameObject.scene : SceneManager.GetSceneByName(zone);
            if (!scene.IsValid()) return 0;
            var spawns = SpawnPointManager.SpawnPointsInScene;
            int spawnCount = spawns?.Count ?? 0;
            if (crowdScene != scene.handle || crowdSpawns != spawnCount)
            {
                crowdScene = scene.handle;
                crowdSpawns = spawnCount;
                CrowdCounts.Clear();
                void Count(string name) => CrowdCounts[name] = (CrowdCounts.TryGetValue(name, out int count) ? count : 0) + 1;
                if (spawns != null)
                    foreach (var spawn in spawns)
                    {
                        if (spawn == null || spawn.gameObject.scene != scene) continue;
                        IEnumerable<GameObject> prefabs = (spawn.CommonSpawns ?? Enumerable.Empty<GameObject>())
                            .Concat(spawn.RareSpawns ?? Enumerable.Empty<GameObject>());
                        foreach (string name in prefabs.Select(prefab => prefab == null ? null : prefab.GetComponent<NPC>())
                            .Where(choice => choice != null).Select(BossName).Distinct(StringComparer.OrdinalIgnoreCase))
                            Count(name);
                    }
                foreach (var placed in UnityEngine.Object.FindObjectsOfType<NPC>())
                    if (placed.gameObject.scene == scene && !(SpawnOf(placed) is SpawnPoint owner && owner)) Count(BossName(placed));
            }
            return CrowdCounts.TryGetValue(BossName(npc), out int found) ? found : 0;
        }

        private static bool Crowd(NPC npc, string zone) => Placements(npc, zone) > CrowdLimit;

        private static int Key(NPC npc) => SpawnOf(npc) is SpawnPoint spawn && spawn
            ? spawn.GetInstanceID() : npc.GetInstanceID();

        internal static string BossName(NPC npc) => string.IsNullOrWhiteSpace(npc.NPCName) ? npc.name : npc.NPCName.Trim();

        private static bool AvailableSpawn(SpawnPoint spawn, Scene scene) => spawn != null
            && spawn.gameObject.scene == scene && spawn.isActiveAndEnabled && spawn.canSpawn
            && (spawn.SpawnUponQuestComplete == null || GameData.IsQuestDone(spawn.SpawnUponQuestComplete.DBName))
            && spawn.StopIfQuestComplete?.Any(quest => quest != null && GameData.IsQuestDone(quest.DBName)) != true;

        private static List<NPC> CombatSpawnChoices(SpawnPoint spawn, string zone)
        {
            IEnumerable<GameObject> prefabs = spawn.CommonSpawns ?? Enumerable.Empty<GameObject>();
            if (spawn.RareNPCChance > 0 && spawn.RareSpawns?.Count > 0)
                prefabs = spawn.RareNPCChance >= 100 ? spawn.RareSpawns : prefabs.Concat(spawn.RareSpawns);
            var choices = prefabs.Select(prefab => prefab == null ? null : prefab.GetComponent<NPC>()).ToList();
            return choices.All(npc => CombatantInZone(npc, zone)) ? choices : new List<NPC>();
        }

        private static bool Living(NPC npc) => npc != null && npc.GetComponent<Character>() is Character character
            && character.Alive && character.MyStats != null && character.MyStats.CurrentHP > 0;

        private static DungeonClearRun BuildRoster(Scene scene, NPC firstDefeated = null)
        {
            var snapshot = new DungeonClearRun();
            string zone = scene.name;
            bool world = IsOutdoor(zone);
            foreach (var spawn in SpawnPointManager.SpawnPointsInScene)
            {
                // A patrol may be anywhere, and what an event brought leaves again: nobody has to look for them.
                if (!AvailableSpawn(spawn, scene) || TierLayout.Patrol(spawn) || spawn.NightSpawn && (world || !Living(spawn.SpawnedNPC))) continue;
                var existing = spawn.SpawnedNPC;
                if (Combatant(existing) && Boss(existing, zone) && (Living(existing) || existing == firstDefeated))
                {
                    snapshot.Register(spawn.GetInstanceID(), BossName(existing));
                    continue;
                }
                var choices = CombatSpawnChoices(spawn, zone);
                if (choices.Count == 0) continue;
                var first = choices[0];
                string boss = Boss(first, zone) && choices.All(npc => Boss(npc, zone) && BossName(npc) == BossName(first))
                    ? BossName(first) : null;
                snapshot.Register(spawn.GetInstanceID(), boss);
            }
            foreach (var npc in UnityEngine.Object.FindObjectsOfType<NPC>())
            {
                if (npc.gameObject.scene != scene || ZoneEvents.Brought(npc) || !Combatant(npc) || !(Living(npc) || npc == firstDefeated)) continue;
                if (SpawnOf(npc) is SpawnPoint spawn && spawn && (world || snapshot.Contains(spawn.GetInstanceID()))) continue;
                snapshot.Register(Key(npc), Boss(npc, zone) ? BossName(npc) : null);
            }
            if (RaidBosses.TryGetValue(zone, out var raidBosses))
                foreach (string name in raidBosses) snapshot.RequireBoss(name);
            return snapshot.Size == 0 ? null : snapshot;
        }

        private static void Snapshot(Scene scene) => run = BuildRoster(scene);
        // The enemies of the area stand elsewhere now: count them again, unless some are defeated already.
        internal static void EnemiesMoved() => resetRosterAt = Time.unscaledTime + 1f;

        internal static void ObserveKill(LootTable loot, Character defeated)
        {
            if (defeated == null || defeated.LastHitBy == null || !Combatant(defeated.MyNPC)) return;
            Tick();
            var actor = owner?.Myself;
            if (actor == null || GameData.Zoning || tier != HeroicRewards.ActiveTier || defeated.gameObject.scene.handle != sceneHandle)
                return;
            if (!FusionGameplay.Friendly(defeated.LastHitBy, actor)
                && defeated.MyNPC.AggroTable?.Any(slot => slot != null && slot.Hate > 0 && FusionGameplay.Friendly(slot.Player, actor)) != true)
                return;
            var scene = SceneManager.GetActiveScene();
            if (run == null) run = BuildRoster(scene, defeated.MyNPC);
            if (run == null) return;
            if (outdoor && exhausted) return;
            bool isBoss = Boss(defeated.MyNPC, scene.name);
            if (revealed && !isBoss) return;
            var spawn = SpawnOf(defeated.MyNPC);
            if (spawn != null && spawn.SpawnedNPC != null && spawn.SpawnedNPC != defeated.MyNPC) return;
            int key = Key(defeated.MyNPC);
            int life = spawn == null ? 0 : SpawnLife(spawn);
            int creature = defeated.GetInstanceID();
            string bossName = isBoss ? BossName(defeated.MyNPC) : null;
            if (!outdoor && (!IsRaid(scene.name) || isBoss)) run.Register(key, bossName);
            if (!run.Contains(key)) return;
            // Use the amount on the original corpse, including difficulty bonuses, before rerolling anything.
            run.RecordGold(key, life, creature, loot.MyGold);
            if (run.Kill(key, life, creature, bossName) && (isBoss || UnityEngine.Random.value < TrashRerollChance))
            {
                var rolled = new List<(Item Item, int Quality)>();
                Reroll(loot, tier, rolled);
                // Scrolls and materials wait in the chest. Of the gear, the best are among those to choose from.
                foreach (var entry in rolled) (entry.Item.RequiredSlot == Item.SlotType.General ? Rewards : Pool).Add(entry);
            }
            if (Following) return;
            if (run.Complete && chest == null && (!exhausted || HasRewards))
            {
                chest = CreateChest(defeated.transform.position);
                exhausted = false;
            }
            else if (!run.Complete && chest != null)
            {
                UnityEngine.Object.Destroy(chest);
                chest = null;
            }
        }

        internal static bool EligibleReward(Item item) => item != null && item.ItemName != null
            && (SceneManager.GetActiveScene().name != DungeonLoot.IslandTombScene || !DungeonLoot.ProtectedProgressionDrop(item))
            && (SceneManager.GetActiveScene().name != DungeonLoot.BonepitsScene || !DungeonLoot.ProtectedBonepitsDrop(item))
            && item.AssignQuestOnRead == null && (CompletionQuest?.GetValue(item) as UnityEngine.Object) == null
            && item.ItemName.IndexOf(" Key", StringComparison.OrdinalIgnoreCase) < 0
            && !item.ItemName.StartsWith("Key ", StringComparison.OrdinalIgnoreCase)
            && (item.RequiredSlot != Item.SlotType.General || !item.NoTradeNoDestroy
                && (item.TeachSpell != null || item.TeachSkill != null || item.Stackable && string.IsNullOrEmpty(item.BookTitle)));

        internal static void Reroll(LootTable loot, int difficulty, List<(Item Item, int Quality)> target)
        {
            var drops = loot.ActualDrops;
            var qualities = loot.ActualDropsQual;
            int gold = loot.MyGold, guaranteed = loot.NumberOfGuaranteedDrops, nonCommon = NonCommon(loot);
            var host = loot.hostChar;
            bool special = loot.special;
            loot.ActualDrops = new List<Item>();
            loot.ActualDropsQual = new List<int>();
            NonCommon(loot) = 0;
            float lootRate = GameData.ServerLootRate + GameData.LootBlessBonus;
            int additionalGuaranteed = Enumerable.Range(2, 4).Count(threshold => lootRate > threshold - .01f);
            loot.NumberOfGuaranteedDrops = Math.Max(0, guaranteed - additionalGuaranteed);
            Rerolling = true;
            try
            {
                InitLoot(loot);
                DungeonLoot.ReplaceRolledGear(loot, difficulty);
                for (int i = 0; i < Math.Min(loot.ActualDrops.Count, loot.ActualDropsQual.Count); i++)
                {
                    var item = loot.ActualDrops[i];
                    if (EligibleReward(item))
                        target.Add((item, ResolveRewardQuality(item.RequiredSlot, loot.ActualDropsQual[i], RollNativeUpgrade)));
                }
            }
            finally
            {
                Rerolling = false;
                loot.ActualDrops = drops;
                loot.ActualDropsQual = qualities;
                loot.MyGold = gold;
                loot.NumberOfGuaranteedDrops = guaranteed;
                NonCommon(loot) = nonCommon;
                loot.hostChar = host;
                loot.special = special;
            }
        }

        private static int RollNativeUpgrade() => UnityEngine.Random.Range(0, 200);

        // InitLootTable stores raw rolls. Only the native loot window normally turns them into item qualities.
        internal static int ResolveRewardQuality(Item.SlotType slot, int roll, Func<int> rollUpgrade)
        {
            if (slot == Item.SlotType.General || slot == Item.SlotType.Aura || slot == Item.SlotType.Charm) return 1;
            if (roll < 1) return EquipmentFusion.BlessedQuality;
            if (roll <= 94) return 1;
            int upgrade = rollUpgrade();
            int rank = upgrade < 1 ? 5 : upgrade < 5 ? 4 : upgrade < 15 ? 3 : upgrade < 50 ? 2 : 1;
            return EquipmentFusion.StandardQuality(rank);
        }

        internal static Vector3 ChestPosition(Vector3 killPosition, Vector3 playerPosition)
        {
            if (!NavMesh.SamplePosition(killPosition, out var origin, 1.1f, NavMesh.AllAreas)) return killPosition;
            Vector3 direction = Vector3.ProjectOnPlane(playerPosition - origin.position, Vector3.up).normalized;
            if (direction.sqrMagnitude < .01f) direction = Vector3.forward;
            foreach (float angle in new[] { 0f, 60f, -60f, 120f, -120f, 180f })
            {
                var candidate = origin.position + Quaternion.Euler(0, angle, 0) * direction * 1.8f;
                if (NavMesh.SamplePosition(candidate, out var placement, .55f, NavMesh.AllAreas)
                    && !NavMesh.Raycast(origin.position, placement.position, out _, NavMesh.AllAreas))
                    return placement.position + .06f * Vector3.up;
            }
            return origin.position + .06f * Vector3.up;
        }

        private static GameObject CreateChest(Vector3 position)
        {
            string title = outdoor ? "Zone clear chest" : IsRaid(SceneManager.GetActiveScene().name) ? "Raid clear chest" : "Dungeon clear chest";
            var root = new GameObject(title);
            var player = GameData.PlayerStats.Myself.transform;
            root.transform.position = ChestPosition(position, player.position);
            if (!twistPaid && DungeonTwists.ChestPiece(SceneManager.GetActiveScene().name, tier) is Item extra)
            {
                twistPaid = true;
                Rewards.Add((extra, 1));
            }
            Vector3 towardPlayer = Vector3.ProjectOnPlane(player.position - root.transform.position, Vector3.up);
            if (towardPlayer.sqrMagnitude > .01f) root.transform.rotation = Quaternion.LookRotation(towardPlayer);
            // A raid's chest is a grade richer, and so is every third Heroic Tier's.
            ClearanceCoffer.Attach(root, (outdoor ? 0 : 1) + (tier + 2) / 3 - (tier >= 10 ? 1 : 0) + (IsRaid(root.scene.name) ? 1 : 0));
            return root;
        }

        private static bool NearChest(Stats player) => chest != null && player?.Myself != null && player.Myself.Alive
            && Vector3.SqrMagnitude(player.Myself.transform.position - chest.transform.position) <= 64f;

        private static bool Visible => run != null && !GameData.Zoning && !GameData.InCharSelect
            && (run.Bosses > 0 || run.TrashNeeded > 0);

        private static bool Paused => HeroicRewards.ActiveTier != tier;
        private static Rect Panel
        {
            get
            {
                float width = Mathf.Min(open ? 440 : 292, Screen.width - 24);
                float height = confirmReset ? 123 : open ? Choices.Count > 0 ? 470 : 358 : Paused || ShownComplete || Coop && !zoneOwner && !Following ? 106 : 72;
                return new Rect((Screen.width - width) / 2f, 54, width, height);
            }
        }

        // Where the zone event panel starts.
        internal static float PanelBottom => Visible ? Panel.yMax : 48f;

        internal static bool Covers(Vector2 mouse) => Visible
            && Panel.Contains(new Vector2(mouse.x, Screen.height - mouse.y));

        private static bool CanOpenChest => ShownComplete && NearChest(owner) && !GameData.InCombat;
        private static bool HasRewards => Rewards.Count > 0 || Choices.Count > 0 || ShownComplete && !choicesMade && chest != null || run?.GoldRemaining > 0;
        private static bool CanResetRun => run != null && owner != null && owner == GameData.PlayerStats
            && owner.Myself != null && owner.Myself.Alive && !GameData.InCombat && !GameData.Zoning && !GameData.InCharSelect
            && sceneHandle == SceneManager.GetActiveScene().handle && zoneOwner;

        // Why the area cannot be reset now although nothing else stands in the way: the respawns would feed a contract against the clock.
        internal static string ResetLocked
        {
            get
            {
                string scene = SceneManager.GetActiveScene().name;
                if (run == null || ShownComplete || ShownPercent >= 100) return null;
                if (DungeonRuns.OnContract) return $"A dungeon contract is under way: clear the area to 100% first ({ShownPercent}% now), or give up the run.";
                var timed = DungeonContracts.TimedHere(scene);
                return timed == null ? null : $"{DungeonContracts.Title(timed)} is against the clock: clear the area to 100% first ({ShownPercent}% now), or abandon the contract.";
            }
        }

        private static bool ResetArea()
        {
            if (ResetLocked is string locked)
            {
                confirmReset = false;
                UpdateSocialLog.LogAdd("The area cannot be reset yet. " + locked, "yellow");
                return false;
            }
            if (!CanResetRun || Coop && !CoopDifficulty.CheckZoneOwner()) return false;
            resetSerial = UnityEngine.Random.Range(1, int.MaxValue);
            var scene = SceneManager.GetActiveScene();
            if (IsRaid(scene.name))
            {
                var area = TravelZones.Find(scene.name);
                if (area == null || GameData.SceneChange == null) return false;
                BroadcastReset(scene.name, raid: true);
                GameData.SceneChange.ChangeSceneSafe(area.Scene, area.Entrance, area.Sun, area.Heading);
                Reset();
                return true;
            }
            var fresh = BuildRoster(scene);
            if (fresh == null) return false;
            foreach (var spawn in SpawnPointManager.SpawnPointsInScene)
            {
                if (!AvailableSpawn(spawn, scene) || !fresh.Contains(spawn.GetInstanceID()) || Living(spawn.SpawnedNPC)) continue;
                // Native spawn logic still checks quest gates and the time of day. Prior corpses keep their own loot.
                spawn.actualSpawnDelay = 0f;
                spawn.recentlyKilled = 0f;
            }
            if (chest != null) UnityEngine.Object.Destroy(chest);
            chest = null;
            Rewards.Clear();
            ForgetChoices();
            lootScroll = Vector2.zero;
            open = revealed = exhausted = confirmReset = twistPaid = false;
            tier = HeroicRewards.ActiveTier;
            LevelSync.NewVisit();
            BossBoons.NewVisit();
            DungeonRuns.AreaReset();
            run = fresh;
            resetRosterAt = Time.unscaledTime + .5f;
            broadcastAt = 0f;
            return true;
        }

        internal static void Draw(AtlasBoardSkin skin, AtlasUiTheme theme)
        {
            if (!Visible) return;
            bool confirming = confirmReset;
            var panel = Panel;
            // The window of a piece looked at from here may lie over the chest.
            if (shown == null && HoverText.Over(panel)) return;
            if (Event.current.type == EventType.Repaint) hovered = null;
            skin.Panel(panel);
            Rect inner = new Rect(panel.x + 12, panel.y + 7, panel.width - 24, panel.height - 14);
            GUI.BeginGroup(inner);
            try
            {
                float width = inner.width;
                bool raid = IsRaid(SceneManager.GetActiveScene().name);
                string title = outdoor ? "Zone Clear" : raid ? "Raid Clear" : "Dungeon Clear";
                GUI.Label(new Rect(0, 0, width - 137, 24), title, theme.RowName);
                GUI.Label(new Rect(width - 135, 0, 43, 24), $"{ShownPercent}%", theme.ResourceAmount);
                bool enabled = GUI.enabled;
                GUI.enabled = enabled && CanResetRun && !confirming;
                bool locked = ResetLocked != null;
                if (Coop && !zoneOwner)
                    GUI.Label(new Rect(width - 72, 2, 72, 20), "Host resets", theme.Status);
                else if (GreyButton(new Rect(width - 88, 0, 88, 22), locked ? "At 100%" : "Reset area", theme.Tab, locked))
                {
                    if (locked) ResetArea();
                    else if (run.HasKills || HasRewards || OthersHere) confirmReset = true;
                    else ResetArea();
                }
                GUI.enabled = enabled;
                AtlasBoardSkin.Rule(0, 25, width);
                string objective = outdoor && ShownBosses == 0 ? "Defeat enemies in this zone" : $"Bosses {ShownBossKills}/{ShownBosses}";
                GUI.Label(new Rect(0, 28, width, 18), objective, theme.Column);
                if (DungeonTwists.Mask != 0)
                {
                    int twists = DungeonRuns.Count(DungeonTwists.Mask);
                    var twist = new GUIContent(twists == 1 ? "Twist: " + DungeonTwists.Names(DungeonTwists.Mask) : $"Twists: {twists}");
                    float twistWidth = theme.Column.CalcSize(twist).x + 4f;
                    GUI.Label(new Rect(width - twistWidth, 28, twistWidth, 18), twist, theme.Column);
                }
                AtlasBoardSkin.Fill(new Rect(0, 49, width, 7), AtlasBoardSkin.Bronze);
                AtlasBoardSkin.Fill(new Rect(1, 50, width - 2, 5), AtlasBoardSkin.Ink);
                if (ShownPercent > 0)
                    AtlasBoardSkin.Fill(new Rect(1, 50, (width - 2) * ShownPercent / 100f, 5), AtlasBoardSkin.Gold);

                if (confirming)
                {
                    GUI.Label(new Rect(0, 58, width, 23), (OthersHere ? "Restart at 0% for everyone here. " : "Restart at 0%. ")
                        + (raid ? "Unclaimed loot is lost." : "Unclaimed chest loot is lost."), theme.Column);
                    GUI.enabled = enabled && CanResetRun;
                    if (GUI.Button(new Rect(0, 82, width / 2f - 3, 25), "Restart", theme.Action)) ResetArea();
                    GUI.enabled = enabled;
                    if (GUI.Button(new Rect(width / 2f + 3, 82, width / 2f - 3, 25), "Cancel", theme.Tab)) confirmReset = false;
                }
                else if (Coop && !zoneOwner && !Following)
                    GUI.Label(new Rect(0, 61, width, 26), "Waiting for the host's progress…", theme.Column);
                else if (Paused)
                    GUI.Label(new Rect(0, 61, width, 26),
                        tier == 0 ? "Return to Normal to resume" : $"Return to Heroic Tier {tier} to resume", theme.Column);
                else if (open)
                    DrawChestLoot(new Rect(0, 62, width, inner.height - 62), theme);
                else if (CanOpenChest)
                {
                    if (GUI.Button(new Rect(0, 62, width, 27), "Open clearance chest", theme.Action)) Open();
                }
                else if (exhausted)
                    GUI.Label(new Rect(0, 61, width, 26), "Run complete", theme.Status);
                else if (ShownComplete)
                    GUI.Label(new Rect(0, 61, width, 26),
                        NearChest(owner) ? "Leave combat to open the chest" : "Clearance chest ready", theme.Status);
            }
            finally { GUI.EndGroup(); }
        }

        // Greyed, but a click still says why.
        private static bool GreyButton(Rect at, string text, GUIStyle style, bool grey)
        {
            var plain = GUI.color;
            if (grey) GUI.color = new Color(plain.r, plain.g, plain.b, plain.a * .55f);
            bool pressed = GUI.Button(at, text, style);
            GUI.color = plain;
            return pressed;
        }

        private static void DrawChestLoot(Rect bounds, AtlasUiTheme theme)
        {
            GUILayout.BeginArea(bounds);
            try
            {
                // Names have a fixed width and wrap, so a long one never pushes its button out of the window.
                nameStyle ??= new GUIStyle(GUI.skin.label) { wordWrap = true, alignment = TextAnchor.MiddleLeft };
                float nameWidth = bounds.width - 150;
                lootScroll = GUILayout.BeginScrollView(lootScroll, false, false, GUIStyle.none, GUI.skin.verticalScrollbar, GUILayout.Height(bounds.height - 33));
                if (run.GoldRemaining > 0)
                {
                    GUILayout.BeginHorizontal();
                    GUILayout.Label($"{run.GoldRemaining:N0} gold", theme.ResourceAmount, GUILayout.ExpandWidth(true));
                    if (GUILayout.Button("Take", theme.Tab, GUILayout.Width(55), GUILayout.Height(26))) TakeGold();
                    GUILayout.EndHorizontal();
                }
                if (Choices.Count > 0)
                {
                    GUILayout.Label("Keep one of these. The others become shards.", theme.Column);
                    for (int i = 0; i < Choices.Count; i++)
                    {
                        var (item, quality) = Choices[i];
                        GUILayout.BeginHorizontal();
                        Icon(item);
                        var usual = GUI.contentColor;
                        GUI.contentColor = RareLootBeam.ColorFor(Math.Max(1, FusionGameplay.LootBeamRarity(item, quality)));
                        GUILayout.Label($"{item.ItemName}{(EquipmentFusion.CanFuse(item) && EquipmentFusion.RankOf(quality) > 0 ? " " + EquipmentFusion.RankLabel(quality) : "")}\n{SlotName(item)}", nameStyle, GUILayout.Width(nameWidth));
                        GUI.contentColor = usual;
                        if (Event.current.type == EventType.Repaint && GUILayoutUtility.GetLastRect().Contains(Event.current.mousePosition)) { hovered = item; hoveredQuality = quality; }
                        if (GUILayout.Button("Choose", theme.Action, GUILayout.Width(70), GUILayout.Height(28)) && Choose(i)) { GUILayout.EndHorizontal(); break; }
                        if (Event.current.type == EventType.Repaint) ChooseRoomForTest = bounds.width - 16f - GUILayoutUtility.GetLastRect().xMax;
                        GUILayout.EndHorizontal();
                    }
                }
                for (int i = 0; i < Rewards.Count; i++)
                {
                    var entry = Rewards[i];
                    GUILayout.BeginHorizontal();
                    Icon(entry.Item);
                    string rank = EquipmentFusion.CanFuse(entry.Item) && EquipmentFusion.RankOf(entry.Quality) > 0
                        ? " " + EquipmentFusion.RankLabel(entry.Quality) : "";
                    var formerColor = GUI.contentColor;
                    int rarity = DungeonLoot.Rarity(entry.Item);
                    if (rarity > 0) GUI.contentColor = RareLootBeam.ColorFor(rarity);
                    GUILayout.Label(entry.Item.ItemName + rank, nameStyle, GUILayout.Width(nameWidth + 15));
                    GUI.contentColor = formerColor;
                    if (GUILayout.Button("Take", theme.Tab, GUILayout.Width(55), GUILayout.Height(26)) && Take(i)) i--;
                    GUILayout.EndHorizontal();
                }
                if (!HasRewards) GUILayout.Label("The chest is empty.");
                GUILayout.EndScrollView();
                GUILayout.BeginHorizontal();
                if ((Rewards.Count > 0 || run.GoldRemaining > 0) && GUILayout.Button("Loot all", theme.Action, GUILayout.Height(26)))
                {
                    TakeGold();
                    for (int i = 0; i < Rewards.Count; i++)
                        if (Take(i)) i--;
                }
                if (GUILayout.Button("Close", theme.Tab, GUILayout.Height(26))) Close();
                GUILayout.EndHorizontal();
            }
            finally { GUILayout.EndArea(); }
        }

        private static bool Open()
        {
            if (exhausted || !NearChest(owner) || GameData.InCombat || GameData.Zoning || HeroicRewards.ActiveTier != tier) return false;
            open = revealed = true;
            MakeChoices();
            chest.GetComponent<ClearanceCoffer>()?.Open();
            lootScroll = Vector2.zero;
            return true;
        }

        private static void Icon(Item item)
        {
            var at = GUILayoutUtility.GetRect(28, 28, GUILayout.Width(28), GUILayout.Height(28));
            if (!(item.ItemIcon is Sprite icon) || icon == null) return;
            var uv = UnityEngine.Sprites.DataUtility.GetOuterUV(icon);
            GUI.DrawTextureWithTexCoords(at, icon.texture, new Rect(uv.x, uv.y, uv.z - uv.x, uv.w - uv.y), true);
        }

        private static string SlotName(Item item) => item.RequiredSlot switch
        {
            Item.SlotType.Primary => "Main hand", Item.SlotType.Secondary => "Off hand", Item.SlotType.PrimaryOrSecondary => "Either hand",
            _ => item.RequiredSlot.ToString()
        };

        private static void ForgetChoices() { Pool.Clear(); Choices.Clear(); choicesMade = died = false; }

        // How good the pieces are: a clear without dying, under twists or of a raid offers better ones, a zone in the open lesser ones.
        internal static int ChoiceScore(bool died, int twists, bool raid, bool outdoor) => (died ? 0 : 1) + (twists >= 2 ? 1 : 0) + (twists >= 4 ? 1 : 0) + (raid ? 1 : 0) - (outdoor ? 1 : 0);
        internal static (DungeonContracts.Grade Grade, int Rank) ChoiceGrade(int score) => (score < 0 ? DungeonContracts.Grade.Medium : score == 0 ? DungeonContracts.Grade.Veteran
            : score < 3 ? DungeonContracts.Grade.Elite : DungeonContracts.Grade.Impossible, Mathf.Clamp(score + 1, 0, 4));

        private static void MakeChoices()
        {
            if (choicesMade || owner == null) return;
            choicesMade = true;
            string scene = SceneManager.GetActiveScene().name;
            var (grade, rank) = ChoiceGrade(ChoiceScore(died, DungeonRuns.Count(DungeonTwists.Mask), IsRaid(scene), outdoor));
            // Something for the class, each for another slot.
            bool Fits(Item item) => item != null && DungeonLoot.UsableBy(item, owner.CharacterClass) && Choices.All(one => one.Item.Id != item.Id && one.Item.RequiredSlot != item.RequiredSlot);
            void Offer(Item item, int quality)
            {
                if (Choices.Count >= ChoiceCount || !Fits(item)) return;
                bool ranked = EquipmentFusion.CanFuse(item) && item.RequiredSlot != Item.SlotType.Aura;
                Choices.Add((item, !ranked ? 1 : EquipmentFusion.RankOf(quality) >= rank ? quality : EquipmentFusion.StandardQuality(rank)));
            }
            // The rarest of what the enemies here could have dropped, then what the place is known for.
            foreach (var (item, quality) in Pool.Select(entry => (entry.Item, entry.Quality, Rare: FusionGameplay.GlowRarity(null, entry.Item, entry.Quality)))
                .Where(entry => entry.Rare >= 5).OrderByDescending(entry => entry.Rare).Select(entry => (entry.Item, entry.Quality)).ToArray())
                if (Choices.Count < ChoiceCount - 1) Offer(item, quality);
            string source = tier >= 1 && DungeonLoot.HasTable(scene) ? LevelSync.GearScene(scene) : scene;
            foreach (var item in AreaLoot.Pieces(source, 12, tier, owner, Math.Max(1, owner.Level), grade, () => UnityEngine.Random.Range(1, 100000))) Offer(item, 1);
            Pool.Clear();
        }

        private static bool Choose(int index)
        {
            if (!CanTake() || (uint)index >= (uint)Choices.Count) return false;
            var (item, quality) = Choices[index];
            var inventory = GameData.PlayerInv;
            if (!inventory.AddItemToInv(item, quality)) { UpdateSocialLog.LogAdd("Make room in your bags first.", "yellow"); return false; }
            Choices.RemoveAt(index);
            int shards = Choices.Sum(one => Salvage.Worth(one.Item, one.Quality).Shards);
            Choices.Clear();
            hovered = null;
            Salvage.Gain(inventory, shards, 0);
            UpdateSocialLog.LogAdd($"You keep {item.ItemName}. The other pieces become {shards} fusion shards.", "yellow");
            return true;
        }

        // The piece under the mouse, in the game's own window beside the chest.
        private static GUIStyle nameStyle;
        internal static float ChooseRoomForTest = -1f;
        private static Item hovered, shown;
        private static int hoveredQuality = 1;
        private static readonly System.Reflection.MethodInfo CloseItem = AccessTools.DeclaredMethod(typeof(ItemInfoWindow), "CloseItemWindow");
        private static void ShowChoice(Item item)
        {
            if (item == shown) return;
            shown = item;
            var window = GameData.ItemInfoWindow;
            if (window == null) return;
            if (item == null) { CloseItem?.Invoke(window, null); return; }
            var panel = Panel;
            window.DisplayItem(item, new Vector2(panel.xMax + 20f, Screen.height - panel.y), hoveredQuality, GameData.PlayerInv);
        }

        // For the live test.
        internal static (Item Item, int Quality)[] ChoicesForTest => Choices.ToArray();
        internal static int RewardGearForTest => Rewards.Count(entry => entry.Item.RequiredSlot != Item.SlotType.General);
        internal static Vector3? ChestForTest => chest != null ? chest.transform.position : (Vector3?)null;
        internal static bool OpenForTest() => Open();
        internal static bool ChooseForTest(int index) => Choose(index);
        internal static void HoverForTest(int index) { hovered = index < 0 ? null : Choices[index].Item; hoveredQuality = index < 0 ? 1 : Choices[index].Quality; ShowChoice(hovered); }

        private static bool Take(int index)
        {
            if (!CanTake() || (uint)index >= (uint)Rewards.Count) return false;
            var entry = Rewards[index];
            if (!GameData.PlayerInv.AddItemToInv(entry.Item, entry.Quality)) return false;
            Rewards.RemoveAt(index);
            return true;
        }

        private static bool CanTake() => open && !GameData.InCombat && !GameData.Zoning && !Paused
            && NearChest(owner) && GameData.PlayerInv != null;

        private static bool TakeGold()
        {
            if (!CanTake()) return false;
            var inventory = GameData.PlayerInv;
            int gold = run.ClaimGold(inventory.Gold);
            if (gold == 0) return false;
            inventory.Gold += gold;
            inventory.UpdatePlayerInventory();
            return true;
        }

        private static void Close()
        {
            open = false;
            if (HasRewards) return;
            exhausted = true;
            if (chest != null) UnityEngine.Object.Destroy(chest);
            chest = null;
        }

        internal static IEnumerable<string> PlayersHere(string scene)
        {
            foreach (var friend in CoopInvites.Friends())
                if (friend.Zone == scene && !string.IsNullOrEmpty(friend.Name)) yield return friend.Name;
        }

        private static bool OthersHere => Coop && PlayersHere(SceneManager.GetActiveScene().name).Any();

        private static void Broadcast(Scene scene)
        {
            broadcastAt = Time.unscaledTime + 1f;
            if (Paused) return;
            var spot = chest != null ? chest.transform.position : (Vector3?)null;
            foreach (string name in PlayersHere(scene.name))
                CoopTrade.SendZone(name, "STATE", scene.name, tier, run.Percent, run.BossKills, run.Bosses, run.Complete ? 1 : 0, resetSerial,
                    spot.HasValue ? spot.Value.x.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) : "",
                    spot.HasValue ? spot.Value.y.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) : "",
                    spot.HasValue ? spot.Value.z.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) : "", DungeonTwists.Day);
        }

        private static void BroadcastReset(string scene, bool raid)
        {
            if (!Coop) return;
            foreach (string name in PlayersHere(scene)) CoopTrade.SendZone(name, "RESET", scene, resetSerial, raid ? 1 : 0);
        }

        private static int Number(string[] parts, int index) => index < parts.Length
            && int.TryParse(parts[index], System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int value) ? value : 0;

        private static float? Coordinate(string[] parts, int index) => index < parts.Length
            && float.TryParse(parts[index], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float value) ? value : (float?)null;

        // Called for hidden zone messages from another player in the session.
        internal static void ReceiveShared(string from, string[] parts)
        {
            if (parts.Length < 3 || !Coop) return;
            // The zone owner runs its own clear and ignores anyone else's.
            zoneOwner = CoopDifficulty.CheckZoneOwner();
            if (zoneOwner) return;
            var scene = SceneManager.GetActiveScene();
            if (parts[1] != scene.name) return;
            if (parts[0] == "RESET")
            {
                int serial = Number(parts, 2);
                if (serial != 0 && serial != followedSerial) { followedSerial = serial; followedHost = from; ApplyHostReset(scene, Number(parts, 3) == 1); }
                return;
            }
            if (parts[0] != "STATE" || parts.Length < 8) return;
            if (!outdoor) DungeonTwists.Follow(scene.name, Number(parts, 11));
            int hostSerial = Number(parts, 7);
            bool sameHost = followedHost == from;
            if (sameHost && followedSerial != -1 && hostSerial != followedSerial) ApplyHostReset(scene, false);
            followedSerial = hostSerial;
            followedHost = from;
            var x = Coordinate(parts, 8); var y = Coordinate(parts, 9); var z = Coordinate(parts, 10);
            shared = new SharedClear
            {
                From = from, Scene = parts[1], Tier = Number(parts, 2), Percent = Math.Max(0, Math.Min(100, Number(parts, 3))),
                BossKills = Number(parts, 4), Bosses = Number(parts, 5), Complete = Number(parts, 6) == 1, Serial = hostSerial,
                Chest = x.HasValue && y.HasValue && z.HasValue ? new Vector3(x.Value, y.Value, z.Value) : (Vector3?)null,
                Seen = Time.unscaledTime
            };
        }

        // The host reset the area: its spawns refill for everyone, and this game starts its own run and chest over.
        private static void ApplyHostReset(Scene scene, bool raid)
        {
            if (raid)
            {
                var area = TravelZones.Find(scene.name);
                if (area != null && GameData.SceneChange != null && !GameData.Zoning)
                {
                    GameData.SceneChange.ChangeSceneSafe(area.Scene, area.Entrance, area.Sun, area.Heading);
                    Reset();
                }
                return;
            }
            if (chest != null) UnityEngine.Object.Destroy(chest);
            chest = null;
            Rewards.Clear();
            ForgetChoices();
            lootScroll = Vector2.zero;
            open = revealed = exhausted = confirmReset = twistPaid = false;
            run = BuildRoster(scene) ?? run;
            resetRosterAt = Time.unscaledTime + .5f;
            if (shared != null) { shared.Percent = shared.BossKills = 0; shared.Complete = false; shared.Chest = null; }
            UpdateSocialLog.LogAdd("The host reset this area.", "yellow");
        }

        // Following the host: the chest appears when the host's run completes, next to the host's chest.
        private static void FollowHostChest(Stats player)
        {
            if (shared.Complete && chest == null && (!exhausted || HasRewards))
            {
                chest = CreateChest(shared.Chest ?? player.Myself.transform.position);
                exhausted = false;
            }
            else if (!shared.Complete && chest != null)
            {
                UnityEngine.Object.Destroy(chest);
                chest = null;
            }
        }

        internal static void Reset()
        {
            hovered = null;
            ShowChoice(null);
            shared = null;
            followedSerial = -1;
            followedHost = null;
            if (chest != null) UnityEngine.Object.Destroy(chest);
            chest = null;
            owner = null;
            sceneHandle = 0;
            resetRosterAt = 0f;
            open = revealed = exhausted = zoneTransition = outdoor = confirmReset = twistPaid = false;
            Rewards.Clear();
            ForgetChoices();
            run = null;
        }
    }
}
