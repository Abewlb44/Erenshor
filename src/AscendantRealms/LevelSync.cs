using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AscendantRealms
{
    // Level sync: while it is on, enemies below your level fight you as enemies of your level, and pay like them, so areas you
    // have outgrown are worth visiting. Nothing about the character or the enemy is changed: your group's hits take as much
    // of an enemy's health as they would from one of your level, and its hits land as hard as that one's. It is each player's
    // own choice, so in co-op a synced player and a low-level friend can fight the same enemy.
    internal static class LevelSync
    {
        // How far an area must be below the character before it counts as outgrown: the game pays nothing from five levels.
        private const int Outgrown = 4;
        private static readonly AccessTools.FieldRef<Character, int> Experience = AccessTools.FieldRefAccess<Character, int>("xp");
        // Enemies whose level is raised while the game works out one hit or one death, and their own level.
        private static readonly Dictionary<Stats, int> Raised = new Dictionary<Stats, int>();
        private static readonly HashSet<string> told = new HashSet<string>(StringComparer.Ordinal);
        private static Stats weakened;
        private static float weakening = 1f;
        private static bool changed;
        private static string path;
        private static int visit;
        private static bool outgrownKill;

        internal static bool On { get; private set; }
        internal static bool Active => On && GameData.PlayerStats != null && !GameData.InCharSelect;
        private static int PlayerLevel => GameData.PlayerStats?.Level ?? 1;
        // Just below the player's own level.
        private static int Target => Math.Max(1, PlayerLevel - 1);

        internal static void Install(Harmony harmony)
        {
            HarmonyMethod Hook(string name, int priority = Priority.Normal, string before = null, string after = null) => new HarmonyMethod(typeof(LevelSync), name)
                { priority = priority, before = before == null ? null : new[] { before }, after = after == null ? null : new[] { after } };
            // The co-op mod sends the returned damage to the other players.
            const string coop = "mizuki.coop";
            foreach (var (method, prefix) in new[] { (nameof(Character.DamageMe), nameof(BeforePhysical)), (nameof(Character.MagicDamageMe), nameof(BeforeMagic)), (nameof(Character.BleedDamageMe), nameof(BeforeBleed)) })
            {
                var original = AccessTools.DeclaredMethod(typeof(Character), method);
                harmony.Patch(original, prefix: Hook(prefix), postfix: Hook(nameof(ShareResult), Priority.First, before: coop), finalizer: Hook(nameof(AfterHit)));
                harmony.Patch(original, postfix: Hook(nameof(KeepResult), Priority.Last, after: coop));
            }
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Character), nameof(Character.DamageShieldTaken)), prefix: Hook(nameof(BeforeShield)), finalizer: Hook(nameof(AfterHit)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Stats), nameof(Stats.ReduceHP)), prefix: Hook(nameof(BeforeLoss), Priority.First), postfix: Hook(nameof(AfterLoss), Priority.Last));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Character), "DoDeath", Type.EmptyTypes), prefix: Hook(nameof(BeforeDeath), Priority.First), finalizer: Hook(nameof(AfterDeath), Priority.Last));
        }

        // --- The setting ----------------------------------------------------------------------------------------------------

        internal static void Tick()
        {
            string profile = FusionTestSession.StoragePath(GameData.PlayerStats);
            if (profile == null || GameData.InCharSelect) { path = null; On = false; return; }
            string file = profile + ".level-sync-v1";
            if (path != file)
            {
                path = file;
                told.Clear();
                try { On = File.Exists(file) && File.ReadAllText(file).Trim() == "1"; }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { On = false; }
            }
            if (GameData.Zoning) return;
            var scene = SceneManager.GetActiveScene();
            if (visit != scene.handle) NewVisit(scene.handle);
            if (!IsOutgrown(scene.name) || !told.Add(scene.name)) return;
            UpdateSocialLog.LogAdd(On ? $"Level sync: enemies here fight and reward you as if they were level {Target}."
                : $"You have outgrown {DungeonContracts.ZoneName(scene.name)}. Turn on Level sync in the Atlas under Heroic to fight here at your own level for full rewards.", "yellow");
        }

        // Null when it was changed, otherwise why not.
        internal static string Set(bool on)
        {
            if (path == null) return "Your character is still loading.";
            if (GameData.InCombat) return "Finish the fight first.";
            On = on;
            told.Clear();
            try { SaveFile.Write(path, on ? "1" : "0"); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { Debug.LogWarning("[AscendantRealms] Level sync. " + ex); }
            return null;
        }

        // --- What counts ------------------------------------------------------------------------------------------------------

        internal static bool IsOutgrown(string scene)
        {
            var area = TravelZones.Find(scene);
            return area != null && area.MaxLevel > 0 && area.MaxLevel < PlayerLevel - Outgrown;
        }

        // A clear counts at your level only when nothing in it was killed without level sync.
        internal static bool WholeVisit => Active && !outgrownKill;
        internal static void NewVisit(int scene = 0) { if (scene != 0) visit = scene; outgrownKill = false; }

        // The level a kill counts at for this player.
        internal static int KillLevel(int level) => Active ? Math.Max(level, Target) : level;
        internal static void Killed(int level) { if (!Active && level < PlayerLevel - Outgrown) outgrownKill = true; }

        // The enemy's own level, also while it is raised.
        internal static int RealLevel(Stats enemy) => enemy == null ? 0 : Raised.TryGetValue(enemy, out int level) ? level : enemy.Level;

        // Where the area's own gear would be far below the player's level, the dungeon nearest that level.
        internal static string GearScene(string scene) => Active && IsOutgrown(scene) ? DungeonContracts.BestDungeon(GameData.PlayerStats) ?? scene : scene;

        // --- Strength by level ----------------------------------------------------------------------------------------------

        // The middle of the game's own formula for an enemy's melee hit.
        internal static float DamageAt(int level) => .8f * Mathf.Pow(level, 1.9f) + 4f;

        // The usual health of an ordinary enemy, measured over seven zones.
        private static readonly (int Level, float Health)[] HealthByLevel =
        {
            (1, 55f), (2, 100f), (4, 300f), (5, 430f), (8, 1400f), (10, 1800f), (12, 2200f), (14, 3000f), (16, 7100f), (18, 15000f),
            (20, 23000f), (23, 26000f), (25, 34000f), (30, 45000f), (33, 90000f), (35, 100000f), (38, 160000f)
        };

        internal static float HealthAt(int level)
        {
            int next = Array.FindIndex(HealthByLevel, entry => entry.Level >= level);
            if (next < 0) return HealthByLevel[HealthByLevel.Length - 1].Health;
            if (next == 0 || HealthByLevel[next].Level == level) return HealthByLevel[next].Health;
            var (low, below) = HealthByLevel[next - 1];
            var (high, above) = HealthByLevel[next];
            return below * Mathf.Pow(above / below, (float)(level - low) / (high - low));
        }

        internal static float Harder(int level) => level >= Target ? 1f : Mathf.Max(1f, DamageAt(Target) / DamageAt(level));
        internal static float Tougher(int level) => level >= Target ? 1f : Mathf.Max(1f, HealthAt(Target) / HealthAt(level));

        // Early dungeons have more health than the game gave them; a synced enemy has that of its new level.
        private static float Tougher(Stats enemy)
        {
            int level = RealLevel(enemy);
            var npc = enemy.GetComponent<NPC>();
            float more = DungeonHealth.More(npc);
            return more <= 1f ? Tougher(level) : Mathf.Max(1f, Tougher(level) * DungeonHealth.At(Target, DungeonClear.Boss(npc, npc.gameObject.scene.name)) / more);
        }
        internal static float TougherForTest(Stats enemy) => Tougher(enemy);

        // --- Fights -----------------------------------------------------------------------------------------------------------

        // The player, their group and their pets, on this player's own game.
        private static bool Mine(Character who)
        {
            for (int i = 0; who != null && i < 3; i++, who = who.Master)
                if (who == GameData.PlayerStats?.Myself || who.MyNPC != null && who.MyNPC.SimPlayer && who.MyNPC.ThisSim != null && who.MyNPC.ThisSim.InGroup) return true;
            return false;
        }

        private static bool Foe(Character who) => who != null && who.MyStats != null && who.MyNPC != null && !who.MyNPC.SimPlayer && !who.MyNPC.MiningNode
            && !who.MyNPC.TreasureChest && !who.MyNPC.NeverAggro && !Mine(who) && RealLevel(who.MyStats) < Target;

        internal struct Hit
        {
            internal Stats Lifted, Before;
            internal float BeforeShare;
            internal bool Set, BeforeChanged;
        }

        private static float Begin(Character target, Character attacker, bool fromPlayer, ref Hit hit)
        {
            if (!Active || target == null || TierBossMechanics.Resolving) return 1f;
            if (Foe(target) && (attacker == null ? fromPlayer : Mine(attacker)))
            {
                hit = new Hit { Set = true, Before = weakened, BeforeShare = weakening, BeforeChanged = changed };
                weakened = target.MyStats;
                weakening = 1f / Tougher(target.MyStats);
                changed = false;
            }
            else if (Foe(attacker) && Mine(target))
            {
                // A blow that sets off another one (the double attacks of Heroic Tiers) passes on damage that is already raised.
                float harder = Harder(RealLevel(attacker.MyStats));
                // The game limits a hit, and rolls armor and resistances, by the attacker's level.
                if (!Lift(attacker.MyStats)) return 1f;
                hit.Lifted = attacker.MyStats;
                return harder;
            }
            return 1f;
        }

        private static bool Lift(Stats enemy)
        {
            if (Raised.ContainsKey(enemy) || enemy.Level >= Target) return false;
            Raised[enemy] = enemy.Level;
            enemy.Level = Target;
            return true;
        }

        private static void Lower(Stats enemy)
        {
            if (enemy is null || !Raised.TryGetValue(enemy, out int level)) return;
            enemy.Level = level;
            Raised.Remove(enemy);
        }

        private static int Times(int amount, float factor) => amount <= 0 || factor == 1f ? amount : (int)Math.Min(int.MaxValue / 4, Math.Max(1d, Math.Round(amount * (double)factor)));

        private static void BeforePhysical(Character __instance, ref int __0, bool __1, Character __3, ref int __6, out Hit __state)
        {
            __state = default;
            float harder = Begin(__instance, __3, __1, ref __state);
            __0 = Times(__0, harder);
            __6 = Times(__6, harder);
        }

        private static void BeforeMagic(Character __instance, ref int __0, bool __1, Character __3, ref int __5, out Hit __state)
        {
            __state = default;
            float harder = Begin(__instance, __3, __1, ref __state);
            if (harder == 1f || __0 <= 0) return;
            // Spells of low-level enemies are strong for their level: they stay within what the game allows a melee hit.
            float most = Target * 15f * (1f + .3f * HeroicRewards.ActiveTier);
            harder = Mathf.Clamp(most / __0, 1f, harder);
            __0 = Times(__0, harder);
            __5 = Times(__5, harder);
        }

        private static void BeforeBleed(Character __instance, ref int __0, bool __1, Character __2, out Hit __state)
        {
            __state = default;
            __0 = Times(__0, Begin(__instance, __2, __1, ref __state));
        }

        private static void BeforeShield(Character __instance, ref int __0, Stats __1, out Hit __state)
        {
            __state = default;
            if (__1 != null) __0 = Times(__0, Begin(__instance, __1.Myself, false, ref __state));
        }

        private static void AfterHit(Hit __state)
        {
            Lower(__state.Lifted);
            if (!__state.Set) return;
            weakened = __state.Before;
            weakening = __state.BeforeShare;
            changed = __state.BeforeChanged;
        }

        // Only what the enemy loses is smaller. The hit itself keeps its size, so damage numbers and life steal are as usual.
        private static void BeforeLoss(Stats __instance, out int __state) => __state = __instance.CurrentHP;

        private static void AfterLoss(Stats __instance, int __0, int __state, ref bool __result)
        {
            int lost = __state - __instance.CurrentHP;
            if (weakened is null || __instance != weakened || lost <= 0 || weakening >= 1f) return;
            __instance.CurrentHP = __state - Times(lost, weakening);
            changed = true;
            __result = __instance.CurrentHP <= 0;
        }

        // How much of the player's hit on this enemy counts against its health, 1 when it is not synced.
        internal static float ShareOf(Character target) => Active && Foe(target) ? 1f / Tougher(target.MyStats) : 1f;

        // For damage dealt straight to an enemy's health.
        internal static bool Drain(Character target, int amount, GameData.DamageType type)
        {
            var hit = default(Hit);
            Begin(target, GameData.PlayerStats?.Myself, true, ref hit);
            try { return target.MyStats.ReduceHP(amount, type, true, false); }
            finally { AfterHit(hit); }
        }

        // The other players' games take the damage the enemy really lost.
        private static void ShareResult(Character __instance, ref int __result)
        {
            shared = __result;
            if (changed && CoopInvites.Running && __instance.MyStats == weakened && __result > 0) __result = Times(__result, weakening);
            sharing = shared != __result;
        }

        private static int shared;
        private static bool sharing;

        private static void KeepResult(ref int __result)
        {
            if (sharing) __result = shared;
            sharing = false;
        }

        // --- Rewards ----------------------------------------------------------------------------------------------------------

        internal struct Death
        {
            internal Stats Lifted;
            internal int Added;
        }

        // The game pays and rolls loot by the enemy's level: it dies as one of the player's level.
        private static void BeforeDeath(Character __instance, out Death __state)
        {
            __state = default;
            if (!Active || !Foe(__instance) || __instance.Master != null) return;
            int level = RealLevel(__instance.MyStats);
            if (!Lift(__instance.MyStats)) return;
            // An enemy's own experience grows evenly with its level.
            __state = new Death { Lifted = __instance.MyStats, Added = Experience(__instance) <= 0 ? 0 : Mathf.RoundToInt(Experience(__instance) * ((float)Target / Math.Max(1, level) - 1f)) };
            Experience(__instance) += __state.Added;
        }

        private static void AfterDeath(Character __instance, Death __state)
        {
            if (__state.Lifted is null) return;
            Lower(__state.Lifted);
            if (__instance != null) Experience(__instance) -= __state.Added;
        }

        // For the live test.
        internal static bool Clean => Raised.Count == 0 && weakened is null;
    }
}
