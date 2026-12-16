using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AscendantRealms
{
    internal static class CoopTrial
    {
        private const byte Packet = 230;
        private const int TrialSpawn = int.MaxValue;
        private enum Signal : byte { Enter = 1, Ready, OpenWall, Clear, Leave }

        private sealed class Run
        {
            internal Guid Id = Guid.NewGuid();
            internal string Scene;
            internal object Layout;
            internal readonly Dictionary<short, object> Guests = new();
            internal readonly HashSet<object> Ready = new();
            internal readonly List<(NPC Enemy, string Prefab, int Frame)> NewEnemies = new();
            internal object Host;
            internal bool InScene, Cleared;
            internal float Deadline;
            internal Transform Walls;
            internal List<GameObject> Gates;
        }

        private static Type provider, manager, layouts, validator, client, server, sync, npcSync, entity, group;
        private static MethodInfo receive, send, spawn, prefab, zone, generateWalls, init;
        private static PropertyInfo peerState;
        private static object delivery;
        private static Run run;
        private static bool initializing;
        private static string spawnModel;
        private static string spawnName;

        internal static void Connect(Type heroic, Harmony harmony)
        {
            if (heroic == null) return;
            var coop = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetType("ErenshorCoop.NetworkedPlayer") != null);
            if (coop == null) return;
            provider = heroic;
            Type Heroic(string name) => heroic.Assembly.GetType(name, true);
            Type Coop(string name) => coop.GetType("ErenshorCoop." + name, true);
            manager = Heroic("ErenshorHeroicdifficulty.Trials.TrialZoneManager");
            layouts = Heroic("ErenshorHeroicdifficulty.Trials.TrialLayoutTextLoader");
            validator = Heroic("ErenshorHeroicdifficulty.Trials.TrialZoneValidator");
            client = Coop("Client.ClientConnectionManager");
            server = Coop("Server.ServerConnectionManager");
            sync = Coop("Shared.SharedNPCSyncManager");
            npcSync = Coop("NPCSync");
            entity = Coop("Shared.Entity");
            group = Coop("Client.Grouping.ClientGroup");
            receive = AccessTools.DeclaredMethod(client, "OnNetworkReceive");
            var peer = receive.GetParameters()[0].ParameterType;
            var mode = receive.GetParameters()[3].ParameterType;
            peerState = AccessTools.Property(peer, "ConnectionState");
            send = AccessTools.DeclaredMethod(peer, "Send", new[] { typeof(byte[]), mode });
            delivery = Enum.Parse(mode, "ReliableOrdered");
            spawn = AccessTools.DeclaredMethod(sync, "ServerSpawnMob");
            prefab = AccessTools.DeclaredMethod(Heroic("ErenshorDifficultyMod.NpcPrefabCache"), "GetPrefab", new[] { typeof(string) });
            zone = AccessTools.DeclaredMethod(Heroic("ErenshorHeroicdifficulty.Config.HeroicUtilities"), "ExecuteToSceneCommand",
                new[] { typeof(string), typeof(Vector3?), typeof(float) });
            generateWalls = AccessTools.DeclaredMethod(Heroic("ErenshorHeroicdifficulty.Trials.TrialWallGenerator"), "GenerateLayoutWalls");
            init = AccessTools.DeclaredMethod(manager, "InitializeTrialZone");
            HarmonyMethod Hook(string method) => new HarmonyMethod(typeof(CoopTrial), method);
            harmony.Patch(AccessTools.DeclaredMethod(manager, "StartTrial"), postfix: Hook(nameof(Start)));
            harmony.Patch(init, prefix: Hook(nameof(BeforeInitialize)));
            harmony.Patch(receive, prefix: Hook(nameof(Receive)));
            harmony.Patch(AccessTools.DeclaredMethod(Heroic("ErenshorHeroicdifficulty.Trials.TrialEnemySpawner"), "InstantiateTrialEnemy"),
                postfix: Hook(nameof(RegisterEnemy)));
            harmony.Patch(AccessTools.DeclaredMethod(Coop("Client.ClientNPCSyncManager"), "SpawnMob"),
                prefix: Hook(nameof(ReadSpawnModel)), postfix: Hook(nameof(SetSpawnHealth)),
                finalizer: Hook(nameof(ClearSpawnModel)));
            harmony.Patch(AccessTools.DeclaredMethod(Coop("Shared.SyncedSpawnPoint"), "GetPrefab"), prefix: Hook(nameof(ResolveTrialPrefab)));
            harmony.Patch(AccessTools.DeclaredMethod(Heroic("ErenshorDifficultyMod.TrialSetGuard"), "ReleaseWall"), prefix: Hook(nameof(OpenWall)));
            harmony.Patch(AccessTools.DeclaredMethod(manager, "OnTrialBossDefeated"), postfix: Hook(nameof(Clear)));
        }

        private static object Field(Type type, string name, object owner = null) => AccessTools.Field(type, name).GetValue(owner);
        private static object Read(object owner, string name) => AccessTools.Property(owner.GetType(), name).GetValue(owner);
        private static object Session => manager == null ? null : Field(manager, "CurrentSession");
        private static object Connection => Field(client, "Instance");
        private static IDictionary Players => Field(client, "Players", Connection) as IDictionary;
        private static string Scene => SceneManager.GetActiveScene().name;
        private static bool IsConnected(object peer) => peer != null && peerState.GetValue(peer).ToString() == "Connected";
        private static bool Grouped(short player) =>
            (bool)AccessTools.DeclaredMethod(group, "IsPlayerInGroup").Invoke(null, new object[] { player, false });
        private static bool Hosting => Field(server, "Instance") is object instance && Read(instance, "IsRunning") is true;

        private static void Start(int __1, bool __2, bool __3, bool __result)
        {
            if (!__result || __1 != 1 || __2 || __3 || !Hosting || Session == null || Connection == null) return;
            object layout = Read(Session, "Layout");
            if (layout == null) return;
            var party = new Run { Layout = layout, Scene = (string)Field(layout.GetType(), "ZoneShortName", layout) };
            foreach (DictionaryEntry guest in Players)
            {
                short id = (short)guest.Key;
                object peer = Field(entity, "peer", guest.Value);
                if (IsConnected(peer) && Equals(Field(entity, "zone", guest.Value), Scene) && Grouped(id))
                    party.Guests[id] = peer;
            }
            if (party.Guests.Count > 0) run = party;
        }

        private static bool BeforeInitialize(Scene __0)
        {
            if (run == null || run.Host != null || initializing) return true;
            if (run.Deadline > 0) return false;
            run.Scene = __0.name;
            run.Deadline = Time.unscaledTime + 40f;
            int index = ((IList)Field(layouts, "OfficialLayouts")).IndexOf(run.Layout);
            if (index < 0)
            {
                run = null;
                return true;
            }
            Broadcast(Signal.Enter, index);
            return false;
        }

        private static void Broadcast(Signal signal, int value = 0)
        {
            foreach (var peer in run.Guests.Values)
                Write(peer, signal, run.Id, value);
        }

        private static void Write(object peer, Signal signal, Guid id, int value = 0)
        {
            if (!IsConnected(peer)) return;
            using var data = new MemoryStream();
            using var packet = new BinaryWriter(data);
            packet.Write(Packet);
            packet.Write((byte)signal);
            packet.Write(id.ToByteArray());
            packet.Write(value);
            packet.Write(Convert.ToInt16(Field(client, "LocalPlayerID", Connection)));
            send.Invoke(peer, new[] { data.ToArray(), delivery });
        }

        private static bool Receive(object __0, object __1)
        {
            if ((int)Read(__1, "AvailableBytes") == 0
                || (byte)AccessTools.Method(__1.GetType(), "PeekByte").Invoke(__1, null) != Packet) return true;
            try
            {
                if ((int)Read(__1, "AvailableBytes") != 24) return false;
                var bytes = (byte[])AccessTools.Method(__1.GetType(), "GetRemainingBytes").Invoke(__1, null);
                using var packet = new BinaryReader(new MemoryStream(bytes, false));
                packet.ReadByte();
                var signal = (Signal)packet.ReadByte();
                var id = new Guid(packet.ReadBytes(16));
                int value = packet.ReadInt32();
                short sender = packet.ReadInt16();
                if (Hosting)
                {
                    if (run?.Host == null && run?.Id == id && signal == Signal.Ready
                        && run.Guests.Values.Contains(__0)) run.Ready.Add(__0);
                }
                else if (ReferenceEquals(Field(client, "peer", Connection), __0))
                {
                    if (signal == Signal.Enter) Enter(__0, id, value, sender);
                    else if (run?.Id == id && run?.Host == __0)
                    {
                        if (signal == Signal.OpenWall && run.Gates != null && value >= 0 && value < run.Gates.Count)
                            UnityEngine.Object.Destroy(run.Gates[value]);
                        if (signal == Signal.Clear && run.InScene && Scene == run.Scene && !run.Cleared)
                        {
                            run.Cleared = true;
                            AccessTools.DeclaredMethod(validator, "GrantTierUnlock").Invoke(null, new object[] { 1 });
                            Announce("Heroic Tier 1 Trial cleared.");
                        }
                        if (signal == Signal.Leave) LeaveGuest();
                    }
                }
            }
            catch (Exception exception) { Debug.LogWarning("[AscendantRealms] Co-op Trial message failed: " + exception); }
            finally { AccessTools.Method(__1.GetType(), "Recycle").Invoke(__1, null); }
            return false;
        }

        private static void Enter(object host, Guid id, int index, short sender)
        {
            var player = GameData.PlayerStats;
            if (run != null || Session != null || player?.Myself?.Alive != true || GameData.InCharSelect || GameData.Zoning
                || GameData.InCombat || Scene != "Azure") return;
            if (!Players.Contains(sender) || !Grouped(sender)) return;
            object[] availability = { player, 1, null };
            if (!(bool)AccessTools.DeclaredMethod(validator, "CanEnterTrial").Invoke(null, availability)
                && (int)Field(provider, "HighestTrialTierBeaten") < 1)
            {
                Announce("You are not eligible to enter the Heroic Tier 1 Trial.");
                return;
            }
            AccessTools.DeclaredMethod(layouts, "LoadOfficialLayouts").Invoke(null, null);
            var official = (IList)Field(layouts, "OfficialLayouts");
            if (index < 0 || index >= official.Count) return;
            var layout = official[index];
            var type = layout.GetType();
            string scene = (string)Field(type, "ZoneShortName", layout);
            run = new Run { Host = host, Id = id, Scene = scene, Layout = layout, Deadline = Time.unscaledTime + 45f };
            zone.Invoke(null, new[] { scene, Field(type, "PlayerSpawnPosition", layout), Field(type, "PlayerSpawnYaw", layout) });
        }

        internal static void Tick()
        {
            if (run == null) return;
            if (run.Host != null)
            {
                if (!IsConnected(run.Host) || !run.InScene && Time.unscaledTime >= run.Deadline)
                {
                    LeaveGuest();
                    return;
                }
                if (!run.InScene && Scene == run.Scene && !GameData.Zoning && GameData.PlayerStats?.Myself?.Alive == true)
                {
                    run.InScene = true;
                    run.Walls = new GameObject("Co-op Trial walls").transform;
                    run.Gates = (List<GameObject>)generateWalls.Invoke(null, new[] { run.Layout, run.Walls });
                    Write(run.Host, Signal.Ready, run.Id);
                }
                else if (run.InScene && !GameData.Zoning && Scene != run.Scene)
                    Reset();
                return;
            }

            if (Session == null || !Hosting)
            {
                Broadcast(Signal.Leave);
                Reset();
                return;
            }
            if (run.InScene)
            {
                PublishEnemies();
                return;
            }
            if (run.Deadline == 0 || GameData.Zoning) return;
            bool present = run.Guests.All(guest => run.Ready.Contains(guest.Value)
                && Players.Contains(guest.Key) && Equals(Field(entity, "zone", Players[guest.Key]), run.Scene));
            if (present)
            {
                run.InScene = true;
                try
                {
                    initializing = true;
                    AccessTools.Property(Session.GetType(), "StartTime").SetValue(Session, DateTime.Now);
                    init.Invoke(null, new object[] { SceneManager.GetActiveScene() });
                }
                finally { initializing = false; }
            }
            else if (Time.unscaledTime >= run.Deadline)
            {
                Broadcast(Signal.Leave);
                Reset();
                AccessTools.DeclaredMethod(manager, "AbortTrial").Invoke(null,
                    new object[] { GameData.PlayerStats, "The co-op party did not reach the Trial.", true });
            }
        }

        private static void RegisterEnemy(string __0, NPC __result)
        {
            if (run?.Host == null && run?.InScene == true && __result)
                run.NewEnemies.Add((__result, __0, Time.frameCount));
        }

        private static void PublishEnemies()
        {
            if (run.NewEnemies.Count == 0 || !(Field(sync, "Instance") is MonoBehaviour authority) || !authority) return;
            // The Heroic engine finalizes Trial stats in Start and LateUpdate.
            foreach (var (enemy, model, frame) in run.NewEnemies)
            {
                if (!enemy || frame >= Time.frameCount) continue;
                var mob = enemy.gameObject;
                var component = mob.GetComponent(npcSync) ?? mob.AddComponent(npcSync);
                AccessTools.Field(entity, "isGuardian").SetValue(component, true);
                string identity = model + "\n" + enemy.NPCName;
                spawn.Invoke(authority, new object[] { mob, TrialSpawn, identity, false, mob.transform.position, mob.transform.rotation, true });
            }
            run.NewEnemies.RemoveAll(entry => entry.Frame < Time.frameCount);
        }

        private static void ReadSpawnModel(object __instance, int __0, ref string __1, short __3, out bool __state)
        {
            __state = false;
            if (__0 != TrialSpawn) return;
            if (run?.Host != null && run.InScene && Scene == run.Scene && !string.IsNullOrEmpty(__1) && __1.Length <= 256)
            {
                int separator = __1.IndexOf('\n');
                spawnModel = separator > 0 ? __1.Substring(0, separator) : __1;
                spawnName = separator > 0 ? __1.Substring(separator + 1) : null;
                __state = !((IDictionary)Field(__instance.GetType(), "NetworkedMobs", __instance)).Contains(__3);
            }
            __1 = "0";
        }

        private static void SetSpawnHealth(object __instance, short __3, object __6, bool __state)
        {
            if (!__state) return;
            var mobs = (IDictionary)Field(__instance.GetType(), "NetworkedMobs", __instance);
            if (!(mobs[__3] is Component mob) || !mob || !mob.TryGetComponent(out Stats stats)) return;
            if (!string.IsNullOrEmpty(spawnName) && mob.TryGetComponent(out NPC npc))
            {
                npc.NPCName = spawnName;
                stats.MyName = spawnName;
            }
            int health = (int)Field(__6.GetType(), "maxHP", __6);
            if (health <= 0) return;
            stats.CurrentHP = stats.CurrentMaxHP = health;
        }

        private static Exception ClearSpawnModel(Exception __exception)
        {
            spawnModel = null;
            spawnName = null;
            return __exception;
        }

        private static bool ResolveTrialPrefab(int __0, ref GameObject __result)
        {
            if (__0 != TrialSpawn) return true;
            if (spawnModel != null) __result = (GameObject)prefab.Invoke(null, new object[] { spawnModel });
            return false;
        }

        private static void OpenWall(Component __instance)
        {
            if (run?.Host != null || run?.InScene != true || !__instance) return;
            const string prefix = "TrialSetGuard_";
            if (__instance.name.StartsWith(prefix, StringComparison.Ordinal)
                && int.TryParse(__instance.name.Substring(prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out int index))
                Broadcast(Signal.OpenWall, index);
        }

        private static void Clear()
        {
            if (run?.Host != null || run?.InScene != true || run.Cleared || Scene != run.Scene
                || Session == null || !(Read(Session, "BossDefeated") is true)
                || (int)Field(provider, "HighestTrialTierBeaten") < 1) return;
            run.Cleared = true;
            foreach (var guest in run.Guests)
                if (run.Ready.Contains(guest.Value) && Players.Contains(guest.Key) && Grouped(guest.Key)
                    && Equals(Field(entity, "zone", Players[guest.Key]), run.Scene))
                    Write(guest.Value, Signal.Clear, run.Id);
            Broadcast(Signal.Leave);
            Reset();
        }

        private static void LeaveGuest()
        {
            bool returnToTown = run.InScene && Scene == run.Scene;
            Reset();
            if (returnToTown) AccessTools.DeclaredMethod(manager, "TeleportPlayerToTown").Invoke(null, null);
        }

        private static void Announce(string text) =>
            UpdateSocialLog.LogAdd(new ChatLogLine(text, ChatLogLine.LogType.SystemMessages, "yellow"));

        internal static void Reset()
        {
            if (run?.Walls != null) UnityEngine.Object.Destroy(run.Walls.gameObject);
            run = null;
        }
    }
}
