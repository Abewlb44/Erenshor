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
