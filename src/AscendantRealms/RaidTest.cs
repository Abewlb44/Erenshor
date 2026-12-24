using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;

namespace AscendantRealms
{
    // raids=1 in the live test, in one of the four raids: who can be a champion, the vows from first kill to payment.
    internal static class RaidTest
    {
        internal static IEnumerable<object> Steps(string scene, int tier, Stats player, string home, Action<string> log, Action<bool, string> Check)
        {
            Champions.Paused = ZoneEvents.Paused = true;
            var caster = player.Myself;
            var active = SceneManager.GetActiveScene();
            string lastBoss = RaidVows.LastBoss(scene);
            Check(lastBoss != null && DungeonClear.RaidBossNames(scene).Contains(lastBoss), $"the last boss is {lastBoss}");
            yield return new WaitForSecondsRealtime(4f);
            Character[] Alive() => UnityEngine.Object.FindObjectsOfType<NPC>().Where(npc => npc.gameObject.scene == active && DungeonClear.Combatant(npc))
                .Select(npc => npc.GetComponent<Character>()).Where(foe => foe != null && foe.Alive && foe.MyStats != null && foe.MyNPC != null && foe.MyStats.CurrentHP > 0).ToArray();

            foreach (var one in Resources.FindObjectsOfTypeAll<NPC>().Where(npc => DungeonClear.BossName(npc) == lastBoss))
            {
                var it = one.GetComponent<Character>();
                log($"  {lastBoss}: {(one.gameObject.scene.IsValid() ? "in the scene" : "prefab")}, active {one.gameObject.activeInHierarchy}, invulnerable {it?.Invulnerable}, faction {it?.MyFaction}, never fights {one.NeverAggro}, base health {one.GetComponent<Stats>()?.BaseHP}, object {one.name}, "
                    + string.Join(" ", one.GetComponents<MonoBehaviour>().Select(part => part?.GetType().Name)));
            }
            var able = new List<Character>();
            foreach (var group in Alive().GroupBy(foe => DungeonClear.BossName(foe.MyNPC)).OrderBy(group => group.Key))
            {
                able.AddRange(group.Where(foe => Champions.Refusal(foe.MyNPC, foe, scene) == null));
                log($"  {group.Count()}x {group.Key}, level {group.Min(foe => foe.MyStats.Level)}, {group.Max(foe => foe.MyStats.CurrentMaxHP)} health, scripted {group.Count(foe => RaidVows.Scripted(foe.MyNPC))}: "
                    + string.Join(", ", group.GroupBy(foe => Champions.Refusal(foe.MyNPC, foe, scene) ?? "champion").Select(entry => $"{entry.Count()} {entry.Key}")));
            }
            var survey = DungeonClear.Survey(active);
            log($"  survey: {survey.Enemies} enemies, {survey.Common} common; recruits {ZoneEvents.Recruits(scene, player).Count}");
            Check(able.Count >= RaidVows.ChampionsNeeded, $"enough enemies can be champions ({able.Count})");
            Check(!able.Any(foe => DungeonClear.Boss(foe.MyNPC, scene)), "no boss is one of them");

            float until = Time.realtimeSinceStartup + 15f;
            while (Time.realtimeSinceStartup < until && RaidVows.Progress(RaidVows.Vow.Legion).Needed == 0) yield return null;
            foreach (var vow in RaidVows.All) log($"  Vow of {vow}: {RaidVows.Task(vow, RaidVows.Progress(vow).Needed)}; {RaidVows.Price(vow)}");
            Check(RaidVows.Here && RaidVows.All.All(vow => !RaidVows.Met(vow) && !RaidVows.Swear(vow)), "no vow can be sworn before its goal is met");
            int foesNeeded = RaidVows.Progress(RaidVows.Vow.Legion).Needed;
            Check(foesNeeded >= 5 && foesNeeded <= survey.Common, $"the enemy goal can be met ({foesNeeded} of {survey.Common})");

            Champions.Paused = false;
            until = Time.realtimeSinceStartup + 12f;
            int Crowned() => Alive().Count(foe => Champions.IsChampion(foe));
            while (Time.realtimeSinceStartup < until && Crowned() < RaidVows.ChampionsNeeded) yield return new WaitForSecondsRealtime(.5f);
            Check(Crowned() >= RaidVows.ChampionsNeeded, $"champions walk the raid ({Crowned()})");
            Champions.Paused = true;
            yield return Shot("vows-open");
            var plugin = UnityEngine.Object.FindObjectOfType<AscendantRealmsPlugin>();
            plugin.ShowFinderForTest(TravelZones.Find(scene));
            yield return new WaitForSecondsRealtime(.6f);
            yield return Shot("page");
            plugin.ShowFinderForTest(null);

            // The secret boss can come between two fights and fall with the rest.
            bool secretFell = false;
            IEnumerable<object> Slay(Character foe)
            {
                secretFell |= Champions.IsSecret(foe);
                bool shielded = foe.Invulnerable;
                foe.Invulnerable = false;
                for (int i = 0; i < 140 && foe != null && foe.Alive; i++)
                {
                    if (Vector3.Distance(foe.transform.position, caster.transform.position) > 20f && NavMesh.SamplePosition(foe.transform.position, out var spot, 8f, NavMesh.AllAreas))
                    { caster.transform.position = spot.position + .2f * Vector3.up; Physics.SyncTransforms(); }
                    bool known = foe.MyNPC.AggroTable.Any(slot => slot != null && slot.Player == caster);
                    int amount = known ? (int)Math.Min(1000000000L, foe.MyStats.CurrentMaxHP * 10L) : Mathf.Max(5, foe.MyStats.CurrentMaxHP / 50);
                    if (i % 2 == 0) foe.MagicDamageMe(amount, true, GameData.DamageType.Magic, caster, 0f, 0); else foe.DamageMe(amount, true, GameData.DamageType.Physical, caster, false, false, 0);
                    yield return null;
                }
                yield return null;
            }
            object Shot(string name) { ScreenCapture.CaptureScreenshot(Path.Combine(home, $"ascendant-raid-{name}.png")); return new WaitForSecondsRealtime(.7f); }

            // The goals, by real kills. Bosses that scripts keep out of reach are counted instead.
            int champions = 0, foes = 0;
            foreach (var foe in Alive().Where(foe => Champions.IsChampion(foe)).Take(RaidVows.ChampionsNeeded).ToArray())
            {
                foreach (var step in Slay(foe)) yield return step;
                if (foe == null || !foe.Alive) { champions++; foes++; } else log($"  could not kill the champion {foe.MyStats.MyName}");
            }
            Check(RaidVows.Progress(RaidVows.Vow.Blood).Done == champions && RaidVows.Met(RaidVows.Vow.Blood), $"champions count ({RaidVows.Progress(RaidVows.Vow.Blood).Done} of {champions})");
            foreach (var foe in Alive().Where(foe => !DungeonClear.Boss(foe.MyNPC, scene) && !Champions.IsSecret(foe) && !RaidVows.Scripted(foe.MyNPC)).ToArray())
            {
                if (RaidVows.Met(RaidVows.Vow.Legion)) break;
                var purse = foe != null ? foe.GetComponent<LootTable>() : null;
                if (foe != null && foe.Alive) { foreach (var step in Slay(foe)) yield return step; foes++; }
                if (foes < 9 && purse != null) log($"  an ordinary {foe?.MyStats?.MyName} pays {purse.MyGold} gold");
            }
            Check(RaidVows.Met(RaidVows.Vow.Legion), $"the enemy goal is met by {foes} kills ({RaidVows.Progress(RaidVows.Vow.Legion).Done}/{foesNeeded})");
            for (int round = 0; round < 6 && !RaidVows.Met(RaidVows.Vow.Glory); round++)
            {
                foreach (var foe in Alive().Where(foe => DungeonClear.Boss(foe.MyNPC, scene) && DungeonClear.BossName(foe.MyNPC) != lastBoss).ToArray())
                {
                    if (foe == null || !foe.Alive || RaidVows.Met(RaidVows.Vow.Glory)) continue;
                    string who = DungeonClear.BossName(foe.MyNPC);
                    foreach (var step in Slay(foe)) yield return step;
                    log($"  {who}: {(foe != null && foe.Alive ? "still alive" : "fell")}, {RaidVows.Progress(RaidVows.Vow.Glory).Done}/{RaidVows.Progress(RaidVows.Vow.Glory).Needed}");
                }
                yield return new WaitForSecondsRealtime(1f);
            }
            Check(RaidVows.Met(RaidVows.Vow.Glory), "the boss goal is met");
            until = Time.realtimeSinceStartup + 25f;
            Character Last() => Alive().FirstOrDefault(foe => DungeonClear.BossName(foe.MyNPC) == lastBoss && RaidVows.Fights(foe));
            // Its own script brings it, or here its spawn point does.
            while (Last() == null && Time.realtimeSinceStartup < until) yield return new WaitForSecondsRealtime(.5f);
            var god = Last();
            if (god == null)
            {
                // Vitheo steps into his arena for whoever brings the last coin.
                var arena = UnityEngine.Object.FindObjectOfType<VithArena>();
                var fight = arena == null ? null : AccessTools.GetDeclaredFields(typeof(VithArena)).Select(field => field.GetValue(arena)).OfType<List<GameObject>>()
                    .FirstOrDefault(list => list.Any(prefab => prefab != null && prefab.GetComponent<NPC>() is NPC npc && DungeonClear.BossName(npc) == lastBoss));
                log($"  {lastBoss} is not here yet: {(fight != null ? "his last coin is played" : "no fight found")}");
                if (fight != null)
                {
                    var play = AccessTools.Method(typeof(VithArena), "SpawnPiece");
                    play.Invoke(arena, play.GetParameters().Select(one => one.ParameterType == typeof(int) ? (object)7 : one.ParameterType.IsInstanceOfType(fight) ? fight : null).ToArray());
                }
                until = Time.realtimeSinceStartup + 10f;
                while (Last() == null && Time.realtimeSinceStartup < until) yield return new WaitForSecondsRealtime(.5f);
                god = Last();
            }
            Check(god != null, $"{lastBoss} is there");
            if (god == null) yield break;
            if (NavMesh.SamplePosition(god.transform.position + 9f * Vector3.back, out var near, 9f, NavMesh.AllAreas)) caster.transform.position = near.position + .2f * Vector3.up;
            caster.transform.LookAt(new Vector3(god.transform.position.x, caster.transform.position.y, god.transform.position.z));
            // Whatever is still after the character would keep the panel small.
            until = Time.realtimeSinceStartup + 25f;
            while (GameData.InCombat && Time.realtimeSinceStartup < until)
            {
                foreach (var foe in Alive().Where(foe => foe != god && foe.MyNPC.CurrentAggroTarget != null).ToArray()) if (foe != null && foe.Alive) foreach (var step in Slay(foe)) yield return step;
                yield return new WaitForSecondsRealtime(.5f);
            }
            yield return new WaitForSecondsRealtime(1.5f);
            int health = god.MyStats.CurrentMaxHP;
            Check(RaidVows.DamageFactor(god) == 1f, "unsworn, it is as it was");
            yield return Shot("vows-met");
            god.MyNPC.CurrentAggroTarget = caster;
            bool refused = !RaidVows.Swear(RaidVows.Vow.Blood);
            god.MyNPC.CurrentAggroTarget = null;
            Check(refused, "no vow can be sworn once the last boss fights");
            bool swore = true;
            foreach (var vow in RaidVows.All) { god.MyNPC.CurrentAggroTarget = null; swore &= RaidVows.Swear(vow) && !RaidVows.Swear(vow); }
            Check(swore && RaidVows.Count(RaidVows.Sworn) == 3, "all three vows are sworn, once each");
            yield return new WaitForSecondsRealtime(3.5f);
            Check(god != null && Mathf.Abs(god.MyStats.CurrentMaxHP / (float)health - RaidVows.BloodHealth) < .03f && god.MyStats.CurrentHP > god.MyStats.CurrentMaxHP * .95f,
                $"its health rises from {health} to {god.MyStats.CurrentHP}/{god.MyStats.CurrentMaxHP}");
            Check(RaidVows.DamageFactor(god) == RaidVows.LegionDamage, "it hits harder");
            var delay = AccessTools.FieldRefAccess<Stats, float>("ActualMHAtkDelay");
            float slow = delay(god.MyStats) = 2f;
            RaidVows.Quicken(god.MyStats);
            Check(Mathf.Abs(delay(god.MyStats) - slow * RaidVows.GloryDelay) < .001f, "it attacks faster");
            Check(god.MyNPC.NamePlateTxt != null && god.MyNPC.NamePlateTxt.text.Contains("Vows:"), "its nameplate shows the vows");
            yield return Shot("vows-sworn");

            foreach (var slot in GameData.PlayerInv.StoredSlots.Where(slot => slot != null && !slot.TrashSlot && slot.MyItem != GameData.PlayerInv.Empty).Reverse().Take(6))
            {
                slot.MyItem = GameData.PlayerInv.Empty;
                slot.Quantity = 0;
                slot.UpdateSlotImage();
            }
            int Fused(int rank) => GameData.PlayerInv.StoredSlots.Count(slot => slot != null && slot.MyItem != GameData.PlayerInv.Empty && slot.Quantity == EquipmentFusion.StandardQuality(rank));
            int bagged = Fused(RaidVows.RankOf(3));
            int seals = DungeonContracts.SealsAt(tier);
            var page = ZoneJournal.Of(scene);
            page.Vows = 0;
            var loot = god.GetComponent<LootTable>();
            foreach (var step in Slay(god)) yield return step;
            yield return new WaitForSecondsRealtime(1f);
            Check(RaidVows.Beaten, "the last boss falls");
            log($"  {lastBoss} drops {loot?.MyGold} gold and " + string.Join(", ", (loot?.ActualDrops ?? new List<Item>()).Where(item => item != null).Select(item => item.ItemName)));
            Check(loot != null && loot.ActualDrops.Count == loot.ActualDropsQual.Count && loot.ActualDropsQual.Count(quality => quality == EquipmentFusion.StandardQuality(RaidVows.RankOf(3))) + Fused(RaidVows.RankOf(3)) - bagged >= 3,
                $"it pays the vows' gear ({loot?.ActualDrops.Count} on it, {Fused(RaidVows.RankOf(3)) - bagged} in the bags)");
            Check(DungeonContracts.SealsAt(tier) == seals + 3 * RaidVows.SealsPerVow, $"it pays {DungeonContracts.SealsAt(tier) - seals} seals");
            Check(ZoneJournal.Of(scene).Vows == 3, "the journal writes the vows down");
            Check(god == null || RaidVows.DamageFactor(god) == 1f, "the vows end with the fight");
            until = Time.realtimeSinceStartup + 45f;
            Character secret = null;
            while (secret == null && !secretFell && Time.realtimeSinceStartup < until)
            {
                foreach (var foe in Alive().Where(foe => foe.MyNPC.CurrentAggroTarget != null && !Champions.IsSecret(foe)).ToArray()) if (foe != null && foe.Alive) foreach (var step in Slay(foe)) yield return step;
                yield return new WaitForSecondsRealtime(.5f);
                secret = Alive().FirstOrDefault(Champions.IsSecret);
            }
            if (secret == null && !secretFell) log($"  called {SecretBosses.Called}, in combat {GameData.InCombat}, place {SecretBosses.Place(caster.transform.position, out _)}, on the ground {NavMesh.SamplePosition(caster.transform.position, out _, 4f, NavMesh.AllAreas)}, recruits {ZoneEvents.Recruits(scene, player).Count}, wanted {AccessTools.Field(typeof(SecretBosses), "wanted").GetValue(null)}");
            Check((secret != null || secretFell) && SecretBosses.Called, $"{SecretBosses.In(scene).Full} comes ({SecretBosses.In(scene).Call})");
            log($"  {SecretBosses.In(scene).Full}: {(secretFell ? "came earlier and fell" : "is here")}");
        }
    }
}
