using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace AscendantRealms
{
    // openworld=patrols in the live test, in an outdoor zone; with worlds=1 on a Heroic Tier.
    internal static class PatrolTest
    {
        private static Character[] Members(TierLayout.Squad squad) => squad.Slots.Select(slot => slot.Spawn != null && slot.Spawn.SpawnedNPC != null ? slot.Spawn.SpawnedNPC.GetComponent<Character>() : null).ToArray();
        private static bool Fine(Character one) => one != null && one.Alive;
        private static float Now => Time.realtimeSinceStartup;

        internal static IEnumerable<object> Steps(string scene, int tier, Stats player, string home, Action<string> log, Action<bool, string> Check)
        {
            var me = player.Myself;
            me.Invulnerable = true;
            for (float until = Now + 20f; Now < until && !(Patrols.All.Any() && Patrols.All.All(squad => Members(squad).All(Fine) && Champions.IsChampion(Members(squad)[0])));) yield return new WaitForSecondsRealtime(.5f);
            var patrols = Patrols.All.ToArray();
            log("  " + TierLayout.Report);
            Check(patrols.Length >= Patrols.Fewest && patrols.Length <= Patrols.Most, $"{patrols.Length} patrols");
            if (patrols.Length == 0) yield break;
            foreach (var squad in patrols)
                log($"  {squad.Name}: {string.Join(", ", Members(squad).Select((one, i) => one == null ? "nobody" : $"{DungeonClear.BossName(one.MyNPC)} {one.MyStats.Level} {squad.Slots[i].Role} {one.MyStats.CurrentMaxHP}"))}; stops {string.Join(", ", squad.Round.Select((at, i) => $"{Vector3.Distance(at, squad.Round[(i + 1) % squad.Round.Count]):0} m"))}");
            Check(patrols.All(squad => squad.Slots.Count >= 3 && squad.Slots.Count <= 5 && Members(squad).All(Fine)), "three to five each, all there");
            Check(patrols.All(squad => Champions.IsChampion(Members(squad)[0]) && Patrols.NameOf(Members(squad)[0]) == squad.Name && squad.Slots[0].Role == TierSquads.Role.None), "each has a leader with a name, a champion");
            Check(patrols.Select(squad => squad.Name.Split(' ')[0]).Distinct().Count() == patrols.Length, "no two leaders share a name");
            Check(patrols.All(squad => Members(squad).Max(one => one.MyStats.Level) - Members(squad).Min(one => one.MyStats.Level) <= 5), "each is of one people");
            Check(patrols.All(squad => squad.Round.Count >= 2), "each has somewhere to go");
            var people = UnityEngine.Object.FindObjectsOfType<NPC>().Where(npc => npc.gameObject.scene.name == scene && !npc.SimPlayer && !npc.MiningNode && !npc.TreasureChest && !DungeonClear.Combatant(npc)).Select(npc => npc.transform.position).ToArray();
            log($"  nearest villager to a stop: {(people.Length == 0 ? 999f : patrols.SelectMany(squad => squad.Round).Min(at => people.Min(person => Vector3.Distance(at, person)))):0} m");
            int enemies = UnityEngine.Object.FindObjectsOfType<NPC>().Count(npc => npc.gameObject.scene.name == scene && DungeonClear.Combatant(npc)), walking = patrols.Sum(squad => squad.Slots.Count);
            log($"  {enemies} enemies here, {walking} of them in patrols");
            var survey = DungeonClear.Survey(UnityEngine.SceneManagement.SceneManager.GetActiveScene());
            log($"  the journal counts {survey.Enemies}, the clear asks for {DungeonClear.ShownTotalForTest}");

            // The walk, three times as fast.
            Time.timeScale = 3f;
            var last = patrols.Select(squad => Members(squad)[0].transform.position).ToArray();
            var walked = new float[patrols.Length];
            var apart = patrols.Select(_ => new List<float>()).ToArray();
            var tail = patrols.Select(_ => new List<float>()).ToArray();
            var fights = new int[patrols.Length];
            for (float until = Now + 40f, from = Now; Now < until;)
            {
                yield return new WaitForSecondsRealtime(.5f);
                for (int i = 0; i < patrols.Length; i++)
                {
                    var members = Members(patrols[i]);
                    if (!Fine(members[0])) continue;
                    walked[i] += Vector3.Distance(members[0].transform.position, last[i]);
                    last[i] = members[0].transform.position;
                    if (members.Any(one => Fine(one) && one.MyNPC.CurrentAggroTarget != null)) fights[i]++;
                    if (Now - from < 12f) continue;
                    bool trails = members.Length >= 4;
                    foreach (var one in members.Skip(1).Take(members.Length - (trails ? 2 : 1))) if (Fine(one)) apart[i].Add(Vector3.Distance(one.transform.position, members[0].transform.position));
                    if (trails && Fine(members[members.Length - 1])) tail[i].Add(Vector3.Distance(members[members.Length - 1].transform.position, members[0].transform.position));
                }
            }
            Time.timeScale = 1f;
            foreach (var squad in patrols)
                foreach (var one in Members(squad).Where(Fine))
                {
                    var agent = one.GetComponent<UnityEngine.AI.NavMeshAgent>();
                    log($"    {squad.Name}, {DungeonClear.BossName(one.MyNPC)}: {Vector3.Distance(one.transform.position, Members(squad)[0].transform.position):0.0} m, runs {one.MyStats.actualRunSpeed:0.0}, pace {agent.speed:0.0}, moves {agent.velocity.magnitude:0.0}, stopped {agent.isStopped}, mana {one.MyStats.CurrentMana}, rest {ZoneEvents.Rest(one.MyNPC):0}");
                }
            float Usual(List<float> values) => values.Count == 0 ? 0f : values.OrderBy(value => value).ElementAt(values.Count / 2);
            for (int i = 0; i < patrols.Length; i++) log($"  {patrols[i].Name} walked {walked[i]:0} m in two minutes; the others {Usual(apart[i]):0.0} m from it, the last {Usual(tail[i]):0.0} m; fighting {fights[i]} of 80 looks; alive {Members(patrols[i]).Count(Fine)}");
            Check(walked.Count(far => far > 40f) >= patrols.Length - 1, "they walk");
            Check(apart.Where(list => list.Count > 0).Count(list => Usual(list) < 9f) >= patrols.Length - 1, "side by side");
            Check(!tail.Any(list => list.Count > 0) || tail.Any(list => Usual(list) > 11f && Usual(list) < 32f), "the last one trails behind");

            // Met on the way.
            var met = patrols.Where(squad => Members(squad).All(Fine)).OrderByDescending(squad => squad.Slots.Count).FirstOrDefault();
            Check(met != null, "one that is whole");
            if (met == null) yield break;
            var group = Members(met);
            Stand(me, group[0].transform.position + group[0].transform.forward * 14f, group[0].transform.position);
            yield return new WaitForSecondsRealtime(1.2f);
            Look(me, group[0].transform.position);
            ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(home, "ascendant-patrol.png"));
            yield return new WaitForSecondsRealtime(.6f);
            log($"  name plate: {group[0].MyNPC.NamePlateTxt?.text.Replace("\n", " / ")}");
            Check(group[0].MyNPC.NamePlateTxt != null && group[0].MyNPC.NamePlateTxt.text.Contains(met.Name), "its name is on its plate");
            me.Invulnerable = false;
            if (group.Length >= 4 && Vector3.Distance(group[group.Length - 1].transform.position, group[0].transform.position) > 17f)
            {
                var alone = group[group.Length - 1];
                Stand(me, alone.transform.position + (alone.transform.position - group[0].transform.position).normalized * 8f, alone.transform.position);
                for (float until = Now + 3f; Now < until;) { player.CurrentHP = player.CurrentMaxHP; if (alone.MyNPC.CurrentAggroTarget == null) alone.MyNPC.ForceAggroOn(me); yield return null; }
                int more = group.Count(one => one != alone && Fine(one) && one.MyNPC.CurrentAggroTarget != null);
                Check(alone.MyNPC.CurrentAggroTarget != null && more == 0, $"the last one can be fought alone ({more} others came)");
            }
            float gap = Vector3.Distance(group[group.Length - 1].transform.position, group[0].transform.position);
            group[0].MyNPC.ForceAggroOn(me);
            // Creatures far below the character may lose interest: a real blow keeps them at it.
            for (float until = Now + 3f; Now < until;) { player.CurrentHP = player.CurrentMaxHP; if (group[0].MyNPC.CurrentAggroTarget == null) group[0].MyNPC.ForceAggroOn(me); yield return null; }
            int come = group.Count(one => Fine(one) && one.MyNPC.CurrentAggroTarget != null);
            log($"  {come} of {group.Length} fight; the last one was {gap:0} m behind");
            Check(come >= Math.Min(3, group.Length - 1), "they fight together");
            ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(home, "ascendant-patrol-fight.png"));
            yield return new WaitForSecondsRealtime(.5f);
            var loot = group[0].GetComponent<LootTable>();
            for (int i = 0; i < 120 && Fine(group[0]); i++) { player.CurrentHP = player.CurrentMaxHP; group[0].MagicDamageMe(group[0].MyStats.CurrentMaxHP * 10, true, GameData.DamageType.Magic, me, 0f, 0); group[0].DamageMe(group[0].MyStats.CurrentMaxHP * 10, true, GameData.DamageType.Physical, me, false, false, 0); yield return null; }
            Check(!group[0].Alive, "the leader falls");
            log($"  it carried {loot?.MyGold} gold and {(loot?.ActualDrops == null ? "nothing" : string.Join(", ", loot.ActualDrops.Where(item => item != null).Select(item => item.ItemName)))}");
            Check(loot != null && loot.MyGold > 0, "with a leader's gold");
            me.Invulnerable = true;

            // Speed: with the patrols and with them put to sleep, last, because they do not wake up from it.
            QualitySettings.vSyncCount = 0; Application.targetFrameRate = -1;
            foreach (var step in Frames(value => with = value)) yield return step;
            foreach (var one in patrols.SelectMany(Members).Where(Fine).ToArray()) one.gameObject.SetActive(false);
            foreach (var step in Frames(value => without = value)) yield return step;
            log($"  a frame takes {with:0.00} ms with them, {without:0.00} ms without");
            Check(with < without * 1.2f + .5f, "they cost next to nothing");
        }

        private static float with, without;
        private static IEnumerable<object> Frames(Action<float> tell)
        {
            yield return new WaitForSecondsRealtime(1f);
            int frames = Time.frameCount;
            float from = Now;
            yield return new WaitForSecondsRealtime(4f);
            tell((Now - from) * 1000f / Math.Max(1, Time.frameCount - frames));
        }

        private static void Look(Character me, Vector3 at) => me.transform.LookAt(new Vector3(at.x, me.transform.position.y, at.z));
        private static void Stand(Character me, Vector3 near, Vector3 toward)
        {
            if (TierLayout.Ground(near, out var spot, 8f)) me.transform.position = spot + .2f * Vector3.up;
            Physics.SyncTransforms();
            Look(me, toward);
        }
    }
}
