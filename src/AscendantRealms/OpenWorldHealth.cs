using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace AscendantRealms
{
    // Characters of this mod outgrow the normal open world: their spells and skills kill its enemies in a few seconds. There, and
    // only on Normal, an ordinary enemy has more health. Dungeons: see DungeonHealth below. Raids and damage stay as they are.
    internal static class OpenWorldHealth
    {
        internal const float More = 1.4f;

        internal static bool Applies(NPC npc)
        {
            if (npc == null || HeroicRewards.ActiveTier != 0) return false;
            string scene = npc.gameObject.scene.name;
            return TravelZones.Find(scene) is TravelZones.Area area && area.Kind == TravelZones.Category.World
                && DungeonClear.Combatant(npc) && !DungeonClear.Boss(npc, scene);
        }

        // What the game itself multiplies an enemy's health by as it appears.
        internal static float GameShare(int level) => Mathf.Max(.01f, GameData.ServerHPMod * GameData.HPScale * (level > 36 ? 1f : level > 7 ? GameData.Under35HPScale : GameData.Under8HPScale));

        internal static void Install(Harmony harmony, Type provider)
        {
            var levels = provider?.Assembly.GetTypes().FirstOrDefault(type => type.Name == "Patch_Stats_LifecycleTuner");
            var update = levels == null ? null : AccessTools.DeclaredMethod(levels, "UpdateStatsDirectly");
            if (update == null) throw new InvalidOperationException("The Heroic engine's enemy health was not found.");
            harmony.Patch(update, postfix: new HarmonyMethod(typeof(OpenWorldHealth), nameof(AfterTier)) { priority = Priority.Last });
            // The engine takes everything with "rock", "ore" or "node" in its name for something to mine: a Rock Fiend or a Corrupted
            // Oread had no health, damage or name plate of the tier.
            var node = AccessTools.Method("ErenshorDifficultyMod.NPCClassificationHelpers:IsHarvestNode") ?? provider.Assembly.GetTypes()
                .Where(type => type.Name == "NPCClassificationHelpers").Select(type => AccessTools.DeclaredMethod(type, "IsHarvestNode")).FirstOrDefault();
            if (node == null) Debug.LogWarning("[AscendantRealms] The Heroic engine's mining nodes were not found.");
            else harmony.Patch(node, postfix: new HarmonyMethod(typeof(OpenWorldHealth), nameof(AfterNode)));
            isNode = node;
            DungeonHealth.Install(harmony);
        }

        private static System.Reflection.MethodInfo isNode;

        // A node only says that it is one once it has started, so its own part is asked for.
        private static void AfterNode(NPC __0, ref bool __result)
        {
            if (__result && DungeonClear.Combatant(__0) && __0.GetComponent<MiningNode>() == null) __result = false;
        }

        // On Normal the engine has just put back the enemy's own health, so this never adds up.
        private static void AfterTier(Stats __0)
        {
            if (__0 == null || __0.BaseHP <= 0) return;
            var npc = __0.GetComponent<NPC>();
            float more = DungeonHealth.LostShare(__0, npc) * (Applies(npc) ? More : DungeonHealth.More(npc));
            if (more == 1f) return;
            // The engine leaves an enemy at full health at the most.
            __0.BaseHP = (int)Math.Min(2000000000.0, Math.Round(__0.BaseHP * (double)more));
            __0.CurrentMaxHP = __0.BaseHP;
            __0.CurrentHP = (int)Math.Min(__0.CurrentMaxHP, Math.Round(__0.CurrentHP * (double)more));
        }

        // openhealth=1 in the live test.
        internal static IEnumerable<object> CheckForTest(string scene, int tier, Action<string> log, Action<bool, string> check)
        {
            Champions.Paused = ZoneEvents.Paused = true;
            yield return new WaitForSecondsRealtime(4f);
            var foes = UnityEngine.Object.FindObjectsOfType<NPC>().Where(npc => npc.gameObject.scene.name == scene && DungeonClear.Combatant(npc)
                && !Champions.IsChampion(npc.GetComponent<Character>()) && npc.GetComponent<Stats>().CurrentMaxHP > 0).ToArray();
            int plain = 0, more = 0, odd = 0;
            foreach (var npc in foes)
            {
                var part = npc.GetComponents<MonoBehaviour>().FirstOrDefault(one => one != null && one.GetType().Name == "DifficultySnapshot");
                if (part == null) continue;
                var stats = npc.GetComponent<Stats>();
                int raw = (int)AccessTools.Field(part.GetType(), "OriginalBaseHP").GetValue(part), level = (int)AccessTools.Field(part.GetType(), "OriginalLevel").GetValue(part);
                float Own(int at) => GameData.ServerHPMod * GameData.HPScale * (at > 36 ? 1f : at > 7 ? GameData.Under35HPScale : GameData.Under8HPScale);
                float own = Own(level);
                float now = stats.BaseHP / (float)Math.Max(1, raw);
                // The game's own share is on it, or was already part of what the engine remembers. Its level may move by one or two
                // after the share was put on.
                bool Near(float wanted) => Mathf.Abs(now / wanted - 1f) < .03f || new[] { level - 2, level, level + 2 }.Any(at => Mathf.Abs(now / (wanted * Own(at)) - 1f) < .03f);
                bool applies = Applies(npc);
                float dungeon = DungeonHealth.More(npc);
                if (tier == 0 && Near(applies ? More : dungeon) && stats.CurrentHP == stats.CurrentMaxHP) { if (applies) more++; else plain++; }
                else if (tier > 0 && !applies) plain++;
                else if (odd++ < 8) log($"  {npc.NPCName} level {level}: {stats.CurrentHP}/{stats.CurrentMaxHP} from {raw}, {now:0.00} times, the game's share {own:0.00}, more: {applies}");
            }
            log($"  {more} with more health, {plain} without");
            bool open = tier == 0 && TravelZones.Find(scene)?.Kind == TravelZones.Category.World;
            check(odd == 0 && (open ? more > 0 : more == 0 && plain > 0), $"{scene} at tier {tier}: {more} enemies have {More:0.0} times their health, {plain} their own, {odd} something else");
            var words = new[] { "deposit", "node", "ore", "herb", "vein", "pool", "rock", "shrub", "flame well", "forge" };
            var alike = UnityEngine.Object.FindObjectsOfType<NPC>().Where(npc => npc.gameObject.scene.name == scene && npc.NPCName != null
                && words.Any(word => npc.NPCName.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0)).ToArray();
            bool Node(NPC npc) => (bool)isNode.Invoke(null, new object[] { npc });
            foreach (var kind in alike.GroupBy(npc => (npc.NPCName, Node(npc), npc.MiningNode, npc.GetComponent<Character>().MyFaction)))
                log($"  {kind.Count()} {kind.Key.NPCName}: node for the engine {kind.Key.Item2}, a real one {kind.Key.MiningNode}, {kind.Key.MyFaction}, health {kind.First().GetComponent<Stats>().CurrentMaxHP}");
            check(alike.All(npc => npc.MiningNode ? Node(npc) : !DungeonClear.Combatant(npc) || !Node(npc)), $"the engine tells {alike.Count(npc => npc.MiningNode)} mining nodes from {alike.Count(DungeonClear.Combatant)} enemies with such a name");
            if (tier != 0 && !DungeonHealth.Dungeon(scene)) yield break;
            // Setting the tier again used to take the game's own share away from every enemy that was already there.
            var before = foes.Where(npc => npc != null).Select(npc => (Npc: npc, Health: npc.GetComponent<Stats>().CurrentMaxHP)).ToArray();
            var again = AccessTools.Method("ErenshorDifficultyMod.MainPlugin:RescaleWorldNPCsAfterProfileLoad");
            again.Invoke(again.IsStatic ? null : UnityEngine.Object.FindObjectOfType(again.DeclaringType), null);
            yield return null;
            var changed = before.Where(one => one.Npc != null && Mathf.Abs(one.Npc.GetComponent<Stats>().CurrentMaxHP / (float)one.Health - 1f) > .01f).ToArray();
            check(changed.Length == 0, $"putting the tier on again leaves all {before.Length} enemies their health ({string.Join(", ", changed.Take(3).Select(one => $"{one.Npc.NPCName} {one.Health} to {one.Npc.GetComponent<Stats>().CurrentMaxHP}"))})");
        }
    }

    // The enemies of the early dungeons were made for characters without this mod's spells: they fell in a second or two, their
    // bosses in three. They have more health, bosses the most. Later dungeons already last long enough, and stay as they are.
    internal static class DungeonHealth
    {
        private static readonly (int Level, float Common, float Boss)[] ByLevel = { (12, 2f, 3.5f), (18, 1.2f, 1.6f), (24, 1f, 1.2f), (28, 1f, 1f) };

        internal static float At(int level, bool boss)
        {
            float Of((int Level, float Common, float Boss) entry) => boss ? entry.Boss : entry.Common;
            if (level <= ByLevel[0].Level) return Of(ByLevel[0]);
            for (int i = 1; i < ByLevel.Length; i++)
                if (level <= ByLevel[i].Level) return Mathf.Lerp(Of(ByLevel[i - 1]), Of(ByLevel[i]), Mathf.InverseLerp(ByLevel[i - 1].Level, ByLevel[i].Level, level));
            return 1f;
        }

        internal static bool Dungeon(string scene) => TravelZones.Find(scene) is TravelZones.Area area && area.Kind == TravelZones.Category.Dungeon;

        // Every tier remembers the enemy's own level, so the same enemy always has the same share. A trial's enemies are made to measure.
        internal static float More(NPC npc)
        {
            if (npc == null || !Dungeon(npc.gameObject.scene.name) || !DungeonClear.Combatant(npc) || npc.name.StartsWith("Trial of ", StringComparison.Ordinal)) return 1f;
            return At(OwnLevel(npc), DungeonClear.Boss(npc, npc.gameObject.scene.name));
        }

        // How much longer the bosses and the ordinary enemies of an area take, for everything that runs against the clock.
        internal static (float Common, float Boss) Of(string scene) => TravelZones.Find(scene) is TravelZones.Area area && area.Kind == TravelZones.Category.Dungeon
            ? (At((area.MinLevel + area.MaxLevel) / 2, false), At((area.MinLevel + area.MaxLevel) / 2, true)) : (1f, 1f);

        private static Type snapshot;
        private static System.Reflection.FieldInfo ownLevel;
        private static int OwnLevel(NPC npc)
        {
            var part = snapshot == null ? null : npc.GetComponent(snapshot);
            return part != null && ownLevel.GetValue(part) is int level && level > 0 ? level : npc.GetComponent<Stats>().Level;
        }

        // The game multiplies an enemy's health once, as it appears. The engine remembers what it was before, and puts that back
        // whenever the tier is set again, often just after an area has loaded: on Normal enemies then had less than half their health.
        private sealed class Share { internal float Times = 1f; }
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Stats, Share> Given = new System.Runtime.CompilerServices.ConditionalWeakTable<Stats, Share>();

        internal static void Install(Harmony harmony)
        {
            snapshot = AccessTools.TypeByName("ErenshorDifficultyMod.DifficultySnapshot") ?? AccessTools.TypeByName("DifficultySnapshot");
            ownLevel = snapshot == null ? null : AccessTools.Field(snapshot, "OriginalLevel");
            if (ownLevel == null) { snapshot = null; Debug.LogWarning("[AscendantRealms] The Heroic engine's own levels were not found."); }
            harmony.Patch(AccessTools.DeclaredMethod(typeof(NPC), "ApplyBalanceAdjustments"),
                prefix: new HarmonyMethod(typeof(DungeonHealth), nameof(BeforeShare)), postfix: new HarmonyMethod(typeof(DungeonHealth), nameof(AfterShare)));
        }

        private static void BeforeShare(NPC __instance, out int __state) => __state = __instance.GetComponent<Stats>()?.BaseHP ?? 0;
        private static void AfterShare(NPC __instance, int __state)
        {
            var stats = __instance.GetComponent<Stats>();
            // Without a memory of the engine yet, it will remember the health with the share on it.
            if (stats == null || __state <= 0 || snapshot == null || __instance.GetComponent(snapshot) == null) return;
            Given.GetOrCreateValue(stats).Times = stats.BaseHP / (float)__state;
            // On Heroic Tiers the tier's own health takes its place in dungeons. It used to depend on how fast the area loaded
            // whether an enemy had both, and more than twice the health.
            if (HeroicRewards.ActiveTier > 0 && Dungeon(__instance.gameObject.scene.name) && DungeonClear.Combatant(__instance) && !__instance.name.StartsWith("Trial of ", StringComparison.Ordinal))
                stats.BaseHP = stats.CurrentMaxHP = stats.CurrentHP = __state;
        }

        internal static float LostShare(Stats stats, NPC npc) => npc != null && HeroicRewards.ActiveTier == 0 && !npc.SimPlayer
            && !DungeonClear.IsRaid(npc.gameObject.scene.name) && Given.TryGetValue(stats, out var share) ? share.Times : 1f;
    }
}
