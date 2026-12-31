using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;

namespace AscendantRealms
{
    // Zone events: every 5 to 8 minutes spent outdoors, something happens within sight of the player. An invasion gathers in
    // two waves, a warlord roams, or a ritual has to be stopped. Taking part is optional: ignored, it ends by itself.
    // The enemies are of the zone's own kinds, but come on top of those who live there, and leave again afterwards. In co-op the
    // zone's own are called instead and go home afterwards: a party sees the same ones. The zone owner runs the event and tells
    // the others.
    internal static class ZoneEvents
    {
        internal enum Kind { Invasion, Warlord, Ritual }
        internal enum Outcome { Running, Won, Lost, Cancelled }

        internal const float MinimumWait = 300f, MaximumWait = 480f, RewardRange = 90f, GearChance = .25f;
        private const float RetryAfter = 10f, Nearest = 45f, Farthest = 80f, RecruitDistance = 35f;
        private const int WaveSize = 3, Channelers = 3;

        private sealed class Member
        {
            internal Character Character;
            // New: made for the event. Pending: the game has not finished making it.
            internal bool Dead, New, Pending;
            internal float Since;
            internal List<Transform> Path;
            internal bool Loop;
            internal Vector3 Home;
            internal GameObject Marker;
        }

        private sealed class Event
        {
            internal int Id, Total, Done, Level, Wave = 1;
            internal Kind Kind;
            internal Outcome Outcome;
            internal Vector3 At;
            internal float Ends, Seen;
            internal string Foe, Host;
            internal bool Mine, Hidden, Helped;
            internal readonly List<Member> Members = new List<Member>();
            internal readonly List<GameObject> Markers = new List<GameObject>();
            internal GameObject Beam;
        }

        private static readonly AccessTools.FieldRef<NPC, List<Transform>> PatrolPath = AccessTools.FieldRefAccess<NPC, List<Transform>>("PatrolPath");
        private static readonly AccessTools.FieldRef<NPC, int> PatrolPoint = AccessTools.FieldRefAccess<NPC, int>("CurrentPatrolPoint");
        private static readonly AccessTools.FieldRef<NPC, int> PatrolDirection = AccessTools.FieldRefAccess<NPC, int>("patrolDir");
        private static readonly AccessTools.FieldRef<NPC, bool> LoopPatrol = AccessTools.FieldRefAccess<NPC, bool>("loopPatrol");
        private static readonly AccessTools.FieldRef<NPC, float> Wander = AccessTools.FieldRefAccess<NPC, float>("wander");
        private static readonly AccessTools.FieldRef<NPC, Vector3> HomePos = AccessTools.FieldRefAccess<NPC, Vector3>("HomePos");
        private static readonly AccessTools.FieldRef<NPC, bool> Leashing = AccessTools.FieldRefAccess<NPC, bool>("Leashing");
        private static readonly int BeamTint = Shader.PropertyToID("_TintColor");

        private static Event current;
        private static int scene, lastPaid;
        private static float wait = -1f, checkAt, sendAt, ringAt;
        private static GUIStyle detailStyle;
        // The live test starts events itself.
        internal static bool Paused;

        internal static bool Running => current != null && current.Outcome == Outcome.Running;
        internal static float Wait { get => wait; set => wait = value; }
        internal static IEnumerable<Character> Enemies => current == null ? Enumerable.Empty<Character>()
            : current.Members.Where(member => !member.Dead && !member.Pending && member.Character != null && member.Character.Alive).Select(member => member.Character);
        internal static (Kind Kind, Vector3 At, int Done, int Total, int Wave, float Left)? State => current == null ? ((Kind, Vector3, int, int, int, float)?)null
            : (current.Kind, current.At, current.Done, current.Total, current.Wave, current.Ends - Time.time);
        internal static event Action<Kind, Outcome, bool> Finished;

        private static Color ColorOf(Kind kind) => kind == Kind.Invasion ? new Color(1f, .3f, .22f) : kind == Kind.Warlord ? new Color(1f, .78f, .25f) : new Color(.7f, .4f, 1f);
        private static string Title(Kind kind) => kind == Kind.Invasion ? "Invasion" : kind == Kind.Warlord ? "Roaming warlord" : "Dark ritual";
        private static float Limit(Kind kind) => kind == Kind.Invasion ? 420f : kind == Kind.Warlord ? 600f : 180f;

        internal static void Tick()
        {
            var active = SceneManager.GetActiveScene();
            var player = GameData.PlayerStats;
            if (visitors.Count > 0) Depart(player?.Myself);
            if (player?.Myself == null || GameData.Zoning || GameData.InCharSelect || !DungeonClear.IsOutdoor(active.name))
            {
                if (current != null) Reset();
                scene = 0;
                return;
            }
            if (scene != active.handle) { Reset(); scene = active.handle; }
            if (current == null)
            {
                if (Paused) return;
                // Only time spent outdoors counts, and it carries over from zone to zone.
                if (wait < 0f) wait = UnityEngine.Random.Range(MinimumWait, MaximumWait);
                wait -= Time.deltaTime;
                if (wait > 0f || Time.time < checkAt) return;
                checkAt = Time.time + RetryAfter;
                if (GameData.InCombat || !player.Myself.Alive || !Owner || WorldBoss.Here || EnemyCamps.Quiet) return;
                var kinds = new[] { Kind.Invasion, Kind.Warlord, Kind.Ritual }.OrderBy(_ => UnityEngine.Random.value);
                if (kinds.Any(Start)) wait = -1f;
                return;
            }
            if (current.Mine) Run(active.name);
            // The host left or lost the connection.
            else if (Time.time - current.Seen > 12f) { Reset(); return; }
            if (current != null) Show(player.Myself);
        }

        // For the live test: the time runs out now.
        internal static void Expire() { if (current != null) current.Ends = Time.time; }

        internal static bool Owner => !CoopInvites.Running || CoopDifficulty.CheckZoneOwner();

        internal static void Reset()
        {
            if (current == null) return;
            Release(current);
            current = null;
        }

        // --- Starting (zone owner) ------------------------------------------------------------------------------------------

        internal static bool Start(Kind kind) => Start(kind, null);

        internal static bool Start(Kind kind, string wanted)
        {
            if (current != null) return false;
            var player = GameData.PlayerStats;
            string zone = SceneManager.GetActiveScene().name;
            int needed = kind == Kind.Warlord ? 1 : WaveSize;
            var pool = Recruits(zone, player);
            if (pool.Count < needed || !FindSite(player.Myself.transform.position, out var site)) return false;
            // One kind of enemy when the zone has enough of them.
            var bands = pool.GroupBy(npc => DungeonClear.BossName(npc)).Where(group => group.Count() >= needed).ToArray();
            string foe = bands.Length == 0 ? null : bands[UnityEngine.Random.Range(0, bands.Length)].Key;
            if (kind == Kind.Warlord)
            {
                // One of the strongest enemies around.
                int strongest = pool.Max(npc => npc.GetComponent<Stats>().Level);
                var great = pool.Where(npc => npc.GetComponent<Stats>().Level >= strongest - 1).ToArray();
                foe = DungeonClear.BossName(great[UnityEngine.Random.Range(0, great.Length)]);
            }
            foe = wanted ?? foe;
            var chosen = Choose(pool, site, foe, needed, kind);
            int extra = CoopInvites.Running ? DungeonClear.PlayersHere(zone).Count() : 0;
            current = new Event
            {
                Id = UnityEngine.Random.Range(1, int.MaxValue), Kind = kind, At = site, Mine = true, Foe = foe,
                Ends = Time.time + Limit(kind), Level = chosen.Max(npc => npc.GetComponent<Stats>().Level),
                Total = kind == Kind.Warlord ? 1 : kind == Kind.Ritual ? Channelers : Math.Min(pool.Count, WaveSize * 2 + extra)
            };
            foreach (var npc in chosen) Call(npc);
            Announce();
            sendAt = 0f;
            return true;
        }

        internal const float ExitDistance = 35f;

        // Ordinary enemies at rest that the player cannot see leave: the ones that could also become champions.
        // Wounded and stronger ones too, if wanted: after a change of tier every enemy is below its new full health for a while.
        internal static List<NPC> Recruits(string zone, Stats player, bool wounded = false)
        {
            var here = player.Myself.transform.position;
            var active = SceneManager.GetActiveScene();
            return UnityEngine.Object.FindObjectsOfType<NPC>().Where(npc =>
            {
                if (npc.gameObject.scene != active || Vector3.Distance(npc.transform.position, here) < RecruitDistance) return false;
                var character = npc.GetComponent<Character>();
                if (character?.MyStats == null || character.MyNPC == null || !character.Alive || character.MyStats.CurrentMaxHP <= 0
                    || !wounded && character.MyStats.Level > player.Level + 3 && !DungeonClear.IsRaid(zone) || Champions.IsChampion(character) || EnemyCamps.Owns(character)
                    || current != null && current.Members.Any(member => member.Character == character)) return false;
                // Night enemies vanish in the morning.
                return Champions.Refusal(npc, character, zone, wounded) == null && npc.GetSpawnPoint()?.NightSpawn != true;
            }).ToList();
        }

        private static List<NPC> Choose(List<NPC> pool, Vector3 site, string foe, int count, Kind kind) => pool
            .OrderBy(npc => foe != null && DungeonClear.BossName(npc) == foe ? 0 : 1)
            .ThenByDescending(npc => kind == Kind.Warlord ? npc.GetComponent<Stats>().Level : 0)
            .ThenBy(npc => Vector3.Distance(npc.transform.position, site)).Take(count).ToList();

        // A place the player can walk to, away from guards, villagers and the ways out of the zone: fighting on one would end the event.
        internal static bool FindSite(Vector3 from, out Vector3 site)
        {
            site = default;
            if (!NavMesh.SamplePosition(from, out var start, 4f, NavMesh.AllAreas)) return false;
            var people = UnityEngine.Object.FindObjectsOfType<NPC>().Where(npc => !npc.SimPlayer && !DungeonClear.Combatant(npc)
                && !npc.MiningNode && !npc.TreasureChest).Select(npc => npc.transform.position).ToArray();
            var exits = UnityEngine.Object.FindObjectsOfType<Zoneline>().SelectMany(exit => exit.GetComponentsInChildren<Collider>()).ToArray();
            for (int attempt = 0; attempt < 40; attempt++)
            {
                float reach = UnityEngine.Random.Range(Nearest, Farthest);
                var spot = start.position + Quaternion.Euler(0f, UnityEngine.Random.Range(0f, 360f), 0f) * Vector3.forward * reach;
                if (!NavMesh.SamplePosition(spot, out var ground, 12f, NavMesh.AllAreas) || Vector3.Distance(ground.position, from) < Nearest * .8f
                    || people.Any(person => Vector3.Distance(person, ground.position) < 30f)
                    || exits.Any(exit => exit.bounds.SqrDistance(ground.position) < ExitDistance * ExitDistance) || !Reachable(start.position, ground.position, reach * 2.2f)) continue;
                site = ground.position;
                return true;
            }
            return false;
        }

        internal static bool Reachable(Vector3 from, Vector3 to, float longest)
        {
            var path = new NavMeshPath();
            if (!NavMesh.CalculatePath(from, to, NavMesh.AllAreas, path) || path.status != NavMeshPathStatus.PathComplete) return false;
            float length = 0f;
            for (int i = 1; i < path.corners.Length; i++) length += Vector3.Distance(path.corners[i - 1], path.corners[i]);
            return length <= longest;
        }

        internal static Vector3 Around(Vector3 center, float angle, float radius)
        {
            // Hills and rocks: turn a little, then come closer, until there is a way.
            foreach (float share in new[] { 1f, .75f, .5f })
                foreach (float turn in new[] { 0f, 40f, -40f, 80f, -80f })
                {
                    var spot = center + Quaternion.Euler(0f, angle + turn, 0f) * Vector3.forward * radius * share;
                    if (NavMesh.SamplePosition(spot, out var ground, Mathf.Max(3f, radius * .6f), NavMesh.AllAreas)
                        && Vector3.Distance(ground.position, center) > radius * .4f && Reachable(center, ground.position, radius * 3f + 5f)) return ground.position;
                }
            return center;
        }

        internal static Transform Marker(Vector3 at)
        {
            var marker = new GameObject("Ascendant zone event waypoint");
            marker.transform.position = at;
            return marker.transform;
        }

        // Brings an enemy to the event and gives it somewhere to walk, with the game's own patrols.
        private static void Call(NPC npc)
        {
            bool brings = !CoopInvites.Running && Champions.PrefabOf(npc, out _) != null;
            if (brings) npc = Bring(npc);
            var character = npc.GetComponent<Character>();
            var member = new Member { Character = character, New = brings, Pending = brings, Since = Time.time, Path = PatrolPath(npc), Loop = LoopPatrol(npc), Home = HomePos(npc) != Vector3.zero ? HomePos(npc) : npc.transform.position };
            int index = current.Members.Count;
            current.Members.Add(member);
            float angle = index * 360f / WaveSize + UnityEngine.Random.Range(-15f, 15f);
            var waypoints = current.Kind == Kind.Warlord
                ? Enumerable.Range(0, 4).Select(corner => Around(current.At, corner * 90f + angle, 25f)).ToArray()
                : new[] { Around(current.At, angle, current.Kind == Kind.Ritual ? 4f : 3f) };
            // The warlord appears at the far end of its round.
            var me = GameData.PlayerStats.Myself.transform.position;
            if (current.Kind == Kind.Warlord)
            {
                int far = Enumerable.Range(0, waypoints.Length).OrderByDescending(i => Vector3.Distance(waypoints[i], me)).First();
                waypoints = waypoints.Skip(far).Concat(waypoints.Take(far)).ToArray();
            }
            var arrival = current.Kind == Kind.Invasion ? Around(current.At, angle, 16f) : waypoints[0];
            var agent = npc.GetComponent<NavMeshAgent>();
            if (agent == null || !agent.enabled || !agent.Warp(arrival)) npc.transform.position = arrival;
            var path = waypoints.Select(Marker).ToList();
            current.Markers.AddRange(path.Select(point => point.gameObject));
            Settle(npc, current.At);
            Walk(npc, path, true);
            KeystoneVisuals.GroundPulse(arrival, ColorOf(current.Kind), 2f, KeystoneParticles.Motion.Impact);
            if (!brings) Raise(character);
        }

        private static void Raise(Character character)
        {
            if (current.Kind != Kind.Warlord) return;
            var traits = new[] { Champions.Trait.Vampiric, Champions.Trait.Frenzied, Champions.Trait.Warded };
            int skipped = UnityEngine.Random.Range(0, traits.Length);
            Champions.Promote(character, traits.Where((_, i) => i != skipped).Aggregate(Champions.Trait.Warlord, (sum, trait) => sum | trait));
        }

        // Another one like it, as its spawn point would make it.
        private static NPC Bring(NPC like)
        {
            var prefab = Champions.PrefabOf(like, out _);
            var made = UnityEngine.Object.Instantiate(prefab, current.At, Quaternion.Euler(0f, UnityEngine.Random.Range(0f, 360f), 0f)).GetComponent<NPC>();
            made.GetComponent<Stats>().Level += like.GetSpawnPoint().levelMod;
            made.InitNewNPC(new List<Transform>());
            NPCTable.LiveNPCs?.Add(made);
            brought.Add(made);
            return made;
        }

        // Everything made for events in this zone, and those who outlived theirs: they walk off, and are gone once nobody is near.
        private static readonly HashSet<NPC> brought = new HashSet<NPC>();
        private static readonly List<(NPC Npc, float Since)> visitors = new List<(NPC, float)>();
        private const float GoneBeyond = 120f, GoneAfter = 90f;
        private static float departAt;
        internal static bool Brought(NPC npc) => npc != null && brought.Contains(npc);
        internal static int VisitorsForTest => visitors.Count;

        private static void Depart(Character me)
        {
            if (Time.time < departAt) return;
            departAt = Time.time + 1f;
            for (int i = visitors.Count - 1; i >= 0; i--)
            {
                var (npc, since) = visitors[i];
                var one = npc != null ? npc.GetComponent<Character>() : null;
                if (one == null || !one.Alive) { visitors.RemoveAt(i); continue; }
                if (npc.CurrentAggroTarget != null || GameData.PlayerControl?.CurrentTarget == one) continue;
                if (me != null && Vector3.Distance(me.transform.position, npc.transform.position) < GoneBeyond && (Time.time - since < GoneAfter || Champions.IsChampion(one))) continue;
                visitors.RemoveAt(i);
                NPCTable.LiveNPCs?.Remove(npc);
                UnityEngine.Object.Destroy(npc.gameObject);
            }
            brought.RemoveWhere(npc => npc == null);
        }

        // Whoever reaches a place rests there for five seconds. This is what is left of it.
        internal static readonly AccessTools.FieldRef<NPC, float> Rest = AccessTools.FieldRefAccess<NPC, float>("updatePatrolDel");

        internal static void Walk(NPC npc, List<Transform> path, bool loop)
        {
            Rest(npc) = 0f;
            PatrolPoint(npc) = 0;
            PatrolDirection(npc) = 1;
            LoopPatrol(npc) = loop;
            PatrolPath(npc) = path;
        }

        // Keeps an enemy at a place until something fights it.
        internal static void StayAt(NPC npc, Vector3 at)
        {
            Settle(npc, at);
            Walk(npc, new List<Transform> { Marker(at) }, true);
        }

        // Some enemies give up a fight, heal and walk home when they are far from it: a moved one needs a new home.
        internal static void Settle(NPC npc, Vector3 home)
        {
            HomePos(npc) = home;
            Leashing(npc) = false;
        }

        // An enemy taken from its place for a while, and what it did there.
        internal sealed class Loan { internal Character Character; internal List<Transform> Path; internal bool Loop; internal Vector3 Home; }
        internal static Loan Borrow(NPC npc) => new Loan { Character = npc.GetComponent<Character>(), Path = PatrolPath(npc), Loop = LoopPatrol(npc), Home = HomePos(npc) != Vector3.zero ? HomePos(npc) : npc.transform.position };
        internal static void Return(Loan loan)
        {
            var npc = loan.Character != null && loan.Character.Alive ? loan.Character.MyNPC : null;
            if (npc == null) return;
            Settle(npc, loan.Home);
            Walk(npc, loan.Path != null && loan.Path.Count > 0 ? loan.Path : Wander(npc) > 0f ? new List<Transform>() : new List<Transform> { Marker(loan.Home) }, loan.Path == null || loan.Path.Count == 0 || loan.Loop);
        }

        // Survivors go back to what they were doing.
        private static void Release(Event ended)
        {
            foreach (var member in ended.Members)
            {
                var npc = member.Character != null && member.Character.Alive ? member.Character.MyNPC : null;
                if (npc == null)
                {
                    if (member.New && member.Pending && member.Character != null) UnityEngine.Object.Destroy(member.Character.gameObject);
                    continue;
                }
                if (member.New)
                {
                    var me = GameData.PlayerStats?.Myself;
                    var away = me == null ? Vector3.forward : Vector3.ProjectOnPlane(npc.transform.position - me.transform.position, Vector3.up);
                    var to = Around(npc.transform.position, Mathf.Atan2(away.x, away.z) * Mathf.Rad2Deg, 45f);
                    Settle(npc, to);
                    Walk(npc, new List<Transform> { Marker(to) }, true);
                    visitors.Add((npc, Time.time));
                    continue;
                }
                bool wanders = Wander(npc) > 0f;
                Settle(npc, member.Home);
                if (member.Path != null && member.Path.Count > 0) Walk(npc, member.Path, member.Loop);
                else if (wanders) Walk(npc, new List<Transform>(), member.Loop);
                else
                {
                    // One that only stood there needs a way back.
                    var home = Marker(member.Home);
                    Walk(npc, new List<Transform> { home }, true);
                }
            }
            foreach (var marker in ended.Markers) if (marker != null) UnityEngine.Object.Destroy(marker);
            if (ended.Beam != null) UnityEngine.Object.Destroy(ended.Beam);
        }

        // --- Running (zone owner) -------------------------------------------------------------------------------------------

        private static void Run(string zone)
        {
            var now = current;
            foreach (var member in now.Members)
            {
                if (member.Dead) continue;
                if (member.Character == null) { member.Dead = true; now.Total--; continue; }
                if (member.Pending)
                {
                    var one = member.Character;
                    if (one.MyNPC != null && one.MyStats != null && one.MyStats.CurrentMaxHP > 0 && one.MyNPC.NamePlate != null)
                    {
                        member.Pending = false;
                        Settle(one.MyNPC, now.At);
                        Raise(one);
                    }
                    else if (Time.time - member.Since > 10f) UnityEngine.Object.Destroy(one.gameObject);
                    continue;
                }
                if (member.Character.Alive) continue;
                member.Dead = true;
                now.Done++;
                sendAt = 0f;
            }
            bool anyLeft = now.Members.Any(member => !member.Dead);
            if (now.Kind == Kind.Warlord && anyLeft) now.At = now.Members[0].Character.transform.position;
            if (!anyLeft && now.Kind == Kind.Invasion && now.Done < now.Total)
            {
                var next = Choose(Recruits(zone, GameData.PlayerStats), now.At, now.Foe, now.Total - now.Done, now.Kind);
                now.Total = now.Done + next.Count;
                if (next.Count > 0)
                {
                    now.Wave++;
                    foreach (var npc in next) Call(npc);
                    UpdateSocialLog.LogAdd("Invasion: the second wave arrives!", "yellow");
                    anyLeft = true;
                }
            }
            if (!anyLeft) Finish(now.Done == 0 ? Outcome.Cancelled : Outcome.Won);
            else if (Time.time >= now.Ends && !now.Members.Any(member => !member.Dead && member.Character.MyNPC?.CurrentAggroTarget != null && now.Kind != Kind.Ritual))
                Finish(Outcome.Lost);
            else if (CoopInvites.Running && Time.time >= sendAt) { sendAt = Time.time + 2f; Broadcast(zone, now); }
        }

        // Called for every enemy killed: was it part of the event, and did the player's side fight it?
        internal static void ObserveKill(Character defeated)
        {
            if (current == null || !current.Mine || current.Helped || defeated == null || !current.Members.Any(member => member.Character == defeated)) return;
            var me = GameData.PlayerStats?.Myself;
            current.Helped = me != null && (FusionGameplay.Friendly(defeated.LastHitBy, me)
                || defeated.MyNPC?.AggroTable?.Any(slot => slot != null && slot.Hate > 0 && FusionGameplay.Friendly(slot.Player, me)) == true);
        }

        private static void Finish(Outcome outcome)
        {
            var ended = current;
            ended.Outcome = outcome;
            if (ended.Mine)
            {
                if (outcome == Outcome.Lost && ended.Kind == Kind.Ritual)
                    foreach (var channeler in Enemies.Where(character => !Champions.IsChampion(character)).ToArray())
                        Champions.Promote(channeler, new[] { Champions.Trait.Vampiric, Champions.Trait.Frenzied, Champions.Trait.Warded }[UnityEngine.Random.Range(0, 3)]);
                if (CoopInvites.Running)
                {
                    string zone = SceneManager.GetActiveScene().name;
                    // Sent twice in case one is lost; the others pay themselves once.
                    Broadcast(zone, ended);
                    Broadcast(zone, ended);
                }
            }
            Release(ended);
            current = null;
            bool paid = outcome == Outcome.Won && (!ended.Mine || ended.Helped || CoopInvites.Running) && Pay(ended);
            if (outcome == Outcome.Won && !paid) UpdateSocialLog.LogAdd($"{Title(ended.Kind)}: it ended without you.", "yellow");
            else if (outcome == Outcome.Lost)
                UpdateSocialLog.LogAdd(ended.Kind == Kind.Ritual ? "The ritual is complete. Its survivors have become champions."
                    : ended.Kind == Kind.Warlord ? "The warlord moves on." : "The invaders move on.", "yellow");
            Finished?.Invoke(ended.Kind, outcome, paid);
        }

        // --- Rewards (each player's own game) ----------------------------------------------------------------------------------

        internal static (int Gold, int Experience, int Seals) RewardFor(Kind kind, int enemyLevel, Stats player)
        {
            int level = Math.Max(1, Math.Min(player.Level, enemyLevel + 3)), tier = HeroicRewards.ActiveTier;
            float outgrown = (float)level / Math.Max(1, player.Level), factor = kind == Kind.Warlord ? 1.5f : 1f;
            return (Mathf.RoundToInt((25 + 10 * tier) * level * factor),
                Math.Max(1, Mathf.RoundToInt(player.ExperienceToLevelUp / 14f * factor * outgrown * outgrown * (1f + .1f * tier))), kind == Kind.Warlord ? 2 : 1);
        }

        private static bool Pay(Event ended)
        {
            var player = GameData.PlayerStats;
            var inventory = GameData.PlayerInv;
            if (lastPaid == ended.Id || player?.Myself == null || !player.Myself.Alive || inventory == null
                || Vector3.Distance(player.Myself.transform.position, ended.At) > RewardRange) return false;
            lastPaid = ended.Id;
            int foes = LevelSync.KillLevel(ended.Level);
            var (gold, experience, seals) = RewardFor(ended.Kind, foes, player);
            string found = "";
            // The warlord carries its gear itself.
            if (ended.Kind != Kind.Warlord && UnityEngine.Random.value < GearChance)
            {
                var slots = DungeonContracts.RewardSlots.Where(slot => slot != Item.SlotType.Aura && slot != Item.SlotType.Charm).ToArray();
                var item = slots.Length == 0 ? null : AreaLoot.Any(UnityEngine.SceneManagement.SceneManager.GetActiveScene().name, HeroicRewards.ActiveTier, player,
                    UnityEngine.Random.Range(1, 100000), Math.Min(player.Level, foes + 3), DungeonContracts.Grade.Medium) ?? DungeonContracts.RewardItem(player, slots[UnityEngine.Random.Range(0, slots.Length)],
                    UnityEngine.Random.Range(1, 100000), Math.Min(player.Level, foes + 3));
                if (item != null && inventory.AddItemToInv(item, EquipmentFusion.CanFuse(item) ? EquipmentFusion.StandardQuality(1) : 1)) found = item.ItemName + ", ";
                else if (item != null) gold *= 2;
            }
            inventory.Gold += gold;
            inventory.UpdatePlayerInventory();
            player.EarnedXP(experience);
            int tier = HeroicRewards.ActiveTier;
            DungeonContracts.AddSeals(seals, tier);
            UpdateSocialLog.LogAdd($"{(ended.Kind == Kind.Invasion ? "Invasion repelled" : ended.Kind == Kind.Warlord ? "Warlord defeated" : "Ritual stopped")}! {found}{gold:N0} gold, "
                + $"{experience:N0} experience and {DungeonContracts.SealName(seals, tier)}.", "yellow");
            return true;
        }

        // --- Looks --------------------------------------------------------------------------------------------------------

        private static string Foes(Event shown) => string.IsNullOrEmpty(shown.Foe) ? "enemies" : shown.Foe;

        private static void Announce()
        {
            string where = Where(GameData.PlayerStats.Myself.transform.position);
            string text = current.Kind == Kind.Invasion ? $"Invasion! A band of invaders gathers {where}: {Foes(current)}."
                : current.Kind == Kind.Warlord ? $"A warlord roams {where}: {Foes(current)}."
                : $"A dark ritual begins {where}. Defeat the channelers within {Limit(Kind.Ritual) / 60f:0} minutes, or they become champions.";
            UpdateSocialLog.LogAdd(text + " Join in, or ignore it.", "yellow");
        }

        private static string Where(Vector3 from) => Where(current.At, from);

        internal static string Where(Vector3 at, Vector3 from)
        {
            var toward = Vector3.ProjectOnPlane(at - from, Vector3.up);
            float distance = toward.magnitude;
            if (distance < 12f) return "right here";
            var view = Camera.main != null ? Camera.main.transform.forward : Vector3.forward;
            float angle = Vector3.SignedAngle(Vector3.ProjectOnPlane(view, Vector3.up), toward, Vector3.up);
            string side = Mathf.Abs(angle) <= 45f ? "ahead" : Mathf.Abs(angle) >= 135f ? "behind you" : angle > 0f ? "to your right" : "to your left";
            return $"{distance:0} m {side}";
        }

        // The game's own light beam marks a place from afar.
        internal static GameObject LightBeam(Vector3 at, Color color, string name)
        {
            if (!(GameData.GM?.SpecialLootBeam is GameObject prefab)) return null;
            var beam = UnityEngine.Object.Instantiate(prefab, at, prefab.transform.rotation);
            beam.name = name;
            foreach (var particle in beam.GetComponentsInChildren<ParticleSystem>(true))
            {
                var settings = particle.main;
                settings.stopAction = ParticleSystemStopAction.None;
                particle.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
                settings.startColor = color;
                settings.loop = true;
                particle.Play(false);
            }
            var block = new MaterialPropertyBlock();
            foreach (var renderer in beam.GetComponentsInChildren<ParticleSystemRenderer>(true))
            {
                if (renderer.sharedMaterial == null || !renderer.sharedMaterial.HasProperty(BeamTint)) continue;
                renderer.GetPropertyBlock(block);
                block.SetColor(BeamTint, new Color(1f, 1f, 1f, renderer.sharedMaterial.GetColor(BeamTint).a));
                renderer.SetPropertyBlock(block);
            }
            return beam;
        }

        private static void Show(Character me)
        {
            var color = ColorOf(current.Kind);
            if (current.Beam == null) current.Beam = LightBeam(current.At, color, "Ascendant zone event");
            if (current.Beam != null) current.Beam.transform.position = current.At;
            if (Time.time < ringAt || Vector3.Distance(me.transform.position, current.At) > 100f) return;
            ringAt = Time.time + 1.6f;
            if (current.Kind == Kind.Warlord) return;
            KeystoneVisuals.Ring(current.At + Vector3.up * .1f, current.Kind == Kind.Ritual ? 5f : 7f, color);
            if (current.Kind != Kind.Ritual) return;
            KeystoneParticles.Emit(current.At, color, KeystoneParticles.Motion.Stars, 14, 1.6f, 1.4f);
            foreach (var channeler in Enemies)
                if (channeler.MyNPC?.CurrentAggroTarget == null) KeystoneVisuals.StarlightTrail(channeler.transform.position + 1.2f * Vector3.up, current.At + 1.6f * Vector3.up, color);
        }

        private static bool Visible => Running && !current.Hidden && !GameData.Zoning && !GameData.InCharSelect && GameData.PlayerStats?.Myself != null;

        private static Rect Panel
        {
            get
            {
                float width = Mathf.Min(292, Screen.width - 24);
                return new Rect((Screen.width - width) / 2f, DungeonClear.PanelBottom + 6f, width, 58f);
            }
        }

        internal static float PanelBottom => Visible ? Panel.yMax : DungeonClear.PanelBottom;

        internal static bool Covers(Vector2 mouse) => Visible && Panel.Contains(new Vector2(mouse.x, Screen.height - mouse.y));

        internal static void Draw(AtlasBoardSkin skin, AtlasUiTheme theme)
        {
            if (!Visible) return;
            detailStyle ??= new GUIStyle(theme.Column) { wordWrap = false, clipping = TextClipping.Clip };
            var panel = Panel;
            skin.Panel(panel);
            GUI.BeginGroup(new Rect(panel.x + 12, panel.y + 6, panel.width - 24, panel.height - 12));
            try
            {
                float width = panel.width - 24;
                var tint = GUI.contentColor;
                GUI.contentColor = Color.Lerp(ColorOf(current.Kind), Color.white, .35f);
                GUI.Label(new Rect(0, 0, width - 104, 24), Title(current.Kind), theme.RowName);
                GUI.contentColor = tint;
                int left = Mathf.Max(0, Mathf.CeilToInt(current.Ends - Time.time));
                GUI.Label(new Rect(width - 104, 0, 44, 24), $"{left / 60}:{left % 60:00}", theme.ResourceAmount);
                if (GUI.Button(new Rect(width - 56, 0, 56, 22), "Ignore", theme.Tab)) current.Hidden = true;
                string progress = current.Kind == Kind.Warlord ? Foes(current) : $"Defeated {current.Done}/{current.Total}";
                GUI.Label(new Rect(0, 26, width, 18), $"{progress} · {Where(GameData.PlayerStats.Myself.transform.position)}", detailStyle);
            }
            finally { GUI.EndGroup(); }
        }

        // --- Co-op ----------------------------------------------------------------------------------------------------------

        // EVENT|scene|id|kind|outcome|x|y|z|seconds left|done|total|level|enemy
        private static void Broadcast(string zone, Event told)
        {
            string text = Write(told);
            foreach (string friend in DungeonClear.PlayersHere(zone)) CoopTrade.SendZone(friend, "EVENT", zone, text);
        }

        private static string Write(Event told) => string.Join("|", new object[]
            {
                told.Id, (int)told.Kind, (int)told.Outcome, told.At.x.ToString("0.#", CultureInfo.InvariantCulture), told.At.y.ToString("0.#", CultureInfo.InvariantCulture),
                told.At.z.ToString("0.#", CultureInfo.InvariantCulture), Mathf.Max(0, Mathf.CeilToInt(told.Ends - Time.time)), told.Done, told.Total, told.Level,
                Uri.EscapeDataString(told.Foe ?? "")
            }.Select(value => Convert.ToString(value, CultureInfo.InvariantCulture)));

        // Null when the message is damaged.
        private static Event Read(string from, string[] parts)
        {
            if (parts.Length < 13) return null;
            var numbers = new float[10];
            for (int i = 0; i < numbers.Length; i++)
                if (!float.TryParse(parts[i + 2], NumberStyles.Float, CultureInfo.InvariantCulture, out numbers[i])) return null;
            if (!int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int id) || numbers[1] < 0 || numbers[1] > 2 || numbers[2] < 0 || numbers[2] > 3) return null;
            return new Event
            {
                Id = id, Host = from, Kind = (Kind)(int)numbers[1], Outcome = (Outcome)(int)numbers[2], At = new Vector3(numbers[3], numbers[4], numbers[5]),
                Ends = Time.time + Mathf.Clamp(numbers[6], 0f, 900f), Done = (int)numbers[7], Total = (int)numbers[8], Level = Mathf.Clamp((int)numbers[9], 1, 100),
                Foe = Uri.UnescapeDataString(parts[12]), Seen = Time.time
            };
        }

        internal static bool RoundTrips()
        {
            var told = new Event { Id = 2147480001, Kind = Kind.Ritual, Outcome = Outcome.Won, At = new Vector3(-12.5f, 3f, 88.1f), Ends = Time.time + 50f, Done = 2, Total = 3, Level = 17, Foe = "A | Wolf" };
            var read = Read("x", ("EVENT|Azure|" + Write(told)).Split('|'));
            return read != null && read.Id == told.Id && read.Kind == told.Kind && read.Outcome == told.Outcome && Vector3.Distance(read.At, told.At) < .2f
                && read.Done == 2 && read.Total == 3 && read.Level == 17 && read.Foe == told.Foe && Read("x", "EVENT|Azure|5|x".Split('|')) == null;
        }

        internal static void Receive(string from, string[] parts)
        {
            var active = SceneManager.GetActiveScene();
            if (!CoopInvites.Running || parts.Length < 2 || parts[1] != active.name || GameData.PlayerStats?.Myself == null || CoopDifficulty.CheckZoneOwner()) return;
            var told = Read(from, parts);
            if (told == null) return;
            if (scene != active.handle) { Reset(); scene = active.handle; }
            bool known = current != null && !current.Mine && current.Id == told.Id;
            if (told.Outcome != Outcome.Running)
            {
                if (known) { current.At = told.At; Finish(told.Outcome); }
                return;
            }
            if (!known)
            {
                Reset();
                current = told;
                Announce();
                return;
            }
            current.At = told.At; current.Ends = told.Ends; current.Done = told.Done; current.Total = told.Total; current.Seen = Time.time;
        }
    }
}
