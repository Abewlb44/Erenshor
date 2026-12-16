#if PALADIN_FIXTURE
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using UnityEngine.AI;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private static bool PaladinFixtureAnchor;
        private static Stats tierBenchmarkTarget;
        private static Character liveVeilEnemy;
        private static Action<Character, int, int> liveLucidEcho;
        private static Action<int, int, GameData.DamageType, string, Character, int, int> ObserveSchoolComponent;
        private static Action<int, int, Stats, int, int> ObserveKeystoneManaSpend;
        private static int canopyTestDamage;
        private static readonly List<(int Damage, int Healed)> canopyTestVolleys = new List<(int, int)>();

        private static void MeasureCanopyHit(string spellName, int __result)
        {
            if (spellName == "Canopy Volley") canopyTestDamage += __result;
        }

        private static void BeforeCanopyTestHeal(Character ally, string damageHealLabel, out int __state) =>
            __state = damageHealLabel == "Volley Heal" && ally == GameData.PlayerStats?.Myself ? ally.MyStats.CurrentHP : -1;

        private static void AfterCanopyTestHeal(Character ally, int __state)
        {
            if (__state < 0) return;
            canopyTestVolleys.Add((canopyTestDamage, ally.MyStats.CurrentHP - __state));
            canopyTestDamage = 0;
        }
        private static (int VeilXP, int SpiritXP, int HealthLost, int WardSpent, string Method)? liveVeilHit;
        private static (int Health, int Ward, int VeilXP, int SpiritXP, string Method)? liveVeilBefore;

        private static int VeilTrialXP(string key) => -active.currentMastery.ExperienceToNextLevel(key, 0);

        private static void BeforeLiveVeilHit(Character recipient, int damage, Character enemy, string method)
        {
            if (liveVeilHit.HasValue || damage <= 0 || liveVeilEnemy == null || enemy != liveVeilEnemy
                || recipient != GameData.PlayerStats?.Myself || !active.HasBoon(recipient, Boon.Veil)
                || !active.HasBoon(recipient, Boon.SpiritReturn)) return;
            int ward = active.barriers.TryGetValue(recipient, out var shield) ? shield.Amount : 0;
            liveVeilBefore = (recipient.MyStats.CurrentHP, ward,
                VeilTrialXP(AbilityKey(7, 18)), VeilTrialXP(SpiritReturnMasteryKey), method);
        }

        private static void AfterLiveVeilHit(Character recipient, Character enemy)
        {
            if (liveVeilHit.HasValue || !liveVeilBefore.HasValue || enemy != liveVeilEnemy
                || recipient != GameData.PlayerStats?.Myself) return;
            var before = liveVeilBefore.Value;
            liveVeilBefore = null;
            int ward = active.barriers.TryGetValue(recipient, out var shield) ? shield.Amount : 0;
            int healthLost = before.Health - recipient.MyStats.CurrentHP;
            int wardSpent = before.Ward - ward;
            if (healthLost <= 0 && wardSpent <= 0) return;
            liveVeilHit = (VeilTrialXP(AbilityKey(7, 18)) - before.VeilXP,
                VeilTrialXP(SpiritReturnMasteryKey) - before.SpiritXP, healthLost, wardSpent, before.Method);
        }

        private static void HoldTierBenchmarkRegeneration(Character target)
        {
            tierBenchmarkTarget = target.MyStats;
            var harmony = new Harmony("atlas.isolated.paladin.tier10.regeneration");
            var regen = AccessTools.DeclaredMethod(typeof(Stats), "RegenEffects", new[] { typeof(float) });
            harmony.Patch(regen, prefix: new HarmonyMethod(AccessTools.DeclaredMethod(typeof(FusionGameplay), nameof(AllowTierBenchmarkRegen))));
        }

        private static bool AllowTierBenchmarkRegen(Stats __instance) => __instance != tierBenchmarkTarget;
        private string PaladinFixtureOutput => Path.Combine(Directory.GetParent(Application.dataPath).FullName, "paladin-fixture.txt");

        private void PaladinLog(string line)
        {
            File.AppendAllText(PaladinFixtureOutput, line + Environment.NewLine);
            Debug.Log("[Paladin test] " + line);
        }

        private void RequirePaladinTest(bool condition, string detail)
        {
            if (!condition) throw new InvalidOperationException(detail);
            PaladinLog("PASS " + detail);
        }

        internal IEnumerator PaladinFixtureDriver()
        {
            if (Environment.GetEnvironmentVariable("AR_PALADIN_READY") == "1")
            {
                yield return PaladinReadyDriver();
                yield break;
            }
            Application.runInBackground = true;
            AudioListener.volume = 0f;
            Application.targetFrameRate = 30;
            File.WriteAllText(PaladinFixtureOutput, "START " + Application.dataPath + Environment.NewLine);
            using (var steps = PaladinFixtureSteps())
            {
                while (true)
                {
                    bool next;
                    try { next = steps.MoveNext(); }
                    catch (Exception exception)
                    {
                        PaladinLog("FAIL " + exception);
                        Application.Quit(1);
                        yield break;
                    }
                    if (!next) break;
                    yield return steps.Current;
                }
            }
            PaladinLog("COMPLETE");
            if (Environment.GetEnvironmentVariable("AR_PALADIN_KEEP_OPEN") != "1") Application.Quit(0);
        }

        private IEnumerator<object> PaladinFixtureSteps()
        {
            const System.Reflection.BindingFlags methods = System.Reflection.BindingFlags.Instance
                | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
            float deadline = Time.realtimeSinceStartup + 40f;
            MainMenu menu = null;
            while ((menu = UnityEngine.Object.FindObjectOfType<MainMenu>()) == null && Time.realtimeSinceStartup < deadline)
                yield return null;
            if (menu == null) throw new InvalidOperationException("The ErenTest title menu never loaded.");
            typeof(MainMenu).GetMethod("LaunchGame", methods).Invoke(menu, null);
            CharSelectManager select = null;
            deadline = Time.realtimeSinceStartup + 45f;
            while (Time.realtimeSinceStartup < deadline)
            {
                select = UnityEngine.Object.FindObjectOfType<CharSelectManager>();
                if (select != null && GameData.SaveSlots != null && GameData.SaveSlots.Count > 3 && GameData.SaveSlots[3]?.CharName == "test") break;
                yield return null;
            }
            if (GameData.SaveSlots?.Count <= 3 || GameData.SaveSlots[3]?.CharName != "test" || select == null)
                throw new InvalidOperationException("The copied test Druid was unavailable.");
            bool liveScrollLoot = Environment.GetEnvironmentVariable("AR_DRUID_LIVE_SCROLL_LOOT") == "1";
            bool liveBonusScrolls = Environment.GetEnvironmentVariable("AR_DRUID_LIVE_BONUS_SCROLLS") == "1";
            bool meterTierOnly = Environment.GetEnvironmentVariable("AR_DRUID_MASTERY_TIER10") == "1";
            bool canopyHealing = Environment.GetEnvironmentVariable("AR_DRUID_CANOPY_HEALING") == "1";
            bool liveManaComparison = Environment.GetEnvironmentVariable("AR_DRUID_LIVE_MANA_COMPARE") == "1";
            bool spellCriticalAffixes = Environment.GetEnvironmentVariable("AR_DRUID_CRIT_AFFIXES") == "1";
            bool liveRegen = Environment.GetEnvironmentVariable("AR_LIVE_REGEN") == "1";
            bool lowLevelMana = Environment.GetEnvironmentVariable("AR_LOW_LEVEL_FUSION_MANA") == "1";
            bool stagedManaBalance = Environment.GetEnvironmentVariable("AR_STAGED_MANA_BALANCE") == "1";
            bool wellTravelProbe = Environment.GetEnvironmentVariable("AR_WELL_TRAVEL") == "1";
            bool wellTravelReady = wellTravelProbe && Environment.GetEnvironmentVariable("AR_WELL_READY") == "1";
            bool masteryBreakdown = Environment.GetEnvironmentVariable("AR_MASTERY_BREAKDOWN") == "1";
            bool azynthiRegression = Environment.GetEnvironmentVariable("AR_REGRESSION_AZYNTHI") == "1";
            bool convictionParity = Environment.GetEnvironmentVariable("AR_CONVICTION_PARITY") == "1";
            typeof(CharSelectManager).GetMethod("SelectSlot", methods).Invoke(select, new object[] { 3 });
            if (convictionParity || liveScrollLoot || liveBonusScrolls || canopyHealing || liveManaComparison || spellCriticalAffixes || liveRegen || wellTravelProbe || lowLevelMana || stagedManaBalance || masteryBreakdown || azynthiRegression)
            {
                var testSlot = GameData.SaveSlots[3];
                string scene = liveScrollLoot || liveRegen || lowLevelMana || stagedManaBalance || wellTravelProbe || masteryBreakdown ? "FernallaField" : "Azynthi";
                testSlot.CurScene = testSlot.SceneName = wellTravelReady ? "Silkengrass" : scene;
                testSlot.currentPos = wellTravelReady ? new Vector3(287.73f, 32.73f, 472.67f) : new Vector3(0f, 4f, 0f);
                GameData.SaveSlots[3] = testSlot;
            }
            typeof(CharSelectManager).GetMethod("Play", methods).Invoke(select, null);
            deadline = Time.realtimeSinceStartup + 60f;
            while ((GameData.PlayerStats == null || GameData.InCharSelect || GameData.ItemDB == null || GameData.PlayerControl == null)
                && Time.realtimeSinceStartup < deadline) yield return null;
            if (Environment.GetEnvironmentVariable("AR_PALADIN_TIER10") == "1" && GameData.PlayerStats?.Myself != null)
                GameData.PlayerStats.Myself.Invulnerable = true;
            yield return new WaitForSecondsRealtime(3f);
            var player = GameData.PlayerStats;
            RequirePaladinTest(player != null && player.MyName == "test" && WorldrootGameplay.IsDruid(player) && player.Level == 35,
                "Loaded the copied level-35 test Druid in muted ErenTest");
            if (Environment.GetEnvironmentVariable("AR_ATLAS_MINOR_PREVIEW") == "1")
            {
                AscendantRealmsPlugin.OpenInventoryWorkspace(-1);
                var panel = AccessTools.Field(typeof(AscendantRealmsPlugin), "activeAtlas").GetValue(null);
                AccessTools.DeclaredMethod(typeof(AscendantRealmsPlugin), "SelectBranch").Invoke(panel, new object[] { 1 });
                AccessTools.DeclaredMethod(typeof(AscendantRealmsPlugin), "SelectNode").Invoke(panel, new object[] { 0 });
                yield return new WaitForSecondsRealtime(1.2f);
                yield return new WaitForEndOfFrame();
                SavePaladinAtlasFrame("druid-minor-node-preview.png");
                yield break;
            }
            if (masteryBreakdown)
            {
                VerifyMasteryRebirthBreakdown(player);
                yield break;
            }
            if (wellTravelReady)
            {
                foreach (var step in PrepareLocalWellTravel(player)) yield return step;
                yield break;
            }
            if (Environment.GetEnvironmentVariable("AR_MERGE_MAX_SCROLLS") == "1")
            {
                VerifyMergeMaxScrolls(player);
                yield break;
            }
            if (Environment.GetEnvironmentVariable("AR_CRIT_SHEET") == "1")
            {
                foreach (var step in VerifyCritMultiplierSheet(player)) yield return step;
                yield break;
            }
            if (lowLevelMana)
            {
                foreach (var step in VerifyLowLevelFusionMana(player)) yield return step;
                yield break;
            }
            if (stagedManaBalance)
            {
                foreach (var step in VerifyEarlyAndEndgameMana(player)) yield return step;
                yield break;
            }
            var caster = player.Myself;
            var control = GameData.PlayerControl;
            var startPos = caster.transform.position;
            var startRot = caster.transform.rotation;
            var inventory = GameData.PlayerInv;
            var primary = inventory.EquipmentSlots.First(slot => EquipmentSlotType(slot) == Item.SlotType.Primary);
            var secondary = inventory.EquipmentSlots.First(slot => EquipmentSlotType(slot) == Item.SlotType.Secondary);
            var beforeWeapon = primary.MyItem;
            var beforeShield = secondary.MyItem;
            var beforeWeaponRank = primary.Quantity;
            var beforeShieldRank = secondary.Quantity;
            var items = Resources.FindObjectsOfTypeAll<Item>();
            var weapon = items.Where(item => item.ThisWeaponType == Item.WeaponType.TwoHandMelee && item.WeaponDmg is >= 16 and <= 36)
                .OrderBy(item => Math.Abs(item.WeaponDmg - 26)).First();
            var shield = items.Where(item => item.Shield && item.ItemIcon != null).OrderBy(item => item.ItemLevel).First();
            var oneHand = items.Where(item => !item.Shield && item.ThisWeaponType == Item.WeaponType.OneHandMelee && item.WeaponDmg > 0)
                .OrderBy(item => Math.Abs(item.WeaponDmg - 22)).First();
            bool tierTen = Environment.GetEnvironmentVariable("AR_PALADIN_TIER10") == "1";
            var heroic = HeroicProgression.Connect(out var tierStatus);
            if ((liveScrollLoot || liveBonusScrolls || meterTierOnly) && tierTen)
            {
                var stableSince = float.PositiveInfinity;
                var tierDeadline = Time.realtimeSinceStartup + 28f;
                while (Time.realtimeSinceStartup < tierDeadline)
                {
                    if (heroic != null && heroic.EnsureProfile(player) && !GameData.Zoning)
                    {
                        if (heroic.Difficulty != 10)
                        {
                            stableSince = float.PositiveInfinity;
                            heroic.ChangeTier(player, 10);
                        }
                        if (heroic.Difficulty == 10 && HeroicRewards.ActiveTier == 10)
                        {
                            stableSince = Math.Min(stableSince, Time.realtimeSinceStartup);
                            if (Time.realtimeSinceStartup - stableSince >= 4f) break;
                            yield return null;
                            continue;
                        }
                    }
                    stableSince = float.PositiveInfinity;
                    yield return null;
                }
                PaladinLog($"TIER profile {heroic?.Difficulty}, effective {HeroicRewards.ActiveTier}, stable for {Time.realtimeSinceStartup - stableSince:0.0}s");
                RequirePaladinTest(heroic.Difficulty == 10 && HeroicRewards.ActiveTier == 10, "Druid verified active Heroic Tier 10");
                GetLedger(player);
                if (meterTierOnly)
                {
                    VerifyMasteryBanking(player);
                    yield break;
                }
                var scrollCheck = liveBonusScrolls ? LiveBonusScrollLoot(caster) : LiveLevelTenScrollLoot(caster, 10);
                foreach (var step in scrollCheck) yield return step;
                yield break;
            }
            if (tierTen)
            {
                RequirePaladinTest(heroic != null && heroic.EnsureProfile(player), "Druid Heroic profile loaded: " + tierStatus);
                if (heroic.Difficulty != 10)
                    RequirePaladinTest(heroic.ChangeTier(player, 10), "Set the isolated Druid to Heroic Tier 10");
                yield return new WaitForSecondsRealtime(2.5f);
                RequirePaladinTest(heroic.Difficulty == 10 && HeroicRewards.ActiveTier == 10, "Druid verified active Heroic Tier 10");
            }
            else if (heroic != null && heroic.EnsureProfile(player) && heroic.Difficulty != 0)
            {
                RequirePaladinTest(heroic.ChangeTier(player, 0), "Reset the cloned game to Normal for the rank comparison");
                yield return new WaitForSecondsRealtime(2f);
            }
            if (tierTen)
            {
                caster.Invulnerable = true;
                if (!caster.Alive)
                {
                    player.CurrentHP = player.CurrentMaxHP;
                    caster.Alive = true;
                    PaladinLog("Fixture restored the isolated Druid at the start of the controlled run.");
                }
            }
            GetLedger(player);
            if (liveManaComparison)
            {
                foreach (var step in CompareLiveDruidMana(player)) yield return step;
                yield break;
            }
            if (Environment.GetEnvironmentVariable("AR_DRUID_MANA_0744") == "1")
            {
                VerifyDruidManaCosts(player);
                yield break;
            }
            if (Environment.GetEnvironmentVariable("AR_DRUID_ENDGAME_MANA") == "1")
            {
                MeasureEndgameDruidMana(player);
                yield break;
            }
            if (Environment.GetEnvironmentVariable("AR_SCROLLS_0742") == "1")
            {
                VerifyRestoredRegenerationAndScrolls(player);
                yield break;
            }
            if (Environment.GetEnvironmentVariable("AR_MINOR_REGEN_PROBE") == "1")
            {
                VerifyMinorRegeneration(player);
                yield break;
            }
            if (Environment.GetEnvironmentVariable("AR_NATIVE_RANK_REGEN") == "1")
            {
                VerifyNativeRanksAndHealthRegen(player);
                yield break;
            }
            if (liveRegen)
            {
                foreach (var step in VerifyLiveMinorRegeneration(player)) yield return step;
                yield break;
            }
            if (wellTravelProbe)
            {
                foreach (var step in VerifyWellTravel(player)) yield return step;
                yield break;
            }
            string rebirthRelog = Environment.GetEnvironmentVariable("AR_VERIFY_0740_POISON_FAWN");
            if (rebirthRelog == "rebirth" || rebirthRelog == "relog")
            {
                VerifyPoisonAndFawnRebirth(player, rebirthRelog == "relog");
                if (rebirthRelog == "relog") VerifyHealingPower(player);
                yield break;
            }
            if (Environment.GetEnvironmentVariable("AR_VERIFY_0740_REBIRTH") == "1")
            {
                VerifyFasterCurveRebirth(player);
                yield break;
            }
            if (Environment.GetEnvironmentVariable("AR_MASTERY_RATES_0739") == "1")
            {
                foreach (var step in VerifyMasteryRates(player)) yield return step;
                yield break;
            }
            if (Environment.GetEnvironmentVariable("AR_NATIVE_METER_PROBE") == "1")
            {
                foreach (var step in ProbeNativeMeter()) yield return step;
                yield break;
            }
            if (Environment.GetEnvironmentVariable("AR_RARE_LOOT_BEAMS") == "1")
            {
                foreach (var step in VerifyRareLootBeams(player)) yield return step;
                yield break;
            }
            if (Environment.GetEnvironmentVariable("AR_METER_UI_0736") == "1")
            {
                VerifyMasteryBanking(player);
                foreach (var step in VerifyMeterAndRebirthScrolls()) yield return step;
                yield break;
            }
            if (Environment.GetEnvironmentVariable("AR_DRUID_BRACKETED_TOOLTIPS") == "1")
            {
                VerifyBracketedTooltipsAndScrollRate(player);
                yield break;
            }
            if (Environment.GetEnvironmentVariable("AR_DRUID_SPELL_XP_SCROLLS") == "1")
            {
                VerifySpellExperienceScrolls(player);
                yield break;
            }
            if (liveScrollLoot)
            {
                foreach (var step in LiveLevelTenScrollLoot(caster)) yield return step;
                yield break;
            }
            bool liveVeil = Environment.GetEnvironmentVariable("AR_DRUID_LIVE_VEIL") == "1";
            // The same native enemy model is used for both classes. Movement is fixture-driven to hold geometry fixed.
            Character foe = null;
            deadline = Time.realtimeSinceStartup + 35f;
            while (foe == null && Time.realtimeSinceStartup < deadline)
            {
                var enemies = UnityEngine.Object.FindObjectsOfType<NPC>().Select(npc => npc.GetComponent<Character>())
                    .Where(enemy => enemy != null && enemy.IsAliveForFixture(caster) && (liveVeil
                        || ((tierTen ? enemy.MyStats.Level == 35 && enemy.MyStats.MyName == "Faceless Necromancer" : enemy.MyStats.Level >= 31)
                            && enemy.MyStats.CurrentMaxHP > (tierTen ? 91455 : 8000))))
                    .OrderBy(enemy => liveVeil ? enemy.MyNPC.BaseAtkDmg : tierTen ? Math.Abs(enemy.MyStats.CurrentMaxHP - 643200) : Math.Abs(enemy.MyStats.Level - 35))
                    .ThenBy(enemy => Vector3.Distance(startPos, enemy.transform.position));
                foreach (var enemy in enemies)
                {
                    for (int angle = 0; angle < 360; angle += 45)
                    {
                        Vector3 trial = enemy.transform.position + Quaternion.Euler(0, angle, 0) * Vector3.forward * 3f;
                        if (!NavMesh.SamplePosition(trial, out var point, .9f, NavMesh.AllAreas)) continue;
                        caster.transform.position = point.position + Vector3.up * .2f;
                        Physics.SyncTransforms();
                        if (!Near(caster, enemy, 3.9f) || !Visible(enemy)) continue;
                        foe = enemy;
                        break;
                    }
                    if (foe != null) break;
                }
                if (foe == null) yield return new WaitForSecondsRealtime(.5f);
            }
            RequirePaladinTest(foe != null, "Found a native enemy in usable melee range and line of sight");
            if (tierTen) HoldTierBenchmarkRegeneration(foe);
            caster.transform.rotation = Quaternion.LookRotation(Vector3.ProjectOnPlane(foe.transform.position - caster.transform.position, Vector3.up));
            control.CurrentTarget = foe;
            PaladinFixtureAnchor = true;
            var normalDirection = caster.transform.rotation;
            var comparisonPosition = caster.transform.position;
            PaladinLog($"TARGET {foe.MyStats.MyName}, level {foe.MyStats.Level}, {foe.MyStats.CurrentMaxHP} HP, AC {foe.MyStats.GetCurrentAC()}, Magic resistance {foe.MyStats.GetCurrentMR()}, scene {UnityEngine.SceneManagement.SceneManager.GetActiveScene().name}");
            var mutedEnemies = UnityEngine.Object.FindObjectsOfType<NPC>().Where(npc => npc.enabled && !npc.SimPlayer).ToArray();
            foreach (var npc in mutedEnemies) npc.enabled = false;
            caster.Invulnerable = tierTen || azynthiRegression;
            control.CurrentTarget = foe;
            foe.MyNPC.CurrentAggroTarget = caster;
            foe.MyNPC.AggroTable.Add(new AggroSlot(caster, 5000));

            void Equip(Item main, Item off, int mainRank = 1, int offRank = 1)
            {
                primary.MyItem = main; primary.Quantity = mainRank;
                secondary.MyItem = off; secondary.Quantity = offRank;
                inventory.UpdatePlayerInventory();
                player.CalcStats();
            }

            var ranksField = AccessTools.Field(typeof(FusionLedger), "entries");
            void Prepare(string key, int rank)
            {
                var save = GetLedger(player);
                var entries = (Dictionary<string, (int Rank, int Copies)>)ranksField.GetValue(save);
                entries[key] = (rank, 0);
                abilityCooldown.Remove(key);
                nextAbility = 0f;
                ClearPendingKeystoneCast();
                paladinCast = null;
                foe.MyStats.CurrentHP = foe.MyStats.CurrentMaxHP;
                if (azynthiRegression) caster.Alive = true;
                player.CurrentMana = player.GetCurrentMaxMana();
                player.CurrentHP = player.CurrentMaxHP;
                player.Stunned = false;
                control.CurrentTarget = foe;
                caster.transform.position = comparisonPosition;
                caster.transform.rotation = normalDirection;
            }

            // Test incoming spell protections with a real NPC attacker and a repeatable damage input.
            int Incoming(int damage, bool magic = false)
            {
                int before = player.CurrentHP;
                bool immune = caster.Invulnerable;
                if (azynthiRegression) caster.Invulnerable = false;
                try
                {
                    if (magic) caster.MagicDamageMe(damage, true, GameData.DamageType.Magic, foe, 0f, damage);
                    else caster.DamageMe(damage, true, GameData.DamageType.Physical, foe, false, false, 0);
                }
                finally { caster.Invulnerable = immune; }
                return before - player.CurrentHP;
            }

            var druidAtlas = worldroot.CurrentAtlas;
            druidAtlas.Reset();

            if (convictionParity)
            {
                var bolt = SpellConstellations.CatalogForClass(player.CharacterClass).First(spell => spell.SpellName == "Magic Bolt");
                var route = SpellConstellations.For(bolt);
                string key = SpellKey(bolt);
                RequirePaladinTest(druidAtlas.RestoreNode(route.Branch, 0) && druidAtlas.RestoreNode(route.Branch, route.Node),
                    "Allocated the Druid’s actual Magic Bolt tier node");
                foreach (int rank in new[] { 0, 10 })
                {
                    for (int attempt = 0; attempt < 8; attempt++)
                    {
                        Prepare(key, rank);
                        nextOffensiveTier = 0f;
                        var vessel = UnityEngine.Object.Instantiate(GameData.EffectDB.ParticleFXVessel).GetComponent<SpellVessel>();
                        vessel.CreateSpellChargeEffect(bolt, foe.transform, foe.MyStats, caster.MySpells, 60f, false, false, 1f);
                        AccessTools.Field(typeof(SpellVessel), "UseMana").SetValue(vessel, true);
                        int beforeMana = player.CurrentMana;
                        try { AccessTools.DeclaredMethod(typeof(SpellVessel), "ResolveSpell").Invoke(vessel, null); }
                        finally { UnityEngine.Object.Destroy(vessel.gameObject); }
                        int mana = beforeMana - player.CurrentMana;
                        yield return new WaitForSecondsRealtime(1.7f);
                        int damage = foe.MyStats.CurrentMaxHP - foe.MyStats.CurrentHP;
                        if (damage == 0 && attempt < 7) continue;
                        RequirePaladinTest(damage > 0 && HasSpellTierNode(bolt), $"Druid Magic Bolt +{rank} landed with the correct tier node");
                        PaladinLog($"MEASURE Druid | Magic Bolt | rank {rank} | damage {damage} | mana {mana}");
                        break;
                    }
                }
                druidAtlas.Reset();
            }

            if (Environment.GetEnvironmentVariable("AR_XP_CADENCE_LIVE") == "1")
            {
                foreach (var step in VerifyCadenceInCombat(player, foe, comparisonPosition)) yield return step;
                yield break;
            }

            if (Environment.GetEnvironmentVariable("AR_DRUID_TANGLE_0737") == "1")
            {
                var spell = GameData.SpellDatabase.GetSpellByID(TangleId);
                var route = SpellConstellations.For(spell);
                Prepare(SpellKey(spell), 10);
                foreach (var step in VerifyTangleTiers(player, foe, druidAtlas, spell, route, comparisonPosition)) yield return step;
                bool nativeMeterHidden = AscendantRealmsPlugin.VerifyVanillaReadoutFixture(out string readout);
                RequirePaladinTest(nativeMeterHidden, $"The original standalone DPS readout was hidden ({readout})");
                foreach (var step in VerifyMeterAndRebirthScrolls()) yield return step;
                yield break;
            }

            if (Environment.GetEnvironmentVariable("AR_DRUID_BRAMBLE_0736") == "1")
            {
                foreach (var step in VerifyBrambleAndMana(player, foe, druidAtlas, comparisonPosition)) yield return step;
                yield break;
            }

            if (Environment.GetEnvironmentVariable("AR_DRUID_COMBAT_METER") == "1")
            {
                foreach (var step in VerifyCombatMeterAndRebirth(player, foe)) yield return step;
                yield break;
            }

            if (Environment.GetEnvironmentVariable("AR_DRUID_ENCHANT_STATS") == "1")
            {
                VerifyEnchantmentStats(player, foe, druidAtlas);
                yield break;
            }
            if (spellCriticalAffixes)
            {
                VerifySpellCriticalAffixes(player, foe);
                yield break;
            }

            if (canopyHealing)
            {
                const string shareText = "8%";
                foreach (int rank in new[] { 0, 10 })
                    RequirePaladinTest(ControlHeadline(ControlStyle.Canopy, value => value, rank).Contains(shareText)
                        && DescribeControl(ControlStyle.Canopy, 100, rank).Contains(shareText),
                        $"Canopy Volley at +{rank} shows {shareText} in the summary and effects text");
                RequirePaladinTest(druidAtlas.RestoreNode(11, 0) && druidAtlas.RestoreNode(11, 19), "Unlocked Canopy Volley in ErenTest");
                Prepare(AbilityKey(11, 19), 10);
                caster.Invulnerable = true;
                player.CurrentHP = 1;
                canopyTestDamage = 0;
                canopyTestVolleys.Clear();
                var harmony = new Harmony("atlas.fixture.canopy-healing");
                harmony.Patch(AccessTools.Method(typeof(FusionGameplay), nameof(Hit)), postfix: PatchMethod(nameof(MeasureCanopyHit)));
                harmony.Patch(AccessTools.Method(typeof(FusionGameplay), nameof(Heal)),
                    prefix: PatchMethod(nameof(BeforeCanopyTestHeal)), postfix: PatchMethod(nameof(AfterCanopyTestHeal)));
                try
                {
                    ReleaseKeystone(player, 11, 19, 10, 0, foe, caster, null);
                    float volleyDeadline = Time.time + 7f;
                    while (canopyTestVolleys.Count < 2 && Time.time < volleyDeadline)
                    {
                        caster.transform.position = comparisonPosition;
                        yield return null;
                    }
                    PaladinLog($"VOLLEY observed {canopyTestVolleys.Count}, pending damage {canopyTestDamage}, enemy HP {foe.MyStats.CurrentHP}, Druid HP {player.CurrentHP}/{player.CurrentMaxHP}");
                    RequirePaladinTest(canopyTestVolleys.Count == 2, "Both volleys healed the test Druid");
                    foreach (var (damage, healed) in canopyTestVolleys)
                        RequirePaladinTest(damage > 0 && healed == (int)Math.Round(damage * .08),
                            $"A volley dealt {damage} damage and restored {healed} HP at the new 8% rate");
                }
                finally { harmony.UnpatchSelf(); }
                yield break;
            }

            if (Environment.GetEnvironmentVariable("AR_DRUID_SCROLL_LOOT_LEVEL") == "1")
            {
                var testObject = new GameObject("Spell scroll loot fixture");
                testObject.SetActive(false);
                var loot = testObject.AddComponent<LootTable>();
                loot.ActualDrops = new List<Item>();
                loot.ActualDropsQual = new List<int>();
                var low = NativeSpellScrolls().Where(scroll => scroll.TeachSpell.RequiredLevel <= 10)
                    .OrderByDescending(scroll => scroll.TeachSpell.RequiredLevel).First();
                var high = NativeSpellScrolls().Where(scroll => scroll.TeachSpell.RequiredLevel > 10)
                    .OrderBy(scroll => scroll.TeachSpell.RequiredLevel).First();
                var keystone = KeystoneScroll(7, 18);
                loot.ActualDrops.AddRange(new[] { high, low, high, keystone });
                loot.ActualDropsQual.AddRange(new[] { 1, 2, 1, 3 });
                RemoveOverLevelSpellScrolls(loot, 10);
                RequirePaladinTest(loot.ActualDrops.SequenceEqual(new[] { low, keystone })
                    && loot.ActualDropsQual.SequenceEqual(new[] { 2, 3 }),
                    $"A level-10 corpse kept the level-{low.TeachSpell.RequiredLevel} and keystone scrolls and removed the level-{high.TeachSpell.RequiredLevel} scrolls");

                int originalLevel = foe.MyStats.Level;
                var randomState = UnityEngine.Random.state;
                try
                {
                    UnityEngine.Random.InitState(730);
                    foreach (int tier in new[] { 0, 10 })
                    foreach (int mobLevel in new[] { 1, 10, 35 })
                    {
                        for (int roll = 0; roll < 32; roll++)
                        {
                            loot.ActualDrops.Clear();
                            loot.ActualDropsQual.Clear();
                            if (!TryDropUniversalSpellScroll(loot, null, 10, mobLevel, tier, 0)
                                || loot.ActualDrops.Count != 1 || loot.ActualDropsQual.Count != 1
                                || loot.ActualDrops[0].TeachSpell.RequiredLevel > mobLevel)
                                throw new InvalidOperationException($"Invalid universal scroll at level {mobLevel}, Heroic tier {tier}");
                        }
                    }
                    PaladinLog("PASS 192 universal rolls honored levels 1, 10, and 35 on Normal and Heroic Tier 10");

                    foe.MyStats.Level = 1;
                    bool dropped = false;
                    for (int i = 0; i < 256 && !dropped; i++)
                    {
                        loot.ActualDrops.Clear();
                        loot.ActualDropsQual.Clear();
                        TryDropKeystoneScroll(loot, foe, caster);
                        dropped = loot.ActualDrops.Any(IsKeystoneScroll);
                    }
                    RequirePaladinTest(dropped, "The corpse loot path dropped a keystone from a level-1 mob without a native scroll roll");
                }
                finally
                {
                    foe.MyStats.Level = originalLevel;
                    UnityEngine.Random.state = randomState;
                    UnityEngine.Object.Destroy(testObject);
                }
                yield break;
            }

            if (Environment.GetEnvironmentVariable("AR_DRUID_VEIL_DURATION") == "1")
            {
                RequirePaladinTest(druidAtlas.RestoreNode(7, 0) && druidAtlas.RestoreNode(7, 18),
                    "Unlocked Beyond the Veil with the Spiritwalker duration node");
                var previousBook = currentMastery;
                currentMastery = new SpellMasteryBook(PaladinFixtureOutput + ".veil-duration-" + Guid.NewGuid().ToString("N"));
                currentMastery.AwardPrecise(VeilMasteryKey, currentMastery.ExperienceToNextLevel(VeilMasteryKey, 16));
                RequirePaladinTest(currentMastery.ArmorRunBonus(VeilMasteryKey) == 17, "Mastery level 17 gives 17 base AC");
                Prepare(VeilMasteryKey, 0);
                control.CurrentTarget = null;
                float deadlineVeil = Time.time + EffectiveKeystoneCastTime(7, 18, 0, player) + 2f;
                float displayedDuration = ExtendBuff(VeilDuration(0));
                RequirePaladinTest(CastAbility(7, 18), "Cast Beyond the Veil at base rank");
                while (!HasBoon(caster, Boon.Veil) && Time.time < deadlineVeil) yield return null;
                RequirePaladinTest(boons.TryGetValue((caster, Boon.Veil), out var castVeil)
                    && Math.Abs(castVeil.Length - displayedDuration) < .02f,
                    $"The live cast used the displayed {displayedDuration:0.##}s duration with the new Spiritwalker rewards");

                // Recreate the 12.6s setup with the root's 5% duration and no other Atlas rewards.
                druidAtlas.Reset();
                RequirePaladinTest(druidAtlas.RestoreNode(7, 0), "Prepared the original 5% duration setup");
                int baseArmor = player.GetCurrentAC() - VeilArmor(caster);
                ReleaseVeil(caster, 0);
                RequirePaladinTest(boons.TryGetValue((caster, Boon.Veil), out var veil) && Math.Abs(veil.Length - 12.6f) < .02f,
                    $"Beyond the Veil starts with a 12.6s timer (actual {veil.Length:0.00}s)");
                RequirePaladinTest(veil.Potency == StrengthenBuff(17) && player.GetCurrentAC() == baseArmor + veil.Potency
                    && (!barriers.TryGetValue(caster, out var masteryWard) || masteryWard.DefenseKey != VeilMasteryKey),
                    $"The active Veil adds {veil.Potency} AC to the real armor getter and creates no mastery overshield");

                int enemyHealth = foe.MyStats.CurrentHP;
                foe.MagicDamageMe(100, true, GameData.DamageType.Magic, caster, 0f, 100);
                RequirePaladinTest(foe.MyStats.CurrentHP < enemyHealth, "The Druid landed a direct hit on the live enemy");
                RequirePaladinTest(HasBoon(caster, Boon.Veil) && boons[(caster, Boon.Veil)].End == veil.End,
                    "The hit left Beyond the Veil active without changing its expiry");
                while (Time.time < veil.End)
                {
                    if (!HasBoon(caster, Boon.Veil) || player.GetCurrentAC() != baseArmor + veil.Potency)
                        throw new InvalidOperationException("Beyond the Veil or its AC bonus ended before its timer.");
                    yield return null;
                }
                RequirePaladinTest(!HasBoon(caster, Boon.Veil) && player.GetCurrentAC() == baseArmor,
                    $"Beyond the Veil and its AC expired with the original {veil.Length:0.00}s timer");
                currentMastery.AwardPrecise(VeilMasteryKey, currentMastery.ExperienceToNextLevel(VeilMasteryKey, 49));
                RequirePaladinTest(currentMastery.ArmorRunBonus(VeilMasteryKey) == 50 && currentMastery.RebirthSkill(VeilMasteryKey, false)
                    && currentMastery.ArmorBankedBonus(VeilMasteryKey) == 25f && currentMastery.ArmorRunBonus(VeilMasteryKey) == 0,
                    "A level-50 rebirth banks 25 permanent AC and resets the current run's AC");
                currentMastery = previousBook;
                yield break;
            }

            if (Environment.GetEnvironmentVariable("AR_DRUID_STARLIGHT_COMBO") == "1")
            {
                int PreviousDruidMana(int branch, int node, int rank)
                {
                    var role = EndStars[branch, node - 18];
                    var control = KeystoneControlStyle(branch, node);
                    var support = ManaSupportStyle(branch, node);
                    int increase;
                    if (KeystoneImpactStyle(branch, node) != ImpactStyle.None
                        || control is ControlStyle.Bramble or ControlStyle.Canopy || IsLivingFortress(branch, node)) increase = 90;
                    else if (support == ManaSupport.Lucid) increase = 65;
                    else if (support != ManaSupport.None) increase = 30;
                    else if (KeystoneWoundStyle(branch, node) == WoundStyle.Pact || IsMountainHeart(branch, node)) increase = 45;
                    else if (RequiresEnemy(role)) increase = 70;
                    else if (role == Ability.Summon) increase = 50;
                    else if (role == Ability.Companion && KeystoneCompanionStyle(branch, node) != CompanionStyle.Bond) increase = 55;
                    else increase = 35;
                    return WorldrootGameplay.PreviousLinearKeystoneMana(Scale(KeystoneBaseMana(branch, node, player.Level), increase), rank, player);
                }

                const int spiritwalker = 7;
                var rewards = Enumerable.Range(0, GrandAtlas.NodeCount).SelectMany(node => AtlasPassives.For(spiritwalker, node)).ToArray();
                RequirePaladinTest(rewards.All(reward => reward.Stat != AtlasStat.ManaRegeneration && reward.Stat != AtlasStat.Recovery),
                    "Spiritwalker awards no mana regeneration or shared cooldown reduction");
                float baseDuration = WorldrootGameplay.ExtendBuff(10f, player);
                int basePotency = WorldrootGameplay.StrengthenBuff(100, player);
                int potencyNode = Enumerable.Range(0, GrandAtlas.NodeCount)
                    .First(node => AtlasPassives.For(spiritwalker, node).Any(reward => reward.Stat == AtlasStat.BuffPotency));
                RequirePaladinTest(druidAtlas.BuyPath(spiritwalker, potencyNode), "Allocated Spiritwalker duration and potency nodes");
                RequirePaladinTest(WorldrootGameplay.ExtendBuff(10f, player) > baseDuration
                    && WorldrootGameplay.StrengthenBuff(100, player) > basePotency,
                    "Both Spiritwalker rewards increased the resolved buff values");
                PaladinLog($"BUFF Spiritwalker duration {baseDuration:0.##}s → {WorldrootGameplay.ExtendBuff(10f, player):0.##}s, potency {basePotency} → {WorldrootGameplay.StrengthenBuff(100, player)}");
                druidAtlas.Reset();

                var keystones = AllKeystones().ToArray();
                foreach (var (branch, node) in keystones)
                {
                    if (IsRebirthRescue(branch, node))
                    {
                        RequirePaladinTest(EffectiveKeystoneMana(branch, node, 10, player.Level, player) == 0,
                            "Automatic Rebirth still costs zero mana");
                        continue;
                    }
                    for (int rank = 0; rank <= 10; rank++)
                    {
                        int before = PreviousDruidMana(branch, node, rank);
                        int after = EffectiveKeystoneMana(branch, node, rank, player.Level, player);
                        if (after < before * 1.4f)
                            throw new InvalidOperationException($"Paid keystone cost failed to rise for {GrandAtlas.Name(branch, node)} at +{rank}: {before} → {after}");
                    }
                }
                RequirePaladinTest(keystones.Length == 40, "Checked all 40 Druid keystones at Base through +10 against 0.7.27");
                foreach (var art in PaladinPrototypeArts)
                {
                    int oldBase = Scale(PaladinArts[(int)art].Mana, IsPaladinAttack(art) ? 70 : 35);
                    for (int rank = 0; rank <= 10; rank++)
                    {
                        int before = WorldrootGameplay.PreviousLinearKeystoneMana(oldBase, rank, player);
                        if (PaladinMana(art, rank, player) < before * 1.4f)
                            throw new InvalidOperationException($"Paladin mana cost failed to rise for {PaladinArtName(art)} at +{rank}");
                    }
                    PaladinLog($"COST {PaladinArtName(art)} +10 {WorldrootGameplay.PreviousLinearKeystoneMana(oldBase, 10, player)} → {PaladinMana(art, 10, player)}");
                }
                foreach (var path in new[] { (8, 18), (8, 19), (7, 18), (15, 19) })
                {
                    int oldCost = PreviousDruidMana(path.Item1, path.Item2, 10);
                    PaladinLog($"COST {GrandAtlas.Name(path.Item1, path.Item2)} +10 {oldCost} → {EffectiveKeystoneMana(path.Item1, path.Item2, 10, player.Level, player)}");
                }

                druidAtlas.RestoreNode(8, 0);
                RequirePaladinTest(druidAtlas.RestoreNode(8, 18) && druidAtlas.RestoreNode(8, 19), "Unlocked both Starweaver keystones");
                HoldTierBenchmarkRegeneration(foe);
                int targetMana = foe.MyStats.GetCurrentMaxMana();
                RequirePaladinTest(targetMana > 0, "The native enemy has mana for the drain comparison");
                foe.MyStats.CurrentMana = targetMana;
                string convergenceKey = AbilityKey(8, 18);
                string starlightKey = AbilityKey(8, 19);
                Prepare(convergenceKey, 10);
                Prepare(starlightKey, 10);
                var spends = new Dictionary<int, int>();
                ObserveKeystoneManaSpend = (branch, node, stats, before, after) =>
                {
                    if (stats == player && branch == 8) spends[node] = before - after;
                };
                try
                {
                    var convergence = KeystoneSpell(8, 18);
                    var starlight = KeystoneSpell(8, 19);
                    UpdateKeystoneCard(convergence, 8, 18, player.Level);
                    UpdateKeystoneCard(starlight, 8, 19, player.Level);
                    player.CurrentMana = convergence.ManaCost - 1;
                    RequirePaladinTest(!CastAbility(8, 18) && Status == $"Requires {convergence.ManaCost} mana.",
                        "A cast with one mana below the displayed cost was rejected");
                    player.CurrentMana = player.GetCurrentMaxMana();
                    RequirePaladinTest(CastAbility(8, 18), "Started Grand Convergence +10");
                    float deadlineConvergence = Time.time + 4f;
                    while (!HasStarlightConvergence(caster, foe) && Time.time < deadlineConvergence) yield return null;
                    RequirePaladinTest(HasStarlightConvergence(caster, foe) && spends[18] == convergence.ManaCost,
                        "Grand Convergence placed its bind and spent its displayed mana cost");
                    float bindEnd = enemyDebuffs[(foe, EnemyDebuff.ConvergenceBind)].Ends;
                    RequirePaladinTest(Math.Abs(bindEnd - Time.time - 1.6f) < .07f, "The Convergence bind started with a 1.6s timer");
                    while (Time.time < bindEnd - .20f) yield return null;
                    RequirePaladinTest(HasStarlightConvergence(caster, foe) && CastAbility(8, 19)
                        && pendingKeystoneCast is KeystoneCast shot && shot.ConvergenceCombo && shot.End > bindEnd,
                        "Starlight Arrow qualified just before the bind expired and would land after expiry");

                    float pinDeadline = Time.time + 2f;
                    while (!enemyDebuffs.ContainsKey((foe, EnemyDebuff.StarlightPin)) && Time.time < pinDeadline) yield return null;
                    RequirePaladinTest(enemyDebuffs.TryGetValue((foe, EnemyDebuff.StarlightPin), out var pin)
                        && foe.MyStats.Rooted && Math.Abs(pin.Ends - Time.time - 1f) < .08f,
                        "Starlight hit the native enemy and pinned it for one second");
                    var burst = GameObject.Find("Grand Atlas rising Starlight arrows");
                    RequirePaladinTest(burst != null && burst.GetComponent<MeshFilter>().sharedMesh.vertexCount == 100,
                        "The live combo emitted a ten-arrow mesh");
                    int manaLimit = player.GetCurrentMaxMana();
                    int standard = Math.Min(targetMana, Math.Min(StarlightManaShare(targetMana, StarlightDrain(10)),
                        StarlightManaShare(manaLimit, StarlightDrainCap(10))));
                    int extra = Math.Min(targetMana - standard, Math.Min(StarlightManaShare(targetMana, ConvergenceDrain),
                        StarlightManaShare(manaLimit, ConvergenceDrainCap)));
                    RequirePaladinTest(extra > 0 && targetMana - foe.MyStats.CurrentMana == standard + extra && spends[19] == starlight.ManaCost,
                        $"Starlight spent {spends[19]} mana as displayed, drained {standard} normally and {extra} once from the combo");
                    while (Time.time <= pin.Ends + .05f) yield return null;
                    RequirePaladinTest(!foe.MyStats.Rooted && !enemyDebuffs.ContainsKey((foe, EnemyDebuff.StarlightPin)),
                        "The pin and its debuff cleared naturally");
                    foe.MyStats.CurrentMana = targetMana;
                    Prepare(starlightKey, 10);
                    RequirePaladinTest(!HasStarlightConvergence(caster, foe) && CastAbility(8, 19), "Cast Starlight Arrow with an expired bind");
                    yield return new WaitForSeconds(1f);
                    RequirePaladinTest(targetMana - foe.MyStats.CurrentMana == standard
                        && !enemyDebuffs.ContainsKey((foe, EnemyDebuff.StarlightPin)) && GameObject.Find("Grand Atlas rising Starlight arrows") == null,
                        "An arrow started after the window applied its standard drain alone");
                }
                finally
                {
                    ObserveKeystoneManaSpend = null;
                    tierBenchmarkTarget = null;
                    foreach (var npc in mutedEnemies) if (npc != null) npc.enabled = true;
                    caster.transform.position = startPos;
                    caster.transform.rotation = startRot;
                }
                yield break;
            }

            if (Environment.GetEnvironmentVariable("AR_DRUID_WATER_HORIZON") == "1")
            {
                int Total(int branch, AtlasStat stat) => Enumerable.Range(0, GrandAtlas.NodeCount)
                    .SelectMany(node => AtlasPassives.For(branch, node)).Where(reward => reward.Stat == stat).Sum(reward => reward.Amount);
                RequirePaladinTest(Total(3, AtlasStat.MeleeDamage) == 50 && Total(3, AtlasStat.PoisonDamage) == 50
                    && Total(4, AtlasStat.WaterDamage) == 35, "Thornweaver splits 50% Physical and 50% Poison, and Moonwarden offers 35% Water");
                druidAtlas.RestoreNode(3, 0);
                druidAtlas.RestoreNode(3, 19);
                int Bramble(GameData.DamageType type) => KeystoneDamageWithMastery(1000, 3, 19, 10, player, false, damageType: type);
                int physicalBefore = Bramble(GameData.DamageType.Physical);
                int poisonBefore = Bramble(GameData.DamageType.Poison);
                RequirePaladinTest(druidAtlas.RestoreNode(3, 7) && Bramble(GameData.DamageType.Physical) > physicalBefore
                    && Bramble(GameData.DamageType.Poison) == poisonBefore, "A Thornweaver Physical node increased Bramble's Physical component only");
                physicalBefore = Bramble(GameData.DamageType.Physical);
                RequirePaladinTest(druidAtlas.RestoreNode(3, 4) && Bramble(GameData.DamageType.Poison) > poisonBefore
                    && Bramble(GameData.DamageType.Physical) == physicalBefore, "A Thornweaver Poison node increased Bramble's Poison component only");

                druidAtlas.Reset();
                var previousBook = currentMastery;
                var hits = new List<(string Name, Character Target, GameData.DamageType Type, int BeforeCritical, int Landed)>();
                int trial = 0;
                ObserveSchoolComponent = (branch, node, element, name, target, amount, dealt) =>
                {
                    if ((branch, node) is (4, 19) or (10, 19) && dealt > 0) hits.Add((name, target, element, amount, dealt));
                };
                void CastSchool(int branch)
                {
                    currentMastery = new SpellMasteryBook(PaladinFixtureOutput + ".school-trial-" + trial++);
                    hits.Clear();
                    foreach (var target in EnemiesNear(caster, foe.transform.position, MoonwellRadius))
                        target.MyStats.CurrentHP = target.MyStats.CurrentMaxHP;
                    Prepare(AbilityKey(branch, 19), 10);
                    RequirePaladinTest(CastAbility(branch, 19), $"Cast {GrandAtlas.Name(branch, 19)} +10 against {foe.MyStats.MyName}");
                }
                try
                {
                    druidAtlas.RestoreNode(4, 0);
                    RequirePaladinTest(druidAtlas.RestoreNode(4, 19), "Unlocked Moonwell Geyser");
                    CastSchool(4);
                    yield return new WaitForSeconds(2f);
                    var water = hits.First(hit => hit.Target == foe);
                    int frost = KeystoneDamageWithMastery(1000, 12, 19, 10, player, false);
                    int stone = KeystoneDamageWithMastery(1000, 14, 19, 10, player, false);
                    RequirePaladinTest(druidAtlas.RestoreNode(4, 4), "Allocated the +5% Water node");
                    CastSchool(4);
                    yield return new WaitForSeconds(2f);
                    var boostedWater = hits.First(hit => hit.Target == foe);
                    var moonwell = KeystoneSpell(4, 19);
                    UpdateKeystoneCard(moonwell, 4, 19, player.Level);
                    RequirePaladinTest(water.Type == GameData.DamageType.Elemental && boostedWater.Type == water.Type
                        && boostedWater.BeforeCritical > water.BeforeCritical && moonwell.SpellDesc.Contains("water damage")
                        && KeystoneDamageWithMastery(1000, 12, 19, 10, player, false) == frost
                        && KeystoneDamageWithMastery(1000, 14, 19, 10, player, false) == stone,
                        $"Water boosted Moonwell's noncritical damage {water.BeforeCritical} → {boostedWater.BeforeCritical}, with Frost and Physical geysers unchanged");

                    druidAtlas.Reset();
                    druidAtlas.RestoreNode(10, 0);
                    RequirePaladinTest(druidAtlas.RestoreNode(10, 19), "Unlocked Dark Horizon");
                    CastSchool(10);
                    yield return new WaitForSeconds(5f);
                    var impact = hits.First(hit => hit.Name == HorizonImpactName && hit.Target == foe);
                    var collapse = hits.Single(hit => hit.Name == HorizonCollapseName);
                    RequirePaladinTest(druidAtlas.RestoreNode(10, 7), "Allocated the +5% Void node");
                    CastSchool(10);
                    yield return new WaitForSeconds(5f);
                    var boostedImpact = hits.First(hit => hit.Name == HorizonImpactName && hit.Target == foe);
                    var boostedCollapse = hits.Single(hit => hit.Name == HorizonCollapseName);
                    RequirePaladinTest(impact.Type == GameData.DamageType.Void && collapse.Type == GameData.DamageType.Void
                        && boostedImpact.Type == impact.Type && boostedCollapse.Type == collapse.Type
                        && boostedImpact.BeforeCritical > impact.BeforeCritical && boostedCollapse.BeforeCritical > collapse.BeforeCritical,
                        $"Both live Void hits scaled: impact {impact.BeforeCritical} → {boostedImpact.BeforeCritical}, collapse {collapse.BeforeCritical} → {boostedCollapse.BeforeCritical} before mitigation");
                }
                finally
                {
                    ObserveSchoolComponent = null;
                    currentMastery = previousBook;
                    foreach (var npc in mutedEnemies) if (npc != null) npc.enabled = true;
                    caster.transform.position = startPos;
                    caster.transform.rotation = startRot;
                }
                yield break;
            }

            if (Environment.GetEnvironmentVariable("AR_DRUID_SPELL_SCHOOLS") == "1")
            {
                var rewards = (from branch in Enumerable.Range(0, GrandAtlas.Specs.Length)
                               from node in Enumerable.Range(0, GrandAtlas.NodeCount)
                               from reward in AtlasPassives.For(branch, node)
                               select (Branch: branch, Node: node, Reward: reward)).ToArray();
                var general = rewards.Where(row => row.Reward.Stat == AtlasStat.SpellDamage).ToArray();
                var schools = rewards.Where(row => AtlasPassives.IsSpellSchool(row.Reward.Stat)).ToArray();
                RequirePaladinTest(general.Length == 5 && general.Select(row => row.Branch).Distinct().Count() == 5
                    && schools.Select(row => row.Reward.Stat).Distinct().Count() == 9,
                    $"Atlas has {general.Length} general spell-damage nodes in different constellations and {schools.Length} school-specific rewards");
                foreach (var group in schools.GroupBy(row => row.Reward.Stat))
                {
                    var node = group.First(row => AtlasPassives.For(row.Branch, row.Node).Length == 1 || row.Reward.Stat == AtlasStat.BloodDamage);
                    druidAtlas.Reset();
                    float before = WorldrootGameplay.StackedSpellDamage(player, null, false, group.Key);
                    float beforeTick = WorldrootGameplay.StackedSpellDamage(player, null, true, group.Key);
                    float generic = WorldrootGameplay.StackedSpellDamage(player, null, false);
                    RequirePaladinTest(druidAtlas.RestoreNode(node.Branch, 0) && (node.Node == 0 || druidAtlas.RestoreNode(node.Branch, node.Node)),
                        $"Restored the original node IDs for {AtlasPassives.Name(group.Key)}");
                    int amount = druidAtlas.RawPassive(group.Key);
                    float tickOnly = druidAtlas.RawPassive(AtlasStat.PeriodicDamage);
                    float addedGeneral = WorldrootGameplay.StackedSpellDamage(player, null, false) - generic;
                    RequirePaladinTest(amount >= node.Reward.Amount
                        && Math.Abs(WorldrootGameplay.StackedSpellDamage(player, null, false, group.Key) - before - addedGeneral - amount) < .02f
                        && Math.Abs(WorldrootGameplay.StackedSpellDamage(player, null, true, group.Key) - beforeTick
                            - addedGeneral * (WorldrootGameplay.PeriodicSpellPowerPercent / 100f) - tickOnly - amount) < .02f,
                        $"{GrandAtlas.Specs[node.Branch]} gives the full +{amount}% school bonus to hits and ticks");
                }

                Spell Native(string name) => SpellConstellations.Catalog().First(spell => spell.SpellName == name);
                var bolt = Native("Magic Bolt");
                var lightning = Native("Major Lightning");
                var weakPoison = Native("Weak Poison");
                var voidTouch = Native("Void Touch");
                var blood = Native("Arterial Decay");
                var poisonEffect = AttachedEffect(weakPoison) ?? weakPoison;
                foreach (var spell in new[] { bolt, lightning, weakPoison, voidTouch, blood })
                {
                    var effect = AttachedEffect(spell) ?? spell;
                    PaladinLog($"NATIVE SCHOOL {spell.SpellName}: {spell.MyDamageType}, {effect.MyDamageType}, lifetap {spell.Lifetap}, {AtlasSpellSchools.Native(spell, effect.MyDamageType, effect)}");
                }
                RequirePaladinTest(AtlasSpellSchools.Native(bolt, bolt.MyDamageType) == AtlasStat.MagicDamage
                    && AtlasSpellSchools.Native(lightning, lightning.MyDamageType) == AtlasStat.LightningDamage
                    && AtlasSpellSchools.Native(weakPoison, poisonEffect.MyDamageType, poisonEffect) == AtlasStat.PoisonDamage
                    && AtlasSpellSchools.Native(voidTouch, voidTouch.MyDamageType) == AtlasStat.VoidDamage
                    && AtlasSpellSchools.Native(blood, blood.MyDamageType) == AtlasStat.BloodDamage,
                    "Magic Bolt, Major Lightning, Weak Poison, Void Touch and Arterial Decay resolved to their intended schools");
                RequirePaladinTest(AtlasSpellSchools.Keystone(16, 19, GameData.DamageType.Elemental) == AtlasStat.FireDamage
                    && AtlasSpellSchools.Keystone(12, 19, GameData.DamageType.Elemental) == AtlasStat.FrostDamage
                    && AtlasSpellSchools.Keystone(8, 19, GameData.DamageType.Magic) == AtlasStat.ArcaneDamage
                    && AtlasSpellSchools.Keystone(17, 19, GameData.DamageType.Elemental) == AtlasStat.LightningDamage
                    && AtlasSpellSchools.Keystone(17, 19, GameData.DamageType.Poison) == AtlasStat.PoisonDamage
                    && AtlasSpellSchools.Keystone(3, 19, GameData.DamageType.Physical) == null,
                    "Keystones distinguished fire, frost and arcane, and kept split damage components in separate schools");

                druidAtlas.Reset();
                druidAtlas.RestoreNode(3, 0);
                string key = AbilityKey(3, 18);
                RequirePaladinTest(druidAtlas.RestoreNode(3, 18), "Unlocked Endless Blight without changing the saved allocation format");
                float PoisonValue() => ScaleNativeSpellDamage(100f, 0f, 0, player, weakPoison, periodic: true,
                    damageType: poisonEffect.MyDamageType, effect: poisonEffect);
                float MagicValue() => ScaleNativeSpellDamage(100f, 0f, 0, player, bolt, periodic: false);
                int Blight(bool periodic) => KeystoneDamageWithMastery(1000, 3, 18, 0, player, periodic);
                int Bramble() => KeystoneDamageWithMastery(1000, 3, 19, 0, player, false, damageType: GameData.DamageType.Physical);
                float poisonBefore = PoisonValue(), magicBefore = MagicValue();
                int hitBefore = Blight(false), tickBefore = Blight(true), brambleBefore = Bramble();
                int poisonBonusBefore = druidAtlas.RawPassive(AtlasStat.PoisonDamage);
                RequirePaladinTest(druidAtlas.RestoreNode(3, 4) && druidAtlas.RawPassive(AtlasStat.PoisonDamage) - poisonBonusBefore == 5,
                    "The Thornweaver node grants +5% poison spell damage");
                RequirePaladinTest(PoisonValue() > poisonBefore && Math.Abs(MagicValue() - magicBefore) < .02f
                    && Blight(false) > hitBefore && Blight(true) > tickBefore && Bramble() == brambleBefore,
                    $"Poison scaling increased Weak Poison ({poisonBefore:0.##} → {PoisonValue():0.##}) and both Endless Blight components ({hitBefore} → {Blight(false)}, {tickBefore} → {Blight(true)}), with Magic Bolt and physical Bramble unchanged");
                RequirePaladinTest(druidAtlas.Refund(3, 4) && Math.Abs(PoisonValue() - poisonBefore) < .02f
                    && Blight(false) == hitBefore && Blight(true) == tickBefore, "Refund immediately removed the school bonus");
                druidAtlas.RestoreNode(3, 4);
                Prepare(key, 0);
                recentSpellDamage.Remove(key);
                RequirePaladinTest(CastAbility(3, 18), "Cast school-buffed Endless Blight on the native enemy");
                var hitDeadline = Time.time + 8f;
                while ((!recentSpellDamage.TryGetValue(key, out var sample) || sample.Amount <= 0 || sample.Tick <= 0)
                    && Time.time < hitDeadline) yield return null;
                RequirePaladinTest(recentSpellDamage.TryGetValue(key, out var landed) && landed.Target == foe && landed.Amount > 0 && landed.Tick > 0,
                    $"Endless Blight reached live combat on {foe.MyStats.MyName}: {landed.Amount} opening damage and {landed.Tick} per tick");
                foreach (var npc in mutedEnemies) if (npc != null) npc.enabled = true;
                caster.transform.position = startPos;
                caster.transform.rotation = startRot;
                yield break;
            }

            if (liveVeil)
            {
                string veilKey = AbilityKey(7, 18);
                string spiritKey = SpiritReturnMasteryKey;
                druidAtlas.RestoreNode(7, 0);
                RequirePaladinTest(druidAtlas.RestoreNode(7, 18) && druidAtlas.RestoreNode(7, 19), "Unlocked both Druid spells in ErenTest");
                var previousBook = currentMastery;
                currentMastery = new SpellMasteryBook(PaladinFixtureOutput + ".live-veil-xp");
                try
                {
                    if (Environment.GetEnvironmentVariable("AR_DRUID_TIMER_ONLY") != "1")
                    {
                    Prepare(veilKey, 10);
                    control.CurrentTarget = null;
                    RequirePaladinTest(AbilityRank(7, 18) == 10 && CastAbility(7, 18), "Cast Beyond the Veil +10");
                    yield return new WaitForSeconds(EffectiveKeystoneCastTime(7, 18, 10, player) + .2f);
                    RequirePaladinTest(HasBoon(caster, Boon.Veil), "Beyond the Veil +10 is active");
                    var original = boons[(caster, Boon.Veil)];

                    Prepare(spiritKey, 10);
                    control.CurrentTarget = null;
                    RequirePaladinTest(AbilityRank(7, 19) == 10 && CastAbility(7, 19), "Cast Spirit Return +10");
                    yield return new WaitForSeconds(SpiritDelay + EffectiveKeystoneCastTime(7, 19, 10, player) + .85f);
                    RequirePaladinTest(HasBoon(caster, Boon.Veil) && HasBoon(caster, Boon.SpiritReturn)
                        && boons[(caster, Boon.Veil)].End == original.End
                        && barriers.TryGetValue(caster, out var wispWard) && wispWard.Amount > 0,
                        "The +10 wisp created its combo ward and Veil retained its original expiration");
                    PaladinLog($"WISP ward {barriers[caster].Amount} HP, Veil originally {original.Length:0.00}s, {original.End-Time.time:0.00}s remaining");

                    liveVeilEnemy = foe;
                    liveVeilHit = null;
                    foe.MyNPC.enabled = true;
                    foe.MyNPC.AggroOn(caster);
                    float liveDeadline = Time.time + 9f;
                    while (!liveVeilHit.HasValue && Time.time < liveDeadline && HasBoon(caster, Boon.Veil))
                        yield return null;
                    foe.MyNPC.enabled = false;
                    RequirePaladinTest(liveVeilHit.HasValue, $"Observed a landed attack from {foe.MyStats.MyName}'s own AI");
                    var strike = liveVeilHit.Value;
                    int expectedVeil = EventExperience(caster, veilKey, 1);
                    int expectedSpirit = EventExperience(caster, spiritKey, 1);
                    PaladinLog($"LIVE HIT {strike.Method}, HP lost {strike.HealthLost}, ward absorbed {strike.WardSpent}, Veil +{strike.VeilXP/(double)SpellMasteryBook.ExperiencePrecision:0.###} XP, Spirit Return +{strike.SpiritXP/(double)SpellMasteryBook.ExperiencePrecision:0.###} XP");
                    RequirePaladinTest(strike.VeilXP == expectedVeil && strike.SpiritXP == expectedSpirit,
                        "The same landed enemy hit credited each +10 keystone exactly one mastery event");
                    PaladinLog($"AFTER HIT Druid alive {caster.Alive}, HP {player.CurrentHP}, Veil active {HasBoon(caster, Boon.Veil)}");
                    yield break;
                    }

                    druidAtlas.RestoreNode(15, 0);
                    RequirePaladinTest(druidAtlas.RestoreNode(15, 18) && druidAtlas.RestoreNode(15, 19), "Unlocked Dream Prison and Lucid Mind");
                    string prisonKey = AbilityKey(15, 18);
                    Prepare(prisonKey, 4);
                    RequirePaladinTest(CastAbility(15, 18), "Cast Dream Prison +4 on the real enemy");
                    yield return new WaitForSeconds(EffectiveKeystoneCastTime(15, 18, 4, player) + .25f);
                    var originalTrap = dreamPrisons[foe];
                    var originalSlow = dreamPrisonSlows[foe.MyStats];
                    RequirePaladinTest(Math.Abs(originalSlow.End - originalTrap.End - 10f) < .02f
                        && Math.Abs(originalSlow.BondEnd - originalTrap.End) < .02f
                        && DreamPrisonSlowFor(foe.MyStats) == DreamPrisonSlow
                        && Math.Abs(HostileCastTime(2f, foe.MyStats) - 2.7f) < .02f
                        && Math.Abs(DreamPrisonAttackProgress(60, foe.MyStats) - 39f) < .02f,
                        "Dream Prison applied a 10s trap and bond and a separate 20s attack/cast slow");
                    var nativeEnemySpell = foe.MySpells.KnownSpells.FirstOrDefault(spell => spell && IsDamageSpell(spell))
                        ?? Resources.FindObjectsOfTypeAll<Spell>().First(spell => spell && spell.SpellName == "Moon Bolt");
                    RequirePaladinTest(!foe.MySpells.StartSpell(nativeEnemySpell, player) && !dreamPrisons.ContainsKey(foe)
                        && dreamPrisonSlows[foe.MyStats] == originalSlow && HasDreamBond(foe, caster),
                        $"Dream Prison interrupted the native {nativeEnemySpell.SpellName} attempt and kept the bond and slow clocks");

                    var echoTargets = new List<Character> { foe };
                    var moved = new List<(Character Enemy, Vector3 Position)>();
                    foreach (var candidate in mutedEnemies.Select(npc => npc.GetComponent<Character>())
                        .Where(enemy => enemy != foe && enemy != null && enemy.IsAliveForFixture(caster))
                        .OrderBy(enemy => Vector3.Distance(foe.transform.position, enemy.transform.position)))
                    {
                        Vector3 old = candidate.transform.position;
                        Vector3 offset = (echoTargets.Count == 1 ? Vector3.right : Vector3.left) * 1.7f;
                        if (!NavMesh.SamplePosition(foe.transform.position + offset, out var point, 1.6f, NavMesh.AllAreas)) continue;
                        candidate.transform.position = point.position + Vector3.up * .15f;
                        Physics.SyncTransforms();
                        if (!Visible(candidate) || !Near(foe, candidate, LucidEchoRange / 2f))
                        {
                            candidate.transform.position = old;
                            continue;
                        }
                        candidate.MyNPC.CurrentAggroTarget = caster;
                        candidate.MyNPC.AggroTable.Add(new AggroSlot(caster, 5000));
                        moved.Add((candidate, old));
                        echoTargets.Add(candidate);
                        if (echoTargets.Count == 3) break;
                    }
                    RequirePaladinTest(echoTargets.Count == 3, "Placed three native enemies in range and line of sight for Lucid Echo");
                    var echoHits = new List<(Character Enemy, int Damage)>();
                    liveLucidEcho = (target, hop, damage) => echoHits.Add((target, damage));
                    float lucidEnd = 0f;
                    try
                    {
                        foreach (int rank in new[] { 4, 10 })
                        {
                            Prepare(AbilityKey(15, 19), rank);
                            control.CurrentTarget = null;
                            foreach (var enemy in echoTargets) enemy.MyStats.CurrentHP = enemy.MyStats.CurrentMaxHP;
                            echoHits.Clear();
                            RequirePaladinTest(CastAbility(15, 19) && CanEchoLucid(caster), $"Cast Lucid Mind +{rank} and armed its echo");
                            var lucid = boons[(caster, Boon.Lucid)];
                            lucidEnd = lucid.End;
                            RequirePaladinTest(Math.Abs(lucid.Length - LucidWindow) < .02f && LucidCastTime(2f, 2f, caster, 1f) < 2f,
                                $"Lucid Mind +{rank} starts with the 10s damage buff and cast haste");
                            keystoneRankSource = (8, 19, 0);
                            try { Hit(caster, foe, 10, canOpen: true, type: GameData.DamageType.Magic); }
                            finally { keystoneRankSource = null; }
                            yield return new WaitForSeconds(.95f);
                            PaladinLog($"LUCID +{rank} echo results {string.Join(", ", echoHits.Select(hit => hit.Enemy.MyStats.MyName + " " + hit.Damage))}");
                            RequirePaladinTest(echoHits.Count == LucidEchoTargets(rank) && echoHits.All(hit => hit.Damage > 0)
                                && echoHits.Select(hit => hit.Enemy).Distinct().Count() == echoHits.Count,
                                $"Lucid Mind +{rank} landed on {LucidEchoTargets(rank)} distinct real enemies");
                            RequirePaladinTest(!CanEchoLucid(caster) && HasBoon(caster, Boon.Lucid)
                                && boons[(caster, Boon.Lucid)].End == lucidEnd && LucidCastTime(2f, 2f, caster, 1f) == 2f,
                                "The echo spent its haste charge and the damage buff kept its original expiration");
                        }
                    }
                    finally
                    {
                        liveLucidEcho = null;
                        foreach (var entry in moved) entry.Enemy.transform.position = entry.Position;
                    }

                    while (Time.time <= originalSlow.BondEnd + .05f) yield return null;
                    RequirePaladinTest(!HasDreamBond(foe, caster) && DreamPrisonSlowFor(foe.MyStats) == DreamPrisonSlow
                        && !enemyDebuffs.ContainsKey((foe, EnemyDebuff.DreamBond)), "Dream Bond expired naturally while the slow stayed active");
                    while (Time.time <= lucidEnd + .05f) yield return null;
                    RequirePaladinTest(!HasBoon(caster, Boon.Lucid) && !boons.ContainsKey((caster, Boon.Lucid)),
                        "Lucid Mind expired naturally and was removed from the buff list");
                    while (Time.time <= originalSlow.End + .05f) yield return null;
                    RequirePaladinTest(DreamPrisonSlowFor(foe.MyStats) == 0 && !enemyDebuffs.ContainsKey((foe, EnemyDebuff.DreamPrisonSlow)),
                        "Dream Prison's full 20s slow expired and its debuff marker cleared");

                    var hudBoons = (Boon[])Enum.GetValues(typeof(Boon));
                    foreach (var boon in hudBoons)
                    {
                        Grant(caster, boon, .75f);
                        var icon = BoonIcon(boon);
                        if (!HasBoon(caster, boon) || !KeystoneSpell(icon.Branch, icon.Node))
                            throw new InvalidOperationException("Missing active timer or icon for " + boon);
                    }
                    RequirePaladinTest(hudBoons.Length == boons.Count(entry => entry.Key.Target == caster),
                        $"Every shared custom buff timer initialized with an icon ({hudBoons.Length} types)");
                    var targetMarkers = (EnemyDebuff[])Enum.GetValues(typeof(EnemyDebuff));
                    control.CurrentTarget = foe;
                    var targetIcons = (List<TargetStatusIcon>)AccessTools.Field(typeof(ShowTargetEffects), "AllIcons").GetValue(GameData.NPCEffects);
                    foreach (var marker in targetMarkers)
                    {
                        MarkEnemyDebuff(foe, marker, 2f, announce: false);
                        var timedMarker = enemyDebuffs[(foe, marker)];
                        var icon = targetIcons.Find(candidate => candidate != null && candidate.Effect == timedMarker.Effect.Effect);
                        if (icon == null || Math.Abs(icon.Duration - (timedMarker.Ends - Time.time)) > .1f)
                            throw new InvalidOperationException("Duration or native target icon missing for " + marker);
                        ClearEnemyDebuff(foe, marker);
                    }
                    RequirePaladinTest(targetMarkers.Length == enemyDebuffSpells.Count,
                        $"Every shared custom enemy marker initialized with a timer and a native target icon ({targetMarkers.Length} types)");

                    MarkEnemyDebuff(foe, EnemyDebuff.DreamBond, .8f, announce: false);
                    var timerSpell = enemyDebuffSpells[EnemyDebuff.DreamBond];
                    float startDebuff = targetIcons.Find(icon => icon != null && icon.Effect == timerSpell).Duration;
                    Ward(caster, 25, .8f, scaleBuff: false, defenseKey: veilKey);
                    FortifyRank(caster, 0, .8f, 4, veilKey);
                    yield return new WaitForSeconds(.3f);
                    var liveDebuff = targetIcons.Find(icon => icon != null && icon.Effect == timerSpell);
                    var wardClock = barriers[caster];
                    var armorClock = rankArmor[player];
                    RequirePaladinTest(liveDebuff != null && liveDebuff.Duration < startDebuff - .2f
                        && StatusProgress(wardClock.Expires - Time.time, wardClock.Duration) is > 0f and < .8f
                        && StatusProgress(armorClock.End - Time.time, armorClock.Duration) is > 0f and < .8f,
                        "A live enemy icon counted down and generic ward/armor bars advanced from their original duration");
                    yield return new WaitForSeconds(1f);
                    RequirePaladinTest(!boons.Keys.Any(key => key.Target == caster) && !barriers.ContainsKey(caster)
                        && !rankArmor.ContainsKey(player) && !enemyDebuffs.ContainsKey((foe, EnemyDebuff.DreamBond))
                        && !targetIcons.Any(icon => icon != null && icon.Effect == timerSpell),
                        "Shared buff, ward, armor and enemy icon state cleared after natural expiry");

                    var nativeTimers = Resources.FindObjectsOfTypeAll<Spell>().Where(spell => spell && spell.SpellDurationInTicks > 0
                        && !string.IsNullOrEmpty(spell.Id) && !spell.Id.StartsWith("ar_", StringComparison.Ordinal)
                        && !spell.Id.StartsWith("atlas_", StringComparison.Ordinal)).GroupBy(spell => spell.Id)
                        .Select(family => family.First()).ToArray();
                    RequirePaladinTest(nativeTimers.Length > 0 && nativeTimers.All(spell => new StatusEffect(spell, true, true, caster).Duration == spell.SpellDurationInTicks),
                        $"Checked native status initialization against all {nativeTimers.Length} loaded timed spell definitions");
                    var keystones = AllKeystones().ToArray();
                    foreach (var path in keystones)
                    foreach (int rank in new[] { 0, 10 })
                    {
                        float cast = EffectiveKeystoneCastTime(path.Branch, path.Node, rank, player);
                        float recharge = EffectiveKeystoneRecharge(path.Branch, path.Node, rank);
                        if (float.IsNaN(cast) || float.IsInfinity(cast) || cast < 0f
                            || float.IsNaN(recharge) || float.IsInfinity(recharge) || recharge <= 0f)
                            throw new InvalidOperationException("Invalid cast or recharge timer for " + GrandAtlas.Name(path.Branch, path.Node));
                    }
                    PaladinLog($"Checked Base and +10 cast/recharge inputs for all {keystones.Length} Druid keystones.");
                }
                finally
                {
                    liveVeilEnemy = null;
                    liveVeilHit = null;
                    liveVeilBefore = null;
                    currentMastery = previousBook;
                    ResetDruidEffects();
                    barriers.Remove(caster);
                    foreach (var npc in mutedEnemies) if (npc != null) npc.enabled = true;
                    caster.transform.position = startPos;
                    caster.transform.rotation = startRot;
                    player.CurrentHP = player.CurrentMaxHP;
                }
                yield break;
            }

            if (Environment.GetEnvironmentVariable("AR_DRUID_SPIRIT_MASTERY") == "1")
            {
                string veilKey = AbilityKey(7, 18);
                string spiritKey = SpiritReturnMasteryKey;
                druidAtlas.RestoreNode(7, 0);
                druidAtlas.RestoreNode(15, 0);
                RequirePaladinTest(druidAtlas.RestoreNode(7, 18) && druidAtlas.RestoreNode(7, 19)
                    && druidAtlas.RestoreNode(15, 18) && druidAtlas.RestoreNode(15, 19), "Unlocked the four Druid spells");
                var previousBook = currentMastery;
                currentMastery = new SpellMasteryBook(PaladinFixtureOutput + ".spirit-xp");
                try
                {
                    int XP(string key) => -currentMastery.ExperienceToNextLevel(key, 0);
                    void CastSupport(int node)
                    {
                        Prepare(AbilityKey(7, node), 0);
                        control.CurrentTarget = null;
                        RequirePaladinTest(CastAbility(7, node), "Cast " + GrandAtlas.Name(7, node) + " on the Druid");
                    }

                    int spiritBefore = XP(spiritKey);
                    int veilBefore = XP(veilKey);
                    Incoming(15);
                    RequirePaladinTest(XP(spiritKey) == spiritBefore && XP(veilKey) == veilBefore, "Unbuffed enemy hit gave neither spell XP");
                    CastSupport(19);
                    RequirePaladinTest(HasBoon(caster, Boon.SpiritReturn) && !HasBoon(caster, Boon.Veil), "Spirit Return applied its resistance buff by itself");
                    Incoming(15, magic: true);
                    RequirePaladinTest(XP(spiritKey) - spiritBefore == EventExperience(caster, spiritKey, 1)
                        && XP(veilKey) == veilBefore, "One incoming enemy spell hit credited exactly one Spirit Return event");

                    CastSupport(18);
                    var veil = boons[(caster, Boon.Veil)];
                    CastSupport(19);
                    yield return new WaitForSeconds(SpiritDelay + EffectiveKeystoneCastTime(7, 19, 0, player) + .75f);
                    PaladinLog($"COMBO veil {HasBoon(caster, Boon.Veil)}, spirit {HasBoon(caster, Boon.SpiritReturn)}, original expiry {veil.End:0.00}, current expiry {(boons.TryGetValue((caster, Boon.Veil), out var activeVeil) ? activeVeil.End : -1f):0.00}, time {Time.time:0.00}, ward {(barriers.TryGetValue(caster, out var observedWard) ? observedWard.Amount : 0)}, timed actions {timed.Count}");
                    RequirePaladinTest(HasBoon(caster, Boon.SpiritReturn) && HasBoon(caster, Boon.Veil)
                        && boons[(caster, Boon.Veil)].End == veil.End
                        && barriers.TryGetValue(caster, out var spiritWard) && spiritWard.Amount > 0,
                        "The combined wisp ward activated and the original Veil stayed active with its original expiry");

                    spiritBefore = XP(spiritKey);
                    veilBefore = XP(veilKey);
                    Incoming(15);
                    RequirePaladinTest(XP(spiritKey) - spiritBefore == EventExperience(caster, spiritKey, 1)
                        && XP(veilKey) - veilBefore == EventExperience(caster, veilKey, 1),
                        "One incoming enemy attack credited each buff once");
                    boons[(caster, Boon.Veil)] = (Time.time - 1f, veil.Length, veil.Potency);
                    var spirit = boons[(caster, Boon.SpiritReturn)];
                    boons[(caster, Boon.SpiritReturn)] = (Time.time - 1f, spirit.Length, spirit.Potency);
                    barriers.Remove(caster);
                    spiritBefore = XP(spiritKey);
                    veilBefore = XP(veilKey);
                    Incoming(15);
                    RequirePaladinTest(XP(spiritKey) == spiritBefore && XP(veilKey) == veilBefore, "Enemy hit after both buffs expired gave neither spell XP");

                    var (level, _, _) = currentMastery.Progress(spiritKey);
                    int immediate = Pct(player.CurrentMaxHP, SpiritInitial(0));
                    int delayed = Pct(player.CurrentMaxHP, SpiritDelayed(0));
                    int oldFlat = LinearSpellMastery(spiritKey).Current;
                    int initial = SpiritReturnHealValue(immediate, 0, player);
                    int later = SpiritReturnHealValue(delayed, 0, player);
                    currentMastery.AwardPrecise(spiritKey, currentMastery.ExperienceToNextLevel(spiritKey, level));
                    int newFlat = LinearSpellMastery(spiritKey).Current;
                    RequirePaladinTest(newFlat == oldFlat + 1
                        && SpiritReturnHealValue(immediate, 0, player) == WorldrootGameplay.ScaleSpellHealing(immediate, newFlat, player, 0)
                        && SpiritReturnHealValue(delayed, 0, player) == WorldrootGameplay.ScaleSpellHealing(delayed, newFlat, player, 0),
                        $"A Spirit Return level added exactly 1 flat base HP to both heals (effective {initial} → {SpiritReturnHealValue(immediate, 0, player)}, {later} → {SpiritReturnHealValue(delayed, 0, player)})");

                    string prison = AbilityKey(15, 18);
                    Prepare(prison, 3);
                    RequirePaladinTest(CastAbility(15, 18), "Cast Dream Prison +3");
                    yield return new WaitForSeconds(1.5f);
                    RequirePaladinTest(dreamPrisons.ContainsKey(foe) && !HasDreamBond(foe, caster), "Dream Prison +3 has its trap without a bond");
                    int PrepareDamage(Character source, Character target)
                    {
                        int damage = 1000;
                        ApplyIncomingHit(target, ref damage, source, out _, physical: false);
                        return damage;
                    }
                    int outgoing = PrepareDamage(caster, foe);
                    int incoming = PrepareDamage(foe, caster);
                    Prepare(prison, 4);
                    RequirePaladinTest(CastAbility(15, 18), "Cast Dream Prison +4");
                    yield return new WaitForSeconds(1.5f);
                    int bondedOutgoing = PrepareDamage(caster, foe);
                    int bondedIncoming = PrepareDamage(foe, caster);
                    RequirePaladinTest(HasDreamBond(foe, caster) && bondedOutgoing == Scale(outgoing, 15)
                        && Math.Abs(bondedIncoming - Scale(incoming, -15)) <= 1,
                        $"Dream Bond changed damage in the combat hook from {outgoing} to {bondedOutgoing} outgoing and {incoming} to {bondedIncoming} incoming");
                    RequirePaladinTest(TriggerDreamPrison(foe, "fixture cast") && HasDreamBond(foe, caster),
                        "The bond survived the interruption");
                    var bond = dreamPrisonSlows[foe.MyStats];
                    dreamPrisonSlows[foe.MyStats] = (bond.Caster, bond.End, bond.Scene, Time.time - 1f);
                    RequirePaladinTest(PrepareDamage(caster, foe) == outgoing && PrepareDamage(foe, caster) == incoming,
                        "Bond damage modifiers stopped on expiry");
                    Prepare(AbilityKey(15, 19), 0);
                    control.CurrentTarget = null;
                    RequirePaladinTest(CastAbility(15, 19) && CanEchoLucid(caster), "Cast Lucid Mind and armed its echo");
                    RequirePaladinTest(PrepareDamage(caster, foe) == Scale(outgoing, 10), "Lucid Mind added 10% damage in the combat hook");
                    SpendLucidEcho(caster, foe);
                    RequirePaladinTest(!CanEchoLucid(caster) && PrepareDamage(caster, foe) == Scale(outgoing, 10),
                        "Lucid damage remained active after its one-shot Arcane Echo was spent");
                    var lucid = boons[(caster, Boon.Lucid)];
                    boons[(caster, Boon.Lucid)] = (Time.time - 1f, lucid.Length, lucid.Potency);
                    RequirePaladinTest(PrepareDamage(caster, foe) == outgoing, "Lucid Mind damage ended on expiry");
                }
                finally
                {
                    currentMastery = previousBook;
                    ResetDruidEffects();
                    barriers.Remove(caster);
                    foreach (var npc in mutedEnemies) if (npc != null) npc.enabled = true;
                    caster.transform.position = startPos;
                    caster.transform.rotation = startRot;
                    player.CurrentHP = player.CurrentMaxHP;
                }
                yield break;
            }

            foreach (var path in new[] { (6, 19), (14, 18), (13, 18), (8, 19), (15, 18) })
            {
                druidAtlas.RestoreNode(path.Item1, 0);
                RequirePaladinTest(druidAtlas.RestoreNode(path.Item1, path.Item2), "Fixture unlocked Druid " + GrandAtlas.Name(path.Item1, path.Item2));
            }

            var observations = new Dictionary<(string Spell, int Rank), int>();
            int[] druidRanks = convictionParity ? new[] { 0, 10 } : tierTen ? new[] { 10 }
                : Environment.GetEnvironmentVariable("AR_PALADIN_REPEAT_DRUID") == "0" ? Array.Empty<int>() : new[] { 0, 10 };
            foreach (int rank in druidRanks)
            {
                foreach (var path in new[] { (13, 18), (8, 19) })
                {
                    string key = AbilityKey(path.Item1, path.Item2);
                    string name = GrandAtlas.Name(path.Item1, path.Item2);
                    int mana = EffectiveKeystoneMana(path.Item1, path.Item2, rank, player.Level, player);
                    int damage = 0;
                    int sampleGoal = convictionParity ? 3 : 1;
                    var samples = new List<int>(sampleGoal);
                    long MeterDamage() => Meter.Rows(false).Where(row => row.Name == name).Sum(row => row.Total);
                    if (convictionParity) Meter.ResetBetweenFights = false;
                    for (int attempt = 0; attempt < sampleGoal + 5 && samples.Count < sampleGoal; attempt++)
                    {
                        Prepare(key, rank);
                        if (convictionParity) ResetDruidEffects();
                        if (tierTen && !OwnAbility(path.Item1, path.Item2))
                        {
                            var current = worldroot.CurrentAtlas;
                            current.RestoreNode(path.Item1, 0);
                            current.RestoreNode(path.Item1, path.Item2);
                        }
                        long before = convictionParity ? MeterDamage() : 0L;
                        RequirePaladinTest(CastAbility(path.Item1, path.Item2),
                            $"Druid {name} rank {rank} cast ({Status}, alive {caster.Alive}, usable {Available}, owns {OwnAbility(path.Item1, path.Item2)})");
                        yield return new WaitForSecondsRealtime(path.Item1 == 13 ? 7.8f : 1.8f);
                        damage = convictionParity ? (int)(MeterDamage() - before) : foe.MyStats.CurrentMaxHP - foe.MyStats.CurrentHP;
                        if (damage > 0) samples.Add(damage);
                        if (damage == 0) PaladinLog($"{name} produced zero damage on attempt {attempt+1}, released {abilityCooldown.ContainsKey(key)}, status {Status}, player alive {caster.Alive}, usable {CanCastKeystone(player)}, owns {OwnAbility(path.Item1,path.Item2)}");
                    }
                    RequirePaladinTest(samples.Count == sampleGoal, $"Druid {name} rank {rank} landed {sampleGoal} measured casts");
                    samples.Sort();
                    damage = samples[samples.Count / 2];
                    string sampleRange = convictionParity ? $" | samples {string.Join(", ", samples)}" : "";
                    PaladinLog($"MEASURE Druid | {name} | rank {rank} | damage {damage} | mana {mana} | recharge {EffectiveKeystoneRecharge(path.Item1, path.Item2, rank):0.##}{sampleRange}");
                    observations[(name, rank)] = damage;
                }
                if (convictionParity) continue;
                Prepare(AbilityKey(6, 19), rank);
                control.CurrentTarget = null;
                RequirePaladinTest(CastAbility(6, 19), $"Druid Ancient Shell rank {rank} cast ({Status}, alive {caster.Alive}, {player.CurrentMana} mana)");
                RequirePaladinTest(barriers.TryGetValue(caster, out var shell) && shell.Amount > 0, "Ancient Shell put its ward on the Druid");
                PaladinLog($"MEASURE Druid | Ancient Shell | rank {rank} | ward {shell.Amount}/{player.CurrentMaxHP} HP");
                barriers.Remove(caster);
                Prepare(AbilityKey(14, 18), rank);
                control.CurrentTarget = null;
                RequirePaladinTest(CastAbility(14, 18), $"Druid Mountain Heart rank {rank} cast ({Status})");
                yield return new WaitForSecondsRealtime(1.05f);
                int raw = tierTen ? 50 : 250;
                if (tierTen) caster.Invulnerable = false;
                int mountainHit = Incoming(raw);
                PaladinLog($"MEASURE Druid | Mountain Heart | rank {rank} | first {raw} raw physical hit took {mountainHit} HP (HP {player.CurrentMaxHP})");
                ResetDruidEffects();
            }

            if (tierTen)
            {
                if (convictionParity)
                {
                    AscendantRealmsPlugin.OpenInventoryWorkspace(-1);
                    var panel = AccessTools.Field(typeof(AscendantRealmsPlugin), "activeAtlas").GetValue(null);
                    AccessTools.DeclaredMethod(typeof(AscendantRealmsPlugin), "SelectBranch").Invoke(panel, new object[] { 8 });
                    AccessTools.DeclaredMethod(typeof(AscendantRealmsPlugin), "SelectNode").Invoke(panel, new object[] { 19 });
                    yield return new WaitForEndOfFrame();
                    SavePaladinAtlasFrame("druid-tier10-description.png");
                }
                foreach (var npc in mutedEnemies) if (npc != null) npc.enabled = true;
                caster.transform.position = startPos;
                caster.transform.rotation = startRot;
                player.CurrentHP = player.CurrentMaxHP;
                yield break;
            }

            Prepare(AbilityKey(15, 18), 0);
            foe.MyStats.ResetMHAtkDelay(180f);
            RequirePaladinTest(CastAbility(15, 18), $"Druid Dream Prison Base cast: {Status}");
            yield return new WaitForSecondsRealtime(.18f);
            RequirePaladinTest(dreamPrisons.ContainsKey(foe) && dreamPrisonSlows.TryGetValue(foe.MyStats, out var dreamSlow)
                && dreamSlow.End - Time.time > 18f, "Dream Prison applied its fresh 20-second slowdown");
            float castDelay = HostileCastTime(2, foe.MyStats);
            float startClock = Time.time;
            float startDelay = foe.MyStats.GetMHAtkDelay();
            yield return new WaitForSecondsRealtime(.42f);
            float rate = (startDelay - foe.MyStats.GetMHAtkDelay()) / ((Time.time - startClock) * 60f);
            PaladinLog($"DREAM timing · cast 2 → {castDelay:0.####} sec · observed attack countdown rate {rate:0.####}x");
            RequirePaladinTest(Math.Abs(castDelay - 2.7f) < .001f && Math.Abs(rate - .65f) < .13f,
                "Dream Prison increased enemy cast time by 35% and the live attack timer ran at 65% speed");
            RequirePaladinTest(!foe.MySpells.StartSpell(Resources.FindObjectsOfTypeAll<Spell>().First(spell => spell.SpellName == "Moon Bolt"), player)
                && !dreamPrisons.ContainsKey(foe) && DreamPrisonSlowFor(foe.MyStats) == 35,
                "The native enemy cast was interrupted and the slow survived the interrupt");
            var markedTarget = dreamPrisonSlows[foe.MyStats];
            dreamPrisonSlows[foe.MyStats] = (markedTarget.Caster, Time.time - 1, markedTarget.Scene, 0f);
            RequirePaladinTest(HostileCastTime(2, foe.MyStats) == 2 && DreamPrisonAttackProgress(60, foe.MyStats) == 60,
                "Expired Dream Prison restores the original cast and attack timing");
            yield return new WaitForSecondsRealtime(.2f);

            // Use the copied Druid's body and non-weapon gear so only the class and required weapon change.
            // This changes test runtime state and uses a separate Paladin Atlas sidecar in the test clone.
            player.CharacterClass = GameData.ClassDB.Paladin;
            var testLedger = GetLedger(player);
            RequirePaladinTest(IsPaladin(player) && testLedger != null && !OwnAbility(6, 19), "Paladin used the class-specific Atlas without inheriting Druid keystones");

            foreach (var art in PaladinPrototypeArts)
                RequirePaladinTest(OwnPaladinArt(art) || UnlockPaladinArt(art), "Unlocked " + PaladinArtName(art) + " through the prototype Atlas");
            RequirePaladinTest(WithKeystones(caster.MySpells).Count(spell => spell.Id != null && spell.Id.StartsWith(PaladinSpellPrefix)) == 4,
                "All four Paladin keystones appeared in the native spellbook and hotkey list");
            RequirePaladinTest(GameData.SpellDatabase.GetSpellByID(PaladinSpellPrefix + "2") == PaladinSpell(PaladinArt.Syzygy),
                "A saved Syzygy hotkey ID resolves through the native spell database");

            var moonBolt = Resources.FindObjectsOfTypeAll<Spell>().First(spell => spell.SpellName == "Moon Bolt");
            if (!caster.MySpells.KnownSpells.Contains(moonBolt)) caster.MySpells.KnownSpells.Add(moonBolt);
            foreach (int rank in new[] { 0, 10 })
            {
                var art = PaladinArt.Verdict;
                Equip(oneHand, shield);
                Prepare(PaladinKey(art), rank);
                RequirePaladinTest(!CastPaladinArt(art) && !string.IsNullOrEmpty(Status), "Verdict rejected a one-handed weapon");
                Equip(weapon, inventory.Empty);
                Prepare(PaladinKey(art), rank);
                // The native skill hook is tested separately. Prime the mark here for an identical landed-hit comparison.
                if (rank == 10) paladinSunders[foe] = Time.time + 8;
                RequirePaladinTest(CastPaladinArt(art), $"Paladin Verdict rank {rank} cast: {Status}");
                int verdictDamage = foe.MyStats.CurrentMaxHP - foe.MyStats.CurrentHP;
                RequirePaladinTest(verdictDamage > 0 && !HasSunder(foe), "Verdict landed one physical hit and used its eligible mark");
                PaladinLog($"MEASURE Paladin | Verdict | rank {rank} | damage {verdictDamage} | mana {PaladinMana(art, rank, player)} | recharge {PaladinCooldownRemaining(art):0.##}");

                art = PaladinArt.Syzygy;
                Prepare(PaladinKey(art), rank);
                for (int attempt = 0; attempt < 4 && !HasPaladinMark(foe); attempt++)
                {
                    RequirePaladinTest(caster.MySpells.StartSpell(moonBolt, foe.MyStats), $"Native Moon Bolt started before Syzygy rank {rank}");
                    yield return new WaitForSecondsRealtime(1.05f);
                }
                RequirePaladinTest(HasPaladinMark(foe), "A landed native Moon Bolt marked the enemy");
                foe.MyStats.CurrentHP = foe.MyStats.CurrentMaxHP;
                nextAbility = 0f;
                RequirePaladinTest(CastPaladinArt(art), $"Paladin Syzygy rank {rank} began casting: {Status}");
                yield return new WaitForSecondsRealtime(.9f);
                int syzygy = foe.MyStats.CurrentMaxHP - foe.MyStats.CurrentHP;
                RequirePaladinTest(syzygy > 0 && !HasPaladinMark(foe), "Syzygy landed and consumed the mark exactly once");
                PaladinLog($"MEASURE Paladin | Syzygy | rank {rank} | damage {syzygy} | mana {PaladinMana(art, rank, player)} | recharge {PaladinCooldownRemaining(art):0.##}");

                art = PaladinArt.Rampart;
                Prepare(PaladinKey(art), rank);
                RequirePaladinTest(!CastPaladinArt(art), "Rampart rejected a missing shield");
                Equip(oneHand, shield);
                int noRampart = Incoming(500);
                Prepare(PaladinKey(art), rank);
                RequirePaladinTest(CastPaladinArt(art), $"Paladin Last Rampart rank {rank} cast: {Status}");
                int start = rampart.Remaining;
                caster.transform.rotation = normalDirection * Quaternion.Euler(0, 180f, 0);
                Incoming(250);
                RequirePaladinTest(rampart.Charges == 2, "Rear attack left both Rampart charges");
                caster.transform.rotation = normalDirection;
                player.CurrentHP = player.CurrentMaxHP;
                int first = Incoming(500);
                int second = Incoming(250);
                PaladinLog($"RAMPART debug charges {rampart.Charges}, remaining {rampart.Remaining}, baseline {noRampart}, hits {first}/{second}, alignment {Vector3.Dot(caster.transform.forward, (foe.transform.position - caster.transform.position).normalized):0.##}, alive {caster.Alive}");
                // Native attacks can be completely blocked or may exhaust the full protection budget.
                for (int attempt = 0; attempt < 4 && rampart.Charges > 0 && rampart.Remaining > 0; attempt++)
                {
                    player.CurrentHP = player.CurrentMaxHP;
                    Incoming(160);
                }
                RequirePaladinTest((rampart.Charges == 0 || rampart.Remaining == 0) && rampart.Remaining < start,
                    "Frontal hits spent the two charges or exhausted the shared cap");
                player.CurrentHP = player.CurrentMaxHP;
                Incoming(250);
                RequirePaladinTest(rampart.Charges == 0 || rampart.Remaining == 0, "A further hit could not reuse the exhausted brace");
                PaladinLog($"MEASURE Paladin | Last Rampart | rank {rank} | prevented {start-rampart.Remaining} | initial budget {start}/{player.CurrentMaxHP} HP | first hit {first} vs {noRampart} no brace | second {second}");

                art = PaladinArt.Dawnseal;
                Prepare(PaladinKey(art), rank);
                player.CurrentHP = Math.Max(1, player.CurrentMaxHP * 3 / 5);
                control.CurrentTarget = null;
                RequirePaladinTest(CastPaladinArt(art), $"Paladin Dawnseal rank {rank} began casting: {Status}");
                yield return new WaitForSecondsRealtime(.7f);
                int expectedWard = Pct(player.CurrentMaxHP, 20) + DefensiveMasteryShield(PaladinKey(art));
                RequirePaladinTest(barriers.TryGetValue(caster, out var seal) && seal.Amount == expectedWard,
                    $"Dawnseal grants its 20% base ward plus defensive mastery ({expectedWard} HP)");
                for (int attempt = 0; attempt < 14 && barriers.ContainsKey(caster); attempt++)
                    Incoming(Math.Max(100, seal.Amount / 2), magic: true);
                bool broken = !barriers.ContainsKey(caster);
                int beforeHeal = player.CurrentHP;
                yield return new WaitForSecondsRealtime(.1f);
                int heal = player.CurrentHP - beforeHeal;
                RequirePaladinTest(broken && (rank == 0 ? heal <= 0 : heal > 0), $"Dawnseal break healing at rank {rank} was {heal} HP");
                PaladinLog($"MEASURE Paladin | Dawnseal | rank {rank} | ward {seal.Amount}/{player.CurrentMaxHP} HP | break heal {heal}");
            }
            Equip(beforeWeapon, beforeShield, beforeWeaponRank, beforeShieldRank);
            caster.transform.position = startPos;
            caster.transform.rotation = startRot;
            player.CharacterClass = GameData.ClassDB.Druid;
            GetLedger(player);
            foreach (var npc in mutedEnemies) if (npc != null) npc.enabled = true;
        }
    }

    internal static class PaladinTestEnemy
    {
        internal static bool IsAliveForFixture(this Character enemy, Character owner) =>
            enemy.Alive && !enemy.Invulnerable && enemy.Master == null && enemy.MyStats != null
            && enemy.MyNPC != null && !enemy.MyNPC.SimPlayer && !enemy.MyNPC.NeverAggro
            && !enemy.MyNPC.MiningNode && !enemy.MyNPC.TreasureChest && !FusionGameplay.Friendly(enemy, owner)
            && enemy.MyFaction is not (Character.Faction.Villager or Character.Faction.GoodHuman
                or Character.Faction.GoodGuard or Character.Faction.OtherGood);
    }
}
#endif
