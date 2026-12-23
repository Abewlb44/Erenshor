using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using Move = AscendantRealms.TierBossMechanics.Move;

namespace AscendantRealms
{
    // bossfx=1 in the live test: every boss move used by a real boss, in every element, with pictures of the warning and the hit.
    internal static class BossLooksTest
    {
        internal static IEnumerable<object> Steps(string scene, string home, Action<string> log, Action<bool, string> Check)
        {
            var caster = GameData.PlayerStats.Myself;
            Champions.Paused = ZoneEvents.Paused = true;
            var missing = KeystoneVisuals.BossEffectNames().Where(name => !KeystoneVisuals.HasEffect(name)).ToArray();
            Check(missing.Length == 0, "every vanilla effect exists: missing " + string.Join(", ", missing));
            var silent = KeystoneVisuals.BossSounds().Where(name => !KeystoneVisuals.HasSound(name)).ToArray();
            Check(silent.Length == 0, "every vanilla sound exists: missing " + string.Join(", ", silent));
            foreach (var element in DungeonLoot.ContractBosses().SelectMany(boss => { var kit = TierBossMechanics.KitOf(boss.Boss); return new[] { kit.First, kit.Second, kit.Final }.Select(move => (boss.Boss, move.Name)); })
                .GroupBy(move => KeystoneVisuals.ElementOf(move.Name, move.Boss)).OrderBy(group => group.Key))
                log($"  {element.Key}: {string.Join(", ", element.Select(move => move.Name).Distinct())}");
            // How far the circles reach at their own size.
            foreach (string name in KeystoneVisuals.BossEffectNames().Where(name => name.StartsWith("Magic", StringComparison.Ordinal) || name.EndsWith("Orbit", StringComparison.Ordinal) || name.StartsWith("FX_", StringComparison.Ordinal)))
            {
                var sample = KeystoneVisuals.Sample(name, caster.transform.position + 6f * caster.transform.forward + .1f * Vector3.up);
                float reach = 0f;
                for (float until = Time.time + .7f; Time.time < until;)
                {
                    if (sample) foreach (var renderer in sample.GetComponentsInChildren<Renderer>()) if (renderer.enabled && renderer.bounds.size.sqrMagnitude > 0f) reach = Mathf.Max(reach, renderer.bounds.extents.x, renderer.bounds.extents.z);
                    yield return null;
                }
                log($"  reach {name}: {reach:0.00}");
                if (sample) UnityEngine.Object.Destroy(sample);
            }

            var boss = UnityEngine.Object.FindObjectsOfType<NPC>().Where(npc => npc.gameObject.scene.name == scene && DungeonClear.Combatant(npc) && DungeonClear.Boss(npc, scene))
                .Select(npc => npc.GetComponent<Character>()).FirstOrDefault(foe => foe != null && foe.Alive);
            Check(boss != null, "a boss to look at");
            if (boss == null) yield break;
            caster.Invulnerable = true;
            var fights = (System.Collections.IDictionary)AccessTools.Field(typeof(TierBossMechanics), "Fights").GetValue(null);
            var use = AccessTools.Method(typeof(TierBossMechanics), "Use", new[] { typeof(Character), typeof(string), typeof(TierBossMechanics.Ability), typeof(bool) });
            var shows = new (string Name, Move Move)[]
            {
                ("Burning Slam", Move.Slam), ("Hail of Ice", Move.Scatter), ("Venom Pool", Move.Pool), ("Thunderclap", Move.Nova), ("Ring of Thorns", Move.Donut), ("Doom Mark", Move.Mark), ("Falling Star", Move.Soak),
                ("Blood Slam", Move.Slam), ("Stone Nova", Move.Nova), ("Spirit Nova", Move.Nova), ("War Cry", Move.Rally), ("Mend Flesh", Move.Mend), ("Mana Siphon", Move.Drain), ("Iron Hide", Move.Ward)
            };
            var home1 = caster.transform.position;
            var stand = home1 + 7f * caster.transform.forward;
            var agent = boss.GetComponent<UnityEngine.AI.NavMeshAgent>();
            foreach (var (name, move) in shows)
            {
                TierBossMechanics.Reset();
                fights.Clear();
                if (UnityEngine.AI.NavMesh.SamplePosition(stand, out var ground, 6f, -1)) { if (agent != null && agent.isOnNavMesh) agent.Warp(ground.position); else boss.transform.position = ground.position; }
                boss.MyNPC.CurrentAggroTarget = caster;
                boss.MyStats.CurrentHP = boss.MyStats.CurrentMaxHP;
                use.Invoke(null, new object[] { boss, DungeonClear.BossName(boss.MyNPC), new TierBossMechanics.Ability(name, move), false });
                // Keep its own moves away.
                foreach (var fight in fights.Values) foreach (string next in new[] { "NextFirst", "NextSecond", "NextFinal" }) AccessTools.Field(fight.GetType(), next).SetValue(fight, Time.time + 60f);
                float warning = move == Move.Pool ? 1.5f : move == Move.Mark ? 5f : move == Move.Soak ? 4f : move == Move.Ward ? 8f : move >= Move.Rally ? 5f : move == Move.Slam || move == Move.Scatter ? 3f : 3.5f;
                float began = Time.time;
                while (Time.time < began + (move >= Move.Rally ? 1.6f : warning * .72f)) yield return null;
                ScreenCapture.CaptureScreenshot(Path.Combine(home, $"ascendant-boss-{name.Replace(' ', '-')}-1.png"));
                while (Time.time < began + warning + .28f) yield return null;
                ScreenCapture.CaptureScreenshot(Path.Combine(home, $"ascendant-boss-{name.Replace(' ', '-')}-2.png"));
                yield return new WaitForSeconds(.5f);
            }
            Check(caster.Alive && boss.Alive, "both are still standing");
            // A channel that is broken.
            use.Invoke(null, new object[] { boss, DungeonClear.BossName(boss.MyNPC), new TierBossMechanics.Ability("Iron Hide", Move.Ward), false });
            yield return new WaitForSeconds(1f);
            boss.MyStats.CurrentHP = boss.MyStats.CurrentMaxHP / 2;
            yield return new WaitForSeconds(.5f);
            Check(GameObject.Find("Boss channel") == null, "a broken channel's effects end at once");
        }
    }
}
