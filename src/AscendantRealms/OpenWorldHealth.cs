using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace AscendantRealms
{
    // Characters of this mod outgrow the normal open world: their spells and skills kill its enemies in a few seconds. There, and
    // only on Normal, an ordinary enemy has more health. Dungeons, raids, bosses, damage and Heroic Tiers stay as they are.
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
        }

        // On Normal the engine has just put back the enemy's own health, so this never adds up.
        private static void AfterTier(Stats __0)
        {
            if (__0 == null || __0.BaseHP <= 0 || !Applies(__0.GetComponent<NPC>())) return;
            __0.BaseHP = Mathf.RoundToInt(__0.BaseHP * More);
            __0.CurrentMaxHP = __0.BaseHP;
            __0.CurrentHP = Mathf.RoundToInt(__0.CurrentHP * More);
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
                if (tier == 0 && Near(applies ? More : 1f) && stats.CurrentHP == stats.CurrentMaxHP) { if (applies) more++; else plain++; }
                else if (tier > 0 && !applies) plain++;
                else if (odd++ < 8) log($"  {npc.NPCName} level {level}: {stats.CurrentHP}/{stats.CurrentMaxHP} from {raw}, {now:0.00} times, the game's share {own:0.00}, more: {applies}");
            }
            log($"  {more} with more health, {plain} without");
            bool open = tier == 0 && TravelZones.Find(scene)?.Kind == TravelZones.Category.World;
            check(odd == 0 && (open ? more > 0 : more == 0 && plain > 0), $"{scene} at tier {tier}: {more} enemies have {More:0.0} times their health, {plain} their own, {odd} something else");
        }
    }
}
