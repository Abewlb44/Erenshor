#if KRAKENGARD_FIXTURE
using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AscendantRealms
{
    internal static partial class KrakengardFixture
    {
        private static IEnumerable<object> CheckRaidTierStats(Stats player, Action<string> log)
        {
            var atlas = AccessTools.Field(typeof(AscendantRealmsPlugin), "activeAtlas").GetValue(null);
            var finder = (DungeonFinder)AccessTools.Field(typeof(AscendantRealmsPlugin), "dungeonFinder").GetValue(atlas);
            var area = TravelZones.Find("PlaneOfFernalla");
            string origin = SceneManager.GetActiveScene().name;
            var heroic = HeroicProgression.Connect(out string status);
            if (heroic == null || !heroic.EnsureProfile(player))
                throw new InvalidOperationException(status);
            int originalTier = heroic.Difficulty;
            foreach (int tier in new[] { 0, 10 })
            {
                if (heroic.Difficulty != tier && !heroic.ChangeTier(player, tier))
                    throw new InvalidOperationException($"Could not set tier {tier}.");
                if (!finder.TryEnter(player, area, out string error))
                    throw new InvalidOperationException(error);
                foreach (var step in AscendantRealmsPlugin.WaitForTravelFixture(area.Scene)) yield return step;
                player = GameData.PlayerStats;
                yield return new WaitForSecondsRealtime(2.6f);
                if (HeroicRewards.ActiveTier != tier || GameData.RaidActive || GameData.GroupMembers.Any(member => member != null))
                    throw new InvalidOperationException("The raid did not load at the intended tier with a solo player.");
                var roster = UnityEngine.Object.FindObjectsOfType<NPC>()
                    .Where(npc => npc.gameObject.scene.name == area.Scene && npc.GetComponent<Character>() is Character character
                        && character.Alive && character.MyStats.CurrentHP > 0)
                    .GroupBy(npc => npc.NPCName).OrderBy(group => group.Key).ToArray();
                if (!roster.Any(group => group.Key == "Fernalla, Goddess of Nature"))
                    throw new InvalidOperationException("Fernalla did not spawn.");
                foreach (var group in roster)
                {
                    var npc = group.First();
                    var stats = npc.GetComponent<Stats>();
                    log($"T{tier} | {group.Key} | Lv {stats.Level} | HP {stats.CurrentMaxHP} | Mana {stats.GetCurrentMaxMana()} | AC {stats.GetCurrentAC()} | Resist M/P/E/V {stats.GetCurrentMR()}/{stats.GetCurrentPR()}/{stats.GetCurrentER()}/{stats.GetCurrentVR()}");
                }
                if (!finder.TryReturn(player, out error))
                    throw new InvalidOperationException(error);
                foreach (var step in AscendantRealmsPlugin.WaitForTravelFixture(origin)) yield return step;
                player = GameData.PlayerStats;
            }
            if (heroic.Difficulty != originalTier && !heroic.ChangeTier(player, originalTier))
                throw new InvalidOperationException("Could not restore the original test difficulty.");
        }

        private static IEnumerable<object> CheckSoloFinderRuns(Stats player, Action<string> log)
        {
            void Check(bool success, string text)
            {
                if (!success) throw new InvalidOperationException(text);
                log("PASS " + text);
            }

            var view = AccessTools.Field(typeof(AscendantRealmsPlugin), "activeAtlas").GetValue(null);
            var finder = (DungeonFinder)AccessTools.Field(typeof(AscendantRealmsPlugin), "dungeonFinder").GetValue(view);
            var currentRun = AccessTools.Field(typeof(DungeonClear), "run");
            var chestObject = AccessTools.Field(typeof(DungeonClear), "chest");
            var rewards = AccessTools.Field(typeof(DungeonClear), "Rewards");
            var isCombatant = AccessTools.DeclaredMethod(typeof(DungeonClear), "Combatant");
            var isBoss = AccessTools.DeclaredMethod(typeof(DungeonClear), "Boss");
            var spawnKey = AccessTools.DeclaredMethod(typeof(DungeonClear), "Key");
            string origin = SceneManager.GetActiveScene().name;
            Vector3 departure = player.Myself.transform.position;
            float speed = Time.timeScale;
            bool originalInvulnerability = player.Myself.Invulnerable;
            int originalTier = HeroicRewards.ActiveTier;
            bool diagnostic = Environment.GetEnvironmentVariable("AR_SOLO_LOOT_DIAGNOSTIC") == "1";
            string requestedScene = Environment.GetEnvironmentVariable("AR_SOLO_TRIAL_SCENE");
            var destinations = new[] { "Krakengard", "PlaneOfFernalla" }
                .Where(scene => string.IsNullOrWhiteSpace(requestedScene) || scene == requestedScene).ToArray();
            if (destinations.Length == 0) throw new InvalidOperationException("No valid solo test destination was selected.");
            bool useDruidTrialSpells = Environment.GetEnvironmentVariable("AR_SOLO_TRIAL_SPELLS") == "1";
            try
            {
                foreach (var scene in destinations)
                {
                    bool raid = scene == "PlaneOfFernalla";
                    var area = TravelZones.Find(scene);
                    int tier = raid ? 0 : 1;
                    var heroic = HeroicProgression.Connect(out string status);
                    Check(heroic != null && heroic.EnsureProfile(player)
                        && (heroic.Difficulty == tier || heroic.ChangeTier(player, tier)), $"Set {(raid ? "Normal" : "Heroic Tier 1")} for {area.Name}.");
                    Array.Clear(GameData.GroupMembers, 0, GameData.GroupMembers.Length);
                    Check(finder.TryEnter(player, area, out string error), $"Entered {area.Name} directly from the finder ({error}).");
                    foreach (var step in AscendantRealmsPlugin.WaitForTravelFixture(scene)) yield return step;
                    player = GameData.PlayerStats;
                    var caster = player.Myself;
                    string startPosition = caster.transform.position.ToString("F1");
                    yield return new WaitForSecondsRealtime(2.6f);
                    Check(GameData.GroupMembers.All(member => member == null) && !GameData.RaidActive
                        && HeroicRewards.ActiveTier == tier, $"Arrived solo at {startPosition} with the intended difficulty.");
                    bool Boss(NPC npc) => (bool)isBoss.Invoke(null, new object[] { npc, scene });
                    bool Alive(NPC npc) => npc != null && npc.GetComponent<Character>() is Character character
                        && character.Alive && character.MyStats.CurrentHP > 0;
                    NPC[] LiveRoster() => UnityEngine.Object.FindObjectsOfType<NPC>()
                        .Where(npc => npc.gameObject.scene.name == scene && Alive(npc)
                            && (bool)isCombatant.Invoke(null, new object[] { npc })).ToArray();
                    var roster = LiveRoster();
                    var initialBosses = roster.Where(Boss).ToArray();
                    int raidBossCount = initialBosses.Select(npc => npc.NPCName).Distinct().Count();
                    log("BOSSES " + string.Join(" · ", initialBosses.Select(npc =>
                        $"{npc.NPCName} Lv{npc.GetComponent<Stats>().Level}, {npc.GetComponent<Stats>().CurrentMaxHP:N0} HP")));
                    var run = (DungeonClearRun)currentRun.GetValue(null);
                    Check(roster.Any(Boss) && (raid || run != null && run.Bosses > 0),
                        $"Found native bosses in {area.Name}.");
                    if (diagnostic)
                    {
                        caster.Invulnerable = true;
                        GameData.Autoattacking = false;
                        GameData.PlayerControl.CurrentTarget = null;
                        log("DIAGNOSTIC Uses native death handling to isolate loot and travel from combat balance.");
                        if (raid)
                        {
                            var mainBoss = initialBosses.OrderByDescending(npc => npc.GetComponent<Stats>().CurrentMaxHP).First();
                            var boss = mainBoss.GetComponent<Character>();
                            var loot = boss.GetComponent<LootTable>();
                            boss.LastHitBy = caster;
                            boss.MyStats.CurrentHP = 0;
                            AccessTools.DeclaredMethod(typeof(Character), "DoDeath").Invoke(boss, null);
                            yield return null;
                            Check(!boss.Alive && loot.ActualDrops.Count == loot.ActualDropsQual.Count,
                                $"{mainBoss.NPCName} ran native death and loot generation.");
                            bool RealItem(Item item) => item != null && item != GameData.PlayerInv.Empty;
                            var items = loot.ActualDrops.Where(RealItem).Select(item => item.ItemName).ToArray();
                            int gold = loot.MyGold, wallet = GameData.PlayerInv.Gold;
                            Check(items.Length > 0, $"Raid boss corpse contained {string.Join(", ", items)} and {gold:N0}g.");
                            Check(PartyStand(caster, boss.transform.position, boss, 2f), "Reached the raid boss corpse.");
                            loot.LoadLootTable();
                            GameData.LootWindow.LootAll();
                            yield return null;
                            Check(GameData.PlayerInv.Gold == wallet + gold && !loot.ActualDrops.Any(RealItem),
                                "Loot All transferred the raid boss items and exact corpse gold.");
                        }
                        else
                        {
                            foreach (var step in VerifyChest(player, roster, log)) yield return step;
                        }
                        GameData.PlayerControl.CurrentTarget = null;
                        GameData.Autoattacking = false;
                        foreach (var pause in WaitForSoloPeace()) yield return pause;
                        Check(finder.TryReturn(player, out error), $"Started the finder return from {area.Name} after the loot check ({error}).");
                        foreach (var step in AscendantRealmsPlugin.WaitForTravelFixture(origin)) yield return step;
                        player = GameData.PlayerStats;
                        Check(Vector3.Distance(player.Myself.transform.position, departure) < 10f,
                            $"Returned from {area.Name} to the original departure point.");
                        continue;
                    }
                    var paused = new HashSet<NPC>();
                    void PauseOtherNpcs()
                    {
                        foreach (var other in UnityEngine.Object.FindObjectsOfType<NPC>()
                            .Where(npc => npc.gameObject.scene.name == scene && npc.enabled && !npc.SummonedByPlayer))
                        {
                            other.enabled = false;
                            paused.Add(other);
                        }
                    }
                    PauseOtherNpcs();
                    Time.timeScale = 8f;
                    int bossKills = 0, trashKills = 0, bossItems = 0, bossGold = 0, explicitGold = 0, lowestHealth = player.CurrentHP;
                    // This is the existing level-35 progression fixture, with the original profile restored before returning.
                    var learned = caster.MySpells.KnownSpells.ToArray();
                    IDisposable trial = useDruidTrialSpells ? FusionGameplay.KrakengardBenchmarkProfile(player, heroic,
                        raid ? 7 : 3, System.IO.Path.Combine(System.IO.Directory.GetParent(Application.dataPath).FullName,
                            "finder-combat-" + Guid.NewGuid().ToString("N")), log) : null;
                    var spellbook = caster.MySpells.KnownSpells.Where(spell => spell != null && spell.RequiredLevel <= player.Level)
                        .Where(spell => SpellConstellations.IsForClass(spell, player.CharacterClass)).ToArray();
                    if (useDruidTrialSpells)
                    {
                        var legalSpells = SpellConstellations.CatalogForClass(player.CharacterClass)
                            .Where(spell => spell.RequiredLevel <= player.Level).ToArray();
                        var extras = new[] { "Minor Healing", "Major Healing", "Healing Light", "Minor Regeneration",
                            "Summon Cursed Fawn", "Summon Decayed Fawn", "Theft of Life", "Toxicity",
                            "Blast of Thorns", "Major Lightning", "Magic Bolt", "Weak Poison" };
                        spellbook = spellbook.Concat(legalSpells.Where(spell => extras.Contains(spell.SpellName))).Distinct().ToArray();
                        caster.MySpells.KnownSpells.AddRange(spellbook.Except(caster.MySpells.KnownSpells).ToArray());
                    }
                    log("SPELLBOOK " + string.Join(", ", spellbook.Select(spell => spell.SpellName)));
                    var direct = spellbook.Where(spell => spell.TargetDamage > 0 && spell.TargetHealing == 0
                        && spell.Type == Spell.SpellType.Damage && !spell.GroupEffect && !spell.SelfOnly
                        && !spell.InflictOnSelf && !spell.CharmTarget)
                        .OrderByDescending(spell => spell.Lifetap).ThenByDescending(spell => spell.TargetDamage).ToArray();
                    var healing = spellbook.Where(spell => SpellConstellations.For(spell).Nature is SpellNature.Heal or SpellNature.GroupHeal)
                        .OrderByDescending(spell => spell.HP).ToArray();
                    var poison = spellbook.FirstOrDefault(spell => spell.SpellName == "Toxicity")
                        ?? spellbook.FirstOrDefault(spell => spell.SpellName == "Weak Poison");
                    var summon = spellbook.Where(spell => SpellConstellations.For(spell).Nature == SpellNature.Companion)
                        .OrderByDescending(spell => spell.RequiredLevel).FirstOrDefault();
                    Character pet = FusionGameplay.ActiveCompanion(caster);
                    try
                    {
                        if (pet == null && summon != null)
                        {
                            GameData.PlayerControl.CurrentTarget = caster;
                            if (caster.MySpells.StartSpell(summon, player)) yield return new WaitForSeconds(5f);
                            pet = FusionGameplay.ActiveCompanion(caster);
                            if (pet != null && pet.MyNPC != null) pet.MyNPC.enabled = true;
                        }
                        log($"SETUP Level {player.Level} Druid · {player.CurrentMaxHP:N0} HP · {player.GetCurrentMaxMana():N0} mana · companion {pet?.MyStats.MyName ?? "none"}.");
                        // Work outward from the entrance and keep uninvolved NPCs idle so kill credit is unambiguous.
                        var slainBosses = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        var defeatedSpawns = new HashSet<int>();
                        var attempted = new HashSet<int>();
                        IEnumerable<NPC> Targets()
                        {
                            for (int wave = 0; wave < 3; wave++)
                            {
                                var current = LiveRoster().Where(npc => !attempted.Contains(npc.GetInstanceID()))
                                    .OrderBy(npc => Boss(npc)).ThenBy(npc =>
                                        (npc.transform.position - caster.transform.position).sqrMagnitude).ToArray();
                                if (current.Length == 0) yield break;
                                foreach (var candidate in current)
                                {
                                    if (raid && !Boss(candidate)) continue;
                                    attempted.Add(candidate.GetInstanceID());
                                    yield return candidate;
                                }
                            }
                        }
                        caster.Invulnerable = false;
                        foreach (var npc in Targets())
                        {
                            if ((!raid && run.Complete) || !caster.Alive) break;
                            if (!Alive(npc)) continue;
                            bool boss = Boss(npc);
                            int key = (int)spawnKey.Invoke(null, new object[] { npc });
                            if (boss ? slainBosses.Contains(npc.NPCName) : defeatedSpawns.Contains(key)) continue;
                            if (!raid && !boss && run.ClearanceKills >= run.TrashNeeded) continue;
                            var foe = npc.GetComponent<Character>();
                            if (!PartyStand(caster, foe.transform.position, foe, raid ? 8f : 5f))
                            {
                                log($"NO APPROACH {npc.NPCName}");
                                continue;
                            }
                            // Rest between pulls using normal recovery and available healing spells.
                            float rest = Time.time + 40f;
                            GameData.PlayerControl.CurrentTarget = caster;
                            while (Time.time < rest && (player.CurrentHP < .82f * player.CurrentMaxHP
                                || player.CurrentMana < .75f * player.GetCurrentMaxMana()))
                            {
                                bool tendWounds = player.CurrentHP < .70f * player.CurrentMaxHP
                                    && player.CurrentMana > .14f * player.GetCurrentMaxMana() && healing.Length != 0;
                                GameData.PlayerControl.Sitting = !tendWounds;
                                if (tendWounds) TrySoloSpell(caster, player, healing);
                                yield return new WaitForSeconds(1f);
                            }
                            GameData.PlayerControl.Sitting = false;
                            PauseOtherNpcs();
                            npc.enabled = true;
                            if (pet != null && pet.Alive)
                            {
                                pet.MyNPC.enabled = true;
                                DirectCompanion(pet, caster, foe, 0, ranged: true);
                            }
                            GameData.PlayerControl.CurrentTarget = foe;
                            float started = Time.time;
                            float nextPoison = 0f;
                            int casts = 0;
                            while (Alive(npc) && caster.Alive && Time.time - started < (boss ? 190f : 45f))
                            {
                                GameData.PlayerControl.CurrentTarget = foe;
                                bool healingNeeded = player.CurrentHP < .61f * player.CurrentMaxHP;
                                bool acted = healingNeeded && (FusionGameplay.KrakengardCast(6, 19) || TrySoloSpell(caster, player, healing));
                                if (!acted && pet != null && pet.Alive && pet.MyStats.CurrentHP < .42f * pet.MyStats.CurrentMaxHP)
                                    acted = TrySoloSpell(caster, pet.MyStats, healing);
                                if (!acted && player.CurrentMana < .42f * player.GetCurrentMaxMana())
                                {
                                    GameData.PlayerControl.CurrentTarget = caster;
                                    acted = FusionGameplay.KrakengardCast(19, 19) || FusionGameplay.KrakengardCast(4, 18);
                                }
                                if (!acted)
                                {
                                    GameData.PlayerControl.CurrentTarget = foe;
                                    acted = FusionGameplay.KrakengardCast(8, 19) || FusionGameplay.KrakengardCast(8, 18)
                                        || FusionGameplay.KrakengardCast(19, 18) || FusionGameplay.KrakengardCast(14, 19);
                                }
                                if (!acted && poison != null && Time.time >= nextPoison && caster.MySpells.StartSpell(poison, foe.MyStats))
                                { acted = true; nextPoison = Time.time + 12f; }
                                if (acted || TrySoloSpell(caster, foe.MyStats, direct)) casts++;
                                lowestHealth = Math.Min(lowestHealth, player.CurrentHP);
                                yield return new WaitForSeconds(.45f);
                            }
                            if (Alive(npc))
                            {
                                log($"STALLED {npc.NPCName} · {foe.MyStats.CurrentHP:N0}/{foe.MyStats.CurrentMaxHP:N0} enemy HP · {player.CurrentHP:N0} Druid HP · {player.CurrentMana:N0} mana · {casts} casts.");
                                npc.enabled = false;
                                if (boss || !caster.Alive) break;
                                continue;
                            }
                            var loot = foe.GetComponent<LootTable>();
                            int gold = loot.MyGold;
                            explicitGold += gold;
                            if (boss)
                            {
                                slainBosses.Add(npc.NPCName);
                                bossKills++;
                                bool RealItem(Item item) => item != null && item != GameData.PlayerInv.Empty;
                                var items = loot.ActualDrops.Where(RealItem).ToArray();
                                Check(loot.ActualDrops.Count == loot.ActualDropsQual.Count
                                    && items.Where(DungeonLoot.IsDungeonGear).All(item => !raid && DungeonLoot.Rarity(item) == tier + 1),
                                    $"{npc.NPCName} produced valid boss loot at the active difficulty.");
                                log($"BOSS {npc.NPCName} defeated in {Time.time - started:F1}s · {casts} casts · {gold:N0}g · {string.Join(", ", items.Select(item => item.ItemName))}");
                                if (items.Length > 0 || gold > 0)
                                {
                                    int wallet = GameData.PlayerInv.Gold;
                                    if (!PartyStand(caster, foe.transform.position, foe, 2f))
                                        throw new InvalidOperationException("Could not approach the defeated boss corpse.");
                                    loot.LoadLootTable();
                                    GameData.LootWindow.LootAll();
                                    yield return null;
                                    int remaining = loot.ActualDrops.Count(RealItem);
                                    Check(GameData.PlayerInv.Gold == wallet + gold &&
                                        (items.Length == 0 || remaining < items.Length),
                                        $"Claimed {npc.NPCName}’s native corpse loot ({items.Length - remaining}/{items.Length} items, {GameData.PlayerInv.Gold - wallet}/{gold}g).");
                                    bossItems += items.Length;
                                    bossGold += gold;
                                }
                            }
                            else
                            {
                                defeatedSpawns.Add(key);
                                trashKills++;
                                if (trashKills % 10 == 0) log($"TRASH {trashKills} native kills · dungeon clear {run.Percent}%.");
                            }
                        }
                        int expectedBosses = raid ? raidBossCount : run.Bosses;
                        Check(caster.Alive && bossKills >= expectedBosses && bossItems > 0,
                            $"{area.Name}: solo Druid alive {caster.Alive}, low {lowestHealth:N0} HP, defeated {bossKills}/{expectedBosses} bosses and collected {bossItems} corpse items and {bossGold:N0}g.");
                        if (!raid)
                        {
                            var chest = chestObject.GetValue(null) as GameObject;
                            var contents = (List<(Item Item, int Quality)>)rewards.GetValue(null);
                            Check(run.Complete && run.Percent == 100 && chest && contents.Count > 0
                                && contents.Where(entry => DungeonLoot.IsDungeonGear(entry.Item)).All(entry => DungeonLoot.Rarity(entry.Item) is 1 or 2),
                                $"Krakengard reached {run.BossKills}/{run.Bosses} bosses and 100% clear with {contents.Count} chest rerolls.");
                            GameData.PlayerControl.CurrentTarget = null;
                            GameData.Autoattacking = false;
                            AscendantRealmsPlugin.PositionFixturePlayer(player, chest.transform.position + Vector3.up);
                            foreach (var pause in WaitForSoloPeace()) yield return pause;
                            int wallet = GameData.PlayerInv.Gold, count = contents.Count;
                            long payout = run.GoldRemaining;
                            Check((bool)AccessTools.DeclaredMethod(typeof(DungeonClear), "Open").Invoke(null, null),
                                $"Opened the coffer (combat {GameData.InCombat}, threat {caster.UnderThreat}, distance {Vector3.Distance(caster.transform.position, chest.transform.position):F1}m).");
                            Check(payout == explicitGold / 2 && (bool)AccessTools.DeclaredMethod(typeof(DungeonClear), "TakeGold").Invoke(null, null)
                                && GameData.PlayerInv.Gold == wallet + payout,
                                $"Claimed {payout:N0}g from the coffer.");
                            Check((bool)AccessTools.DeclaredMethod(typeof(DungeonClear), "Take").Invoke(null, new object[] { 0 })
                                && contents.Count == count - 1,
                                $"Claimed a completion chest item and {payout:N0}g, half of {explicitGold:N0}g original corpse gold.");
                            AccessTools.DeclaredMethod(typeof(DungeonClear), "Close").Invoke(null, null);
                        }
                        RestoreLearned();
                        trial?.Dispose();
                        trial = null;
                        GameData.PlayerControl.CurrentTarget = null;
                        GameData.Autoattacking = false;
                        foreach (var pause in WaitForSoloPeace()) yield return pause;
                        Check(finder.TryReturn(player, out error), $"Started the finder return from {area.Name} ({error}).");
                        foreach (var step in AscendantRealmsPlugin.WaitForTravelFixture(origin)) yield return step;
                        player = GameData.PlayerStats;
                        Check(Vector3.Distance(player.Myself.transform.position, departure) < 10f, $"Returned to the original departure after {area.Name}.");
                    }
                    finally
                    {
                        RestoreLearned();
                        trial?.Dispose();
                        GameData.PlayerControl.Sitting = false;
                        foreach (var npc in paused) if (npc) npc.enabled = true;
                        Time.timeScale = speed;
                    }

                    void RestoreLearned()
                    {
                        if (!useDruidTrialSpells || !caster || caster.MySpells == null) return;
                        caster.MySpells.KnownSpells.Clear();
                        caster.MySpells.KnownSpells.AddRange(learned);
                    }
                }
            }
            finally
            {
                Time.timeScale = speed;
                if (GameData.PlayerStats?.Myself != null) GameData.PlayerStats.Myself.Invulnerable = originalInvulnerability;
                var heroic = HeroicProgression.Connect(out _);
                if (heroic != null && heroic.Difficulty != originalTier && GameData.PlayerStats != null && !GameData.Zoning)
                    heroic.ChangeTier(GameData.PlayerStats, originalTier);
            }
        }

        private static bool TrySoloSpell(Character caster, Stats target, IEnumerable<Spell> spells)
        {
            var control = GameData.PlayerControl;
            control.CurrentTarget = target.Myself;
            foreach (var spell in spells)
                if (caster.MySpells.StartSpell(spell, target)) return true;
            return false;
        }

        private static IEnumerable<object> WaitForSoloPeace()
        {
            float timeout = Time.time + 24f;
            while (GameData.InCombat && Time.time < timeout) yield return new WaitForSeconds(.35f);
        }
    }
}
#endif
