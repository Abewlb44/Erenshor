using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.AI;

namespace AscendantRealms
{
    // openworld=danger in the live test, in a dungeon.
    internal static class DangerTest
    {
        private static WaitForSecondsRealtime Wait(float seconds) => new WaitForSecondsRealtime(seconds);
        private static float Now => Time.realtimeSinceStartup;
        private static void Mend(Stats player) { player.CurrentHP = player.CurrentMaxHP; player.CurrentMana = player.GetCurrentMaxMana(); }
        private static void Calm() { foreach (var npc in UnityEngine.Object.FindObjectsOfType<NPC>()) if (!npc.SimPlayer) { npc.AggroTable?.Clear(); npc.CurrentAggroTarget = null; } }

        private static bool Stand(Character caster, Vector3 near, Vector3 look)
        {
            if (!NavMesh.SamplePosition(near, out var spot, 8f, NavMesh.AllAreas)) return false;
            caster.transform.position = spot.position + .2f * Vector3.up;
            caster.transform.LookAt(new Vector3(look.x, caster.transform.position.y, look.z));
            Physics.SyncTransforms();
            return true;
        }

        internal static IEnumerable<object> Steps(string scene, int tier, Stats player, string home, Action<string> log, Action<bool, string> Check)
        {
            var me = player.Myself;
            yield return Wait(4f);
            var all = UnityEngine.Object.FindObjectsOfType<NPC>().Where(npc => DungeonClear.Combatant(npc) && npc.GetComponent<Character>()?.Alive == true).ToArray();
            var casters = all.Where(npc => DangerSpells.Caster(npc, scene)).Select(npc => npc.GetComponent<Character>()).ToArray();
            log($"{TierLayout.Report}; {casters.Length} casters of {all.Length}: " + string.Join(", ", casters.GroupBy(one => DungeonClear.BossName(one.MyNPC)).Select(group => $"{group.Key} x{group.Count()} level {group.First().MyStats.Level}")));
            Check(casters.Length > 0, $"casters in this dungeon ({casters.Length})");

            // What a squad deals together, next to one of them alone.
            DangerSpells.Paused = true;
            // On a Heroic Tier any blow is too much for this character: there only the spells are tested.
            DangerSpells.SoftForTest = tier > 0;
            if (tier < 1) foreach (var squad in TierLayout.Squads.Where(squad => !squad.Patrol).OrderByDescending(squad => squad.Slots.Count).Take(3))
            {
                var members = squad.Slots.Select(slot => slot.Spawn?.SpawnedNPC?.GetComponent<Character>()).Where(one => one != null && one.Alive).ToArray();
                if (members.Length < 2) continue;
                float alone = 0f;
                for (int turn = 0; turn <= members.Length; turn++)
                {
                    int many = turn < members.Length ? 1 : members.Length;
                    var fighters = turn < members.Length ? new[] { members[turn] } : members;
                    TierSquads.HoldForTest = many == 1;
                    Mend(player);
                    if (!Stand(me, fighters[0].transform.position + 2f * Vector3.back, fighters[0].transform.position)) continue;
                    yield return Wait(.3f);
                    foreach (var one in fighters) one.MyNPC.ForceAggroOn(me);
                    float lost = 0f; int before = player.CurrentHP;
                    for (float until = Now + 8f; Now < until;)
                    {
                        // Whoever else comes is not counted.
                        foreach (var npc in all) if (npc != null && npc.CurrentAggroTarget != null && !fighters.Any(one => one != null && one.MyNPC == npc)) { npc.AggroTable?.Clear(); npc.CurrentAggroTarget = null; }
                        yield return null;
                        lost += Math.Max(0, before - player.CurrentHP);
                        if (player.CurrentHP < player.CurrentMaxHP / 2) Mend(player);
                        before = player.CurrentHP;
                    }
                    float each = lost * 100f / 8f / player.CurrentMaxHP;
                    if (many == 1) alone += each / members.Length;
                    log($"  {(many == 1 ? DungeonClear.BossName(fighters[0].MyNPC) + " " + TierSquads.RoleOf(fighters[0]) : "all " + many)}, level {fighters[0].MyStats.Level}: {each:0.0}% of health a second{(many > 1 ? $", one alone {alone:0.0}%" : "")}, alive {me.Alive}, hexer {TierSquads.Hexes(fighters[0])}");
                    Calm();
                    yield return Wait(1f);
                }
                TierSquads.HoldForTest = false;
            }
            if (casters.Length == 0) yield break;

            Mend(player);
            var caster = casters.Where(one => one != null && one.Alive).OrderBy(one => Math.Abs(one.MyStats.Level - player.Level)).First();
            TierSquads.HoldForTest = true;
            DangerSpells.ForgetForTest();
            Stand(me, caster.transform.position + 6f * Vector3.back, caster.transform.position);
            yield return Wait(.3f);
            caster.MyNPC.ForceAggroOn(me);
            DangerSpells.Paused = false;
            float began = Now;
            string last = "";
            bool gone = false;
            while (!DangerSpells.Busy && Now - began < 25f)
            {
                if (caster == null || !caster.Alive)
                {
                    if (!gone) { gone = true; log($"  the caster {(caster == null ? "is gone" : "died")} after {Now - began:0.0} s; just before: {last}"); }
                    caster = casters.Where(one => one != null && one.Alive).OrderBy(one => Vector3.Distance(one.transform.position, me.transform.position)).FirstOrDefault();
                    if (caster == null) break;
                    Stand(me, caster.transform.position + 6f * Vector3.back, caster.transform.position);
                    began = Now;
                }
                last = $"{DungeonClear.BossName(caster.MyNPC)} health {caster.MyStats.CurrentHP} of {caster.MyStats.CurrentMaxHP}, {Vector3.Distance(caster.transform.position, me.transform.position):0} m, spawn {caster.MyNPC.GetInstanceID()}";
                Mend(player); caster.MyStats.CurrentHP = caster.MyStats.CurrentMaxHP; if (caster.MyNPC.CurrentAggroTarget == null) caster.MyNPC.ForceAggroOn(me); yield return null; }
            if (caster == null) { Check(false, "a caster that lives"); yield break; }
            Check(DangerSpells.Busy && Now - began > 4f, $"a caster begins one by itself after {Now - began:0.0} s ({DangerSpells.What})");
            DangerSpells.Paused = true;
            yield return Wait(.8f);
            me.transform.LookAt(new Vector3(caster.transform.position.x, me.transform.position.y, caster.transform.position.z));
            ScreenCapture.CaptureScreenshot(Path.Combine(home, "ascendant-danger.png"));
            yield return Wait(.3f);

            foreach (string how in new[] { "hit", "stun", "burst", "little", "kick", "weapon" })
            {
                DangerSpells.ForgetForTest();
                caster.MyStats.CurrentHP = caster.MyStats.CurrentMaxHP;
                Stand(me, caster.transform.position + 3f * Vector3.back, caster.transform.position);
                caster.MyNPC.ForceAggroOn(me);
                DangerSpells.Begin(caster, DangerSpells.Kind.Bolt, me);
                var stood = caster.transform.position;
                int low = player.CurrentMaxHP;
                if (how == "kick") DangerSpells.SkillUsed(GameData.SkillDatabase.SkillDatabase.First(one => one != null && one.SkillName == "Kick"), caster);
                if (how == "weapon") DangerSpells.Interrupt(caster);
                for (float end = Now + 5f; DangerSpells.Busy && Now < end;)
                {
                    caster.MyStats.CurrentHP = (int)(caster.MyStats.CurrentMaxHP * (how == "burst" ? .7f : how == "little" ? .85f : 1f));
                    if (how == "stun") caster.MyStats.Stunned = true;
                    if (caster.MyNPC.CurrentAggroTarget == null) caster.MyNPC.ForceAggroOn(me);
                    player.CurrentHP = player.CurrentMaxHP;
                    yield return null;
                    low = Math.Min(low, player.CurrentHP);
                }
                caster.MyStats.Stunned = false;
                float share = 100f * (player.CurrentMaxHP - low) / player.CurrentMaxHP;
                var wanted = how is "hit" or "little" ? DangerSpells.End.Done : DangerSpells.End.Stopped;
                Check(DangerSpells.Last == wanted, $"{how}: {DangerSpells.Last}, it cost {share:0}% of health, the caster moved {Vector3.Distance(stood, caster.transform.position):0.0} m");
                if (how == "hit") Check(share >= 5f && share <= DangerSpells.Pain(tier) + 12f && me.Alive, $"finished, it hurts but does not kill ({share:0}%, at most {DangerSpells.Pain(tier)}% its own)");
                yield return Wait(.4f);
            }
            yield return Wait(.6f);
            Check(!caster.MyStats.Rooted, "it walks again afterwards");

            // Out of sight: a place near the caster that it cannot see.
            var hidden = Vector3.zero;
            for (int i = 0; i < 160 && hidden == Vector3.zero; i++)
                if (NavMesh.SamplePosition(ZoneEvents.Around(caster.transform.position, i * 37f, 8f + i % 5 * 6f), out var spot, 3f, NavMesh.AllAreas))
                {
                    me.transform.position = spot.position + .2f * Vector3.up;
                    Physics.SyncTransforms();
                    if (!TierSquads.Sees(caster, me)) hidden = me.transform.position;
                }
            if (hidden == Vector3.zero) log("  nowhere to hide here");
            else
            {
                DangerSpells.ForgetForTest();
                DangerSpells.Begin(caster, DangerSpells.Kind.Bolt, me);
                for (float end = Now + 5f; DangerSpells.Busy && Now < end;) { Mend(player); me.transform.position = hidden; if (caster.MyNPC.CurrentAggroTarget == null) caster.MyNPC.ForceAggroOn(me); yield return null; }
                Check(DangerSpells.Last == DangerSpells.End.Hidden, $"it misses who hides ({DangerSpells.Last})");
            }

            // The other two, and when they are chosen.
            Calm();
            yield return Wait(.5f);
            var friends = all.Select(npc => npc != null ? npc.GetComponent<Character>() : null).Where(one => one != null && one.Alive && one != caster && one.MyFaction == caster.MyFaction && !DungeonClear.Boss(one.MyNPC, scene) && !Champions.IsChampion(one))
                .OrderBy(one => Vector3.Distance(one.transform.position, caster.transform.position)).Take(2).ToArray();
            Check(friends.Length == 2, "two friends of its people");
            if (friends.Length < 2) yield break;
            Stand(me, caster.transform.position + 5f * Vector3.back, caster.transform.position);
            foreach (var one in friends) one.GetComponent<NavMeshAgent>()?.Warp(caster.transform.position + 2f * Vector3.right);
            foreach (var one in friends.Append(caster)) { one.MyStats.CurrentHP = one.MyStats.CurrentMaxHP; one.MyNPC.ForceAggroOn(me); }
            yield return Wait(.3f);
            DangerSpells.ForgetForTest();
            void Tell(string when) => log($"  {when}: " + string.Join("; ", friends.Append(caster).Select(one => one == null ? "gone" : $"{DungeonClear.BossName(one.MyNPC)} {Vector3.Distance(one.transform.position, caster.transform.position):0.0} m, alive {one.Alive}, health {100f * one.MyStats.CurrentHP / one.MyStats.CurrentMaxHP:0}%, target {one.MyNPC.CurrentAggroTarget?.name ?? "nobody"}, listed {NPCTable.LiveNPCs.Contains(one.MyNPC)}, faction {one.MyFaction}, champion {Champions.IsChampion(one)}")));
            // The game lets go of a target for a moment now and then.
            void Fight() { foreach (var one in friends.Append(caster)) if (one.MyNPC.CurrentAggroTarget == null) one.MyNPC.ForceAggroOn(me); }
            Fight();
            Tell("before");
            var chosen = DangerSpells.Choose(caster, me);
            Check(chosen.Item1 == DangerSpells.Kind.Chant, $"with two friends it chants ({chosen.Item1})");
            friends[0].MyStats.CurrentHP = (int)(friends[0].MyStats.CurrentMaxHP * .3f);
            chosen = DangerSpells.Choose(caster, me);
            Check(chosen.Item1 == DangerSpells.Kind.Heal && chosen.Item2 == friends[0], $"a wounded friend is healed ({chosen.Item1})");
            foreach (var what in new[] { DangerSpells.Kind.Heal, DangerSpells.Kind.Chant })
            {
                friends[0].MyStats.CurrentHP = (int)(friends[0].MyStats.CurrentMaxHP * .3f);
                DangerSpells.Begin(caster, what, what == DangerSpells.Kind.Heal ? friends[0] : caster);
                for (float end = Now + 5f; DangerSpells.Busy && Now < end;) { Mend(player); Fight(); yield return null; Fight(); }
                Tell("after " + what);
                float health = friends[0].MyStats.CurrentHP / (float)friends[0].MyStats.CurrentMaxHP;
                if (what == DangerSpells.Kind.Heal) Check(DangerSpells.Last == DangerSpells.End.Done && health > .95f, $"the healing is complete ({health * 100f:0}%)");
                else
                {
                    int damage = 1000, basis = 1000;
                    DangerSpells.Before(me, friends[0], false, ref damage, ref basis);
                    Check(DangerSpells.Last == DangerSpells.End.Done && (tier > 0 ? DangerSpells.RousedForTest(friends[0]) : damage == 1250), $"the chant makes a friend hit harder ({damage} of 1000)");
                }
            }
            chosen = DangerSpells.Choose(caster, me);
            Check(chosen.Item1 == DangerSpells.Kind.Bolt, $"it neither heals nor chants twice in a row ({chosen.Item1})");
            DangerSpells.Begin(caster, DangerSpells.Kind.Bolt, me);
            for (int i = 0; i < 60 && caster.Alive; i++) { caster.MagicDamageMe(caster.MyStats.CurrentMaxHP * 10, true, i % 2 == 0 ? GameData.DamageType.Magic : GameData.DamageType.Poison, me, 0f, 0); yield return null; }
            yield return Wait(.3f);
            Check(!DangerSpells.Busy && !caster.Alive, "a dead caster casts no more");
            TierSquads.HoldForTest = false;
        }
    }
}
