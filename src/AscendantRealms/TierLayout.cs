using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;

namespace AscendantRealms
{
    // Where the enemies of an area stand on a Heroic Tier, and who they are. When an area loads, before its first enemy
    // appears, the host of the tier regroups the area's spawn points into squads and gives some squads to its own creatures.
    // Respawns follow, because the spawn points themselves moved. The same area and tier always look the same.
    // Bosses, named, rare, night and quest enemies stay where they are, and most of every kind stays at home for contracts.
    internal static class TierLayout
    {
        internal const int ManyOfAKind = 8;
        internal const float InvadersOfAKind = .4f, InvaderSquads = .5f, SwarmHealth = .6f, SwarmDamage = .7f, SwarmMore = .5f,
            Gather = 45f, Apart = 15f, FoesApart = 35f, EntranceClear = 22f, BossClear = 12f;

        internal sealed class Slot
        {
            internal SpawnPoint Spawn;
            internal Squad Squad;
            internal TierSquads.Role Role;
            internal bool Extra, Weak;
            // Where it stood, and what lived there before an invader came.
            internal Vector3 Home;
            internal GameObject Local, Invader;
            internal float Wander;
            internal List<GameObject> Commons;
        }

        internal sealed class Squad
        {
            internal Vector3 Centre;
            internal bool Invaders, Moving, Patrol;
            // Of the leader of a patrol.
            internal string Name;
            internal List<Vector3> Round = new List<Vector3>();
            internal readonly List<Slot> Slots = new List<Slot>();
        }

        private static readonly Dictionary<SpawnPoint, Slot> Slots = new Dictionary<SpawnPoint, Slot>();
        internal static readonly List<Squad> Squads = new List<Squad>();
        private static readonly Dictionary<string, GameObject> Prefabs = new Dictionary<string, GameObject>(StringComparer.Ordinal);
        private static int scene;
        internal static int Tier { get; private set; }
        // On Normal, a part of the enemies stand in small packs, and more of them in dungeons. Nobody else moves in.
        internal static bool Packs { get; private set; }
        internal static bool PacksPausedForTest;
        internal const int PackLevel = 4;
        private const float PackGather = 30f;
        private static bool PacksWanted(Scene place) => !PacksPausedForTest && HeroicRewards.ActiveTier < 1 && !CoopInvites.Running && (DungeonClear.IsOutdoor(place.name) || DungeonClear.IsDungeon(place.name) && !DungeonClear.IsRaid(place.name));
        internal static bool In(Scene place) => scene == place.handle;
        internal static Slot Of(SpawnPoint spawn) => !(spawn is null) && Slots.TryGetValue(spawn, out var slot) ? slot : null;
        internal static bool Extra(SpawnPoint spawn) => Of(spawn)?.Extra == true;
        internal static bool Patrol(SpawnPoint spawn) => Of(spawn)?.Squad?.Patrol == true;
        // Those with a job never become champions, so the others do more often, and an area has as many as ever.
        internal static float ChampionFactor
        {
            get
            {
                if (Tier < 1 || Slots.Count == 0) return 1f;
                int ordinary = 0, jobs = 0;
                foreach (var squad in Squads) if (!squad.Patrol) foreach (var slot in squad.Slots) { if (!slot.Extra) ordinary++; if (slot.Role != TierSquads.Role.None) jobs++; }
                int all = Math.Max(1, Alone + ordinary), free = Alone + Squads.Where(squad => !squad.Patrol).Sum(squad => squad.Slots.Count) - jobs;
                return Mathf.Clamp(all / (float)Math.Max(1, free), .5f, 4f);
            }
        }
        internal static int Alone { get; private set; }
        internal static bool Invaded(SpawnPoint spawn) => Of(spawn)?.Invader != null;
        // For the live test.
        internal static string Report { get; private set; } = "";

        internal static void Install(Harmony harmony) => harmony.Patch(AccessTools.DeclaredMethod(typeof(SpawnPoint), "SpawnNPC"),
            prefix: new HarmonyMethod(typeof(TierLayout), nameof(BeforeSpawn)), postfix: new HarmonyMethod(typeof(TierLayout), nameof(AfterSpawn)));

        private static void BeforeSpawn(SpawnPoint __instance)
        {
            var place = __instance.gameObject.scene;
            if (place.handle == scene) return;
            scene = place.handle; Tier = 0; Packs = false;
            Slots.Clear(); Squads.Clear();
            Report = "";
            if (!TierWorlds.Place(place.name) || place != SceneManager.GetActiveScene()) return;
            if (Wanted > 0 || PacksWanted(place)) Plan(place, Wanted);
        }

        private static int Wanted => TierWorlds.PausedForTest || CoopInvites.Running ? 0 : HeroicRewards.ActiveTier;
        private static float followAt;

        // The tier can change while the player stands in the area: another host moves in at once.
        internal static void Follow(Scene place)
        {
            if (Time.time < followAt) return;
            followAt = Time.time + .5f;
            if (scene != place.handle || Wanted == Tier || GameData.InCombat || CoopInvites.Running || SpawnPointManager.SpawnPointsInScene == null || !TierWorlds.Place(place.name)) return;
            var moved = new HashSet<SpawnPoint>(Slots.Keys);
            foreach (var slot in Slots.Values.ToArray())
            {
                var spawn = slot.Spawn;
                if (spawn == null) continue;
                if (slot.Extra)
                {
                    moved.Remove(spawn);
                    Dismiss(spawn);
                    SpawnPointManager.SpawnPointsInScene.Remove(spawn);
                    UnityEngine.Object.Destroy(spawn.gameObject);
                    continue;
                }
                spawn.transform.position = slot.Home;
                if (slot.Commons == null) continue;
                spawn.RandomWanderRange = slot.Wander;
                spawn.CommonSpawns = slot.Commons;
            }
            Slots.Clear(); Squads.Clear();
            Tier = 0; Packs = false; Report = "";
            if (Wanted > 0 || PacksWanted(place)) Plan(place, Wanted);
            moved.UnionWith(Slots.Keys);
            // Those who live appear anew in their new place; the dead come back when they would.
            foreach (var spawn in moved)
                if (spawn != null && spawn.SpawnedNPC != null && spawn.SpawnedNPC.GetComponent<Character>() is Character one && one.Alive && Of(spawn)?.Extra != true)
                {
                    Dismiss(spawn);
                    Delay(spawn) = 0f;
                }
            DungeonClear.EnemiesMoved();
        }

        private static readonly AccessTools.FieldRef<SpawnPoint, float> Delay = AccessTools.FieldRefAccess<SpawnPoint, float>("actualSpawnDelay");
        private static void Dismiss(SpawnPoint spawn)
        {
            var npc = spawn.SpawnedNPC;
            if (npc == null || npc.GetComponent<Character>()?.Alive != true) return;
            NPCTable.LiveNPCs?.Remove(npc);
            UnityEngine.Object.Destroy(npc.gameObject);
            spawn.SpawnedNPC = null;
        }

        private static void Plan(Scene place, int tier)
        {
            Tier = tier; Packs = tier < 1;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            try { Arrange(place, TierWorlds.At(tier) ?? (DungeonClear.IsDungeon(place.name) ? TierWorlds.Halls : TierWorlds.Loose), tier); }
            catch (Exception exception) { Debug.LogWarning("[AscendantRealms] Tier layout: " + exception); }
            Report += $" in {watch.ElapsedMilliseconds} ms";
        }

        // --- The plan -----------------------------------------------------------------------------------------------------------

        internal static NPC Kind(SpawnPoint spawn) => spawn.CommonSpawns != null && spawn.CommonSpawns.Count > 0 && spawn.CommonSpawns[0] != null ? spawn.CommonSpawns[0].GetComponent<NPC>() : null;

        // An ordinary place for ordinary enemies: nothing in the game waits for exactly this one.
        internal static bool Ordinary(SpawnPoint spawn, string zone)
        {
            if (!spawn.isActiveAndEnabled || !spawn.canSpawn || spawn.NightSpawn || spawn.Protector != null || spawn.SpawnUponQuestComplete != null
                || spawn.PatrolPoints?.Count > 0 || spawn.EventNodes?.Count > 0 || spawn.EventPoints?.Count > 0 || spawn.EssentailSpawnPoints?.Count > 0
                || spawn.StopIfQuestComplete?.Count > 0 || spawn.NPCSpecificObject != null || !(spawn.CommonSpawns?.Count > 0)) return false;
            return spawn.CommonSpawns.All(prefab => prefab != null && prefab.GetComponent<NPC>() is NPC npc && Common(npc) && !DungeonClear.Boss(npc, zone)
                && DungeonClear.Placements(npc, zone) > 1);
        }

        private static bool Common(NPC npc)
        {
            var character = npc.GetComponent<Character>();
            return DungeonClear.Combatant(npc) && npc.GetComponent<Stats>() != null && character.BossXp <= 1f && !character.Invulnerable && npc.GetComponent<NPCInvuln>() == null
                && character.QuestCompleteOnDeath == null && character.SpawnOnDeath == null && string.IsNullOrEmpty(npc.SetAchievementOnDefeat);
        }

        internal static bool Ground(Vector3 at, out Vector3 ground, float reach = 4f)
        {
            bool found = NavMesh.SamplePosition(at, out var hit, reach, NavMesh.AllAreas);
            ground = hit.position;
            return found;
        }

        private static void Arrange(Scene place, TierWorlds.World world, int tier)
        {
            string zone = place.name;
            var random = new System.Random(unchecked(DungeonContracts.StableHash(zone) * 17 + tier * 7919));
            var all = SpawnPointManager.SpawnPointsInScene.Where(spawn => spawn != null && spawn.gameObject.scene == place).ToList();
            var free = all.Where(spawn => Ordinary(spawn, zone) && Ground(spawn.transform.position, out _)
                && (tier > 0 || Kind(spawn).GetComponent<Stats>().Level + spawn.levelMod >= PackLevel)).ToList();
            // Contracts under way count on their targets.
            var wanted = new HashSet<string>(DungeonContracts.Active.Where(contract => contract.Scene == zone && contract.Target != null).Select(contract => contract.Target), StringComparer.Ordinal);
            var kinds = free.GroupBy(spawn => DungeonClear.BossName(Kind(spawn))).ToDictionary(group => group.Key, group =>
                group.Count() >= ManyOfAKind && !wanted.Contains(group.Key) ? Mathf.FloorToInt(group.Count() * InvadersOfAKind) : 0);
            var closed = new List<Vector3>();
            if (TravelZones.Find(zone) is TravelZones.Area area) closed.Add(area.Entrance);
            closed.AddRange(UnityEngine.Object.FindObjectsOfType<Zoneline>().Select(exit => exit.transform.position));
            var great = all.Where(spawn => Kind(spawn) is NPC npc && DungeonClear.Boss(npc, zone)).Select(spawn => spawn.transform.position).ToArray();
            var roles = TierWorlds.RolesOf(tier, zone, DungeonTwists.Today);
            float gather = tier > 0 ? Gather : PackGather;
            int goal = Mathf.RoundToInt(free.Count * world.Share), used = 0, extras = 0, invaders = 0;
            var rest = free.OrderBy(_ => random.Next()).ToList();
            foreach (var seed in rest.ToArray())
            {
                if (used >= goal) break;
                if (!rest.Contains(seed) || !Ground(seed.transform.position, out var centre)) continue;
                if (closed.Any(at => Vector3.Distance(at, centre) < EntranceClear) || great.Any(at => Vector3.Distance(at, centre) < BossClear)
                    || Squads.Any(other => Vector3.Distance(other.Centre, centre) < Apart)) continue;
                // A swarm is made of fewer real enemies, and its extra ones fill it up.
                int size = world.Spread == TierWorlds.Spread.Swarm ? Mathf.CeilToInt(world.Size / (1f + SwarmMore)) : world.Size;
                var members = rest.Where(other => other != seed && Vector3.Distance(other.transform.position, centre) < gather)
                    .OrderBy(other => Vector3.Distance(other.transform.position, centre)).Take(size * 3)
                    .Where(other => Friends(seed, other) && Ground(other.transform.position, out var from) && ZoneEvents.Reachable(centre, from, Gather * 1.8f)).Take(size - 1).ToList();
                members = members.Where((other, at) => members.Take(at).All(one => Friends(one, other))).ToList();
                if (members.Count == 0) continue;
                // Enemies of theirs keep a greater distance, as they would without a host.
                if (Squads.Any(other => Vector3.Distance(other.Centre, centre) < FoesApart && !Friends(seed, other.Slots[0].Spawn))) continue;
                members.Insert(0, seed);
                var squad = new Squad { Centre = centre };
                foreach (var spawn in members) { rest.Remove(spawn); squad.Slots.Add(new Slot { Spawn = spawn, Squad = squad, Home = spawn.transform.position, Wander = spawn.RandomWanderRange, Commons = spawn.CommonSpawns }); }
                used += members.Count;
                if (world.Spread == TierWorlds.Spread.Swarm)
                    for (int i = 0, more = Mathf.RoundToInt(members.Count * SwarmMore); i < more; i++) { squad.Slots.Add(new Slot { Squad = squad, Extra = true, Home = centre }); extras++; }
                squad.Moving = random.NextDouble() < world.Moving;
                squad.Round = new[] { centre }.Concat(squad.Slots.Where(slot => !slot.Extra).Select(slot => Ground(slot.Home, out var home) ? home : centre)
                    .Where(home => Vector3.Distance(home, centre) > 10f && great.All(at => Vector3.Distance(at, home) > BossClear)
                        && closed.All(at => Vector3.Distance(at, home) > EntranceClear))).Take(3).ToList();
                squad.Moving &= squad.Round.Count > 1;
                // A pack of the normal world has one enemy with a job.
                if (tier < 1) roles = new[] { TierWorlds.Loose.Roles[Squads.Count % TierWorlds.Loose.Roles.Length] };
                for (int i = 0; i < squad.Slots.Count; i++) if (TierSquads.Share(roles, squad.Slots.Count, i) is TierSquads.Role role) squad.Slots[i].Role = role;
                // Invaders come as whole squads.
                if (tier > 0 && random.NextDouble() < InvaderSquads && members.GroupBy(spawn => DungeonClear.BossName(Kind(spawn))).All(group => kinds[group.Key] >= group.Count()))
                {
                    var level = members.Max(spawn => Kind(spawn).GetComponent<Stats>().Level + spawn.levelMod);
                    var brood = Brood(world, level, random);
                    if (brood.Length > 0)
                    {
                        squad.Invaders = true;
                        foreach (var slot in squad.Slots)
                        {
                            if (slot.Spawn != null) kinds[DungeonClear.BossName(Kind(slot.Spawn))]--;
                            slot.Local = Kind(slot.Spawn ?? seed).gameObject;
                            slot.Invader = brood[random.Next(brood.Length)];
                            invaders++;
                        }
                    }
                }
                Squads.Add(squad);
                Settle(squad, seed, world.Spread == TierWorlds.Spread.Swarm, random);
            }
            Alone = rest.Count;
            if (world.Spread == TierWorlds.Spread.Swarm)
                foreach (var spawn in rest) Cast(Slots[spawn] = new Slot { Spawn = spawn, Weak = true, Home = spawn.transform.position, Wander = spawn.RandomWanderRange, Commons = spawn.CommonSpawns });
            Report = $"{all.Count} places, {free.Count} ordinary, {Squads.Count} squads of {string.Join("/", Squads.GroupBy(squad => squad.Slots.Count).OrderBy(group => group.Key).Select(group => $"{group.Key}x{group.Count()}"))}, "
                + $"{Squads.Count(squad => squad.Moving)} moving, {invaders} invaders, {extras} extra, {rest.Count} alone";
            Report += Patrols.Plan(place, tier, all, free, random);
        }

        // A patrol: more enemies of a kind the zone has, that belong to no place of it.
        internal static void Enlist(Squad squad, SpawnPoint seed, int size, int tier)
        {
            var roles = tier > 0 ? TierWorlds.At(tier)?.Roles ?? new TierSquads.Role[0] : new[] { TierWorlds.Loose.Roles[Squads.Count % TierWorlds.Loose.Roles.Length] };
            // What a swarm made weaker is still there as it was.
            var kinds = (IEnumerable<GameObject>)(Of(seed)?.Commons ?? seed.CommonSpawns);
            // One people: not a spider that walks with bears, only because they share a place.
            var first = kinds.First();
            string people = first.GetComponent<NPC>().NPCName.Split(' ')[0];
            kinds = kinds.Where(prefab => prefab == first || prefab.GetComponent<Character>().MyFaction == first.GetComponent<Character>().MyFaction && Math.Abs(prefab.GetComponent<Stats>().Level - first.GetComponent<Stats>().Level) <= 2
                && (prefab.GetComponent<NPC>().NPCName == first.GetComponent<NPC>().NPCName || people.Length > 3 && prefab.GetComponent<NPC>().NPCName.StartsWith(people, StringComparison.Ordinal))).ToList();
            for (int i = 0; i < size; i++)
            {
                var at = ZoneEvents.Around(squad.Centre, i * 360f / size, 3f);
                var spawn = UnityEngine.Object.Instantiate(seed.gameObject, at, seed.transform.rotation, seed.transform.parent).GetComponent<SpawnPoint>();
                spawn.name = "Ascendant patrol";
                spawn.SpawnPointIgnoresPastData = true;
                spawn.RareSpawns = new List<GameObject>();
                spawn.CommonSpawns = new List<GameObject>(kinds);
                spawn.RandomWanderRange = 0f;
                spawn.SpawnDelay = Mathf.Max(spawn.SpawnDelay, Patrols.Respawn);
                var slot = new Slot { Spawn = spawn, Squad = squad, Extra = true, Home = at };
                // The leader has no job but to lead.
                if (i > 0 && TierSquads.Share(roles, size - 1, i - 1) is TierSquads.Role role) slot.Role = role;
                squad.Slots.Add(slot);
                Slots[spawn] = slot;
            }
            Squads.Add(squad);
        }

        // Moves the spawn points of a squad together.
        private static void Settle(Squad squad, SpawnPoint seed, bool weak, System.Random random)
        {
            float turn = random.Next(360), step = 360f / squad.Slots.Count, wide = squad.Slots.Count > 4 ? 3.6f : 2.4f;
            for (int i = 0; i < squad.Slots.Count; i++)
            {
                var slot = squad.Slots[i];
                slot.Weak = weak;
                var at = ZoneEvents.Around(squad.Centre, turn + step * i, wide);
                if (slot.Extra)
                {
                    slot.Spawn = UnityEngine.Object.Instantiate(seed.gameObject, at, seed.transform.rotation, seed.transform.parent).GetComponent<SpawnPoint>();
                    slot.Spawn.name = "Ascendant extra enemy";
                    slot.Spawn.SpawnPointIgnoresPastData = true;
                    slot.Spawn.RareSpawns = new List<GameObject>();
                    slot.Spawn.CommonSpawns = new List<GameObject>(seed.CommonSpawns);
                }
                else slot.Spawn.transform.position = at;
                slot.Spawn.RandomWanderRange = 0f;
                Cast(slot);
                Slots[slot.Spawn] = slot;
            }
        }

        // Enemies made ready before they appear: Heroic Tiers read their health at the very moment they do.
        private static readonly Dictionary<(GameObject, GameObject, bool), GameObject> Ready = new Dictionary<(GameObject, GameObject, bool), GameObject>();
        private static Transform shelf;

        private static void Cast(Slot slot)
        {
            var kinds = slot.Invader != null ? new List<GameObject> { slot.Invader } : slot.Spawn.CommonSpawns;
            if (slot.Invader != null || slot.Weak) slot.Spawn.CommonSpawns = kinds.Select(prefab => Made(prefab, slot.Invader != null ? slot.Local : null, slot.Weak)).ToList();
        }

        private static GameObject Made(GameObject prefab, GameObject local, bool weak)
        {
            if (prefab == null) return null;
            if (Ready.TryGetValue((prefab, local, weak), out var made) && made != null) return made;
            // Nothing on a shelf that is switched off wakes up.
            if (shelf == null) { Ready.Clear(); var holder = new GameObject("Ascendant enemies"); holder.SetActive(false); shelf = holder.transform; }
            made = UnityEngine.Object.Instantiate(prefab, shelf);
            made.name = prefab.name;
            if (local != null) Disguise(made.GetComponent<NPC>(), local, 0);
            if (weak)
            {
                var stats = made.GetComponent<Stats>();
                stats.BaseHP = Math.Max(1, Mathf.RoundToInt(stats.BaseHP * SwarmHealth));
                var character = made.GetComponent<Character>();
                Experience(character) = Mathf.RoundToInt(Experience(character) * SwarmHealth);
            }
            return Ready[(prefab, local, weak)] = made;
        }

        // One of the host's creatures for its trial: of the level it is asked for, on nobody's side but its own, and worth nothing.
        internal static GameObject Challenger(GameObject prefab, int level, float health, float size, string name)
        {
            if (shelf == null) { Ready.Clear(); var holder = new GameObject("Ascendant enemies"); holder.SetActive(false); shelf = holder.transform; }
            foreach (Transform old in shelf) if (old.name.StartsWith("Trial of ", StringComparison.Ordinal)) UnityEngine.Object.Destroy(old.gameObject);
            var made = UnityEngine.Object.Instantiate(prefab, shelf);
            made.name = "Trial of " + prefab.name;
            var npc = made.GetComponent<NPC>();
            var stats = made.GetComponent<Stats>();
            var self = made.GetComponent<Character>();
            int from = Math.Max(1, stats.Level);
            float harder = LevelSync.DamageAt(level) / LevelSync.DamageAt(from);
            // Some creatures of the game have a hundred times the health of others, or hit far harder: here they are all ordinary.
            stats.BaseHP = Math.Max(1, Mathf.RoundToInt(LevelSync.HealthAt(level) * health));
            npc.DamageMult = Mathf.Min(1f, npc.DamageMult); npc.ArmorPenMult = Mathf.Min(1f, npc.ArmorPenMult); npc.NoDmgCap = false;
            stats.Level = level;
            npc.BaseAtkDmg = Mathf.RoundToInt(npc.BaseAtkDmg * harder); npc.OHAtkDmg = Mathf.RoundToInt(npc.OHAtkDmg * harder); npc.MinAtkDmg = Mathf.RoundToInt(npc.MinAtkDmg * harder);
            npc.PowerAttackBaseDmg = Mathf.RoundToInt(npc.PowerAttackBaseDmg * harder);
            npc.HardSetAC = Mathf.RoundToInt(npc.HardSetAC * (float)level / from);
            // Nobody may bring others along: what the game's casters summon is of any level, and would outlive the trial.
            npc.MyPetSpell = null;
            foreach (var script in made.GetComponents<MonoBehaviour>())
                if (script is NPCFightEvent || script is NPCSpawnEnvDmg) UnityEngine.Object.DestroyImmediate(script);
            npc.GroupEncounter = false; npc.NeverAggro = false; npc.AggroRegardlessOfLevel = true; npc.SetAchievementOnSpawn = ""; npc.SetAchievementOnDefeat = "";
            if (name != null) npc.NPCName = name;
            self.MyFaction = self.BaseFaction = self.TempFaction = Character.Faction.OtherEvil;
            self.MyWorldFaction = null; self.factionMods = null; self.TriggerGMBroadcast = false; self.ShoutOnDeath = null; self.BossXp = 0f;
            self.AggressiveTowards = new List<Character.Faction> { Character.Faction.Player, Character.Faction.PC };
            self.Allies = new List<Character.Faction> { Character.Faction.OtherEvil };
            Experience(self) = -5 * level;
            made.transform.localScale *= size;
            return made;
        }

        // Whatever may appear in the one place gets along with whatever may appear in the other.
        internal static bool Friends(SpawnPoint one, SpawnPoint other) => Sides(one).All(a => Sides(other).All(b => Friends(a, b)));
        private static IEnumerable<Character> Sides(SpawnPoint spawn) => spawn.CommonSpawns.Concat(spawn.RareSpawns ?? Enumerable.Empty<GameObject>())
            .Where(prefab => prefab != null).Select(prefab => prefab.GetComponent<Character>()).Where(one => one != null).Distinct();
        private static bool Friends(Character a, Character b)
        {
            return a.MyFaction == b.MyFaction || a.AggressiveTowards?.Contains(b.MyFaction) != true && b.AggressiveTowards?.Contains(a.MyFaction) != true;
        }

        // One or two kinds of the host's creatures, nearest to the level of those they replace.
        private static GameObject[] Brood(TierWorlds.World world, int level, System.Random random)
        {
            var near = world.Family.OrderBy(entry => Math.Abs(entry.Level - level)).Take(3).Where(entry => entry.Level - level <= 6 && level - entry.Level <= 16)
                .OrderBy(_ => random.Next()).Select(entry => Load(entry.Prefab)).Where(prefab => prefab != null).Take(2).ToArray();
            return near;
        }

        internal static GameObject Load(string name)
        {
            if (Prefabs.TryGetValue(name, out var known) && known != null) return known;
            var prefab = Resources.Load<GameObject>("NPCs/" + name);
            if (prefab != null && !(prefab.GetComponent<NPC>() is NPC npc && Common(npc))) prefab = null;
            return Prefabs[name] = prefab;
        }

        // --- Each enemy as it appears -------------------------------------------------------------------------------------------

        private static readonly AccessTools.FieldRef<Character, int> Experience = AccessTools.FieldRefAccess<Character, int>("xp");

        private static void AfterSpawn(SpawnPoint __instance)
        {
            if (Tier < 1 && !Packs || __instance.gameObject.scene.handle != scene || !Slots.TryGetValue(__instance, out var slot)) return;
            var npc = __instance.SpawnedNPC;
            if (npc == null) return;
            try
            {
                TierSquads.Join(npc.GetComponent<Character>(), slot);
                Patrols.Appeared(npc.GetComponent<Character>(), slot);
            }
            catch (Exception exception) { Debug.LogWarning("[AscendantRealms] Tier layout: " + exception); }
        }

        // An invader is as strong as the enemy whose place it took, and stands on its side. Only its body, its spells and its loot are its own.
        private static void Disguise(NPC npc, GameObject local, int levels)
        {
            Stats from = local.GetComponent<Stats>(), to = npc.GetComponent<Stats>();
            to.Level = from.Level + levels;
            to.BaseHP = from.BaseHP; to.BaseAC = from.BaseAC; to.BaseMana = Math.Max(from.BaseMana, to.BaseMana);
            to.BaseStr = from.BaseStr; to.BaseEnd = from.BaseEnd; to.BaseDex = from.BaseDex; to.BaseAgi = from.BaseAgi; to.BaseInt = from.BaseInt;
            to.BaseWis = from.BaseWis; to.BaseCha = from.BaseCha; to.BaseRes = from.BaseRes;
            to.BaseMR = from.BaseMR; to.BaseER = from.BaseER; to.BasePR = from.BasePR; to.BaseVR = from.BaseVR;
            to.BaseAttackRollModifier = from.BaseAttackRollModifier; to.BaseLifesteal = from.BaseLifesteal; to.BaseMHAtkDelay = from.BaseMHAtkDelay; to.BaseOHAtkDelay = from.BaseOHAtkDelay;
            to.OverrideHPforNPC = from.OverrideHPforNPC; to.BaseArmorPenPercentage = from.BaseArmorPenPercentage;
            var model = local.GetComponent<NPC>();
            npc.BaseAtkDmg = model.BaseAtkDmg; npc.DamageRange = model.DamageRange; npc.HardSetAC = model.HardSetAC; npc.OHAtkDmg = model.OHAtkDmg; npc.MinAtkDmg = model.MinAtkDmg;
            npc.DamageMult = model.DamageMult; npc.ArmorPenMult = model.ArmorPenMult; npc.NoDmgCap = model.NoDmgCap; npc.HandSetResistances = model.HandSetResistances;
            // It notices the player just as the other did.
            npc.AggroRegardlessOfLevel = model.AggroRegardlessOfLevel; npc.AggroRegardlessofLOS = model.AggroRegardlessofLOS; npc.IgnoreLOSForAggro = model.IgnoreLOSForAggro; npc.NeverAggro = model.NeverAggro;
            npc.SetAchievementOnSpawn = "";
            npc.PowerAttackBaseDmg = model.PowerAttackBaseDmg; npc.PowerAttackFreq = model.PowerAttackFreq; npc.LeashRange = model.LeashRange; npc.GroupEncounter = model.GroupEncounter;
            Character self = npc.GetComponent<Character>(), old = local.GetComponent<Character>();
            self.MyFaction = old.MyFaction; self.BaseFaction = old.BaseFaction; self.TempFaction = old.TempFaction; self.MyWorldFaction = old.MyWorldFaction;
            self.AggressiveTowards = new List<Character.Faction>(old.AggressiveTowards); self.Allies = new List<Character.Faction>(old.Allies);
            
            // The game multiplies this with the size of the body, and some small creatures are great models made small or the other way round.
            self.AggroRange = old.AggroRange * Mathf.Abs(local.transform.localScale.x) / Mathf.Max(.05f, Mathf.Abs(npc.transform.localScale.x));
            self.SeeInvisible = old.SeeInvisible; self.CanNeverSeeInvis = old.CanNeverSeeInvis; self.factionMods = old.factionMods; self.ShoutOnDeath = old.ShoutOnDeath; self.TriggerGMBroadcast = false; self.BossXp = old.BossXp;
            Experience(self) = Experience(old);
        }
    }
}
