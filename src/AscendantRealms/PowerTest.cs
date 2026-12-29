using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using UnityEngine.AI;

namespace AscendantRealms
{
    internal static partial class DungeonLoot
    {
        // The ordinary item of the game behind a piece of this mod.
        internal static Item VanillaOf(Item item)
        {
            if (item?.Id == null) return item;
            string id = EquipmentEnchantments.OriginalId(item), source = null;
            if (!DecodeLevel(id, out _, out _, out source) && !DecodeSecret(id, out _, out _, out source) && !DecodeArea(id, out _, out _, out _, out source)) source = id;
            return GameData.ItemDB.ItemDB.FirstOrDefault(entry => entry != null && entry.Id == source);
        }
    }

    // power=1 in the live test: how long enemies of the character's own level last and how much they hurt, in the gear of the
    // save and in the ordinary items it was made from, with basic attacks alone and with the whole hotbar.
    internal static class PowerTest
    {
        private static bool measuring;
        private static long hurt;
        private static void Hurt(Stats __instance, ref int __0)
        {
            if (!measuring || __instance != GameData.PlayerStats || __0 <= 0) return;
            hurt += __0;
            __0 = 0;
        }

        // pace=1 in the live test: how long the ordinary enemies and the bosses of this place last against the whole hotbar.
        internal static IEnumerable<object> Pace(string scene, Stats player, Harmony harmony, Action<string> log, Action<bool, string> Check)
        {
            Champions.Paused = ZoneEvents.Paused = true;
            var me = player.Myself;
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Stats), nameof(Stats.ReduceHP)), prefix: new HarmonyMethod(typeof(PowerTest), nameof(Hurt)) { priority = Priority.First });
            me.Invulnerable = false;
            var all = UnityEngine.Object.FindObjectsOfType<NPC>().Where(npc => npc.gameObject.scene.name == scene && DungeonClear.Combatant(npc) && npc.GetComponent<Character>() is Character one
                && one.Alive && !one.Invulnerable && one.MyStats != null && one.MyStats.CurrentMaxHP > 0).ToArray();
            var bosses = all.Where(npc => DungeonClear.Boss(npc, scene)).GroupBy(npc => npc.NPCName).Select(group => group.First()).ToArray();
            var common = all.Where(npc => !DungeonClear.Boss(npc, scene)).ToArray();
            int Health(NPC npc) => npc.GetComponent<Stats>().CurrentMaxHP;
            log($"  level {player.Level}: health {player.CurrentMaxHP:N0}, strength {player.GetCurrentStr()}; {common.Length} ordinary enemies of level {string.Join("/", common.Select(npc => npc.GetComponent<Stats>().Level).Distinct().OrderBy(level => level))}, "
                + $"{string.Join("/", common.Select(Health).Distinct().OrderBy(health => health).Select(health => health.ToString("N0")))} health; bosses {string.Join(", ", bosses.Select(npc => $"{npc.NPCName} {npc.GetComponent<Stats>().Level} ({Health(npc):N0})"))}");
            foreach (var one in all) one.enabled = false;
            var results = new List<(bool Boss, float Kill)>();
            foreach (var npc in common.GroupBy(npc => npc.NPCName).Select(group => group.First()).OrderBy(Health).Where((_, i) => i % 2 == 0).Take(4).Concat(bosses.Take(3)))
            {
                bool boss = bosses.Contains(npc);
                var foe = npc.GetComponent<Character>();
                npc.enabled = true;
                yield return null;
                int full = foe.MyStats.CurrentMaxHP;
                long dealt = 0;
                npc.GetComponent<NavMeshAgent>()?.Warp(me.transform.position + me.transform.forward * 2f);
                yield return null;
                npc.ForceAggroOn(me);
                foe.MyStats.CurrentHP = full;
                hurt = 0; measuring = true;
                float began = Time.time, press = 0f, lasts = boss ? 24f : 14f;
                int key = 0;
                while (foe != null && foe.Alive && Time.time - began < lasts)
                {
                    dealt += Math.Max(0, full - foe.MyStats.CurrentHP);
                    foe.MyStats.CurrentHP = full;
                    var toward = Vector3.ProjectOnPlane(foe.transform.position - me.transform.position, Vector3.up);
                    if (toward.sqrMagnitude > .01f) me.transform.rotation = Quaternion.LookRotation(toward);
                    GameData.PlayerControl.CurrentTarget = foe;
                    if (!GameData.Autoattacking) GameData.PlayerCombat.ForceAttackOn();
                    if (toward.magnitude > 2.6f) npc.GetComponent<NavMeshAgent>()?.Warp(me.transform.position + me.transform.forward * 1.6f);
                    player.CurrentMana = Math.Max(player.CurrentMana, player.GetCurrentMaxMana() / 2);
                    if (Time.time >= press)
                    {
                        press = Time.time + .15f;
                        var keys = GameData.GM.HKManager.AllHotkeys.Where(one => one != null && (one.AssignedSpell != null || one.AssignedSkill != null)).ToArray();
                        if (keys.Length > 0) keys[key++ % keys.Length].DoHotkeyTask();
                    }
                    yield return null;
                }
                float took = Time.time - began;
                bool killed = foe == null || !foe.Alive;
                if (killed) dealt += full;
                measuring = false;
                GameData.PlayerCombat.ForceAttackOff();
                float kill = took * full / Math.Max(1L, dealt);
                results.Add((boss, kill));
                log($"    {(boss ? "boss" : "ordinary")} {npc?.NPCName} level {foe?.MyStats.Level}, {full:N0} health: {kill:0.0} s at {dealt / took:N0} damage a second, takes {hurt / took:N0} a second ({hurt / took * kill / player.CurrentMaxHP:P0} of your health for the kill){(killed ? ", died in one blow" : "")}");
                if (npc != null) { npc.enabled = false; npc.GetComponent<NavMeshAgent>()?.Warp(me.transform.position + me.transform.right * 40f); }
                yield return new WaitForSecondsRealtime(.4f);
            }
            foreach (var one in all) if (one != null) one.enabled = true;
            float Mean(bool boss) => results.Where(one => one.Boss == boss).Select(one => one.Kill).DefaultIfEmpty(0f).Average();
            log($"  on average: ordinary {Mean(false):0.0} s, boss {Mean(true):0.0} s");
            Check(results.Any(one => !one.Boss) && results.All(one => one.Kill < 1500f), $"{results.Count} enemies were measured");
        }

        internal static IEnumerable<object> Steps(string scene, Stats player, Harmony harmony, Action<string> log, Action<bool, string> Check)
        {
            Champions.Paused = ZoneEvents.Paused = true;
            BossBoons.HoldForTest();
            var me = player.Myself;
            var bags = GameData.PlayerInv;
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Stats), nameof(Stats.ReduceHP)), prefix: new HarmonyMethod(typeof(PowerTest), nameof(Hurt)) { priority = Priority.First });
            me.Invulnerable = false;
            var worn = bags.EquipmentSlots.Where(slot => slot != null && slot.MyItem != null && slot.MyItem != bags.Empty).ToArray();
            var own = worn.Select(slot => (Slot: slot, slot.MyItem, slot.Quantity)).ToArray();
            var plain = own.Select(one => (one.Slot, MyItem: DungeonLoot.VanillaOf(one.MyItem) ?? bags.Empty, Quantity: 1)).ToArray();
            for (int i = 0; i < own.Length; i++) log($"  {own[i].MyItem.ItemName} (x{own[i].Quantity}) from {plain[i].MyItem.ItemName}, level {plain[i].MyItem.ItemLevel}");
            IEnumerable<NPC> Foes() => UnityEngine.Object.FindObjectsOfType<NPC>().Where(npc => DungeonClear.Combatant(npc) && !DungeonClear.Boss(npc, scene) && npc.GetComponent<Character>() is Character one && one.Alive && one.MyStats != null && one.MyStats.CurrentMaxHP > 0
                && Math.Abs(one.MyStats.Level - player.Level) <= 3).OrderBy(npc => Math.Abs(npc.GetComponent<Stats>().Level - player.Level));
            Check(Foes().Any(), $"there are enemies of about level {player.Level} here: {string.Join(", ", Foes().Take(8).Select(npc => $"{npc.NPCName} {npc.GetComponent<Stats>().Level} ({npc.GetComponent<Stats>().CurrentMaxHP:N0} health)"))}");
            var results = new Dictionary<string, (float Kill, float Loss)>();
            // The same few enemies every time, each alone with the character and never dying: what counts is the damage both deal.
            var chosen = Foes().GroupBy(npc => npc.NPCName).Select(group => group.First()).Concat(Foes()).Distinct().Take(3).ToArray();
            log($"  against {string.Join(", ", chosen.Select(npc => $"{npc.NPCName} (level {npc.GetComponent<Stats>().Level}, {npc.GetComponent<Stats>().CurrentMaxHP:N0} health)"))}");
            var away = UnityEngine.Object.FindObjectsOfType<NPC>().Where(npc => DungeonClear.Combatant(npc)).Where(one => one.enabled).ToArray();
            // Only their minds are switched off: an enemy that was inactive never fights again.
            foreach (var one in away) one.enabled = false;
            foreach (var (name, gear) in new[] { ("your gear", own), ("the same items as vanilla made them", plain) })
            {
                foreach (var one in gear) { one.Slot.MyItem = one.MyItem; one.Slot.Quantity = one.Quantity; }
                EquipmentEnchantments.Invalidate(); bags.UpdatePlayerInventory(); player.CalcStats(); player.CalcStats();
                yield return new WaitForSecondsRealtime(1f);
                player.CurrentHP = player.CurrentMaxHP;
                log($"  {name}: health {player.CurrentMaxHP:N0}, mana {player.GetCurrentMaxMana():N0}, armor {player.GetCurrentAC()}, strength {player.GetCurrentStr()}, weapon {bags.EquipmentSlots.Where(slot => slot?.MyItem != null).Max(slot => slot.MyItem.WeaponDmg)}");
                foreach (bool all in new[] { false, true })
                {
                    var kills = new List<float>(); var losses = new List<float>(); var notes = new List<string>();
                    foreach (var npc in chosen)
                    {
                        if (npc == null) continue;
                        var foe = npc.GetComponent<Character>();
                        npc.enabled = true;
                        yield return null;
                        long dealt = 0;
                        int full = foe.MyStats.CurrentMaxHP;
                        npc.GetComponent<NavMeshAgent>()?.Warp(me.transform.position + me.transform.forward * 2f);
                        yield return null;
                        npc.ForceAggroOn(me);
                        GameData.PlayerControl.CurrentTarget = foe;
                        foe.MyStats.CurrentHP = foe.MyStats.CurrentMaxHP;
                        hurt = 0; measuring = true;
                        GameData.PlayerCombat.ForceAttackOn();
                        float began = Time.time, press = 0f;
                        int key = 0;
                        while (foe != null && foe.Alive && Time.time - began < 14f)
                        {
                            dealt += Math.Max(0, full - foe.MyStats.CurrentHP);
                            foe.MyStats.CurrentHP = full;
                            var toward = Vector3.ProjectOnPlane(foe.transform.position - me.transform.position, Vector3.up);
                            if (toward.sqrMagnitude > .01f) me.transform.rotation = Quaternion.LookRotation(toward);
                            GameData.PlayerControl.CurrentTarget = foe;
                            if (!GameData.Autoattacking) GameData.PlayerCombat.ForceAttackOn();
                            var beside = me.transform.position + me.transform.forward * 1.6f;
                            if (toward.magnitude > 2.2f) npc.GetComponent<NavMeshAgent>()?.Warp(beside);
                            player.CurrentMana = Math.Max(player.CurrentMana, player.GetCurrentMaxMana() / 2);
                            if (all && Time.time >= press)
                            {
                                press = Time.time + .15f;
                                var keys = GameData.GM.HKManager.AllHotkeys.Where(one => one != null && (one.AssignedSpell != null || one.AssignedSkill != null)).ToArray();
                                if (keys.Length > 0) keys[key++ % keys.Length].DoHotkeyTask();
                            }
                            yield return null;
                        }
                        float took = Time.time - began;
                        if (foe == null || !foe.Alive) dealt += full;
                        measuring = false;
                        GameData.PlayerCombat.ForceAttackOff();
                        float kill = took * full / Math.Max(1L, dealt);
                        kills.Add(kill); losses.Add(hurt / took * kill / player.CurrentMaxHP);
                        notes.Add($"{kill:0.0} s");
                        if (npc != null) { npc.enabled = false; npc.GetComponent<NavMeshAgent>()?.Warp(me.transform.position + me.transform.right * 40f); }
                        yield return new WaitForSecondsRealtime(.4f);
                    }
                    if (kills.Count == 0) continue;
                    results[name + all] = (kills.Average(), losses.Average());
                    log($"    {(all ? "whole hotbar" : "basic attacks")}: a kill takes {kills.Average():0.0} s ({string.Join(", ", notes)}) and costs {losses.Average():P0} of your health");
                }
            }
            foreach (var one in away) if (one != null) one.enabled = true;
            foreach (var one in own) { one.Slot.MyItem = one.MyItem; one.Slot.Quantity = one.Quantity; }
            Check(results.Count == 4 && results.Values.All(one => one.Kill < 1500f && one.Loss > 0f), $"all four ways of fighting were measured ({results.Count}), and both sides were hurt in each");
        }
    }
}
