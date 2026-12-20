using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AscendantRealms
{
    internal static class CoopDifficulty
    {
        internal enum EnemyKind { Common, Elite, Rare, DungeonBoss, RaidBoss }

        private sealed class Encounter
        {
            internal int BaseMax;
            internal int ScaledMax;
            internal int Players;
            internal EnemyKind Kind;
            internal float LastCombat = float.NegativeInfinity;
        }

        private static readonly ConditionalWeakTable<Stats, Encounter> Encounters = new();
        private static readonly FieldInfo NextSpawn = AccessTools.Field(typeof(SpawnPoint), "NextSpawn");
        private static FieldInfo connection, zoneOwner, remotePlayers, remoteZone;
        private static PropertyInfo connected;
        private static bool resolvedCoop;
        private static float nextRefresh;
        private static int humans = 1;
        private static bool authoritative = true;
        private static bool hadScaling;
        internal static bool CanResetLocalZone => authoritative && humans == 1;

        // True when this game runs the zone: solo, or the co-op zone owner. Others in the zone follow its clear progress.
        internal static bool CheckZoneOwner()
        {
            ReadRoster();
            return authoritative;
        }

        internal static bool CheckLocalZoneReset()
        {
            ReadRoster();
            return CanResetLocalZone;
        }

        internal static (int Health, int Defense, int Damage) Rates(EnemyKind kind) => kind switch
        {
            // Percent added per extra player in the zone (health, defense, damage), up to six players.
            EnemyKind.Elite => (150, 25, 35),
            EnemyKind.Rare => (160, 27, 35),
            EnemyKind.DungeonBoss => (185, 30, 40),
            EnemyKind.RaidBoss => (220, 35, 45),
            _ => (130, 22, 30)
        };

        internal static int Scale(int value, int rate, int players)
        {
            if (value <= 0 || players <= 1) return value;
            long scaled = ((long)value * (100 + rate * (Math.Min(players, 6) - 1)) + 50) / 100;
            return (int)Math.Min(int.MaxValue, scaled);
        }

        internal static void Install(Harmony harmony)
        {
            HarmonyMethod Hook(string name, int priority = Priority.Normal) =>
                new HarmonyMethod(AccessTools.DeclaredMethod(typeof(CoopDifficulty), name)) { priority = priority };
            foreach (string method in new[] { nameof(NPC.AggroOn), nameof(NPC.ForceAggroOn) })
                harmony.Patch(AccessTools.DeclaredMethod(typeof(NPC), method), prefix: Hook(nameof(BeforeAggro)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Character), nameof(Character.DamageMe)),
                prefix: Hook(nameof(BeforePhysical), Priority.First));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Character), nameof(Character.MagicDamageMe)),
                prefix: Hook(nameof(BeforeMagic), Priority.First));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Stats), nameof(Stats.CalcStats)),
                prefix: Hook(nameof(BeforeCalcStats)), postfix: Hook(nameof(AfterCalcStats), Priority.Last));
            foreach (string stat in new[] { nameof(Stats.GetCurrentAC), nameof(Stats.GetCurrentMR),
                nameof(Stats.GetCurrentER), nameof(Stats.GetCurrentPR), nameof(Stats.GetCurrentVR) })
                harmony.Patch(AccessTools.DeclaredMethod(typeof(Stats), stat), postfix: Hook(nameof(ScaleDefense), Priority.Last));
        }

        internal static void Tick()
        {
            if (Time.unscaledTime < nextRefresh) return;
            nextRefresh = Time.unscaledTime + 1f;
            ReadRoster();
            if (!authoritative || GameData.PlayerStats == null || GameData.InCharSelect || GameData.Zoning
                || !hadScaling && humans == 1) return;

            var scene = SceneManager.GetActiveScene();
            bool scaled = false;
            foreach (var npc in UnityEngine.Object.FindObjectsOfType<NPC>())
            {
                var character = npc.GetComponent<Character>();
                if (npc.gameObject.scene != scene || !Eligible(character)) continue;
                var encounter = UpdateEncounter(character, false);
                scaled |= encounter?.Players > 1;
            }
            hadScaling = scaled;
        }

        private static void ReadRoster()
        {
            humans = 1;
            authoritative = true;
            if (!resolvedCoop)
            {
                var client = AppDomain.CurrentDomain.GetAssemblies()
                    .Select(assembly => assembly.GetType("ErenshorCoop.Client.ClientConnectionManager"))
                    .FirstOrDefault(type => type != null);
                if (client == null) return;
                resolvedCoop = true;
                var zone = client.Assembly.GetTypes().FirstOrDefault(type => type.Name == "ClientZoneOwnership");
                var remote = client.Assembly.GetType("ErenshorCoop.NetworkedPlayer");
                connected = AccessTools.Property(client, "IsConnected");
                zoneOwner = zone == null ? null : AccessTools.Field(zone, "isZoneOwner");
                remotePlayers = AccessTools.Field(client, "Players");
                remoteZone = remote == null ? null : AccessTools.Field(remote, "zone");
                connection = AccessTools.Field(client, "Instance");
            }

            var clientInstance = connection?.GetValue(null) as MonoBehaviour;
            if (clientInstance == null || !(connected?.GetValue(clientInstance) is true)) return;
            authoritative = zoneOwner?.GetValue(null) is true;
            if (!authoritative || !(remotePlayers?.GetValue(clientInstance) is IDictionary players)) return;
            string scene = SceneManager.GetActiveScene().name;
            foreach (var player in players.Values)
                if (player is Component proxy && proxy != null && Equals(remoteZone?.GetValue(proxy), scene)) humans++;
            humans = Math.Min(6, humans);
        }

        private static bool Eligible(Character character) => character != null && character.Alive
            && character.Master == null && character.MyStats != null && character.MyStats.CurrentHP > 0
            && character.MyNPC is NPC npc && npc != null && !npc.SimPlayer && !npc.NeverAggro
            && !npc.MiningNode && !npc.TreasureChest;

        private static EnemyKind Classify(Character character)
        {
            var npc = character.MyNPC;
            if (DungeonLoot.Boss(npc.gameObject.scene.name, npc.NPCName)) return EnemyKind.DungeonBoss;
            var zone = GameData.CurrentZoneAnnounce;
            if (zone != null && zone.gameObject.scene == npc.gameObject.scene && character.BossXp > 0)
            {
                if (zone.RaidCapable && character.BossXp >= 2) return EnemyKind.RaidBoss;
                if (zone.isDungeon && npc.GroupEncounter) return EnemyKind.DungeonBoss;
            }
            var spawn = npc.GetSpawnPoint();
            if (spawn != null && NextSpawn?.GetValue(spawn) is GameObject template
                && spawn.RareSpawns.Contains(template)) return EnemyKind.Rare;
            return npc.GroupEncounter ? EnemyKind.Elite : EnemyKind.Common;
        }

        private static Encounter UpdateEncounter(Character character, bool enteringCombat)
        {
            var npc = character.MyNPC;
            var stats = character.MyStats;
            if (!Encounters.TryGetValue(stats, out var encounter) && humans == 1) return null;
            encounter ??= Encounters.GetValue(stats, _ => new Encounter { Players = 1, Kind = Classify(character) });

            int currentMax = stats.CurrentMaxHP;
            if (currentMax <= 0) return encounter;
            if (currentMax != encounter.ScaledMax) encounter.BaseMax = currentMax;

            // Wait for a full reset so leaving or joining cannot heal an engaged enemy.
            if (npc.CurrentAggroTarget == null && stats.CurrentHP >= currentMax
                && Time.unscaledTime - encounter.LastCombat >= 5f)
                encounter.Players = humans;
            if (enteringCombat || npc.CurrentAggroTarget != null) encounter.LastCombat = Time.unscaledTime;

            ApplyHealth(stats, encounter, currentMax);
            hadScaling |= encounter.Players > 1;
            return encounter;
        }

        private static void BeforeAggro(NPC __instance)
        {
            if (!authoritative || humans == 1 && !hadScaling) return;
            var character = __instance.GetComponent<Character>();
            if (Eligible(character)) UpdateEncounter(character, true);
        }

        private static void ApplyHealth(Stats stats, Encounter encounter, int previousMax)
        {
            int max = Scale(encounter.BaseMax, Rates(encounter.Kind).Health, encounter.Players);
            if (max != previousMax && stats.CurrentHP > 0)
                stats.CurrentHP = Mathf.Clamp((int)Math.Round(Math.Min(1d, (double)stats.CurrentHP / previousMax) * max), 1, max);
            stats.CurrentMaxHP = encounter.ScaledMax = max;
        }

        private static void BeforeCalcStats(Stats __instance, out int __state) =>
            __state = __instance.CurrentMaxHP;

        private static void AfterCalcStats(Stats __instance, int __state)
        {
            if (!authoritative || __state <= 0 || !Encounters.TryGetValue(__instance, out var encounter)
                || encounter.Players <= 1 || !Eligible(__instance.Myself)) return;
            // Some stat providers skip the native calculation. Keep the unscaled baseline
            // when the call left our last result in place.
            if (__instance.CurrentMaxHP != encounter.ScaledMax) encounter.BaseMax = __instance.CurrentMaxHP;
            ApplyHealth(__instance, encounter, __state);
        }

        private static void ScaleDefense(Stats __instance, ref int __result)
        {
            if (authoritative && Encounters.TryGetValue(__instance, out var encounter) && Eligible(__instance.Myself))
                __result = Scale(__result, Rates(encounter.Kind).Defense, encounter.Players);
        }

        private static Encounter DamageEncounter(Character defender, Character attacker)
        {
            if (!authoritative || humans == 1 && !hadScaling) return null;
            if (Eligible(defender)) UpdateEncounter(defender, true);
            return Eligible(attacker) ? UpdateEncounter(attacker, true) : null;
        }

        private static void BeforePhysical(Character __instance, ref int __0, Character __3, ref int __6)
        {
            if (TierBossMechanics.Resolving) return;
            var encounter = DamageEncounter(__instance, __3);
            if (encounter == null || encounter.Players <= 1) return;
            int rate = Rates(encounter.Kind).Damage;
            __0 = Scale(__0, rate, encounter.Players);
            __6 = Scale(__6, rate, encounter.Players);
        }

        private static void BeforeMagic(Character __instance, ref int __0, Character __3, ref int __5)
        {
            if (TierBossMechanics.Resolving) return;
            var encounter = DamageEncounter(__instance, __3);
            if (encounter == null || encounter.Players <= 1) return;
            int rate = Rates(encounter.Kind).Damage;
            __0 = Scale(__0, rate, encounter.Players);
            __5 = Scale(__5, rate, encounter.Players);
        }
    }
}
