#if PALADIN_FIXTURE
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using UnityEngine.AI;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private static Stats liveManaDruid;
        private static Action<Stats, string, int> observePaladinMana;
        private static void KeepLiveManaPool(Stats __instance, ref int ___CurrentMaxMana)
        {
            if (__instance == liveManaDruid) ___CurrentMaxMana = 8000;
        }

        private IEnumerable<object> CompareLiveDruidMana(Stats player)
        {
            const int pool = 8000;
            const float limit = 150f;
            bool paladin = IsPaladin(player);
            bool stagedBalance = !paladin && Environment.GetEnvironmentVariable("AR_STAGED_MANA_BALANCE") == "1";
            var profile = HeroicProgression.Connect(out string status);
            RequirePaladinTest(profile != null && profile.EnsureProfile(player), "Loaded the isolated Heroic profile " + status);
            int priorTier = profile.Difficulty;
            if (priorTier != 10) RequirePaladinTest(profile.ChangeTier(player, 10), "Started Heroic Tier 10");
            RequirePaladinTest(HeroicRewards.ActiveTier == 10, "Heroic Tier 10 is active");

            var owner = player.Myself;
            Vector3 home = owner.transform.position;
            var control = GameData.PlayerControl;
            var candidates = UnityEngine.Object.FindObjectsOfType<NPC>().Select(AsCharacter)
                .Where(enemy => enemy != null && enemy.IsAliveForFixture(owner) && enemy.MyStats.Level >= 33
                    && enemy.MyStats.CurrentMaxHP > 85000)
                .OrderBy(enemy => Vector3.Distance(owner.transform.position, enemy.transform.position)).ToArray();
            var mobs = candidates.Where(enemy => enemy.MyStats.MyName == "Faceless Necromancer" && enemy.MyStats.Level == 35).Take(2)
                .Concat(candidates.Where(enemy => enemy.MyStats.MyName == "Deadweb Spider" && enemy.MyStats.Level == 33).Take(1))
                .ToArray();
            RequirePaladinTest(mobs.Length == 3, "Found three living, high-HP native Heroic mobs");
            var location = mobs[0].transform.position;
            Vector3 stand = default;
            bool found = false;
            for (int angle = 0; angle < 360; angle += 30)
            {
                if (!NavMesh.SamplePosition(location + Quaternion.Euler(0, angle, 0) * Vector3.forward * 3f,
                    out var spot, 1f, NavMesh.AllAreas)) continue;
                owner.transform.position = spot.position + Vector3.up * .2f;
                Physics.SyncTransforms();
                if (!Visible(mobs[0])) continue;
                stand = owner.transform.position;
                found = true;
                break;
            }
            RequirePaladinTest(found, "Found a position with line of sight to the benchmark mob");

            var maxRanks = profile.Abilities(player, false).ToArray();
            var ranks = (Dictionary<string, int>)AccessTools.Field(profile.Provider, "PurchasedAARanks").GetValue(null);
            var savedRanks = ranks.ToArray();
            var originalLedger = ledger;
            var originalMastery = currentMastery;
            var atlasField = AccessTools.Field(typeof(WorldrootGameplay), "store");
            var originalAtlas = atlasField.GetValue(worldroot);
            var allocated = new GrandAtlas(paladin);
            allocated.SetBudget(GrandAtlas.Cap);
            if (!paladin)
            {
                foreach (int branch in new[] { 19, 8, 4, 0, 3, 1, 16, 7 })
                    for (int node = 0; node < GrandAtlas.NodeCount; node++) allocated.BuyPath(branch, node);
                RequirePaladinTest(allocated.Spent == GrandAtlas.Cap, "Prepared the same legal 256-point mana build as the audit");
            }
            else
                foreach (var art in PaladinPrototypeArts)
                    RequirePaladinTest(allocated.BuyPath(PaladinConstellations.ArtBranch(art), PaladinConstellations.ArtNode),
                        $"Prepared the shared Atlas path to {PaladinArtName(art)}");

            var inventory = GameData.PlayerInv;
            var main = inventory.EquipmentSlots.First(slot => EquipmentSlotType(slot) == Item.SlotType.Primary);
            var off = inventory.EquipmentSlots.First(slot => EquipmentSlotType(slot) == Item.SlotType.Secondary);
            (Item Item, int Rank) originalMain = (main.MyItem, main.Quantity), originalOff = (off.MyItem, off.Quantity);
            object burstState = null;
            PropertyInfo burstRank = null;
            var burstValues = new List<(PropertyInfo Property, object Value)>();
            bool useDruidAA = !paladin && Environment.GetEnvironmentVariable("AR_LIVE_MANA_SURGE") == "1";

            var offense = new[] { (3, 19), (1, 19), (16, 19) };
            var support = new[] { (19, 19), (4, 18) };
            var mobState = mobs.Select(enemy => (Enemy: enemy, Position: enemy.transform.position,
                Health: enemy.MyStats.CurrentHP, Aggro: enemy.MyNPC.CurrentAggroTarget)).ToArray();
            var excluded = UnityEngine.Object.FindObjectsOfType<NPC>().Where(npc => npc.enabled && !npc.SimPlayer
                && !mobs.Any(enemy => enemy.MyNPC == npc)).ToArray();
            var harmony = new Harmony("ascendant.fixture.live-mana");
            string scratch = PaladinFixtureOutput + ".live-mana";
            var fillers = stagedBalance ? SpellConstellations.CatalogForClass(player.CharacterClass)
                .Where(spell => spell.SpellName == "Magic Bolt" || spell.SpellName == "Weak Poison").ToArray() : Array.Empty<Spell>();
            float speed = Time.timeScale;
            bool invulnerable = owner.Invulnerable;
            int originalMana = player.CurrentMana;
            try
            {
                File.WriteAllText(scratch + ".atlas", "AscendantRealms atlas v4\nxp:" + GrandAtlas.MaxAtlasXp + "\n"
                    + string.Concat(allocated.OrderedAllocations.Select(node => $"{node.Branch}:{node.Node}\n")));
                atlasField.SetValue(worldroot, new AtlasStore(scratch + ".atlas", paladin));
                File.WriteAllLines(scratch + ".spellxp", new[] { "AscendantRealms spell mastery v15", "0\t1\t0",
                    $"{CosmicBalanceMasteryKey}\t144655000\t0\t0\t1020500\t30\t0\t735500",
                    $"{AbilityKey(4, 18)}\t144655000\t0\t0\t1020500\t30\t0\t0" }
                    .Concat(fillers.Select(spell => $"{MasteryKey(spell)}\t144675000\t0\t0\t0\t0\t0\t0")));
                currentMastery = new SpellMasteryBook(scratch + ".spellxp");
                ledger = new FusionLedger(scratch + ".fusion");
                foreach (var spell in fillers) PrepareManaTrialFusion(SpellKey(spell), spell.SpellName);
                Spell moonBolt = null, moonburst = null;
                HeroicProgression.Ability burst = null;
                if (paladin)
                {
                    var sword = inventory.StoredSlots.First(slot => slot.MyItem != null
                        && slot.MyItem.ThisWeaponType == Item.WeaponType.TwoHandMelee);
                    (main.MyItem, main.Quantity) = (sword.MyItem, sword.Quantity);
                    (off.MyItem, off.Quantity) = (inventory.Empty, 1);
                    inventory.UpdatePlayerInventory();
                    RequirePaladinTest(HasPaladinTwoHander, "Equipped the test Paladin two-hander for Verdict");
                    var catalog = SpellConstellations.CatalogForClass(player.CharacterClass);
                    moonBolt = catalog.Single(spell => spell.SpellName == "Moon Bolt II");
                    moonburst = catalog.Single(spell => spell.SpellName == "Moonburst");
                    foreach (var art in PaladinPrototypeArts)
                    {
                        PrepareManaTrialFusion(PaladinKey(art), PaladinArtName(art));
                    }
                    foreach (var spell in new[] { moonBolt, moonburst }) PrepareManaTrialFusion(SpellKey(spell), spell.SpellName);
                }
                if (paladin || useDruidAA)
                {
                    string name = paladin ? "Burst of Mana" : HeroicCombatCaps.SurgeOfMana;
                    burst = profile.Abilities(player, true).Single(aa => aa.Name == name);
                    var instance = AccessTools.Property(profile.Provider, "Instance").GetValue(null);
                    burstState = AccessTools.Method(profile.Provider, "GetActivatedAAState", new[] { typeof(string) })
                        .Invoke(instance, new object[] { burst.Name });
                    foreach (var property in burstState.GetType().GetProperties().Where(property => property.CanRead && property.CanWrite))
                        burstValues.Add((property, property.GetValue(burstState)));
                    burstRank = AccessTools.Property(burstState.GetType(), "PurchasedRank");
                    burstRank.SetValue(burstState, burst.MaxRank);
                    burst = profile.Abilities(player, true).Single(aa => aa.Name == burst.Name);
                    PaladinLog($"{name} | {burst.Description} | rank {burst.Rank}");
                }
                if (!paladin) foreach (var (branch, node) in offense.Concat(support))
                {
                    string key = AbilityKey(branch, node);
                    PrepareManaTrialFusion(key, GrandAtlas.Name(branch, node));
                }
                ranks.Clear();
                foreach (var aa in maxRanks) ranks[aa.Name] = aa.MaxRank;
                liveManaDruid = player;
                harmony.Patch(AccessTools.DeclaredMethod(typeof(Stats), nameof(Stats.CalcStats)),
                    postfix: PatchMethod(nameof(KeepLiveManaPool)));
                player.CalcStats();
                RequirePaladinTest(player.GetCurrentMaxMana() == pool && (paladin || CosmicCastMasteryMana() == 785),
                    paladin ? "8,000 starting mana, max passive AAs, and the playable Paladin Atlas"
                            : "8,000 starting mana, all passive AAs, and 30 full skill rebirths on the mana tools");
                PaladinLog("MOBS | " + string.Join(" | ", mobs.Select(mob => $"{mob.MyStats.MyName} Lv{mob.MyStats.Level} {mob.MyStats.CurrentMaxHP} HP")));
                foreach (var npc in excluded) npc.enabled = false;
                owner.Invulnerable = true;
                Time.timeScale = 4f;
                var groupSizes = Environment.GetEnvironmentVariable("AR_LIVE_MANA_GROUP_ONLY") == "1"
                    ? new[] { 3 } : new[] { 1, 3 };
                var reportModes = !useDruidAA ? new[] { 0, 1 }
                    : Environment.GetEnvironmentVariable("AR_LIVE_MANA_SURGE_ONLY") == "1" ? new[] { 2 } : new[] { 0, 1, 2 };
                foreach (int count in groupSizes)
                foreach (int mode in reportModes)
                {
                    bool restore = mode > 0;
                    ClearPendingKeystoneCast();
                    timed.Clear();
                    abilityCooldown.Clear();
                    boons.Clear();
                    lunarCycle = default;
                    nextAbility = 0;
                    player.CurrentMana = pool;
                    owner.transform.position = stand;
                    player.Stunned = false;
                    ResetPaladinRuntime();
                    if (burstState != null)
                    {
                        foreach (var value in burstValues) value.Property.SetValue(burstState, value.Value);
                        burstRank.SetValue(burstState, burst.MaxRank);
                    }
                    control.CurrentTarget = mobs[0];
                    for (int index = 0; index < mobs.Length; index++)
                    {
                        var enemy = mobs[index];
                        var agent = enemy.GetComponent<NavMeshAgent>();
                        var destination = index < count ? location + index * 1.2f * Vector3.right : mobState[index].Position;
                        if (NavMesh.SamplePosition(destination, out var spot, 2f, NavMesh.AllAreas) && agent != null && agent.enabled)
                            agent.Warp(spot.position);
                        enemy.MyStats.CurrentHP = enemy.MyStats.CurrentMaxHP;
                        enemy.MyNPC.enabled = index < count;
                        enemy.MyNPC.CurrentAggroTarget = index < count ? owner : null;
                        if (index < count) enemy.MyNPC.AggroTable.Add(new AggroSlot(owner, 5000));
                    }
                    Physics.SyncTransforms();
                    if (paladin)
                    {
                        foreach (var step in MeasurePaladinManaFight(player, profile, burst, mobs.Take(count).ToArray(),
                            stand, count == 1 ? moonBolt : moonburst, restore, pool, limit))
                            yield return step;
                        continue;
                    }

                    var used = new Dictionary<(int, int), int>();
                    int spent = 0, minimum = pool;
                    int combatSamples = 0, samples = 0;
                    int surgeUses = 0, surgeMana = 0;
                    float nextSurge = 0f;
                    int fillerCasts = 0, fillerSpent = 0;
                    float nextFiller = 0f;
                    var damaged = new HashSet<Character>();
                    ObserveKeystoneManaSpend = (branch, node, stats, before, after) =>
                    {
                        if (stats != player) return;
                        var key = (branch, node);
                        used.TryGetValue(key, out int times);
                        used[key] = times + 1;
                        spent += before - after;
                        minimum = Math.Min(minimum, after);
                    };
                    float start = Time.time, blocked = float.NaN;
                    while (Time.time - start < limit)
                    {
                        if (HeroicRewards.ActiveTier != 10) throw new InvalidOperationException("Heroic Tier 10 changed mid-fight.");
                        if ((owner.transform.position - stand).sqrMagnitude > .5f) owner.transform.position = stand;
                        var primary = mobs.Take(count).FirstOrDefault(enemy => enemy.Alive && Visible(enemy));
                        if (primary == null) throw new InvalidOperationException("The trial lost line of sight to all surviving enemies.");
                        control.CurrentTarget = primary;
                        foreach (var mob in mobs.Take(count).Where(enemy => enemy.MyStats.CurrentHP < enemy.MyStats.CurrentMaxHP)) damaged.Add(mob);
                        if (GameData.InCombat) combatSamples++;
                        samples++;
                        if (mode == 2 && pool - player.CurrentMana >= 1600 && Time.time >= nextSurge)
                        {
                            nextSurge = Time.time + 1f;
                            int before = player.CurrentMana;
                            if (profile.Activate(player, burst))
                            {
                                surgeUses++;
                                surgeMana += Math.Max(0, player.CurrentMana - before);
                            }
                        }
                        bool Ready((int Branch, int Node) key) => !abilityCooldown.TryGetValue(AbilityKey(key.Branch, key.Node), out float ready)
                            || Time.time >= ready;
                        int Cost((int Branch, int Node) key) => EffectiveKeystoneMana(key.Branch, key.Node, 10, player.Level, player);
                        if (!pendingKeystoneCast.HasValue && CanCastKeystone(player) && Time.time >= nextAbility)
                        {
                            bool cast = false;
                            if (restore)
                                foreach (var key in support)
                                {
                                    int threshold = key.Item1 == 19 ? 2500 : 800;
                                    if (pool - player.CurrentMana < threshold || player.CurrentMana < Cost(key) || !Ready(key)) continue;
                                    if (CastAbility(key.Item1, key.Item2)) { cast = true; break; }
                                }
                            if (!cast)
                                foreach (var key in offense)
                                {
                                    if (!Ready(key)) continue;
                                    if (player.CurrentMana < Cost(key))
                                    {
                                        if (float.IsNaN(blocked)) blocked = Time.time - start;
                                        continue;
                                    }
                                    if (CastAbility(key.Item1, key.Item2)) break;
                                }
                        }
                        if (fillers.Length > 0 && !pendingKeystoneCast.HasValue && CanCastKeystone(player) && Time.time >= nextFiller)
                        {
                            var filler = fillers[fillerCasts % fillers.Length];
                            if (player.CurrentMana >= WorldrootGameplay.EffectiveCastingMana(filler, player))
                            {
                                nextFiller = Time.time + 4f;
                                int previousMana = player.CurrentMana;
                                ResolveManaTestSpell(player, filler, primary);
                                int cost = previousMana - player.CurrentMana;
                                if (cost > 0)
                                {
                                    fillerCasts++;
                                    fillerSpent += cost;
                                    minimum = Math.Min(minimum, player.CurrentMana);
                                }
                            }
                        }
                        yield return null;
                    }
                    RequirePaladinTest(used.Keys.Any(key => offense.Contains(key)) && damaged.Count == count,
                        $"Paid offensive casts hit all {count} intended Heroic enemies");
                    int attacks = offense.Sum(key => used.TryGetValue(key, out int n) ? n : 0);
                    int cosmic = used.TryGetValue(support[0], out int c) ? c : 0;
                    int lunar = used.TryGetValue(support[1], out int l) ? l : 0;
                    PaladinLog($"LIVE MANA|{count}|{restore}|{(float.IsNaN(blocked) ? $"over {limit:0}" : blocked.ToString("0.0"))}|{attacks}|{cosmic}|{lunar}|{spent}|{minimum}|{player.CurrentMana}|{combatSamples * 100f / samples:0.#}%");
                    if (stagedBalance) RequirePaladinTest(fillerCasts > 0,
                        $"LIVE FILLERS | {count} enemies | mana tools {restore} | {fillerCasts} +10 filler casts | {fillerSpent} mana spent");
                    if (mode == 1) RequirePaladinTest(cosmic > 0 && lunar > 0, "Mana-support run cast both restore spells");
                    if (mode == 2)
                    {
                        PaladinLog($"DRUID SURGE | {count} targets | {surgeUses} activations | {surgeMana} mana restored");
                        RequirePaladinTest(surgeUses > 0 && surgeMana > 0, "Activated the installed Surge of Mana AA in combat");
                    }
                    yield return null;
                }
            }
            finally
            {
                ObserveKeystoneManaSpend = null;
                observePaladinMana = null;
                Time.timeScale = speed;
                foreach (var npc in excluded) if (npc != null) npc.enabled = true;
                foreach (var (enemy, position, health, aggro) in mobState)
                    if (enemy != null && enemy.Alive)
                    {
                        enemy.MyNPC.enabled = true;
                        enemy.MyNPC.CurrentAggroTarget = aggro;
                        enemy.MyStats.CurrentHP = health;
                        var agent = enemy.GetComponent<NavMeshAgent>();
                        if (agent != null && agent.enabled) agent.Warp(position);
                    }
                harmony.UnpatchSelf();
                liveManaDruid = null;
                ranks.Clear();
                foreach (var pair in savedRanks) ranks[pair.Key] = pair.Value;
                ledger = originalLedger;
                currentMastery = originalMastery;
                if (burstState != null)
                    foreach (var value in burstValues) value.Property.SetValue(burstState, value.Value);
                atlasField.SetValue(worldroot, originalAtlas);
                if (paladin)
                {
                    (main.MyItem, main.Quantity) = originalMain;
                    (off.MyItem, off.Quantity) = originalOff;
                    inventory.UpdatePlayerInventory();
                }
                owner.Invulnerable = invulnerable;
                owner.transform.position = home;
                ClearPendingKeystoneCast();
                ResetPaladinRuntime();
                timed.Clear();
                abilityCooldown.Clear();
                boons.Clear();
                if (priorTier != profile.Difficulty) profile.ChangeTier(player, priorTier);
                player.CalcStats();
                player.CurrentMana = Math.Min(originalMana, player.GetCurrentMaxMana());
                foreach (var suffix in new[] { ".atlas", ".spellxp", ".spellxp.lock", ".fusion", ".fusion.lock" }) File.Delete(scratch + suffix);
            }
        }

        private void PrepareManaTrialFusion(string key, string name)
        {
            if (!ledger.AddCopies(key, FusionLedger.CopyLimit(key)) || !ledger.UpgradeAll(key) || ledger.Rank(key) != 10)
                throw new InvalidOperationException($"Could not prepare {name} at +10.");
        }

        private IEnumerable<object> MeasurePaladinManaFight(Stats player, HeroicProgression profile, HeroicProgression.Ability burst,
            Character[] enemies, Vector3 stand, Spell filler, bool restore, int pool, float limit)
        {
            var owner = player.Myself;
            var control = GameData.PlayerControl;
            var used = new Dictionary<string, int>();
            var damaged = new HashSet<Character>();
            int spent = 0, minimum = pool, burstUses = 0, burstMana = 0, samples = 0, inCombat = 0;
            int targetIndex = 0;
            float start = Time.time, blocked = float.NaN, nextNative = 0f, nextBurst = 0f;
            observePaladinMana = (stats, key, cost) =>
            {
                if (stats != player || cost <= 0) return;
                used.TryGetValue(key, out int times);
                used[key] = times + 1;
                spent += cost;
                minimum = Math.Min(minimum, player.CurrentMana);
            };
            while (Time.time - start < limit)
            {
                if (HeroicRewards.ActiveTier != 10) throw new InvalidOperationException("Heroic Tier 10 changed mid-fight.");
                if ((owner.transform.position - stand).sqrMagnitude > .5f) owner.transform.position = stand;
                var targets = enemies.Where(enemy => enemy.Alive && Visible(enemy)).ToArray();
                if (targets.Length == 0) throw new InvalidOperationException("The trial lost all targets.");
                var target = targets[targetIndex % targets.Length];
                control.CurrentTarget = target;
                foreach (var enemy in enemies.Where(enemy => enemy.MyStats.CurrentHP < enemy.MyStats.CurrentMaxHP)) damaged.Add(enemy);
                samples++;
                if (GameData.InCombat) inCombat++;
                minimum = Math.Min(minimum, player.CurrentMana);
                if (restore && pool - player.CurrentMana >= 1600 && Time.time >= nextBurst)
                {
                    nextBurst = Time.time + 1f;
                    int before = player.CurrentMana;
                    if (profile.Activate(player, burst))
                    {
                        burstUses++;
                        burstMana += Math.Max(0, player.CurrentMana - before);
                    }
                }
                if (!paladinCast.HasValue && CanCastKeystone(player) && Time.time >= nextAbility)
                {
                    bool casting = false;
                    foreach (var art in new[] { PaladinArt.Syzygy, PaladinArt.Verdict })
                    {
                        if (PaladinCooldownRemaining(art) > 0 || art == PaladinArt.Syzygy && !HasPaladinMark(target)
                            || art == PaladinArt.Verdict && !Near(owner, target, 4f)) continue;
                        if (player.CurrentMana < PaladinMana(art, 10, player))
                        {
                            if (float.IsNaN(blocked)) blocked = Time.time - start;
                            continue;
                        }
                        if (CastPaladinArt(art)) { casting = true; break; }
                    }
                    if (!casting && Time.time >= nextNative)
                    {
                        int cost = WorldrootGameplay.CastingManaAtRank(filler, player, 10);
                        nextNative = Time.time + .5f;
                        if (player.CurrentMana < cost)
                        {
                            if (float.IsNaN(blocked)) blocked = Time.time - start;
                        }
                        else if (owner.MySpells.StartSpell(filler, target.MyStats))
                        {
                            nextNative = Time.time + Mathf.Max(3f, UtilityIndividualRecovery(filler.Cooldown, filler, player)
                                + filler.SpellChargeTime / 60f);
                            if (enemies.Length > 1) targetIndex++;
                        }
                    }
                }
                yield return null;
            }
            observePaladinMana = null;
            RequirePaladinTest(damaged.Count == enemies.Length && used.ContainsKey(PaladinKey(PaladinArt.Verdict))
                && used.ContainsKey(PaladinKey(PaladinArt.Syzygy)) && used.ContainsKey(SpellKey(filler)),
                $"The Paladin damaged all {enemies.Length} real enemies and paid for both keystones and {filler.SpellName}");
            if (restore) RequirePaladinTest(burstUses > 0, "Activated the installed Burst of Mana AA in combat");
            PaladinLog($"PALADIN MANA|{enemies.Length}|{restore}|{(float.IsNaN(blocked) ? $"over {limit:0}" : blocked.ToString("0.0"))}"
                + $"|{used[PaladinKey(PaladinArt.Verdict)]}|{used[PaladinKey(PaladinArt.Syzygy)]}"
                + $"|{used[SpellKey(filler)]}|{burstUses}|{burstMana}|{spent}|{minimum}|{player.CurrentMana}|{inCombat * 100f / samples:0.#}%");
        }
    }
}
#endif
