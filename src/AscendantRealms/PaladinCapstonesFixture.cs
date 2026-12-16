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
        private IEnumerable<object> VerifyPaladinCapstones(Stats player)
        {
            void Check(bool success, string detail)
            {
                if (!success) throw new InvalidOperationException(detail + " · " + Status);
                File.AppendAllText(PaladinReadyOutput, "PASS " + detail + Environment.NewLine);
            }

            var guard = new Harmony("ascendant.fixture.paladin-capstones");
            guard.Patch(AccessTools.DeclaredMethod(typeof(GameManager), "SaveGameData", new[] { typeof(bool) }),
                prefix: new HarmonyMethod(AccessTools.DeclaredMethod(typeof(FusionGameplay), nameof(SkipPaladinMapFixtureSave))));
            string scratch = PaladinReadyOutput + ".capstones-" + Guid.NewGuid().ToString("N");
            var originalLedger = GetLedger(player);
            var originalAtlas = UsePaladinFixtureAtlas(scratch + ".atlas");
            var originalMastery = currentMastery;
            var caster = player.Myself;
            var control = GameData.PlayerControl;
            var start = caster.transform.position;
            var main = player.MyInv.EquipmentSlots.First(item => EquipmentSlotType(item) == Item.SlotType.Primary);
            var off = player.MyInv.EquipmentSlots.First(item => EquipmentSlotType(item) == Item.SlotType.Secondary);
            var equipment = (main.MyItem, main.Quantity, off.MyItem, off.Quantity);
            var hotbar = (Hotkeys)((IList)AccessTools.Field(typeof(HotkeyManager), "FirstHotkeys").GetValue(GameData.GM.HKManager))[0];
            var originalHotkey = HotbarSpell(hotbar);
            var assign = AccessTools.DeclaredMethod(typeof(Hotkeys), "AssignSpellFromBook", new[] { typeof(Spell) });
            var execute = AccessTools.DeclaredMethod(typeof(Hotkeys), "DoHotkeyTask", Type.EmptyTypes);
            var arts = PaladinAvailableArts.Where(IsPaladinCapstone).ToArray();
            NPC[] paused = Array.Empty<NPC>();
            try
            {
                PaladinFixtureAnchor = true;
                caster.Invulnerable = true;
                currentMastery = new SpellMasteryBook(scratch + ".spellxp");
                ledger = new FusionLedger(scratch);
                var items = GameData.ItemDB.ItemDB.Where(item => item != null && item.ItemLevel <= player.Level
                    && (item.Classes == null || item.Classes.Count == 0 || item.Classes.Contains(player.CharacterClass))).ToArray();
                var oneHand = items.First(item => item.ThisWeaponType == Item.WeaponType.OneHandMelee && item.WeaponDmg > 0);
                var twoHand = items.First(item => item.ThisWeaponType == Item.WeaponType.TwoHandMelee && item.WeaponDmg > 0);
                var shield = items.First(item => item.Shield && item.RequiredSlot == Item.SlotType.Secondary);
                void Equip(bool two)
                {
                    (main.MyItem, main.Quantity) = (two ? twoHand : oneHand, 1);
                    (off.MyItem, off.Quantity) = (two ? player.MyInv.Empty : shield, 1);
                    player.MyInv.UpdatePlayerInventory();
                }

                Check(PaladinAvailableArts.Count == 40 && arts.Length == 20
                    && PaladinAvailableArts.Select(art => (PaladinConstellations.ArtBranch(art), PaladinConstellations.ArtNodeOf(art)))
                        .Distinct().Count() == 40, "All 20 branches have two separately mapped active keystones");
                Check(PaladinAvailableArts.Count(IsPaladinAttack) == 28
                    && PaladinAvailableArts.Count(art => !IsPaladinAttack(art)) == 12,
                    "The Paladin roster contains exactly 28 damage and 12 support keystones");
                foreach (var art in PaladinAvailableArts)
                    Check(PaladinExpansionMilestones(art).Length == 5 || art is PaladinArt.Rampart or PaladinArt.Syzygy or PaladinArt.Dawnseal,
                        $"{PaladinArtName(art)} has a five-milestone progression");
                foreach (int branch in Enumerable.Range(0, GrandAtlas.Specs.Length))
                foreach (int node in Enumerable.Range(0, GrandAtlas.NodeCount))
                {
                    var rewards = PaladinConstellations.Rewards(branch, node);
                    if (rewards.Length == 0) continue;
                    if (GrandAtlas.IsSecondary(node) && (rewards.Length != 3 || rewards.Sum(reward => reward.Amount) < 26))
                        throw new InvalidOperationException($"Paladin secondary {branch}/{node} did not match the Druid reward budget.");
                    if (GrandAtlas.NodeTier(node) == 0 && node != GrandAtlas.FirstLink
                        && rewards.Any(reward => reward.Amount != (reward.Stat == AtlasStat.SpellCriticalChance ? 2 : 5)))
                        throw new InvalidOperationException($"Paladin minor {branch}/{node} had some old rank values.");
                }
                Check(true, "All Paladin minor and secondary awards match Druid-sized budgets with a separate crit chance allowance");
                var fusionUi = new FusionPanel(this);
                var fusionOptions = fusionUi.KeystoneOptions();
                Check(fusionOptions.Length == 40 && fusionOptions.All(option => option.Art.HasValue)
                    && !fusionOptions.Any(option => option.Name == "Ancient Shell" || option.Name == "Bramble Arrowstorm"),
                    "The Paladin Fusion tab shows all 40 Paladin keystones from the class catalog");
                var keystoneSprites = fusionOptions.Select(option => option.Icon).ToArray();
                Check(keystoneSprites.All(icon => icon != null && icon.texture == paladinKeystoneSheet)
                    && keystoneSprites.Select(icon => icon.rect).Distinct().Count() == 40
                    && fusionOptions.All(option => option.Icon == PaladinSpell(option.Art.Value).SpellIcon
                        && option.Icon.name == option.Name),
                    "All 40 Paladin keystones use unique artwork shared by Fusion, the Atlas, and native spells");
                var verdictCard = PaladinSpell(PaladinArt.Verdict);
                UpdatePaladinCard(verdictCard, PaladinArt.Verdict, player, showLastResult: true);
                var hover = AtlasTextSection.LinesOf(verdictCard.SpellDesc);
                Check(hover.Length >= 2 && hover[0].Contains("physical damage") && hover[1].Contains("mana")
                    && hover[1].Contains("recharge"), "The Paladin hotbar puts the live effect and timing before mastery");
                const PaladinArt mergeArt = PaladinArt.PiercingLight;
                var scroll = PaladinScroll(mergeArt);
                int originalCopies = PaladinScrollCount(mergeArt);
                int scrolls = FusionLedger.CopyCost(0) + FusionLedger.CopyCost(1) + FusionLedger.CopyCost(2);
                Check(originalCopies == 0 && player.MyInv.AddItemToInv(scroll, scrolls), "Inserted Paladin scrolls into the isolated inventory");
                var mergeRow = fusionUi.KeystoneOptions().Single(option => option.Art == mergeArt);
                Check(mergeRow.Copies == scrolls && !mergeRow.Unlocked && fusionUi.MergeKeystone(mergeRow, false)
                    && PaladinRank(mergeArt) == 1 && PaladinScrollCount(mergeArt) == scrolls - FusionLedger.CopyCost(0),
                    "Merge spends the correct Paladin scroll even before the keystone is unlocked");
                mergeRow = fusionUi.KeystoneOptions().Single(option => option.Art == mergeArt);
                Check(fusionUi.MergeKeystone(mergeRow, true) && PaladinRank(mergeArt) == 3 && PaladinScrollCount(mergeArt) == 0,
                    "Merge max reaches +3 and spends the remaining matching scrolls");
                AscendantRealmsPlugin.OpenInventoryWorkspace(1);
                yield return new WaitForEndOfFrame();
                SavePaladinAtlasFrame("paladin-keystone-fusion.png");
                var atlasPanel = AccessTools.Field(typeof(AscendantRealmsPlugin), "activeAtlas").GetValue(null);
                AccessTools.Field(typeof(AscendantRealmsPlugin), "open").SetValue(atlasPanel, false);
                ledger = new FusionLedger(scratch + ".mastery-tests");
                var vanilla = SpellConstellations.CatalogForClass(player.CharacterClass)
                    .Where(spell => !spell.Id.StartsWith("ar_", StringComparison.Ordinal)).ToArray();
                foreach (var spell in vanilla)
                {
                    var route = SpellConstellations.For(spell);
                    var panels = SpellTierSections(spell, 10);
                    if (!GrandAtlas.IsSecondary(route.Node)
                        || !SpellConstellations.SpellsForNode(player.CharacterClass, route.Branch, route.Node).Contains(spell)
                        || !panels.Any(panel => panel.Title == "Atlas tier unlock" && panel.Lines.Any(line =>
                            line.StartsWith(PaladinConstellations.Name(route.Branch), StringComparison.Ordinal)))
                        || !panels.Any(panel => panel.Title.Contains("milestones") && panel.Lines.Length == 5))
                        throw new InvalidOperationException($"{spell.SpellName} lacks a Paladin tier route or milestone description.");
                }
                Check(vanilla.Length > 0, $"All {vanilla.Length} catalogued native Paladin spells have an Atlas route and five tier descriptions");
                foreach (var art in arts)
                {
                    var spell = PaladinSpell(art);
                    int branch = PaladinConstellations.ArtBranch(art);
                    PaladinConstellations.TryArt(branch, out var first);
                    var atlas = new GrandAtlas(paladin: true);
                    atlas.SetBudget(GrandAtlas.Cap);
                    Check(PaladinConstellations.TryArt(branch, 19, out var second) && second == art
                        && atlas.BuyPath(branch, 18) && atlas.BuyPath(branch, 19) && atlas.Refund(branch, 19)
                        && atlas.Owned[branch, 18] && spell.SpellIcon != null && spell.SpellIcon != PaladinSpell(first).SpellIcon
                        && PaladinExpansionMilestones(art).Length == 5,
                        $"{spell.SpellName} has its own connected endpoint, icon and five tier perks");
                    for (int rank = 0; rank <= 10; rank++)
                    {
                        string description = PaladinDescription(art, rank, player);
                        if (string.IsNullOrWhiteSpace(description) || !description.Contains("mana")
                            || PaladinMana(art, rank, player) <= 0)
                            throw new InvalidOperationException($"{spell.SpellName} +{rank} has an invalid spell preview.");
                    }
                }

                Character foe = null;
                bool tierTen = Environment.GetEnvironmentVariable("AR_PALADIN_TIER10") == "1";
                var heroic = HeroicProgression.Connect(out _);
                if (tierTen)
                {
                    Check(heroic != null && heroic.EnsureProfile(player), "Loaded the isolated Heroic profile");
                    if (heroic.Difficulty != 10) Check(heroic.ChangeTier(player, 10), "Set Heroic Tier 10 on testpaladin");
                    yield return new WaitForSecondsRealtime(4f);
                    Check(HeroicRewards.ActiveTier == 10, "Heroic Tier 10 is active");
                }
                else if (HeroicRewards.ActiveTier != 0) heroic?.ChangeTier(player, 0);
                float deadline = Time.realtimeSinceStartup + 24f;
                while (foe == null && Time.realtimeSinceStartup < deadline)
                {
                    foreach (var candidate in UnityEngine.Object.FindObjectsOfType<NPC>().Select(AsCharacter)
                        .Where(enemy => enemy != null && enemy.IsAliveForFixture(caster) && (tierTen
                            ? enemy.MyStats.Level == 35 && enemy.MyStats.MyName == "Faceless Necromancer" && enemy.MyStats.CurrentMaxHP > 91455
                            : enemy.MyStats.Level >= 33))
                        .OrderBy(enemy => tierTen ? Math.Abs(enemy.MyStats.CurrentMaxHP - 1463280) : 0)
                        .ThenBy(enemy => Vector3.Distance(start, enemy.transform.position)))
                    {
                        for (int angle = 0; angle < 360; angle += 45)
                        {
                            Vector3 close = candidate.transform.position + Quaternion.Euler(0, angle, 0) * Vector3.forward * 3f;
                            if (!NavMesh.SamplePosition(close, out var stand, 2f, NavMesh.AllAreas)) continue;
                            caster.transform.position = stand.position + .15f * Vector3.up;
                            Physics.SyncTransforms();
                            if (!Near(caster, candidate, 4f) || !Visible(candidate)) continue;
                            foe = candidate;
                            break;
                        }
                        if (foe != null) break;
                    }
                    if (foe == null) yield return new WaitForSecondsRealtime(.25f);
                }
                Check(foe != null, "Found a live high-level NPC for the endpoint casts");
                if (tierTen) HoldTierBenchmarkRegeneration(foe);
                void Measure(string line) => File.AppendAllText(PaladinReadyOutput, line + Environment.NewLine);
                Measure($"TARGET {foe.MyStats.MyName} | level {foe.MyStats.Level} | HP {foe.MyStats.CurrentMaxHP} | AC {foe.MyStats.GetCurrentAC()} | MR {foe.MyStats.GetCurrentMR()}");
                paused = UnityEngine.Object.FindObjectsOfType<NPC>().Where(npc => npc.enabled).ToArray();
                foreach (var npc in paused) npc.enabled = false;
                foe.MyNPC.ForceAggroOn(caster);
                foreach (var step in VerifyPaladinRoleCasts(player, foe, hotbar, assign, execute, scratch, Equip, Check, Measure))
                    yield return step;
                if (Environment.GetEnvironmentVariable("AR_PALADIN_ROLES_ONLY") == "1") yield break;
                if (Environment.GetEnvironmentVariable("AR_PALADIN_TWO_HANDED_ONLY") == "1")
                {
                    foreach (var step in VerifyPaladinTwoHandedConviction(player, foe, () => Equip(true), Check)) yield return step;
                    yield break;
                }
                foreach (var step in VerifyPaladinConvictionAndMastery(player, foe, () => Equip(false), Check)) yield return step;
                foreach (var step in VerifyPaladinTwoHandedConviction(player, foe, () => Equip(true), Check)) yield return step;
                if (Environment.GetEnvironmentVariable("AR_PALADIN_COMBO_ONLY") == "1") yield break;
                ledger = new FusionLedger(scratch + ".endpoints");
                masteryCreditWindows.Clear();

                foreach (int rank in new[] { 0, 10 })
                foreach (var art in arts.Where(art => !HasPaladinRole(art)))
                {
                    string key = PaladinKey(art);
                    var spell = PaladinSpell(art);
                    var spec = CapstoneOf(art);
                    bool requiresTwo = art is PaladinArt.BladeOfConviction or PaladinArt.RadiantArsenal;
                    Equip(!requiresTwo);
                    ChangePaladinAtlas(atlas => { atlas.Reset(); return true; });
                    Check(!OwnPaladinArt(art) && !WithCastableKeystones(caster.MySpells).Contains(spell),
                        $"{spell.SpellName} is unavailable before its own endpoint is allocated");
                    Check(UnlockPaladinArt(art) && WithCastableKeystones(caster.MySpells).Contains(spell)
                        && GameData.SpellDatabase.GetSpellByID(spell.Id) == spell
                        && GameData.ItemDB.GetItemByID(PaladinScroll(art).Id) == PaladinScroll(art),
                        $"{spell.SpellName} unlocks in the spellbook and resolves its matching scroll");
                    if (rank == 10)
                    {
                        ledger.AddCopies(key, FusionLedger.CopyLimit(key));
                        for (int fusionRank = 0; fusionRank < rank; fusionRank++)
                            Check(ledger.Upgrade(key), $"{spell.SpellName} fused to +{fusionRank + 1}");
                    }
                    nextAbility = 0f;
                    abilityCooldown.Remove(key);
                    player.CurrentMana = Math.Max(player.GetCurrentMaxMana(), 5000);
                    control.CurrentTarget = caster;
                    if (PaladinWeaponRequirement(art) != null)
                        Check(!CastPaladinArt(art) && Status.Contains("requires"), $"{spell.SpellName} rejected the wrong equipment");
                    Equip(requiresTwo);
                    barriers.Remove(caster);
                    rankArmor.Remove(player);
                    rankResists.Remove(player);
                    paladinMarks.Clear();
                    paladinSunders.Clear();
                    capstoneStance = default;
                    player.CurrentHP = player.CurrentMaxHP / 4;
                    player.Stunned = false;
                    int beforeHeal = player.CurrentHP;
                    recentSpellDamage.Remove(key);
                    assign.Invoke(hotbar, new object[] { spell });
                    foe.MyStats.CurrentHP = foe.MyStats.CurrentMaxHP;
                    nextAbility = 0f;
                    abilityCooldown.Remove(key);
                    player.CurrentMana = Math.Max(player.GetCurrentMaxMana(), 5000);
                    execute.Invoke(hotbar, null);
                    float castDeadline = Time.realtimeSinceStartup + 3f;
                    while (paladinCast.HasValue && Time.realtimeSinceStartup < castDeadline) yield return null;
                    Check(HotbarSpell(hotbar)?.Id == spell.Id && abilityCooldown.ContainsKey(key),
                        $"{spell.SpellName} +{rank} cast from the native hotbar and started recharge");
                    if (spec.Action is CapstoneAction.Arsenal or CapstoneAction.Retaliate)
                    {
                        int charges = capstoneStance.Charges;
                        Equip(!requiresTwo);
                        TriggerCapstoneStance(caster, foe, spec.Action == CapstoneAction.Retaliate);
                        Check(capstoneStance.Charges == charges, $"{spell.SpellName} could not proc after an invalid weapon swap");
                        Equip(requiresTwo);
                        var heldWard = barriers.TryGetValue(caster, out var savedWard);
                        for (int attempt = 0; attempt < 4 && capstoneStance.Charges == charges; attempt++)
                        {
                            if (spec.Action == CapstoneAction.Retaliate)
                            {
                                barriers.Remove(caster);
                                caster.Invulnerable = false;
                                player.CurrentHP = player.CurrentMaxHP;
                                caster.DamageMe(Math.Max(50, player.CurrentMaxHP / 4), false, GameData.DamageType.Physical, foe, false, false, 0);
                                caster.Invulnerable = true;
                            }
                            else
                            {
                                bool previousWeaponHit = weaponHit;
                                weaponHit = true;
                                try { foe.DamageMe(100, false, GameData.DamageType.Physical, caster, false, false, 0); }
                                finally { weaponHit = previousWeaponHit; }
                            }
                        }
                        if (heldWard) barriers[caster] = savedWard;
                        Check(charges > 0 && capstoneStance.Charges == charges - 1,
                            $"{spell.SpellName} used one correctly gated charge through a native damage event");
                    }
                    if (CapstoneWardPercent(art, rank) > 0)
                        Check(barriers.TryGetValue(caster, out var ward) && ward.Amount > 0, $"{spell.SpellName} created a real ward");
                    if (spec.Action == CapstoneAction.Heal)
                        Check(player.CurrentHP > beforeHeal, $"{spell.SpellName} restored actual health");
                    if (art == PaladinArt.EverlastingLight)
                    {
                        yield return new WaitForSecondsRealtime(1.0f);
                        Check(player.CurrentHP > beforeHeal && recentSpellHealing.TryGetValue(key, out var healing) && healing.Tick > 0,
                            $"{spell.SpellName} healed on its scheduled pulse");
                    }
                }
                ChangePaladinAtlas(atlas => { atlas.Reset(); return true; });
                UnlockPaladinArt(PaladinArt.BladeOfConviction);
                string bladeKey = PaladinKey(PaladinArt.BladeOfConviction);
                ledger.AddCopies(bladeKey, FusionLedger.CopyLimit(bladeKey));
                for (int step = 0; step < 10; step++)
                    Check(ledger.Upgrade(bladeKey), $"Blade of Conviction fused to +{step + 1} for the rank preview check");
                Equip(true);
                AscendantRealmsPlugin.OpenInventoryWorkspace(-1);
                var panel = AccessTools.Field(typeof(AscendantRealmsPlugin), "activeAtlas").GetValue(null);
                AccessTools.DeclaredMethod(typeof(AscendantRealmsPlugin), "SelectPaladinMapNode")
                    .Invoke(panel, new object[] { PaladinArt.BladeOfConviction, false });
                Check((int)AccessTools.Field(typeof(AscendantRealmsPlugin), "rankPreview").GetValue(panel) == 10,
                    "The allocated endpoint opens at the spell’s current +10 rank");
                yield return new WaitForEndOfFrame();
                SavePaladinAtlasFrame("paladin-oathblade-endpoints.png");
                AccessTools.Field(typeof(AscendantRealmsPlugin), "open").SetValue(panel, false);

                foreach (var art in new[] { PaladinArt.Verdict, PaladinArt.Daybreak, PaladinArt.IronVigil, PaladinArt.Judgment, PaladinArt.MoonlitReach })
                {
                    string key = PaladinKey(art);
                    Equip(art != PaladinArt.IronVigil);
                    ChangePaladinAtlas(atlas => { atlas.Reset(); return true; });
                    Check(UnlockPaladinArt(art), $"Allocated the original {PaladinArtName(art)} endpoint");
                    var original = PaladinSpell(art);
                    assign.Invoke(hotbar, new object[] { original });
                    control.CurrentTarget = foe;
                    foreach (int rank in new[] { 0, 10 })
                    {
                        if (rank == 10)
                        {
                            ledger.AddCopies(key, FusionLedger.CopyLimit(key));
                            for (int step = 0; step < rank; step++)
                                if (!ledger.Upgrade(key)) throw new InvalidOperationException($"Could not fuse {original.SpellName}.");
                        }
                        recentSpellDamage.Remove(key);
                        for (int attempt = 0; attempt < 5 && !recentSpellDamage.ContainsKey(key); attempt++)
                        {
                            if (!Near(caster, foe, 4f) || !Visible(foe))
                            {
                                for (int angle = 0; angle < 360; angle += 45)
                                {
                                    Vector3 close = foe.transform.position + Quaternion.Euler(0, angle, 0) * Vector3.forward * 3f;
                                    if (!NavMesh.SamplePosition(close, out var stand, 2f, NavMesh.AllAreas)) continue;
                                    caster.transform.position = stand.position + .15f * Vector3.up;
                                    Physics.SyncTransforms();
                                    if (Near(caster, foe, 4f) && Visible(foe)) break;
                                }
                            }
                            control.CurrentTarget = foe;
                            foe.MyStats.CurrentHP = foe.MyStats.CurrentMaxHP;
                            nextAbility = 0f;
                            abilityCooldown.Remove(key);
                            player.CurrentMana = Math.Max(player.GetCurrentMaxMana(), 5000);
                            execute.Invoke(hotbar, null);
                            var castDeadline = Time.realtimeSinceStartup + 3f;
                            while (paladinCast.HasValue && Time.realtimeSinceStartup < castDeadline) yield return null;
                        }
                        Check(PaladinRank(art) == rank && recentSpellDamage.TryGetValue(key, out var hit) && hit.Amount > 0,
                            $"{original.SpellName} +{rank} landed from the hotbar with the correct weapon " +
                            $"(distance {Vector3.Distance(caster.transform.position, foe.transform.position):0.0}m, visible {Visible(foe)})");
                        Measure($"MEASURE Paladin | {original.SpellName} | +{rank} | damage {foe.MyStats.CurrentMaxHP - foe.MyStats.CurrentHP} | mana {PaladinMana(art, rank, player)} | recharge {PaladinRecharge(art, player):0.##}");
                    }
                }
            }
            finally
            {
                guard.UnpatchSelf();
                PaladinFixtureAnchor = false;
                ResetPaladinRuntime();
                (main.MyItem, main.Quantity, off.MyItem, off.Quantity) = equipment;
                foreach (var npc in paused) if (npc != null) npc.enabled = true;
                player.MyInv.UpdatePlayerInventory();
                if (originalHotkey != null) assign.Invoke(hotbar, new object[] { originalHotkey });
                caster.transform.position = start;
                currentMastery = originalMastery;
                ledger = originalLedger;
                PaladinFixtureAtlasStore.SetValue(worldroot, originalAtlas);
                RefreshKeystoneBook();
            }
        }

        private IEnumerable<object> VerifyPaladinConvictionAndMastery(Stats player, Character enemy, Action equipShield,
            Action<bool, string> check)
        {
            var caster = player.Myself;
            var control = GameData.PlayerControl;
            equipShield();
            ChangePaladinAtlas(atlas => { atlas.Reset(); return true; });
            check(UnlockPaladinArt(PaladinArt.GuardiansResolve), "An allocated spender enables the Conviction resource");
            var bash = KnownPaladinSkills(player).First(skill => skill.SkillName == "Shield Bash");
            string key = PaladinNativeSkillKey(bash);
            float reach = Mathf.Clamp(bash.SkillRange * .7f, .8f, 1.65f);
            for (int angle = 0; angle < 360; angle += 45)
            {
                var point = enemy.transform.position + Quaternion.Euler(0, angle, 0) * Vector3.forward * reach;
                if (!NavMesh.SamplePosition(point, out var stand, 1.2f, NavMesh.AllAreas)) continue;
                caster.transform.position = stand.position + .15f * Vector3.up;
                Physics.SyncTransforms();
                if (Visible(enemy) && Near(caster, enemy, reach + .25f)) break;
            }
            currentMastery.AwardPrecise(key, currentMastery.ExperienceToNextLevel(key, 9));
            check(MasteryLevel(key) == 10 && PaladinNativeSkillSections(bash).Any(section => section.Lines.Any(line =>
                line.Contains("Level 10") && line.Contains("Unlocked"))), "Shield Bash’s first mastery tier is visible at level 10");
            conviction = default;
            string before = currentMastery.Progress(key).ToString();
            control.CurrentTarget = enemy;
            int bestDamage = 0;
            bool used = false;
            for (int attempt = 0; attempt < 8 && currentMastery.Progress(key).ToString() == before; attempt++)
            {
                enemy.MyStats.CurrentHP = enemy.MyStats.CurrentMaxHP;
                player.Stunned = false;
                used |= caster.MySkills.DoSkill(bash, enemy);
                bestDamage = Math.Max(bestDamage, enemy.MyStats.CurrentMaxHP - enemy.MyStats.CurrentHP);
                yield return null;
            }
            check(currentMastery.Progress(key).ToString() != before && ConvictionStacks == 1,
                $"A native Shield Bash awards skill mastery XP and builds one Conviction (accepted {used}, damage {bestDamage}, "
                + $"distance {Vector3.Distance(caster.transform.position, enemy.transform.position):0.0}m, Conviction {ConvictionStacks})");
            GainConviction(caster, true);
            check(ConvictionStacks == 1, "The generation interval prevents double-credit from one action");
            for (int i = 0; i < MaxConviction + 1; i++)
            {
                conviction.NextGain = 0f;
                GainConviction(caster, true);
            }
            check(ConvictionStacks == MaxConviction, "Conviction is capped at five stacks");
            ReleasePaladinArt(player, caster, PaladinArt.GuardiansResolve, 10, 0);
            check(ConvictionStacks == 2 && capstoneStance.Spent == 3 && capstoneStance.Charges == 4,
                "Guardian’s Resolve spends exactly three stacks and gains an extra counter at higher rank");

            var moon = SpellConstellations.CatalogForClass(player.CharacterClass).First(spell => spell.SpellName == "Moon Bolt");
            var mend = SpellConstellations.CatalogForClass(player.CharacterClass).First(spell => spell.SpellName == "Minor Healing");
            void ResolveNativeSpell(Spell spell, Stats target)
            {
                player.CurrentMana = Math.Max(player.GetCurrentMaxMana(), 5000);
                player.Stunned = false;
                control.CurrentTarget = target.Myself;
                var vessel = UnityEngine.Object.Instantiate(GameData.EffectDB.ParticleFXVessel).GetComponent<SpellVessel>();
                vessel.CreateSpellChargeEffect(spell, target.transform, target, caster.MySpells, 60f, false, false, 1f);
                AccessTools.Field(typeof(SpellVessel), "UseMana").SetValue(vessel, true);
                try { AccessTools.DeclaredMethod(typeof(SpellVessel), "ResolveSpell").Invoke(vessel, null); }
                finally { UnityEngine.Object.Destroy(vessel.gameObject); }
            }
            foreach (var spell in new[] { moon, mend })
            {
                bool healing = spell == mend;
                string spellKey = MasteryKey(spell);
                var beforeSpell = currentMastery.Progress(spellKey);
                int landed = 0;
                for (int attempt = 0; attempt < 8 && currentMastery.Progress(spellKey) == beforeSpell; attempt++)
                {
                    player.CurrentHP = player.CurrentMaxHP / 3;
                    enemy.MyStats.CurrentHP = enemy.MyStats.CurrentMaxHP;
                    var target = healing ? player : enemy.MyStats;
                    int hp = target.CurrentHP;
                    ResolveNativeSpell(spell, target);
                    landed = Math.Abs(target.CurrentHP - hp);
                    yield return null;
                }
                check(landed > 0 && currentMastery.Progress(spellKey) != beforeSpell,
                    $"{spell.SpellName} earns live vanilla spell mastery XP on the Paladin ({landed} {(healing ? "healing" : "damage")})");
            }

            string moonKey = SpellKey(moon);
            var route = SpellConstellations.For(moon);
            ledger.AddCopies(moonKey, FusionLedger.CopyLimit(moonKey));
            check(ledger.UpgradeAll(moonKey) && ledger.Rank(moonKey) == 10 && !HasSpellTierNode(moon),
                "Moon Bolt +10 keeps mechanical tiers locked until the exact Atlas node is allocated");
            string echoName = moon.SpellName + " conviction echo";
            long EchoDamage() => Meter.Rows(false).Where(row => row.Name == echoName).Sum(row => row.Total);
            long beforeEcho = EchoDamage();
            for (int attempt = 0; attempt < 8; attempt++)
            {
                enemy.MyStats.CurrentHP = enemy.MyStats.CurrentMaxHP;
                ResolveNativeSpell(moon, enemy.MyStats);
                bool landed = enemy.MyStats.CurrentHP < enemy.MyStats.CurrentMaxHP;
                yield return null;
                if (!landed && attempt < 7) continue;
                check(landed && EchoDamage() == beforeEcho, "A landed Moon Bolt +10 did not echo while its Atlas node was locked");
                break;
            }
            check(ChangePaladinAtlas(a => (a.Owned[route.Branch, 0] || a.RestoreNode(route.Branch, 0))
                && a.RestoreNode(route.Branch, route.Node)) && HasSpellTierNode(moon), "Paladin’s actual Moon Bolt tier node unlocks its perks");
            check(UnlockPaladinArt(PaladinArt.Syzygy), "Allocated Syzygy for a native Moon Bolt combo");
            conviction = default;
            for (int attempt = 0; attempt < 9 && ConvictionStacks < 3; attempt++)
            {
                enemy.MyStats.CurrentHP = enemy.MyStats.CurrentMaxHP;
                float timing = Time.time;
                long echoBeforeCast = EchoDamage();
                int manaBeforeCast = Math.Max(player.GetCurrentMaxMana(), 5000);
                nextOffensiveTier = 0f;
                ResolveNativeSpell(moon, enemy.MyStats);
                int manaUsed = manaBeforeCast - player.CurrentMana;
                yield return new WaitForSecondsRealtime(1.65f);
                if (ConvictionStacks == 3)
                {
                    check(nextOffensiveTier >= timing && HasPaladinMark(enemy) && conviction.Expires - Time.time > 14f && EchoDamage() > beforeEcho,
                        $"Moon Bolt +10 built Conviction, left a Lunar mark, and dealt {EchoDamage() - beforeEcho} total echo damage");
                    File.AppendAllText(PaladinReadyOutput, $"MEASURE Paladin | Moon Bolt | +10 | damage {enemy.MyStats.CurrentMaxHP - enemy.MyStats.CurrentHP} | echo {EchoDamage() - echoBeforeCast} | mana {manaUsed}" + Environment.NewLine);
                }
            }
            check(ConvictionStacks == 3 && HasPaladinMark(enemy), "Three native Moon Bolt hits built the three-stack Syzygy combo");
            const PaladinArt syzygy = PaladinArt.Syzygy;
            string syzygyKey = PaladinKey(syzygy);
            ledger.AddCopies(syzygyKey, FusionLedger.CopyLimit(syzygyKey));
            ledger.UpgradeAll(syzygyKey);
            recentSpellDamage.Remove(syzygyKey);
            for (int attempt = 0; attempt < 5 && !recentSpellDamage.ContainsKey(syzygyKey); attempt++)
            {
                conviction = (caster, UnityEngine.SceneManagement.SceneManager.GetActiveScene().handle, 3, Time.time + 18f, 0);
                ApplyPaladinMark(enemy, true, 10f, moon.SpellName);
                ReleasePaladinArt(player, enemy, syzygy, 10, 0);
                yield return null;
            }
            check(ConvictionStacks == 0 && !HasPaladinMark(enemy) && recentSpellDamage.TryGetValue(syzygyKey, out var syzygyHit)
                && syzygyHit.Amount > 0, "Syzygy +10 consumed both the native Lunar mark and three Conviction against the live target");
            File.AppendAllText(PaladinReadyOutput, $"MEASURE Paladin | Syzygy (Moon Bolt + 3 Conviction) | +10 | damage {recentSpellDamage[syzygyKey].Amount} | mana {PaladinMana(syzygy, 10, player)} | recharge {PaladinRecharge(syzygy, player):0.##}" + Environment.NewLine);

            string healKey = SpellKey(mend);
            var healRoute = SpellConstellations.For(mend);
            ledger.AddCopies(healKey, FusionLedger.CopyLimit(healKey));
            check(ledger.UpgradeAll(healKey) && ChangePaladinAtlas(a => (a.Owned[healRoute.Branch, 0] || a.RestoreNode(healRoute.Branch, 0))
                && a.RestoreNode(healRoute.Branch, healRoute.Node)), "Fused Minor Healing +10 and allocated its own tier node");
            bool combatBefore = GameData.InCombat;
            barriers.Remove(caster);
            nextSupportTier = 0f;
            player.CurrentHP = player.CurrentMaxHP / 4;
            int beforeHealing = player.CurrentHP;
            try
            {
                GameData.InCombat = true;
                ResolveNativeSpell(mend, player);
                while (pendingEvents.Count > 0) ApplySpellTier(player, pendingEvents.Dequeue());
            }
            finally { GameData.InCombat = combatBefore; }
            int healed = player.CurrentHP - beforeHealing;
            check(healed > 0 && barriers.TryGetValue(caster, out var healWard) && healWard.Amount > 0 && rankResists.ContainsKey(player),
                $"Minor Healing +10 restored {healed} HP and applied its ward and resistances during the Tier 10 combat test");

            check(UnlockPaladinArt(PaladinArt.Consecration), "Allocated Consecration for a periodic damage mastery test");
            string consecration = PaladinKey(PaladinArt.Consecration);
            var baseline = ExpansionDamage(player, PaladinArt.Consecration, 0, periodic: true);
            currentMastery.AwardPrecise(consecration, currentMastery.ExperienceToNextLevel(consecration, 9));
            check(ExpansionDamage(player, PaladinArt.Consecration, 0, periodic: true) > baseline,
                "Consecration’s tick damage rises with mastery");
            var beforeTick = currentMastery.Progress(consecration);
            int consecrationDamage = 0;
            recentSpellDamage.Remove(consecration);
            for (int attempt = 0; attempt < 4 && currentMastery.Progress(consecration) == beforeTick; attempt++)
            {
                control.CurrentTarget = enemy;
                enemy.MyNPC.ForceAggroOn(caster);
                enemy.MyStats.CurrentHP = enemy.MyStats.CurrentMaxHP;
                ReleasePaladinArt(player, enemy, PaladinArt.Consecration, 0, 0, enemy.transform.position);
                yield return new WaitForSecondsRealtime(1.2f * ConsecrationPulses(0) + .25f);
                consecrationDamage = enemy.MyStats.CurrentMaxHP - enemy.MyStats.CurrentHP;
            }
            check(currentMastery.Progress(consecration) != beforeTick
                && recentSpellDamage.TryGetValue(consecration, out var tick) && tick.Tick > 0,
                $"Real Consecration pulses deal periodic damage and award mastery XP ({consecrationDamage} damage, "
                + $"visible {Visible(enemy)}, engaged {Engaged(enemy, caster)}, invulnerable {enemy.Invulnerable})");
            File.AppendAllText(PaladinReadyOutput, $"MEASURE Paladin | Consecration ({ConsecrationPulses(0)} pulses, mastery Lv10) | Base | damage {consecrationDamage} | mana {PaladinMana(PaladinArt.Consecration, 0, player)} | recharge {PaladinRecharge(PaladinArt.Consecration, player):0.##}" + Environment.NewLine);

            check(UnlockPaladinArt(PaladinArt.KeepTheCandle), "Allocated Keep the Candle for the healing echo test");
            conviction = (caster, UnityEngine.SceneManagement.SceneManager.GetActiveScene().handle,
                MaxConviction, Time.time + ConvictionLifetime, 0);
            string candle = PaladinKey(PaladinArt.KeepTheCandle);
            ledger.AddCopies(candle, FusionLedger.CopyLimit(candle));
            while (ledger.Upgrade(candle)) { }
            var beforeCandle = currentMastery.Progress(candle);
            player.CurrentHP = player.CurrentMaxHP / 4;
            ReleasePaladinArt(player, caster, PaladinArt.KeepTheCandle, 10, 0);
            var directHeal = currentMastery.Progress(candle);
            player.CurrentHP = player.CurrentMaxHP / 4;
            yield return new WaitForSecondsRealtime(2.4f);
            check(directHeal != beforeCandle && currentMastery.Progress(candle) != directHeal
                && recentSpellHealing.TryGetValue(candle, out var echo) && echo.Tick > 0,
                "Keep the Candle’s direct heal and spent-Conviction healing tick each award mastery XP");
            ResetPaladinRuntime();
        }

        private IEnumerable<object> VerifyPaladinTwoHandedConviction(Stats player, Character enemy,
            Action equipTwoHander, Action<bool, string> check)
        {
            var caster = player.Myself;
            ChangePaladinAtlas(a => { a.Reset(); return true; });
            equipTwoHander();
            GameData.PlayerControl.CurrentTarget = enemy;
            check(UnlockPaladinArt(PaladinArt.Verdict) && UnlockPaladinArt(PaladinArt.Judgment),
                "Allocated Judgment and Soluna’s Verdict for the two-handed Conviction combo");
            const PaladinArt verdict = PaladinArt.Verdict;
            string verdictKey = PaladinKey(verdict);
            ledger.AddCopies(verdictKey, FusionLedger.CopyLimit(verdictKey));
            ledger.UpgradeAll(verdictKey);
            recentSpellDamage.Remove(verdictKey);
            for (int attempt = 0; attempt < 8 && !recentSpellDamage.ContainsKey(verdictKey); attempt++)
            {
                enemy.MyStats.CurrentHP = enemy.MyStats.CurrentMaxHP;
                ReleasePaladinArt(player, enemy, PaladinArt.Judgment, 4, 0);
                if (!HasSunder(enemy)) continue;
                conviction = (caster, UnityEngine.SceneManagement.SceneManager.GetActiveScene().handle, 3, Time.time + 18f, 0);
                ReleasePaladinArt(player, enemy, verdict, 10, 0);
            }
            check(ConvictionStacks == 0 && !HasSunder(enemy) && recentSpellDamage.TryGetValue(verdictKey, out var verdictHit)
                && verdictHit.Amount > 0, "Soluna’s Verdict +10 consumed a real Judgment Sunder and three Conviction");

            check(UnlockPaladinArt(PaladinArt.RadiantArsenal), "Allocated Radiant Arsenal for the two-handed Conviction combo");
            const PaladinArt arsenal = PaladinArt.RadiantArsenal;
            string arsenalKey = PaladinKey(arsenal);
            ledger.AddCopies(arsenalKey, FusionLedger.CopyLimit(arsenalKey));
            ledger.UpgradeAll(arsenalKey);
            conviction = (caster, UnityEngine.SceneManagement.SceneManager.GetActiveScene().handle, 3, Time.time + 18f, 0);
            ReleasePaladinArt(player, caster, arsenal, 10, 0);
            int arsenalCharges = capstoneStance.Charges;
            check(ConvictionStacks == 0 && capstoneStance.Spent == 3
                && arsenalCharges == 3 + CapstoneBonus(arsenal, 10, CapstonePerk.Charge),
                "Radiant Arsenal +10 spent three Conviction and armed its extra fire charge");
            recentSpellDamage.Remove(arsenalKey);
            for (int attempt = 0; attempt < 8 && !recentSpellDamage.ContainsKey(arsenalKey); attempt++)
            {
                capstoneStance.Next = 0f;
                bool previousWeaponHit = weaponHit;
                weaponHit = true;
                try { enemy.DamageMe(100, false, GameData.DamageType.Physical, caster, false, false, 0); }
                finally { weaponHit = previousWeaponHit; }
                yield return null;
            }
            check(recentSpellDamage.TryGetValue(arsenalKey, out var arsenalHit) && arsenalHit.Amount > 0,
                "Radiant Arsenal delivered its fire damage through a native weapon hit against the live NPC");
            ResetPaladinRuntime();
        }
    }
}
#endif
