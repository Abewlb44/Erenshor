#if PALADIN_FIXTURE
using System;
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
        private IEnumerable<object> VerifyHolyPaladin(Stats player)
        {
            void Log(string text) => File.AppendAllText(PaladinReadyOutput, text + Environment.NewLine);
            void Check(bool success, string text)
            {
                if (!success) throw new InvalidOperationException(text + " · " + Status);
                Log("PASS " + text);
            }
            var guard = new Harmony("ascendant.fixture.holy-paladin");
            guard.Patch(AccessTools.DeclaredMethod(typeof(GameManager), "SaveGameData", new[] { typeof(bool) }),
                prefix: new HarmonyMethod(AccessTools.DeclaredMethod(typeof(FusionGameplay), nameof(SkipPaladinMapFixtureSave))));
            var caster = player.Myself;
            var control = GameData.PlayerControl;
            var originalTarget = control.CurrentTarget;
            var start = caster.transform.position;
            var main = player.MyInv.MH;
            var off = player.MyInv.EquipmentSlots.First(item => EquipmentSlotType(item) == Item.SlotType.Secondary);
            var items = (main.MyItem, main.Quantity, off.MyItem, off.Quantity);
            var prior = (player.CurrentHP, player.CurrentMana, caster.Invulnerable);
            string scratch = PaladinReadyOutput + ".holy-" + Guid.NewGuid().ToString("N");
            var priorLedger = GetLedger(player);
            var priorAtlas = UsePaladinFixtureAtlas(scratch + ".atlas");
            var priorMastery = currentMastery;
            Character foe = null, ally = null;
            NPC[] paused = Array.Empty<NPC>();
            var afflictions = new List<Spell>();
            var arts = PaladinAvailableArts.Where(IsHolyRework).ToArray();
            var weaponsToVerify = new[] { PaladinArt.SlashAndBash, PaladinArt.CrescentRiposte, PaladinArt.Daybreak,
                PaladinArt.MoonfallCleave, PaladinArt.SealOfTheWellspring, PaladinArt.MarchOfTheResolute };
            bool capture = Environment.GetEnvironmentVariable("AR_PALADIN_VISUAL_REVIEW") == "1";
            try
            {
                PaladinFixtureAnchor = true;
                ledger = new FusionLedger(scratch);
                currentMastery = new SpellMasteryBook(scratch + ".spellxp");
                if (Environment.GetEnvironmentVariable("AR_TOTEM_HEALING_CHECK") == "1")
                {
                    foreach (var step in VerifyTotemHealing(player, Check)) yield return step;
                    yield break;
                }
                var atlas = worldroot.CurrentAtlas;
                foreach (var art in arts.Append(PaladinArt.SealOfDawn).Append(PaladinArt.HallowedChalice).Concat(weaponsToVerify))
                {
                    int branch = PaladinConstellations.ArtBranch(art), node = PaladinConstellations.ArtNodeOf(art);
                    Check(PaladinConstellations.TryArt(branch, node, out var decoded) && decoded == art,
                        $"{PaladinArtName(art)} matches its Atlas node.");
                    atlas.Owned[branch, node] = true;
                }
                RefreshKeystoneBook();
                var weapons = GameData.ItemDB.ItemDB.Where(item => item && item.WeaponDmg > 0 && !item.Template
                    && item.Classes?.Contains(player.CharacterClass) == true).ToArray();
                Item two = weapons.First(item => item.ThisWeaponType == Item.WeaponType.TwoHandMelee);
                Item one = weapons.First(item => item.ThisWeaponType == Item.WeaponType.OneHandMelee
                    && item.RequiredSlot is Item.SlotType.Primary or Item.SlotType.PrimaryOrSecondary);
                Item shield = GameData.ItemDB.ItemDB.First(item => item && item.Shield && item.Classes?.Contains(player.CharacterClass) == true);
                void Equip(bool twoHanded)
                {
                    main.MyItem = twoHanded ? two : one;
                    main.Quantity = 1;
                    off.MyItem = twoHanded ? player.MyInv.Empty : shield;
                    off.Quantity = 1;
                    player.MyInv.UpdatePlayerInventory();
                    player.CalcStats();
                }
                float until = Time.realtimeSinceStartup + 25f;
                Character[] enemies;
                do
                {
                    enemies = UnityEngine.Object.FindObjectsOfType<NPC>().Select(AsCharacter)
                        .Where(enemy => enemy != null && enemy.IsAliveForFixture(caster))
                        .OrderBy(enemy => Math.Abs(enemy.MyStats.Level - 35)).ThenBy(enemy => Vector3.Distance(start, enemy.transform.position)).ToArray();
                    if (enemies.Length >= 2) break;
                    yield return new WaitForSecondsRealtime(.5f);
                } while (Time.realtimeSinceStartup < until);
                foreach (var enemy in enemies)
                {
                    if (enemy.BossXp >= 1f || enemy.MyStats.Unstunnable || enemy.GetComponent<CastSpell>() == null) continue;
                    for (int angle = 0; angle < 360; angle += 45)
                    {
                        Vector3 close = enemy.transform.position + Quaternion.Euler(0, angle, 0) * Vector3.forward * 3f;
                        if (!NavMesh.SamplePosition(close, out var point, 3f, NavMesh.AllAreas)) continue;
                        caster.transform.position = point.position + Vector3.up * .15f;
                        Physics.SyncTransforms();
                        if (Near(caster, enemy, 4f) && Visible(enemy)) { foe = enemy; break; }
                    }
                    if (foe != null) break;
                }
                Check(foe != null && enemies.Length >= 2, $"Found a live target in {UnityEngine.SceneManagement.SceneManager.GetActiveScene().name}.");
                ally = enemies.First(enemy => enemy != foe);
                var allyPosition = ally.transform.position;
                var allyMaster = ally.Master;
                var allyAgent = ally.GetComponent<NavMeshAgent>();
                bool allyFollowsAgent = allyAgent != null && allyAgent.updatePosition;
                var baseEnemyHp = (foe.MyStats.CurrentHP, foe.MyStats.CurrentMaxHP);
                int baseResistance = foe.MyStats.BaseMR;
                var baseAllyHp = ally.MyStats.CurrentHP;
                int baseSpellShield = player.SpellShield;
                var heroic = HeroicProgression.Connect(out _);
                int previousTier = HeroicRewards.ActiveTier;
                if (previousTier != 0) heroic?.ChangeTier(player, 0);
                paused = UnityEngine.Object.FindObjectsOfType<NPC>().Where(npc => npc.enabled && !npc.SimPlayer).ToArray();
                foreach (var npc in paused) npc.enabled = false;
                caster.Invulnerable = true;
                ally.Master = caster;
                if (allyAgent != null) allyAgent.updatePosition = false;
                foe.MyNPC.ForceAggroOn(caster);
                foe.MyStats.BaseMR = 0;
                Log($"FIELD {foe.MyStats.MyName}, level {foe.MyStats.Level}; controlled Magic resistance for repeatability; ally {ally.MyStats.MyName} under Paladin control.");

                void Refill()
                {
                    player.Stunned = false;
                    player.CurrentMana = Math.Max(10000, player.GetCurrentMaxMana());
                    nextAbility = 0f;
                    abilityCooldown.Clear();
                }
                IEnumerable<object> Cast(PaladinArt art, Character target)
                {
                    if (target == ally && (!Near(caster, ally, 5f) || !Visible(ally)))
                    {
                        for (int angle = 0; angle < 360; angle += 45)
                        {
                            Vector3 close = caster.transform.position + Quaternion.Euler(0, angle, 0) * Vector3.forward * 2f;
                            if (!NavMesh.SamplePosition(close, out var point, 1.5f, NavMesh.AllAreas)) continue;
                            ally.transform.position = point.position + Vector3.up * .15f;
                            Physics.SyncTransforms();
                            if (Near(caster, ally, 5f) && Visible(ally)) break;
                        }
                    }
                    control.CurrentTarget = target;
                    Refill();
                    Check(CastPaladinArt(art), $"{PaladinArtName(art)} +{PaladinRank(art)} cast through the player spell path.");
                    float deadline = Time.realtimeSinceStartup + 4f;
                    while (paladinCast.HasValue && Time.realtimeSinceStartup < deadline) yield return null;
                    if (!abilityCooldown.ContainsKey(PaladinKey(art))) throw new InvalidOperationException($"{PaladinArtName(art)} did not resolve.");
                }
                try
                {
                    if (Environment.GetEnvironmentVariable("AR_PALADIN_BASH_PROC") == "1")
                    {
                        Equip(false);
                        foreach (var step in VerifySlashAndBashProc(player, foe, off, Cast, Check)) yield return step;
                        yield break;
                    }
                    if (Environment.GetEnvironmentVariable("AR_PALADIN_SEAL_CHECK") == "1")
                    {
                        Equip(false);
                        var nearby = enemies.First(enemy => enemy != foe && enemy != ally && enemy.BossXp < 1f);
                        foreach (var step in VerifyPaladinSealReleases(player, foe, nearby, ally, Cast, Check)) yield return step;
                        yield break;
                    }
                    if (Environment.GetEnvironmentVariable("AR_PALADIN_SOLAR_CHECK") == "1")
                    {
                        Equip(false);
                        foreach (var step in VerifyPaladinSolarSpells(player, foe, Refill, Check)) yield return step;
                        yield break;
                    }
                    if (Environment.GetEnvironmentVariable("AR_PALADIN_INTELLIGENCE") == "1")
                    {
                        foreach (var step in VerifyPaladinIntelligence(player, foe, Equip, Cast, Check, Log)) yield return step;
                        yield break;
                    }
                    foreach (var step in VerifyPaladinOrbs(player, foe, Refill, Check, Log, capture)) yield return step;
                    foreach (int rank in new[] { 0, 10 })
                    {
                        if (rank == 10)
                            foreach (var art in arts.Append(PaladinArt.SealOfDawn).Append(PaladinArt.HallowedChalice).Concat(weaponsToVerify))
                                PrepareManaTrialFusion(PaladinKey(art), PaladinArtName(art));

                        foreach (var step in VerifyPaladinWeaponCombos(caster, foe, rank, Equip, Cast, Check)) yield return step;

                        foreach (var art in arts.Where(IsHolyJudgment))
                        {
                            Equip(art == PaladinArt.Verdict);
                            foreach (var seal in new PaladinArt?[] { null, PaladinArt.SealOfDawn, PaladinArt.HallowedChalice })
                            foreach (int orbs in new[] { 0, MaxConviction })
                            {
                                int shieldBefore = KeystoneVisuals.NativeShieldFlights;
                                int shieldModelsBefore = KeystoneVisuals.NativeShieldMeshes;
                                bool visualSample = capture && rank == 10 && seal == PaladinArt.SealOfDawn && orbs == MaxConviction;
                                if (visualSample) yield return new WaitForSecondsRealtime(1.7f);
                                bool landed = false;
                                int damage = 0;
                                for (int attempt = 0; attempt < 9 && !landed; attempt++)
                                {
                                    string key = PaladinKey(art);
                                    recentSpellDamage.Remove(key);
                                    ResetPaladinSeals();
                                    ClearHolyMercy();
                                    ClearPaladinJudgment();
                                    if (seal.HasValue) foreach (var step in Cast(seal.Value, caster)) yield return step;
                                    ally.MyStats.CurrentHP = Math.Max(1, ally.MyStats.CurrentMaxHP / 2);
                                    player.CurrentHP = Math.Max(1, player.CurrentMaxHP / 2);
                                    if (art == PaladinArt.FaithAegis)
                                        ApplyPaladinMark(foe, orbs == 0, 8f, "Fixture");
                                    conviction = (caster, UnityEngine.SceneManagement.SceneManager.GetActiveScene().handle,
                                        orbs / 2, orbs - orbs / 2, Time.time + 30f, 0);
                                    if (ConvictionStacks != orbs) throw new InvalidOperationException("The selected Conviction count was not active.");
                                    foe.MyStats.CurrentHP = foe.MyStats.CurrentMaxHP = 1000000;
                                    foreach (var step in Cast(art, foe)) yield return step;
                                    damage = recentSpellDamage.TryGetValue(key, out var hit) ? hit.Amount : 0;
                                    landed = damage > 0 && (!seal.HasValue || !PaladinSealActive(caster))
                                        && (art != PaladinArt.MeasuredMercy || mercyJudgment.Target == foe && mercyJudgment.Orbs == orbs);
                                }
                                Check(landed && ConvictionOrbs == (0, 0),
                                    $"{PaladinArtName(art)} +{rank}, {seal?.ToString() ?? "no seal"}, {orbs} orbs · {damage:N0} damage, seal released when armed.");
                                if (visualSample)
                                {
                                    if (art == PaladinArt.IronVigil)
                                    {
                                        Check(KeystoneVisuals.NativeShieldFlights > shieldBefore, "The Bulwark launched the native shield effect.");
                                        Log($"Bulwark copied {KeystoneVisuals.NativeShieldMeshes - shieldModelsBefore} equipped shield renderers across its flights.");
                                    }
                                    yield return new WaitForSecondsRealtime(art is PaladinArt.IronVigil or PaladinArt.FaithAegis ? .095f : .19f);
                                    yield return new WaitForEndOfFrame();
                                    CaptureSpellScene(caster, foe, "visual-" + art + ".png");
                                    if (art is PaladinArt.IronVigil or PaladinArt.FaithAegis)
                                    {
                                        yield return new WaitForSecondsRealtime(.18f);
                                        yield return new WaitForEndOfFrame();
                                        CaptureSpellScene(caster, foe, "visual-" + art + "-impact.png");
                                    }
                                }
                                if (art == PaladinArt.MeasuredMercy)
                                {
                                    int hp = player.CurrentHP = player.CurrentMaxHP / 3;
                                    int usedOrbs = mercyJudgment.Orbs;
                                    TriggerHolyMercy(caster, foe);
                                    Check(player.CurrentHP > hp && usedOrbs == orbs,
                                        $"Mercy +{rank} healed its attacker for {player.CurrentHP - hp} HP with {orbs} orbs.");
                                }
                            }
                        }

                        Equip(twoHanded: true);
                        foreach (var step in Cast(PaladinArt.VowOfSteel, caster)) yield return step;
                        int before = foe.MyStats.CurrentHP;
                        int reduction = ResolveHolyGuard(caster, foe, 400, physical: true);
                        Check(reduction == (rank == 0 ? 200 : 140) && holyGuard.Charges == 0 && foe.MyStats.CurrentHP <= before,
                            $"Vow +{rank} turned 400 incoming damage into {reduction} and spent its counter.");

                        Equip(twoHanded: false);
                        int remaining = 400;
                        before = player.CurrentHP;
                        for (int attempt = 0; attempt < 5 && (attempt == 0 || player.CurrentHP == before); attempt++)
                        {
                            foreach (var step in Cast(PaladinArt.GuardiansResolve, ally)) yield return step;
                            caster.Invulnerable = false;
                            player.SpellShield = 0;
                            // Chalice may leave a ward on the Paladin after the preceding Judgment cases.
                            barriers.Remove(caster);
                            before = player.CurrentHP = player.CurrentMaxHP;
                            remaining = ResolveHolyGuard(ally, foe, 400, physical: false);
                            caster.Invulnerable = true;
                        }
                        Check(remaining == (rank == 0 ? 120 : 60) && holyGuard.Charges == (rank == 10 ? 1 : 0)
                            && player.CurrentHP < before, $"Intercession +{rank} left {remaining} on the ally and moved {before - player.CurrentHP} actual damage to the Paladin.");

                        var poison = GameData.SpellDatabase.GetSpellByID("4259300");
                        var vines = GameData.SpellDatabase.GetSpellByID("2207876");
                        foreach (var harmful in new[] { poison, vines })
                        {
                            var affliction = UnityEngine.Object.Instantiate(harmful.StatusEffectToApply ?? harmful);
                            affliction.Id = affliction.SpellName = $"holy_test_affliction_{rank}_{harmful.Id}";
                            afflictions.Add(affliction);
                            ally.MyStats.AddStatusEffect(affliction, false, 20, foe);
                        }
                        int AfflictionCount() => ally.MyStats.StatusEffects.Count(status => status?.Effect?.Id?.StartsWith("holy_test_affliction_") == true);
                        int afflictionsBefore = AfflictionCount();
                        Check(afflictionsBefore == 2, "Weak Poison and Biting Vines are both active before the cleanse.");
                        ally.MyStats.CurrentHP = ally.MyStats.CurrentMaxHP / 3;
                        int injured = ally.MyStats.CurrentHP;
                        foreach (var step in Cast(PaladinArt.RestoringVow, ally)) yield return step;
                        Check(afflictionsBefore - AfflictionCount() == (rank == 0 ? 1 : 2) && ally.MyStats.CurrentHP > injured
                            && HolyHealingReceived(ally.MyStats, 100) == (rank == 0 ? 112 : 122),
                            $"Absolution +{rank} removed {afflictionsBefore - AfflictionCount()} live afflictions, healed, and raised healing received.");
                        for (int i = ally.MyStats.StatusEffects.Length - 1; i >= 0; i--)
                            if (afflictions.Contains(ally.MyStats.StatusEffects[i]?.Effect)) ally.MyStats.RemoveStatusEffect(i);

                        foe.MyStats.CurrentHP = foe.MyStats.CurrentMaxHP = 1000000;
                        recentSpellDamage.Remove(PaladinKey(PaladinArt.KeepTheCandle));
                        var enemyCast = foe.GetComponent<CastSpell>();
                        enemyCast.InterruptCast();
                        Check(enemyCast.StartSpell(poison, player, 12f) && enemyCast.isCasting(),
                            $"{foe.MyStats.MyName} started a controlled Weak Poison cast.");
                        foreach (var step in Cast(PaladinArt.KeepTheCandle, foe)) yield return step;
                        if (capture && rank == 10)
                        {
                            yield return new WaitForSecondsRealtime(.32f);
                            yield return new WaitForEndOfFrame();
                            CaptureSpellScene(caster, foe, "visual-Sunspire.png");
                            for (int frame = 1; frame <= 4; frame++)
                            {
                                yield return new WaitForSecondsRealtime(.12f);
                                yield return new WaitForEndOfFrame();
                                CaptureSpellScene(caster, foe, $"visual-Sunspire-{frame}.png");
                            }
                        }
                        yield return new WaitForSecondsRealtime(SunspirePulses(rank) + .4f);
                        Check(foe.MyStats.CurrentHP < 1000000 && recentSpellDamage.TryGetValue(PaladinKey(PaladinArt.KeepTheCandle), out var result) && result.Tick > 0
                            && !enemyCast.isCasting(), $"Sunspire +{rank} landed periodic Holy damage in its fixed area and interrupted Weak Poison.");
                    }
                    if (capture)
                    {
                        yield return new WaitForSecondsRealtime(1.1f);
                        var artsForReview = (PaladinArt[])Enum.GetValues(typeof(PaladinArt));
                        for (int index = 0; index < artsForReview.Length; index++)
                        {
                            var art = artsForReview[index];
                            string assets = KeystoneVisuals.VerifyPaladinNativeCue(art);
                            KeystoneVisuals.PaladinBuildup(art, caster.transform, .64f, null);
                            var cue = KeystoneVisuals.PaladinRelease(art, caster.transform, foe.transform, null);
                            var impact = KeystoneVisuals.PaladinImpact(art, foe.transform.position, sound: false);
                            Check(cue && impact && impact.GetComponentsInChildren<ParticleSystem>(true).Length > 0
                                && impact.GetComponentsInChildren<Collider>(true).Length == 0
                                && !impact.GetComponentsInChildren<MonoBehaviour>(true).Any(component =>
                                    component && component.GetType().Assembly == typeof(SpellVessel).Assembly),
                                $"{PaladinArtName(art)} used native FX and audio with no native combat scripts: {assets}.");
                            if (index % 6 == 5) yield return new WaitForSecondsRealtime(1.75f);
                            yield return null;
                        }
                        yield return new WaitForSecondsRealtime(1.75f);
                        var druidCues = new HashSet<string>();
                        foreach (var (branch, node) in AllKeystones())
                        {
                            var cue = KeystoneVisuals.NamedRelease(branch, node, foe.transform.position, caster.transform.forward);
                            if (cue == null || !druidCues.Add(cue.name)) throw new InvalidOperationException("Missing or duplicate Druid cue.");
                            UnityEngine.Object.Destroy(cue);
                            yield return null;
                        }
                        Check(druidCues.Count == 40, "All 40 Druid keystones have distinct release cues.");

                        yield return new WaitForSecondsRealtime(1.1f);
                        var moonBolt = player.Myself.MySpells.KnownSpells.First(spell => spell && spell.SpellName == "Moon Bolt");
                        var beforeBolts = foe.MyStats.CurrentHP = foe.MyStats.CurrentMaxHP = 1000000;
                        bool addedSignature = false;
                        bool capturedImpact = false;
                        for (int attempt = 0; attempt < 4 && !capturedImpact; attempt++)
                        {
                            Refill();
                            if (!caster.MySpells.StartSpell(moonBolt, foe.MyStats))
                            {
                                yield return new WaitForSecondsRealtime(.75f);
                                continue;
                            }
                            Log("Native Moon Bolt started with its original cast path.");
                            float castDeadline = Time.realtimeSinceStartup + 3f;
                            yield return new WaitForSecondsRealtime(.14f);
                            yield return new WaitForEndOfFrame();
                            CaptureSpellScene(caster, foe, "visual-MoonBolt-charge.png");
                            while (Time.realtimeSinceStartup < castDeadline)
                            {
                                addedSignature |= UnityEngine.Object.FindObjectOfType<KeystoneSignatureCue>() != null;
                                if (foe.MyStats.CurrentHP < beforeBolts)
                                {
                                    capturedImpact = true;
                                    yield return new WaitForSecondsRealtime(.12f);
                                    yield return new WaitForEndOfFrame();
                                    CaptureSpellScene(caster, foe, "visual-MoonBolt-impact.png");
                                    break;
                                }
                                yield return null;
                            }
                            if (capturedImpact && caster.MySpells.isCasting())
                            {
                                yield return new WaitForSecondsRealtime(.25f);
                                yield return new WaitForEndOfFrame();
                            }
                        }
                        Check(!caster.MySpells.isCasting() && foe.MyStats.CurrentHP < beforeBolts,
                            "Native Moon Bolt resolved and dealt damage with the keystone-only visual update.");
                        Check(!addedSignature, "Native Moon Bolt did not create an added keystone charge or release cue.");
                    }
                }
                finally
                {
                    ally.Master = allyMaster;
                    ally.transform.position = allyPosition;
                    if (allyAgent != null) allyAgent.updatePosition = allyFollowsAgent;
                    ally.MyStats.CurrentHP = baseAllyHp;
                    foe.MyStats.CurrentHP = baseEnemyHp.Item1;
                    foe.MyStats.CurrentMaxHP = baseEnemyHp.Item2;
                    foe.MyStats.BaseMR = baseResistance;
                    player.SpellShield = baseSpellShield;
                    if (HeroicRewards.ActiveTier != previousTier) heroic?.ChangeTier(player, previousTier);
                }
            }
            finally
            {
                ResetPaladinRuntime();
                foreach (var npc in paused) if (npc) npc.enabled = true;
                (main.MyItem, main.Quantity, off.MyItem, off.Quantity) = items;
                player.MyInv.UpdatePlayerInventory();
                (player.CurrentHP, player.CurrentMana, caster.Invulnerable) = prior;
                caster.transform.position = start;
                control.CurrentTarget = originalTarget;
                ledger = priorLedger;
                currentMastery = priorMastery;
                PaladinFixtureAtlasStore.SetValue(worldroot, priorAtlas);
                RefreshKeystoneBook();
                PaladinFixtureAnchor = false;
                foreach (var spell in afflictions) UnityEngine.Object.Destroy(spell);
                guard.UnpatchSelf();
            }
        }

        private IEnumerable<object> VerifyPaladinOrbs(Stats player, Character enemy, Action refill,
            Action<bool, string> check, Action<string> log, bool capture)
        {
            var caster = player.Myself;
            var nativeSpells = SpellConstellations.CatalogForClass(player.CharacterClass);
            log("PALADIN SUN SPELLS " + string.Join(", ", nativeSpells.Where(spell => NativePaladinAspect(spell.SpellName) == CelestialMark.Sun)
                .Select(spell => $"{spell.SpellName} (level {spell.RequiredLevel})")));
            var moon = nativeSpells.First(spell => spell.SpellName == "Moon Bolt");
            var glare = nativeSpells.First(spell => spell.SpellName == "Glare of Soluna");
            enemy.MyStats.CurrentHP = enemy.MyStats.CurrentMaxHP = 1000000;
            conviction = default;

            IEnumerable<object> Cast(Spell spell, Stats recipient, Func<bool> landed)
            {
                for (int attempt = 0; attempt < 6 && !landed(); attempt++)
                {
                    if (!caster.MySpells.KnownSpells.Contains(spell)) caster.MySpells.KnownSpells.Add(spell);
                    refill();
                    conviction.NextGain = 0f;
                    GameData.PlayerControl.CurrentTarget = recipient.Myself;
                    check(caster.MySpells.StartSpell(spell, recipient), $"{spell.SpellName} started through its native cast path");
                    float deadline = Time.realtimeSinceStartup + 6f;
                    while (caster.MySpells.isCasting() && Time.realtimeSinceStartup < deadline) yield return null;
                    yield return new WaitForSecondsRealtime(.18f);
                }
            }

            bool Marked(bool lunar) => HasPaladinMark(enemy) && paladinMarks[enemy].Lunar == lunar;
            foreach (var step in Cast(moon, enemy.MyStats, () => Marked(true) && ConvictionOrbs.Moon > 0)) yield return step;
            check(Marked(true) && ConvictionOrbs == (0, 1), "Moon Bolt applied Moonlit and filled only the Moon meter");
            foreach (var step in Cast(glare, enemy.MyStats, () => Marked(false) && ConvictionOrbs.Sun > 0)) yield return step;
            check(Marked(false) && ConvictionOrbs == (1, 1), "Glare of Soluna applied Sunlit on a successful debuff and filled only the Sun meter");

            foreach (string name in new[] { "Soluna's Touch", "Solar Winds" })
            {
                var spell = nativeSpells.First(candidate => candidate.SpellName == name);
                int priorSun = ConvictionOrbs.Sun;
                foreach (var step in Cast(spell, enemy.MyStats, () => Marked(false) && ConvictionOrbs.Sun > priorSun)) yield return step;
                check(Marked(false) && ConvictionOrbs == (priorSun + 1, 1), $"{name} applied Sunlit and built a Sun orb");
            }
            var smite = GameData.SkillDatabase.SkillDatabase.First(skill => skill && IsCelestialSmite(skill));
            paladinMarks.Remove(enemy);
            conviction.NextGain = 0f;
            ObservePaladinStarterSkill(smite, enemy, 100);
            check(Marked(false) && ConvictionOrbs == (4, 1), "A landed Celestial Smite applies Sunlit and builds one Sun orb");
            int before = ConvictionStacks;
            for (int i = 0; i < MaxConviction; i++)
            {
                conviction.NextGain = 0f;
                GainConviction(caster, true, CelestialMark.Moon);
            }
            check(before >= 2 && ConvictionStacks == MaxConviction && ConvictionOrbs.Sun > 0 && ConvictionOrbs.Moon > 0,
                "The two meters share the existing five-orb cap");
            if (capture)
            {
                yield return new WaitForSecondsRealtime(.8f);
                yield return new WaitForEndOfFrame();
                check(sunConvictionOrb && moonConvictionOrb, "The player HUD drew the sun and crescent icons");
                var frame = ScreenCapture.CaptureScreenshotAsTexture();
                try
                {
                    File.WriteAllBytes(Path.Combine(Path.GetDirectoryName(PaladinReadyOutput), "visual-paladin-orbs.png"),
                        frame.EncodeToPNG());
                }
                finally { UnityEngine.Object.Destroy(frame); }
            }
            check(SpendConviction(caster, PaladinArt.FaithAegis) == MaxConviction && ConvictionOrbs == (0, 0),
                "A Judgment spends both orb types and preserves the total payoff");
            conviction.NextGain = 0f;
            GainConviction(caster, true, CelestialMark.Moon);
            conviction.Expires = Time.time - 1f;
            check(ConvictionOrbs == (0, 0), "Expired orbs disappear from both meters");
            conviction = default;
        }

        private static void CaptureSpellScene(Character caster, Character target, string filename)
        {
            var source = Camera.main ?? Camera.allCameras.First(camera => !camera.orthographic);
            var rig = new GameObject("Keystone review camera");
            var camera = rig.AddComponent<Camera>();
            camera.CopyFrom(source);
            camera.enabled = false;
            Vector3 direction = Vector3.ProjectOnPlane(caster.transform.position - target.transform.position, Vector3.up).normalized;
            Vector3 side = Quaternion.Euler(0, 77f, 0) * direction;
            Vector3 center = Vector3.Lerp(target.transform.position, caster.transform.position, .34f) + Vector3.up * 1.15f;
            camera.transform.position = center + side * 5.3f + Vector3.up * 2.45f;
            camera.transform.LookAt(center);
            camera.fieldOfView = 52f;
            camera.nearClipPlane = .08f;
            var surface = new RenderTexture(960, 600, 24);
            var pixels = new Texture2D(960, 600, TextureFormat.RGB24, false);
            var previous = RenderTexture.active;
            try
            {
                camera.targetTexture = surface;
                camera.Render();
                RenderTexture.active = surface;
                pixels.ReadPixels(new Rect(0, 0, 960, 600), 0, 0);
                pixels.Apply(false);
                string path = Path.Combine(Directory.GetParent(Application.dataPath).FullName, filename);
                File.WriteAllBytes(path, pixels.EncodeToPNG());
            }
            finally
            {
                RenderTexture.active = previous;
                camera.targetTexture = null;
                surface.Release();
                UnityEngine.Object.Destroy(surface);
                UnityEngine.Object.Destroy(pixels);
                UnityEngine.Object.Destroy(rig);
            }
        }
    }
}
#endif
