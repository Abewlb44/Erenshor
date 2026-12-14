#if KRAKENGARD_FIXTURE
using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using UnityEngine.AI;

namespace AscendantRealms
{
    internal static partial class KrakengardFixture
    {
        private static Character measuredFoe;
        private static readonly HashSet<Character> HitSources = new HashSet<Character>();

        private static void BeforePartyHit(Character __instance, out int __state) =>
            __state = __instance == measuredFoe ? __instance.MyStats.CurrentHP : -1;

        private static void AfterPartyHit(Character __instance, Character __3, int __state)
        {
            if (__state > 0 && __3 != null && __instance == measuredFoe && __instance.MyStats.CurrentHP < __state)
                HitSources.Add(__3);
        }

        private static IEnumerable<object> PartyRun(Stats player, Item[] gear, int tier, Action<string> log)
        {
            var caster = player.Myself;
            var inventory = GameData.PlayerInv;
            var slots = inventory.EquipmentSlots.Select(slot => (Slot: slot, Item: slot.MyItem, Rank: slot.Quantity)).ToArray();
            var slotType = AccessTools.FieldRefAccess<ItemIcon, Item.SlotType>("ThisSlotType");
            var used = new HashSet<Item>();
            var team = new List<Character>();
            var fighting = new List<NPC>();
            var runField = AccessTools.Field(typeof(DungeonClear), "run");
            var chestField = AccessTools.Field(typeof(DungeonClear), "chest");
            var roster = UnityEngine.Object.FindObjectsOfType<NPC>()
                .Where(npc => npc.gameObject.scene.name == "Krakengard"
                    && (bool)AccessTools.Method(typeof(DungeonClear), "Combatant").Invoke(null, new object[] { npc }))
                .Where(npc => npc.GetComponent<Character>() is Character character && character.Alive && character.MyStats.CurrentHP > 0)
                .ToArray();
            var paused = roster.Where(npc => npc.enabled).ToArray();
            float previousSpeed = Time.timeScale;
            var monitor = new Harmony("atlas.fixture.krakengard-party-combat");
            try
            {
                foreach (string method in new[] { "DamageMe", "MagicDamageMe" })
                    monitor.Patch(AccessTools.Method(typeof(Character), method),
                        prefix: new HarmonyMethod(typeof(KrakengardFixture), nameof(BeforePartyHit)),
                        postfix: new HarmonyMethod(typeof(KrakengardFixture), nameof(AfterPartyHit)));
                foreach (var npc in paused) npc.enabled = false;
                foreach (var entry in slots)
                {
                    var slot = slotType(entry.Slot);
                    if (slot == Item.SlotType.Aura) continue;
                    var item = gear.Where(piece => piece.Classes.Contains(player.CharacterClass) && !used.Contains(piece)
                        && (piece.RequiredSlot == slot || slot == Item.SlotType.Primary && piece.RequiredSlot == Item.SlotType.PrimaryOrSecondary))
                        .OrderByDescending(piece => piece.HP + piece.Mana + 3 * piece.AC + 5 * piece.WeaponDmg).FirstOrDefault();
                    entry.Slot.MyItem = item ?? inventory.Empty;
                    entry.Slot.Quantity = 1;
                    if (item != null) used.Add(item);
                }
                inventory.UpdatePlayerInventory();
                player.CalcStats();
                log($"ART painted gear {used.Count(item => item.ItemIcon?.name.StartsWith("Krakengard artwork") == true)}/{used.Count}");
                player.CurrentHP = player.CurrentMaxHP;
                player.CurrentMana = player.GetCurrentMaxMana();

                bool safeStaging = Environment.GetEnvironmentVariable("AR_KRAKENGARD_SAFE_STAGE") == "1";
                if (safeStaging)
                {
                    if (!SetPartyStagingPoint(caster, roster, out float distance))
                        throw new InvalidOperationException("No safe navigable staging point was found.");
                    log($"STAGING · {distance:F1} m from the nearest hostile");
                }
                else
                {
                    var anchor = roster.First(npc => npc.NPCName == "Molorai Militia Warrior").GetComponent<Character>();
                    if (!PartyStand(caster, anchor.transform.position, anchor))
                        throw new InvalidOperationException("No valid standing point for the group.");
                }
                var sims = GameData.SimMngr.Sims.Where(entry => entry != null && entry.simIndex >= 0 && !entry.Rival
                    && entry.Level <= player.Level + 3 && !entry.SimName.StartsWith("GM", StringComparison.OrdinalIgnoreCase))
                    .OrderByDescending(entry => entry.Level).ThenBy(entry => entry.InTutorial).ToArray();
                log($"SIM ROSTER {sims.Length} · {string.Join(", ", sims.GroupBy(entry => entry.ClassName).Select(group => $"{group.Key}:{group.Count()}"))}");
                var recruited = new HashSet<SimPlayerTracking>();
                foreach (var className in new[] { "Paladin", "Druid", "Reaver" })
                {
                    var entry = sims.FirstOrDefault(candidate => !recruited.Contains(candidate)
                        && (!safeStaging || candidate.Level >= player.Level - 5)
                        && candidate.ClassName?.IndexOf(className, StringComparison.OrdinalIgnoreCase) >= 0)
                        ?? sims.FirstOrDefault(candidate => !recruited.Contains(candidate) && (!safeStaging || candidate.Level >= player.Level - 5));
                    if (entry == null) continue;
                    recruited.Add(entry);
                    if (entry.MyAvatar == null || entry.MyAvatar.gameObject.scene.name != "Krakengard")
                    {
                        var spawned = entry.SpawnMeInGame(caster.transform.position + Vector3.right, entry);
                        if (entry.MyAvatar == null && spawned != null) entry.MyAvatar = spawned;
                        yield return new WaitForSecondsRealtime(1.1f);
                    }
                    var avatar = entry.MyAvatar?.GetComponent<Character>();
                    log($"INVITE {entry.SimName} · {entry.ClassName} · avatar {avatar != null} · alive {avatar != null && avatar.Alive}");
                    if (avatar == null || !avatar.Alive) continue;
                    avatar.transform.position = caster.transform.position + Vector3.right * recruited.Count;
                    if (!GameData.GroupMembers.Contains(entry))
                    {
                        if (GameData.SimMngr.IsSimGrouped(entry)) GameData.SimMngr.RemoveSimFromGroup(entry);
                        AccessTools.Field(typeof(SimPlayer), "InGroup").SetValue(entry.MyAvatar, false);
                        AccessTools.Field(typeof(SimPlayerTracking), "PersonalInvite").SetValue(entry, true);
                        GameData.SimPlayerGrouping.InviteToGroup(avatar);
                        yield return new WaitForSecondsRealtime(.3f);
                    }
                    if (!GameData.GroupMembers.Contains(entry))
                    {
                        int empty = Array.FindIndex(GameData.GroupMembers, member => member == null);
                        if (empty < 0) continue;
                        GameData.GroupMembers[empty] = entry;
                        entry.Grouped = true;
                        AccessTools.Field(typeof(SimPlayer), "InGroup").SetValue(entry.MyAvatar, true);
                        avatar.MyNPC.InGroup = true;
                        if (!GameData.SimPlayerGrouping.GroupTargets.Contains(avatar))
                            GameData.SimPlayerGrouping.GroupTargets.Add(avatar);
                        AccessTools.Method(typeof(SimPlayerGrouping), "SetRoles")?.Invoke(GameData.SimPlayerGrouping, null);
                        log($"TEST GROUP SLOT {entry.SimName} provisioned in the isolated fixture");
                    }
                    if (GameData.GroupMembers.Contains(entry)) team.Add(avatar);
                }
                log($"PARTY T{tier} · {used.Count} T{tier - 1} items · {string.Join(", ", team.Select(ally => $"{ally.MyStats.MyName} Lv{ally.MyStats.Level} {ally.MyStats.CharacterClass.name}"))}");
                if (team.Count < 2) throw new InvalidOperationException($"Only {team.Count} native group members joined.");
                GameData.SimPlayerGrouping.GroupFollow();
                var native = player.Myself.MySpells.KnownSpells.Where(spell => spell != null).ToArray();
                var summon = native.FirstOrDefault(spell => spell.SpellName == "Summon Cursed Fawn")
                    ?? SpellConstellations.CatalogForClass(player.CharacterClass).FirstOrDefault(spell => spell.SpellName == "Summon Cursed Fawn");
                var bolt = native.First(spell => spell.SpellName == "Magic Bolt");
                var poison = native.First(spell => spell.SpellName == "Weak Poison");
                var heal = native.FirstOrDefault(spell => spell.SpellName == "Major Healing")
                    ?? native.FirstOrDefault(spell => spell.SpellName == "Minor Healing");
                Character pet = FusionGameplay.ActiveCompanion(caster);
                for (int retry = 0; retry < 2 && pet == null; retry++)
                {
                    GameData.PlayerControl.CurrentTarget = caster;
                    caster.MySpells.InterruptCast();
                    if (summon != null) caster.MySpells.StartSpell(summon, player);
                    yield return new WaitForSecondsRealtime(3f);
                    pet = FusionGameplay.ActiveCompanion(caster);
                }
                if (pet == null && summon != null)
                {
                    if (caster.MyCharmedNPC != null
                        && caster.MyCharmedNPC.GetComponent<Character>() is Character previous && !previous.Alive)
                        caster.MyCharmedNPC = null;
                    var vessel = UnityEngine.Object.Instantiate(GameData.EffectDB.ParticleFXVessel).GetComponent<SpellVessel>();
                    vessel.CreateSpellChargeEffect(summon, caster.transform, player, caster.MySpells, 60f, true, false, 1f);
                    try { AccessTools.Method(typeof(SpellVessel), "ResolveSpell").Invoke(vessel, null); }
                    finally { UnityEngine.Object.Destroy(vessel.gameObject); }
                    yield return new WaitForSecondsRealtime(1.2f);
                    pet = FusionGameplay.ActiveCompanion(caster);
                    log($"SUMMON SETUP used the native spell resolver · owned companion {pet != null}");
                }
                if (pet == null) throw new InvalidOperationException("Cursed Fawn did not summon in this trial.");
                log($"SUMMON {pet.MyStats.MyName} · {pet.MyStats.CurrentMaxHP} HP");
                if (safeStaging && heal != null)
                {
                    foreach (var ally in team.Concat(new[] { pet }))
                    {
                        for (int attempt = 0; attempt < 2 && ally.Alive && ally.MyStats.CurrentHP < .85f * ally.MyStats.CurrentMaxHP; attempt++)
                        {
                            GameData.PlayerControl.CurrentTarget = ally;
                            if (caster.MySpells.StartSpell(heal, ally.MyStats)) yield return new WaitForSecondsRealtime(2.4f);
                        }
                    }
                }
                var bossMethod = AccessTools.Method(typeof(DungeonClear), "Boss");
                bool Boss(NPC npc) => (bool)bossMethod.Invoke(null, new object[] { npc, "Krakengard" });
                bool Alive(NPC npc) => npc && npc.GetComponent<Character>() is Character c && c.Alive && c.MyStats.CurrentHP > 0;
                var ordered = roster.OrderBy(npc => Boss(npc)).ThenBy(npc => npc.NPCName == "Overseer Orlok").ToArray();
                var challenge = tier == 10 ? ordered : ordered.Where(npc => npc.NPCName == "Molorai Militia Warrior").Take(3).ToArray();
                int kills = 0, groupContributions = 0, petContributions = 0;
                caster.Invulnerable = false;
                bool rangedTrial = Environment.GetEnvironmentVariable("AR_KRAKENGARD_RANGED") == "1";
                Time.timeScale = tier == 10 && !rangedTrial ? 8 : 5;
                foreach (var npc in challenge)
                {
                    var progress = (DungeonClearRun)runField.GetValue(null);
                    if (tier == 10 && progress?.Complete == true) break;
                    if (tier == 10 && !Boss(npc) && progress != null && progress.ClearanceKills >= progress.TrashNeeded) continue;
                    if (!Alive(npc)) continue;
                    var foe = npc.GetComponent<Character>();
                    if (!caster.Alive) break;
                    if (!PartyStand(caster, foe.transform.position, foe, rangedTrial ? 9f : 3f))
                    {
                        log($"NO APPROACH T{tier} · {npc.NPCName}");
                        continue;
                    }
                    if (rangedTrial && heal != null)
                    {
                        foreach (var ally in team.Where(ally => ally.Alive && ally.MyStats.CurrentHP < .75f * ally.MyStats.CurrentMaxHP))
                        {
                            DirectCompanion(ally, caster, foe, 1, engage: false);
                            GameData.PlayerControl.CurrentTarget = ally;
                            if (caster.MySpells.StartSpell(heal, ally.MyStats))
                                yield return new WaitForSeconds(3f);
                        }
                    }
                    if (kills > 0 && (player.CurrentHP < .75f * player.CurrentMaxHP || player.CurrentMana < .55f * player.GetCurrentMaxMana()))
                    {
                        float recoverBy = Time.time + 18f;
                        while (caster.Alive && Time.time < recoverBy && (player.CurrentHP < .75f * player.CurrentMaxHP
                            || player.CurrentMana < .55f * player.GetCurrentMaxMana()))
                        {
                            GameData.PlayerControl.CurrentTarget = caster;
                            if (!FusionGameplay.KrakengardCast(19, 19) && heal != null)
                                caster.MySpells.StartSpell(heal, player);
                            yield return new WaitForSeconds(1f);
                        }
                    }
                    measuredFoe = foe;
                    HitSources.Clear();
                    foreach (var next in fighting) if (next != null) next.enabled = false;
                    fighting.Clear();
                    fighting.Add(npc);
                    npc.enabled = true;
                    var companions = team.Concat(new[] { pet }).Where(ally => ally != null && ally.Alive).ToArray();
                    for (int i = 0; i < companions.Length; i++)
                        DirectCompanion(companions[i], caster, foe, i, rangedTrial);
                    Physics.SyncTransforms();
                    var tank = team.FirstOrDefault(ally => ally.Alive);
                    if (tank != null) npc.ForceAggroOn(tank);
                    GameData.PlayerControl.CurrentTarget = foe;
                    GameData.SimPlayerGrouping.GroupAttack(foe);
                    float start = Time.time;
                    float nextAssist = start + 5f;
                    bool poisoned = false;
                    if (kills == 0) log("PARTY HEALTH " + string.Join(", ", companions.Select(ally =>
                        $"{ally.MyStats.MyName} {ally.MyStats.CurrentHP}/{ally.MyStats.CurrentMaxHP}")));
                    while (Alive(npc) && caster.Alive && Time.time - start < (Boss(npc) ? 160f : 95f))
                    {
                        GameData.PlayerControl.CurrentTarget = foe;
                        if (Time.time >= nextAssist)
                        {
                            for (int i = 0; i < companions.Length; i++)
                            {
                                var ally = companions[i];
                                if (ally != null && ally.Alive && (ally.MyNPC.CurrentAggroTarget != foe
                                    || Vector3.SqrMagnitude(ally.transform.position - foe.transform.position) > 100f))
                                    DirectCompanion(ally, caster, foe, i, rangedTrial);
                            }
                            nextAssist = Time.time + 5f;
                        }
                        var injured = team.Concat(new[] { caster, pet }).Where(ally => ally != null && ally.Alive && ally.MyStats.CurrentHP < .55f * ally.MyStats.CurrentMaxHP)
                            .OrderBy(ally => ally.MyStats.CurrentHP / (float)ally.MyStats.CurrentMaxHP).FirstOrDefault();
                        if (injured != null && heal != null && caster.MySpells.StartSpell(heal, injured.MyStats)) { }
                        else if (FusionGameplay.KrakengardCast(8, 19) || FusionGameplay.KrakengardCast(8, 18)
                            || FusionGameplay.KrakengardCast(19, 18)) { }
                        else if (!poisoned && caster.MySpells.StartSpell(poison, foe.MyStats)) poisoned = true;
                        else caster.MySpells.StartSpell(bolt, foe.MyStats);
                        yield return new WaitForSeconds(.45f);
                    }
                    bool allyHit = team.Any(HitSources.Contains);
                    bool petHit = pet != null && HitSources.Contains(pet);
                    if (allyHit) groupContributions++;
                    if (petHit) petContributions++;
                    if (!Alive(npc)) kills++;
                    if (tier < 10 || Boss(npc) || Alive(npc) || kills % 10 == 0)
                        log($"PULL T{tier} · {npc.NPCName} · enemy {Math.Max(0, foe.MyStats.CurrentHP)}/{foe.MyStats.CurrentMaxHP} HP · Druid {Math.Max(0, player.CurrentHP)}/{player.CurrentMaxHP} HP · {Time.time - start:F1}s · allied damage {allyHit} · pet damage {petHit}");
                    if (!caster.Alive || Alive(npc) && Boss(npc)) break;
                }
                var run = (DungeonClearRun)runField.GetValue(null);
                log($"RESULT T{tier} · {kills} kills · ally contribution on {groupContributions} · pet contribution on {petContributions} · clear {run?.Percent}% · bosses {run?.BossKills}/{run?.Bosses} · trash {run?.TrashKills}/{run?.TrashNeeded}");
                if (tier == 10 && run?.Complete == true && chestField.GetValue(null) is GameObject chest)
                {
                    caster.transform.position = chest.transform.position + Vector3.up;
                    float deadline = Time.realtimeSinceStartup + 10;
                    while (GameData.InCombat && Time.realtimeSinceStartup < deadline) yield return null;
                    bool opened = (bool)AccessTools.Method(typeof(DungeonClear), "Open").Invoke(null, null);
                    bool claimed = opened && (bool)AccessTools.Method(typeof(DungeonClear), "Take").Invoke(null, new object[] { 0 });
                    log($"CHEST T10 · opened {opened} · claimed reward {claimed}");
                }
            }
            finally
            {
                Time.timeScale = previousSpeed;
                measuredFoe = null;
                HitSources.Clear();
                monitor.UnpatchSelf();
                foreach (var npc in paused) if (npc) npc.enabled = true;
                foreach (var entry in slots)
                {
                    entry.Slot.MyItem = entry.Item;
                    entry.Slot.Quantity = entry.Rank;
                }
                inventory.UpdatePlayerInventory();
                player.CalcStats();
            }
        }

        private static bool SetPartyStagingPoint(Character caster, NPC[] enemies, out float distance)
        {
            distance = 0;
            Vector3 best = default;
            var vertices = NavMesh.CalculateTriangulation().vertices;
            var positions = enemies.Select(npc => npc.transform.position).ToArray();
            if (positions.Length == 0) return false;
            for (int i = 0; i < vertices.Length; i += 4)
            {
                var vertex = vertices[i];
                float nearest = positions.Min(position => Vector3.SqrMagnitude(position - vertex));
                if (nearest <= distance) continue;
                distance = nearest;
                best = vertex;
            }
            if (distance < 144f || !NavMesh.SamplePosition(best, out var stand, 2f, NavMesh.AllAreas)) return false;
            distance = Mathf.Sqrt(distance);
            caster.transform.position = stand.position + .2f * Vector3.up;
            Physics.SyncTransforms();
            return true;
        }

        private static void DirectCompanion(Character ally, Character caster, Character foe, int offset, bool ranged = false, bool engage = true)
        {
            if (ally.MyNPC == null) return;
            Vector3 intended = ranged
                ? foe.transform.position + Quaternion.Euler(0, 110 + offset * 65, 0) * caster.transform.forward * (offset == 1 ? 4.5f : 2f)
                : caster.transform.position + Quaternion.Euler(0, 60 + offset * 70, 0) * caster.transform.forward * 1.8f;
            if (NavMesh.SamplePosition(intended, out var stand, 2f, NavMesh.AllAreas))
            {
                var agent = ally.GetComponent<NavMeshAgent>();
                if (agent == null || !agent.isActiveAndEnabled || !agent.Warp(stand.position))
                    ally.transform.position = stand.position + .15f * Vector3.up;
            }
            if (engage) ally.MyNPC.ForceAggroOn(foe);
        }

        private static bool PartyStand(Character caster, Vector3 center, Character foe, float range = 3f)
        {
            for (int angle = 0; angle < 360; angle += 30)
            {
                Vector3 trial = center + Quaternion.Euler(0, angle, 0) * Vector3.forward * range;
                if (!NavMesh.SamplePosition(trial, out var stand, 1.8f, NavMesh.AllAreas)) continue;
                caster.transform.position = stand.position + .2f * Vector3.up;
                Vector3 direction = Vector3.ProjectOnPlane(center - caster.transform.position, Vector3.up);
                if (direction.sqrMagnitude > .01f) caster.transform.rotation = Quaternion.LookRotation(direction);
                Physics.SyncTransforms();
                if (GameData.PlayerControl.CheckLOS(foe)) return true;
            }
            return range > 3f && PartyStand(caster, center, foe);
        }
    }
}
#endif
