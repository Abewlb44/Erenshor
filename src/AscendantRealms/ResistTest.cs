using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace AscendantRealms
{
    // resist=1 in the live test: how much of the player's magic the enemies of a zone stop, before and after the game works out
    // their stats again (which any buff or debuff makes it do).
    internal static class ResistTest
    {
        internal static IEnumerable<object> Steps(Stats player, Action<string> log, Action<bool, string> Check)
        {
            Champions.Paused = ZoneEvents.Paused = true;
            yield return new WaitForSecondsRealtime(1f);
            var foes = UnityEngine.Object.FindObjectsOfType<NPC>().Where(npc => DungeonClear.Combatant(npc) && npc.GetComponent<Character>() is Character foe && foe.Alive && foe.MyStats != null)
                .Select(npc => npc.GetComponent<Character>()).GroupBy(foe => foe.MyNPC.NPCName).Select(group => group.First()).Take(25).ToArray();
            int Land(Character foe) => Enumerable.Range(0, 40).Count(_ => foe != null && foe.Alive && foe.MagicDamageMe(1, true, GameData.DamageType.Magic, player.Myself, 0f, 0) > 0);
            int worst = 40;
            foreach (var foe in foes)
            {
                int before = foe.MyStats.GetCurrentMR(), landed = Land(foe);
                foe.MyStats.CalcStats();
                int now = foe.MyStats.GetCurrentMR(), after = Land(foe);
                worst = Math.Min(worst, after);
                log($"  {foe.MyNPC.NPCName} {foe.MyStats.Level}{(DungeonClear.Boss(foe.MyNPC, foe.gameObject.scene.name) ? " (boss)" : "")}: magic {before} -> {now}, landed {landed} -> {after} of 40, others {foe.MyStats.GetCurrentER()}/{foe.MyStats.GetCurrentPR()}/{foe.MyStats.GetCurrentVR()}");
            }
            Check(foes.Length > 0 && worst > 0, $"no enemy is immune to magic (worst {worst} of 40)");
        }
    }
}
