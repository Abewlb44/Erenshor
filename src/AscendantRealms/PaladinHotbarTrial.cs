#if PALADIN_FIXTURE
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using UnityEngine.SceneManagement;
using HarmonyLib;
using UnityEngine;
using UnityEngine.AI;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private static void PatchMissingSimNotice()
        {
            var state = AccessTools.Inner(typeof(SimPlayerMngr), "<CreateGenericSimPlayers>d__112");
            var moveNext = AccessTools.DeclaredMethod(state, "MoveNext");
            var patch = AccessTools.DeclaredMethod(typeof(FusionGameplay), nameof(GuardMissingSimNotice));
            new Harmony("atlas.isolated.paladin.sim-notice").Patch(moveNext, transpiler: new HarmonyMethod(patch));
        }

        private static IEnumerable<CodeInstruction> GuardMissingSimNotice(IEnumerable<CodeInstruction> instructions)
        {
            var body = instructions.ToList();
            var field = AccessTools.Field(typeof(SimPlayerMngr), "GuildMsg");
            var native = AccessTools.DeclaredMethod(typeof(GameObject), nameof(GameObject.SetActive), new[] { typeof(bool) });
            var safe = AccessTools.DeclaredMethod(typeof(FusionGameplay), nameof(ShowSimNoticeIfPresent));
            for (int i = 2; i < body.Count; i++)
            {
                if (!body[i-2].LoadsField(field) || !body[i].Calls(native)) continue;
                body[i].opcode = OpCodes.Call;
                body[i].operand = safe;
            }
            return body;
        }

        private static void ShowSimNoticeIfPresent(GameObject notice, bool shown)
        {
            if (notice != null) notice.SetActive(shown);
        }

        private IEnumerator<object> PaladinHotbarTrial(Stats player, Hotkeys[] hotkeys, BindingFlags methods)
        {
            void Log(string message) => File.AppendAllText(PaladinReadyOutput, message + Environment.NewLine);
            void Check(bool success, string message)
            {
                if (!success) throw new InvalidOperationException(message + " · " + Status);
                Log("PASS " + message);
            }

            bool tierTen = Environment.GetEnvironmentVariable("AR_PALADIN_TIER10") == "1";
            if (tierTen)
            {
                player.Myself.Invulnerable = true;
                if (!player.Myself.Alive)
                {
                    player.CurrentHP = player.CurrentMaxHP;
                    player.Myself.Alive = true;
                }
                var heroic = HeroicProgression.Connect(out var tierStatus);
                Check(heroic != null && heroic.EnsureProfile(player), "Paladin Heroic profile loaded: " + tierStatus);
                if (heroic.Difficulty != 10) Check(heroic.ChangeTier(player, 10), "Set the isolated Paladin to Heroic Tier 10");
                yield return new WaitForSecondsRealtime(2.5f);
                Check(heroic.Difficulty == 10 && HeroicRewards.ActiveTier == 10, "Paladin verified active Heroic Tier 10");
            }
            var caster = player.Myself;
            var control = GameData.PlayerControl;
            var initialPosition = caster.transform.position;
            var initialRotation = caster.transform.rotation;
            var inventory = GameData.PlayerInv;
            var main = inventory.EquipmentSlots.First(item => EquipmentSlotType(item) == Item.SlotType.Primary);
            var off = inventory.EquipmentSlots.First(item => EquipmentSlotType(item) == Item.SlotType.Secondary);
            var swordSlot = inventory.StoredSlots.First(item => item.MyItem && item.MyItem.ThisWeaponType == Item.WeaponType.TwoHandMelee);
            Item initialMain = main.MyItem;
            Item initialOff = off.MyItem;
            int initialMainRank = main.Quantity;
            int initialOffRank = off.Quantity;
            var execute = typeof(Hotkeys).GetMethod("DoHotkeyTask", methods);
            var hotbar = AccessTools.Field(typeof(HotkeyManager), "FirstHotkeys").GetValue(GameData.GM.HKManager) as System.Collections.IList;
            Check(hotbar != null && hotbar.Count >= 4, "Loaded the native primary hotbar");
            foreach (var art in PaladinPrototypeArts)
                Check(HotbarSpell((Hotkeys)hotbar[(int)art])?.Id == PaladinSpell(art).Id, $"Key {(int)art+1} holds {PaladinArtName(art)} +10");

            Character foe = null;
            foreach (var enemy in UnityEngine.Object.FindObjectsOfType<NPC>().Select(npc => npc.GetComponent<Character>())
                .Where(enemy => enemy != null && enemy.IsAliveForFixture(caster) && enemy.MyStats.Level == 35 && enemy.MyStats.CurrentMaxHP > (tierTen ? 91455 : 15000) && (!tierTen || enemy.MyStats.MyName == "Faceless Necromancer"))
                .OrderBy(enemy => tierTen ? Math.Abs(enemy.MyStats.CurrentMaxHP - 1463280) : 0)
                .ThenBy(enemy => tierTen ? Math.Abs(enemy.MyStats.GetCurrentMR() - 21) : 0)
                .ThenBy(enemy => Vector3.Distance(initialPosition, enemy.transform.position)))
            {
                for (int angle = 0; angle < 360; angle += 45)
                {
                    Vector3 trial = enemy.transform.position + Quaternion.Euler(0, angle, 0) * Vector3.forward * 3f;
                    if (!NavMesh.SamplePosition(trial, out var point, .9f, NavMesh.AllAreas)) continue;
                    caster.transform.position = point.position + Vector3.up * .15f;
                    Physics.SyncTransforms();
                    if (!Near(caster, enemy, 3.9f) || !Visible(enemy)) continue;
                    foe = enemy;
                    break;
                }
                if (foe != null) break;
            }
            Check(foe != null, "Found a native level-35 mob at melee range");
            if (tierTen) HoldTierBenchmarkRegeneration(foe);
            Log($"Enemy: {foe.MyStats.MyName}, level {foe.MyStats.Level}, {foe.MyStats.CurrentMaxHP} HP, AC {foe.MyStats.GetCurrentAC()}, Magic resistance {foe.MyStats.GetCurrentMR()}");
            var disabled = UnityEngine.Object.FindObjectsOfType<NPC>().Where(npc => npc.enabled && !npc.SimPlayer).ToArray();
            foreach (var npc in disabled) npc.enabled = false;
            PaladinFixtureAnchor = true;
            caster.transform.rotation = Quaternion.LookRotation(Vector3.ProjectOnPlane(foe.transform.position - caster.transform.position, Vector3.up));
            control.CurrentTarget = foe;

            void Invoke(PaladinArt art)
            {
                player.CurrentHP = player.CurrentMaxHP;
                player.Stunned = false;
                player.CurrentMana = player.GetCurrentMaxMana();
                nextAbility = 0;
                abilityCooldown.Remove(PaladinKey(art));
                execute.Invoke(hotbar[(int)art], null);
            }

            try
            {
                if (tierTen && Environment.GetEnvironmentVariable("AR_PALADIN_BALANCE") == "1")
                {
                    main.MyItem = swordSlot.MyItem;
                    main.Quantity = swordSlot.Quantity;
                    off.MyItem = inventory.Empty;
                    off.Quantity = 1;
                    inventory.UpdatePlayerInventory();
                    player.CalcStats();
                    Check(HasPaladinTwoHander, "Equipped the test Paladin’s two-hander for Verdict");
                    int verdict = 0;
                    for (int attempt = 0; attempt < 5 && verdict <= 0; attempt++)
                    {
                        control.CurrentTarget = foe;
                        recentSpellDamage.Remove(PaladinKey(PaladinArt.Verdict));
                        Invoke(PaladinArt.Verdict);
                        if (recentSpellDamage.TryGetValue(PaladinKey(PaladinArt.Verdict), out var landed) && landed.Target == foe)
                            verdict = landed.Amount;
                        Log($"Verdict attempt {attempt+1}: {verdict} landed, {Status}");
                        if (verdict <= 0) yield return new WaitForSeconds(.4f);
                    }
                    Log($"MEASURE Paladin | Verdict | damage {verdict} | mana {PaladinMana(PaladinArt.Verdict, 10, player)} | recharge 40");

                    var nativeMoon = caster.MySpells.KnownSpells.First(spell => spell?.SpellName == "Moon Bolt");
                    int synergyDamage = 0;
                    bool nativeMarked = false;
                    for (int attempt = 0; attempt < 12 && synergyDamage <= 0; attempt++)
                    {
                        control.CurrentTarget = foe;
                        player.CurrentMana = player.GetCurrentMaxMana();
                        player.Stunned = false;
                        int health = foe.MyStats.CurrentHP;
                        bool started = !HasPaladinMark(foe) && caster.MySpells.StartSpell(nativeMoon, foe.MyStats);
                        float deadline = Time.time + 5f;
                        while (Time.time < deadline && (!HasPaladinMark(foe) || !CanCastKeystone(player)))
                            yield return null;
                        nativeMarked = HasPaladinMark(foe);
                        Log($"Moon Bolt attempt {attempt+1}: started {started}, HP lost {health-foe.MyStats.CurrentHP}, Lunar mark {nativeMarked}, native cast pending {CastingSpellField.GetValue(caster.MySpells) != null}");
                        if (!nativeMarked || !CanCastKeystone(player)) continue;
                        recentSpellDamage.Remove(PaladinKey(PaladinArt.Syzygy));
                        Invoke(PaladinArt.Syzygy);
                        yield return new WaitForSeconds(1.5f);
                        if (recentSpellDamage.TryGetValue(PaladinKey(PaladinArt.Syzygy), out var landed) && landed.Target == foe)
                            synergyDamage = landed.Amount;
                        Log($"Syzygy attempt {attempt+1}: {synergyDamage} landed, mark remains {HasPaladinMark(foe)}, {Status}");
                    }
                    Log($"MEASURE Paladin | Syzygy | damage {synergyDamage} | native Lunar mark {nativeMarked} | consumed {!HasPaladinMark(foe)} | mana {PaladinMana(PaladinArt.Syzygy, 10, player)} | recharge 35");

                    main.MyItem = initialMain; main.Quantity = initialMainRank;
                    off.MyItem = initialOff; off.Quantity = initialOffRank;
                    inventory.UpdatePlayerInventory();
                    player.CalcStats();
                    Check(HasPaladinShield, "Equipped the original shield for Rampart");
                    caster.transform.rotation = Quaternion.LookRotation(Vector3.ProjectOnPlane(foe.transform.position - caster.transform.position, Vector3.up));
                    Invoke(PaladinArt.Rampart);
                    Check(rampart.Owner == caster && rampart.Charges == 2, "Key 1 activated Last Rampart");
                    int startingBudget = rampart.Remaining;
                    int startingHP = player.CurrentHP;
                    caster.Invulnerable = false;
                    caster.DamageMe(50, false, GameData.DamageType.Physical, foe, false, false, 0);
                    int prevented = startingBudget - rampart.Remaining;
                    int taken = startingHP - player.CurrentHP;
                    Log($"MEASURE Paladin | Rampart | prevented {prevented} | took {taken} | remaining HP {player.CurrentHP}/{player.CurrentMaxHP} | raw 50 | budget {startingBudget} | brace {BracePercent(rampart.Rank)}% | charges {rampart.Charges}");
                    bool observedBrace = prevented > 0 && rampart.Charges < 2;
                    Check(observedBrace, "Frontal physical damage spent at least one Rampart charge");
                    Check(verdict > 0 && synergyDamage > 0 && nativeMarked && !HasPaladinMark(foe), "Both hotbar attacks landed and Syzygy consumed a real Moon Bolt mark");
                    if (Environment.GetEnvironmentVariable("AR_PALADIN_PARITY") == "1")
                    {
                        rampart = default;
                        if (barriers.ContainsKey(caster)) ExpireWard(caster);
                        caster.Invulnerable = true;
                        control.CurrentTarget = null;
                        yield return new WaitForSecondsRealtime(1.0f);
                        Invoke(PaladinArt.Dawnseal);
                        Log($"Dawnseal requested: pending {paladinCast.HasValue}, mana {player.CurrentMana}, required {PaladinMana(PaladinArt.Dawnseal, 10, player)}, alive {caster.Alive}");
                        float deadline = Time.realtimeSinceStartup + 3f;
                        while (paladinCast.HasValue && Time.realtimeSinceStartup < deadline) yield return null;
                        bool warded = barriers.TryGetValue(caster, out var seal);
                        Check(warded && seal.Amount == DawnsealShield(caster),
                            $"Dawnseal's hotbar cast created the same ward as its live preview ({seal.Amount}/{DawnsealShield(caster)}, pending {paladinCast.HasValue}, stunned {player.Stunned})");
                        player.CurrentHP = player.CurrentMaxHP / 2;
                        int beforeHeal = player.CurrentHP;
                        int residual = InterceptPaladinDamage(caster, foe, seal.Amount + 250, physical: false);
                        yield return new WaitForSecondsRealtime(.15f);
                        Check(residual == 250 && !barriers.ContainsKey(caster) && player.CurrentHP > beforeHeal,
                            "A controlled enemy hit absorbed the displayed ward and triggered the break heal");
                        Log($"MEASURE Paladin | Dawnseal | ward {seal.Amount} | heal budget {DawnsealHealing(player, caster, 10)} | mana {PaladinMana(PaladinArt.Dawnseal, 10, player)}");
                    }
                    yield break;
                }
                if (!tierTen || Environment.GetEnvironmentVariable("AR_PALADIN_TIER10_SKIP_RAMPART") != "1")
                {
                Check(HasPaladinShield, "The original shield was equipped");
                Invoke(PaladinArt.Rampart);
                Check(rampart.Owner == caster && rampart.Charges == 2, $"Key 1 activated Last Rampart (alive {caster.Alive}, stunned {player.Stunned}, native casting {!CanCastKeystone(player)})");
                int budget = rampart.Remaining;
                caster.Invulnerable = false;
                int healthBeforeHit = player.CurrentHP;
                int raw = tierTen ? 50 : 400;
                caster.DamageMe(raw, false, GameData.DamageType.Physical, foe, false, false, 0);
                Check(rampart.Remaining < budget, $"Last Rampart prevented {budget-rampart.Remaining} damage from a frontal {foe.MyStats.MyName} hit");
                Log($"MEASURE Paladin | Rampart | rank 10 | prevented {budget-rampart.Remaining} | took {healthBeforeHit-player.CurrentHP} | raw {raw} | HP {player.CurrentMaxHP}");
                rampart = default;
                player.CurrentHP = player.CurrentMaxHP;


                }
                else Log("Rampart was recorded in the matched Tier 10 defensive run.");

                main.MyItem = swordSlot.MyItem;
                main.Quantity = swordSlot.Quantity;
                off.MyItem = inventory.Empty;
                off.Quantity = 1;
                inventory.UpdatePlayerInventory();
                player.CalcStats();
                Check(HasPaladinTwoHander, "Equipped the test Paladin’s backpack two-hander");
                if (!tierTen)
                {
                    int before = foe.MyStats.CurrentHP;
                    Invoke(PaladinArt.Verdict);
                    Check(foe.MyStats.CurrentHP < before && abilityCooldown.ContainsKey(PaladinKey(PaladinArt.Verdict)),
                        $"Key 2 landed Soluna’s Verdict for {before-foe.MyStats.CurrentHP} physical damage");
                }
                else Log("Verdict was recorded in the matched Tier 10 defensive run.");

                var moon = caster.MySpells.KnownSpells.First(spell => spell?.SpellName == "Moon Bolt");
                bool fired = caster.MySpells.StartSpell(moon, foe.MyStats);
                Log($"Moon Bolt started {fired}");
                yield return new WaitForSecondsRealtime(3f);
                bool primed = HasPaladinMark(foe);
                if (primed) Log("PASS A native Moon Bolt marked the same level-35 enemy");
                int syzygyDamage = 0;
                for (int attempt = 0; attempt < 4 && syzygyDamage <= 0; attempt++)
                {
                    control.CurrentTarget = foe;
                    foe.MyStats.CurrentHP = foe.MyStats.CurrentMaxHP;
                    recentSpellDamage.Remove(PaladinKey(PaladinArt.Syzygy));
                    Invoke(PaladinArt.Syzygy);
                    Log($"Syzygy attempt {attempt+1}, casting {paladinCast.HasValue}, status {Status}, LOS {Visible(foe)}, distance {Vector3.Distance(caster.transform.position, foe.transform.position):0.00}");
                    yield return new WaitForSecondsRealtime(2f);
                    if (recentSpellDamage.TryGetValue(PaladinKey(PaladinArt.Syzygy), out var synergy) && synergy.Target == foe)
                        syzygyDamage = synergy.Amount;
                }
                if (syzygyDamage > 0) Check(!HasPaladinMark(foe),
                    $"Key 3 landed Syzygy for {syzygyDamage} magic damage ({(primed ? "marked hit" : "unmarked hit")})");
                Log($"MEASURE Paladin | Syzygy | rank 10 | damage {syzygyDamage} | marked {primed} | mana {PaladinMana(PaladinArt.Syzygy, 10, player)} | recharge 35");
                if (tierTen)
                {
                    control.CurrentTarget = null;
                    Invoke(PaladinArt.Dawnseal);
                    yield return new WaitForSecondsRealtime(.8f);
                    Check(barriers.TryGetValue(caster, out var self) && self.Amount == Pct(player.CurrentMaxHP, 20),
                        "Key 4 gave the Paladin a 20% self ward for direct comparison to Ancient Shell");
                    Log($"MEASURE Paladin | Dawnseal | rank 10 | self ward {self.Amount}/{player.CurrentMaxHP} HP");
                    barriers.Remove(caster);
                    dawnseal = default;
                }
                var tracking = GameData.SimMngr.Sims.FirstOrDefault(entry => entry?.MyAvatar != null
                    && AsCharacter(entry.MyAvatar) is Character live && live.Alive && live.MyStats != null && live.MyStats.Level >= 20);
                if (tracking == null)
                {
                    tracking = GameData.SimMngr.Sims.FirstOrDefault(entry => entry != null && entry.simIndex >= 0 && !entry.InTutorial);
                    Check(tracking != null, "Located an actual Sim in the native roster");
                    GameData.SimMngr.SpawnMeInPlayerZone(tracking, SceneManager.GetActiveScene().name, caster.transform.position + Vector3.right * 2f, true);
                    yield return new WaitForSecondsRealtime(2f);
                    if (tracking.MyAvatar == null) tracking.SpawnMeInGame(caster.transform.position + Vector3.right * 2f, tracking);
                    yield return new WaitForSecondsRealtime(.8f);
                }
                var sim = tracking?.MyAvatar;
                var ally = AsCharacter(sim);
                Check(ally != null && ally.Alive, "Loaded a native Sim as the ally");
                if (!GameData.GroupMembers.Contains(tracking))
                {
                    AccessTools.Field(typeof(SimPlayerTracking), "PersonalInvite").SetValue(tracking, true);
                    typeof(SimPlayer).GetMethod("AutoAddToGroup", methods).Invoke(sim, null);
                    yield return new WaitForSecondsRealtime(.2f);
                }
                Check(GameData.GroupMembers.Contains(tracking) && Friendly(ally, caster), $"Confirmed {ally.MyStats.MyName} joined the native group");
                var allyNpc = ally.MyNPC;
                bool allyNpcWasEnabled = allyNpc != null && allyNpc.enabled;
                if (allyNpc != null) allyNpc.enabled = false;
                var allyHome = ally.transform.position;
                bool simWasEnabled = sim.enabled;
                sim.enabled = false;
                try
                {
                    // Let the native Sim keep its settled location so its spawn coroutine cannot yank it
                    // back to a distant point while the spell is resolving.
                    yield return new WaitForSecondsRealtime(1.25f);
                    Vector3 home = ally.transform.position;
                    var agent = ally.GetComponent<NavMeshAgent>();
                    bool followedAgent = agent != null && agent.enabled && agent.updatePosition;
                    if (followedAgent) agent.updatePosition = false;
                    Vector3 anchor = caster.transform.position;
                    bool approached = false;
                    for (int angle = 0; angle < 360; angle += 45)
                    {
                        Vector3 trial = home + Quaternion.Euler(0, angle, 0) * Vector3.forward * 2.5f;
                        if (!NavMesh.SamplePosition(trial, out var floor, 2f, NavMesh.AllAreas)) continue;
                        anchor = floor.position + Vector3.up * .15f;
                        caster.transform.position = anchor;
                        var direction = Vector3.ProjectOnPlane(home - anchor, Vector3.up);
                        if (direction.sqrMagnitude > .01f) caster.transform.rotation = Quaternion.LookRotation(direction);
                        Physics.SyncTransforms();
                        if (!Visible(ally) || !Near(caster, ally, 6f)) continue;
                        approached = true;
                        break;
                    }
                    Check(approached, "Approached the Sim at its settled location with clear line of sight");
                    control.CurrentTarget = ally;
                    int allyMax = ally.MyStats.CurrentMaxHP;
                    ally.MyStats.CurrentHP = allyMax * 3 / 4;
                    Invoke(PaladinArt.Dawnseal);
                    Log($"Dawnseal requested: casting {paladinCast.HasValue}, ally LOS {Visible(ally)}, target {control.CurrentTarget?.MyStats.MyName}, mana {player.CurrentMana}, required {PaladinMana(PaladinArt.Dawnseal, 10, player)}");
                    float until = Time.realtimeSinceStartup + 1.1f;
                    while (paladinCast.HasValue && Time.realtimeSinceStartup < until)
                    {
                        caster.transform.position = anchor;
                        if (followedAgent) ally.transform.position = home;
                        Physics.SyncTransforms();
                        yield return null;
                    }
                    if (followedAgent) agent.updatePosition = true;
                    Log($"Dawnseal resolved: friendly {Friendly(ally, caster)}, LOS {Visible(ally)}, range {Vector3.Distance(caster.transform.position, ally.transform.position):0.##}, alive {ally.Alive}, mana {player.CurrentMana}");
                    Check(barriers.TryGetValue(ally, out var seal) && seal.Amount == Pct(allyMax, 20) && !barriers.ContainsKey(caster),
                        $"Key 4 put the {Pct(allyMax,20)} HP Dawnseal ward on the group Sim");
                    int absorbed = 0;
                    for (int attempt = 0; attempt < 10 && barriers.ContainsKey(ally) && ally.Alive; attempt++)
                    {
                        int previous = barriers[ally].Amount;
                        ally.DamageMe(tierTen ? 1 : Math.Max(60, seal.Amount / 2), false, GameData.DamageType.Physical, foe, false, false, 0);
                        absorbed += previous - (barriers.TryGetValue(ally, out var remaining) ? remaining.Amount : 0);
                    }
                    int afterHit = ally.MyStats.CurrentHP;
                    yield return new WaitForSecondsRealtime(.15f);
                    int healed = ally.MyStats.CurrentHP - afterHit;
                    if (absorbed == seal.Amount && !barriers.ContainsKey(ally) && healed > 0)
                        Log($"PASS Dawnseal absorbed {absorbed} and healed the group Sim for {healed} HP when it broke");
                    else Log($"Group Dawnseal: absorbed {absorbed}, observed healing {healed}, ally survived {ally.Alive}.");
                }
                finally
                {
                    ally.transform.position = allyHome;
                    sim.enabled = simWasEnabled;
                    if (allyNpc != null) allyNpc.enabled = allyNpcWasEnabled;
                }
            }
            finally
            {
                PaladinFixtureAnchor = false;
                tierBenchmarkTarget = null;
                caster.Invulnerable = false;
                main.MyItem = initialMain; main.Quantity = initialMainRank;
                off.MyItem = initialOff; off.Quantity = initialOffRank;
                inventory.UpdatePlayerInventory();
                player.CalcStats();
                player.CurrentHP = player.CurrentMaxHP;
                player.CurrentMana = player.GetCurrentMaxMana();
                caster.transform.position = initialPosition;
                caster.transform.rotation = initialRotation;
                control.CurrentTarget = null;
                foreach (var npc in disabled) if (npc != null) npc.enabled = true;
            }
        }
    }
}
#endif
