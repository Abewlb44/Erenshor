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
        private IEnumerable<object> VerifyPaladinClassProgression(Stats player)
        {
            void Log(string text) => File.AppendAllText(PaladinReadyOutput, text + Environment.NewLine);
            void Check(bool success, string detail)
            {
                if (!success) throw new InvalidOperationException(detail);
                Log("PASS " + detail);
            }

            var atlas = new GrandAtlas(paladin: true);
            atlas.SetBudget(GrandAtlas.Cap);
            foreach (var art in PaladinAvailableArts.Where(art => !IsPaladinCapstone(art)))
            {
                atlas.Reset();
                int branch = PaladinConstellations.ArtBranch(art);
                var artPath = atlas.PurchasePath(branch, PaladinConstellations.ArtNode);
                Check(artPath.Length == 10 && atlas.BuyPath(branch, PaladinConstellations.ArtNode)
                    && atlas.Spent == artPath.Length, $"{PaladinArtName(art)} used a connected ten-point path.");
                var capstonePath = atlas.PurchasePath(branch, 19);
                Check(capstonePath.Length > 0 && atlas.BuyPath(branch, 19)
                    && PaladinConstellations.TryArt(branch, 19, out var second) && second != art,
                    $"{PaladinConstellations.NodeName(branch, 19)} unlocks a second active skill.");
                Check(atlas.Refund(branch, 19) && !atlas.Owned[branch, 19] && atlas.Owned[branch, PaladinConstellations.ArtNode],
                    $"Refunding the second keystone kept {PaladinArtName(art)} unlocked.");
            }
            atlas.Reset();
            for (int branch = 0; branch < GrandAtlas.Specs.Length; branch++)
                atlas.BuyPath(branch, 0);
            for (int order = 0; order < 4; order++)
            {
                int family = atlas.FamilyAt(order);
                Check(family >= 0 && atlas.FamilyBudget(family) == new[] { 96, 64, 64, 32 }[order],
                    $"Paladin family {order + 1} has the expected point budget.");
            }

            var profile = HeroicProgression.Connect(out string status);
            if (profile == null || !profile.EnsureProfile(player))
                throw new InvalidOperationException("The Paladin AA profile did not load. " + status);
            var layOnHands = profile.Abilities(player, true).Single(aa => aa.Name == "Lay on Hands");
            var instance = AccessTools.Property(profile.Provider, "Instance").GetValue(null);
            var state = AccessTools.Method(profile.Provider, "GetActivatedAAState", new[] { typeof(string) })
                .Invoke(instance, new object[] { layOnHands.Name });
            var fields = state.GetType().GetProperties().Where(property => property.CanRead && property.CanWrite)
                .Select(property => (Property: property, Value: property.GetValue(state))).ToArray();
            int hp = player.CurrentHP;
            var target = GameData.PlayerControl.CurrentTarget;
            try
            {
                AccessTools.Property(state.GetType(), "PurchasedRank").SetValue(state, layOnHands.MaxRank);
                layOnHands = profile.Abilities(player, true).Single(aa => aa.Name == layOnHands.Name);
                GameData.PlayerControl.CurrentTarget = player.Myself;
                player.CurrentHP = Math.Max(1, player.CurrentMaxHP / 4);
                int injured = player.CurrentHP;
                Check(profile.Activate(player, layOnHands), "Paladin Lay on Hands activated on the injured test character.");
                Check(player.CurrentHP > injured, $"Lay on Hands immediately restored {player.CurrentHP - injured} HP.");
                Check(!profile.Activate(player, layOnHands), "Lay on Hands rejected immediate reuse on cooldown.");
                yield return null;
            }
            finally
            {
                foreach (var field in fields) field.Property.SetValue(state, field.Value);
                player.CurrentHP = hp;
                GameData.PlayerControl.CurrentTarget = target;
            }
        }

        private IEnumerable<object> VerifyPaladinExpansion(Stats player)
        {
            void Log(string text) => File.AppendAllText(PaladinReadyOutput, text + Environment.NewLine);
            void Check(bool success, string detail)
            {
                if (!success) throw new InvalidOperationException(detail + " · " + Status);
                Log("PASS " + detail);
            }

            var readOnly = new Harmony("ascendant.fixture.paladin-expansion");
            readOnly.Patch(AccessTools.DeclaredMethod(typeof(GameManager), "SaveGameData", new[] { typeof(bool) }),
                prefix: new HarmonyMethod(AccessTools.DeclaredMethod(typeof(FusionGameplay), nameof(SkipPaladinMapFixtureSave))));
            string scratch = PaladinReadyOutput + ".expansion-" + Guid.NewGuid().ToString("N");
            var originalLedger = GetLedger(player);
            var originalAtlas = UsePaladinFixtureAtlas(scratch + ".atlas");
            var originalMastery = currentMastery;
            var caster = player.Myself;
            var control = GameData.PlayerControl;
            var start = caster.transform.position;
            var offhand = player.MyInv.EquipmentSlots.First(item => EquipmentSlotType(item) == Item.SlotType.Secondary);
            var originalShield = offhand.MyItem;
            int originalQuality = offhand.Quantity;
            bool originalInvulnerability = caster.Invulnerable;
            var hotbar = (Hotkeys)((IList)AccessTools.Field(typeof(HotkeyManager), "FirstHotkeys").GetValue(GameData.GM.HKManager))[0];
            var originalHotkey = HotbarSpell(hotbar);
            var assign = AccessTools.DeclaredMethod(typeof(Hotkeys), "AssignSpellFromBook", new[] { typeof(Spell) });
            var execute = AccessTools.DeclaredMethod(typeof(Hotkeys), "DoHotkeyTask", Type.EmptyTypes);
            var atlasPanel = AccessTools.Field(typeof(AscendantRealmsPlugin), "activeAtlas").GetValue(null);
            var select = AccessTools.DeclaredMethod(typeof(AscendantRealmsPlugin), "SelectPaladinMapNode");
            var arts = PaladinAvailableArts.Where(ExtendedPaladinArt).ToArray();
            NPC[] paused = Array.Empty<NPC>();
            try
            {
                PaladinFixtureAnchor = true;
                caster.Invulnerable = true;
                currentMastery = new SpellMasteryBook(scratch + ".spellxp");
                ledger = new FusionLedger(scratch);
                Check(PaladinAvailableArts.Select(PaladinConstellations.ArtBranch).Distinct().Count() == 20
                    && arts.Length == 16 && arts.Select(art => PaladinSpell(art).SpellIcon).Distinct().Count() == 16
                    && arts.All(art => PaladinExpansionIcon(art) != null && PaladinExpansionMilestones(art).Length == 5),
                    "All 20 branches have a spell, all 16 new icons load, and each new spell has five milestones.");
                var shield = originalShield?.Shield == true ? originalShield : player.MyInv.StoredSlots.Select(slot => slot.MyItem)
                    .FirstOrDefault(item => item != null && item.Shield) ?? GameData.ItemDB.ItemDB.First(item => item != null && item.Shield);
                offhand.MyItem = shield;
                offhand.Quantity = 1;
                player.MyInv.UpdatePlayerInventory();
                Check(HasPaladinShield, "Equipped a shield for the live Iron Vigil check.");

                Character[] foes;
                float spawnDeadline = Time.realtimeSinceStartup + 20f;
                do
                {
                    foes = UnityEngine.Object.FindObjectsOfType<NPC>().Select(AsCharacter)
                        .Where(enemy => enemy != null && enemy.IsAliveForFixture(caster) && enemy.MyStats.Level >= 33)
                        .OrderBy(enemy => Vector3.Distance(start, enemy.transform.position)).ToArray();
                    if (foes.Length != 0) break;
                    yield return new WaitForSecondsRealtime(.5f);
                } while (Time.realtimeSinceStartup < spawnDeadline);
                Log($"FIELD {caster.gameObject.scene.name}: {foes.Length} high-level targets spawned.");
                Character foe = null;
                foreach (var enemy in foes)
                {
                    for (int angle = 0; angle < 360; angle += 45)
                    {
                        Vector3 close = enemy.transform.position + Quaternion.Euler(0, angle, 0) * Vector3.forward * 3f;
                        if (!NavMesh.SamplePosition(close, out var stand, 2f, NavMesh.AllAreas)) continue;
                        caster.transform.position = stand.position + Vector3.up * .15f;
                        Physics.SyncTransforms();
                        if (!Near(caster, enemy, 5f) || !Visible(enemy)) continue;
                        foe = enemy;
                        break;
                    }
                    if (foe != null) break;
                }
                Check(foe != null, "Found a live high-level enemy for the spell trials.");
                paused = UnityEngine.Object.FindObjectsOfType<NPC>().Where(npc => npc.enabled && !npc.SimPlayer).ToArray();
                foreach (var npc in paused) npc.enabled = false;
                foe.MyNPC.ForceAggroOn(caster);
                var heroic = HeroicProgression.Connect(out _);
                if (HeroicRewards.ActiveTier != 0) heroic?.ChangeTier(player, 0);

                foreach (int rank in new[] { 0, 10 })
                {
                    if (rank == 10)
                        foreach (var art in arts) PrepareManaTrialFusion(PaladinKey(art), PaladinArtName(art));
                    foreach (var art in arts)
                    {
                        ChangePaladinAtlas(atlas => { atlas.Reset(); return true; });
                        string key = PaladinKey(art);
                        var spell = PaladinSpell(art);
                        Check(UnlockPaladinArt(art) && WithCastableKeystones(caster.MySpells).Contains(spell)
                            && GameData.SpellDatabase.GetSpellByID(spell.Id) == spell
                            && GameData.ItemDB.GetItemByID(PaladinScroll(art).Id) == PaladinScroll(art)
                            && IsPaladinMasteryKey(key), $"{spell.SpellName} allocated and resolved in the spellbook, mastery and scroll database.");
                        bool offense = IsPaladinAttack(art) && art != PaladinArt.SealOfDawn;
                        ResetPaladinSeals();
                        barriers.Remove(caster);
                        rankArmor.Remove(player);
                        rankResists.Remove(player);
                        player.CurrentHP = player.CurrentMaxHP / 4;
                        control.CurrentTarget = offense ? foe : caster;
                        player.Stunned = false;
                        player.CurrentMana = Math.Max(player.GetCurrentMaxMana(), 5000);
                        int beforeHealth = player.CurrentHP;
                        recentSpellDamage.Remove(key);
                        assign.Invoke(hotbar, new object[] { spell });
                        Check(HotbarSpell(hotbar)?.Id == spell.Id && PaladinRank(art) == rank, $"{spell.SpellName} +{rank} bound to the native hotbar.");
                        for (int attempt = 0; attempt < (offense ? 4 : 1); attempt++)
                        {
                            foe.MyStats.CurrentHP = foe.MyStats.CurrentMaxHP = 100000;
                            nextAbility = 0f;
                            abilityCooldown.Remove(key);
                            player.CurrentMana = Math.Max(player.GetCurrentMaxMana(), 5000);
                            execute.Invoke(hotbar, null);
                            float until = Time.realtimeSinceStartup + 3f;
                            while (paladinCast.HasValue && Time.realtimeSinceStartup < until) yield return null;
                            if (art == PaladinArt.Consecration) yield return new WaitForSecondsRealtime(1.7f);
                            if (!offense || recentSpellDamage.ContainsKey(key)) break;
                        }
                        Check(abilityCooldown.ContainsKey(key), $"{spell.SpellName} +{rank} cast through the native hotbar and started recharge.");
                        if (offense)
                            Check(recentSpellDamage.TryGetValue(key, out var landed) && (PaladinTicks(art) ? landed.Tick : landed.Amount) > 0,
                                $"{spell.SpellName} +{rank} damaged {foe.MyStats.MyName}.");
                        if (PaladinHeals(art))
                            Check(player.CurrentHP > beforeHealth, $"{spell.SpellName} +{rank} restored real HP.");
                        if (art is PaladinArt.FaithAegis or PaladinArt.EnduringWard or PaladinArt.GraceUnderPressure)
                            Check(barriers.TryGetValue(caster, out var ward) && ward.Amount > 0, $"{spell.SpellName} +{rank} created a ward.");

                        if (art is PaladinArt.SealOfDawn or PaladinArt.HallowedChalice)
                        {
                            Check(PaladinSealActive(caster) && PaladinRecharge(art, player) <= 8,
                                $"{spell.SpellName} +{rank} armed the timed seal and short cooldown.");
                            player.CurrentMana = player.GetCurrentMaxMana() / 4;
                            int health = player.CurrentHP;
                            TriggerPaladinSeal(caster, foe, 400);
                            Check(PaladinSealActive(caster)
                                && (art == PaladinArt.SealOfDawn ? recentSpellDamage.ContainsKey(key) : player.CurrentHP > health && player.CurrentMana == player.GetCurrentMaxMana() / 4),
                                $"{spell.SpellName} +{rank} applied its melee effect while leaving the seal active.");
                        }
                        if (IsPaladinAttack(art))
                            Log($"BALANCE {spell.SpellName} +{rank} · {ExpansionDamage(player, art, rank, periodic: PaladinTicks(art))} pre-resist · {PaladinMana(art, rank, player)} mana · {PaladinRecharge(art, player):0.#}s recharge");
                    }

                    var verdict = PaladinDamage(player, PaladinArt.Verdict, rank, marked: false);
                    var comparison = EffectiveKeystoneDamage(8, 19, player, rank);
                    Log($"REFERENCE +{rank} · Starlight Arrow {comparison.Direct} direct at {EffectiveKeystoneMana(8, 19, rank, player.Level, player)} mana · Soluna’s Verdict {verdict} direct");
                    Check(ExpansionDamage(player, PaladinArt.Judgment, rank) < verdict
                        && ExpansionDamage(player, PaladinArt.Consecration, rank, periodic: true) * ConsecrationPulses(rank) < verdict,
                        "A full single-target Consecration and one Judgment stay below the dedicated two-hander burst.");
                }

                var second = foes.FirstOrDefault(enemy => enemy != foe && enemy.Alive);
                Check(second != null, "Found a second live enemy for ricochets and the ground area.");
                var secondStart = second.transform.position;
                var arena = foe.transform.position;
                Vector3 side = Vector3.Cross(Vector3.up, (caster.transform.position - arena).normalized);
                var agent = second.GetComponent<NavMeshAgent>();
                bool tracksAgent = agent != null && agent.enabled && agent.updatePosition;
                if (tracksAgent) agent.updatePosition = false;
                for (int angle = 0; angle < 360; angle += 45)
                {
                    Vector3 group = arena + Quaternion.Euler(0, angle, 0) * side * 1.65f;
                    if (NavMesh.SamplePosition(group, out var groupPoint, 1f, NavMesh.AllAreas)) group = groupPoint.position;
                    second.transform.position = group;
                    Physics.SyncTransforms();
                    if (Visible(second)) break;
                }
                Check(Visible(second) && Near(foe, second, 5f), "Both live targets are in reach and line of sight.");
                second.MyNPC.ForceAggroOn(caster);
                var shieldArt = PaladinArt.IronVigil;
                UnlockPaladinArt(shieldArt);
                int firstHP = foe.MyStats.CurrentHP;
                second.MyStats.CurrentHP = second.MyStats.CurrentMaxHP = 100000;
                for (int attempt = 0; attempt < 8 && (foe.MyStats.CurrentHP >= firstHP || second.MyStats.CurrentHP >= 100000); attempt++)
                {
                    player.CurrentMana = 10000;
                    ReleasePaladinArt(player, foe, shieldArt, 10, PaladinMana(shieldArt, 10, player));
                }
                Check(foe.MyStats.CurrentHP < firstHP && second.MyStats.CurrentHP < 100000,
                    "Iron Vigil +10 hit the primary and ricocheted to a second real enemy.");

                if (heroic != null && HeroicRewards.ActiveTier != 10)
                    Check(heroic.ChangeTier(player, 10), "Enabled Heroic Tier 10 on the isolated Paladin.");
                var groundArt = PaladinArt.Consecration;
                Check(UnlockPaladinArt(groundArt), "Allocated Consecration for a live two-target field test.");
                Check(UnlockPaladinArt(PaladinArt.Judgment), "Allocated Judgment for the Sunder combo.");
                foe.MyStats.CurrentHP = foe.MyStats.CurrentMaxHP = 100000;
                second.MyStats.CurrentHP = second.MyStats.CurrentMaxHP = 100000;
                player.CurrentMana = 10000;
                ConsumePaladinSunder(foe);
                ReleasePaladinArt(player, foe, PaladinArt.Judgment, 2, PaladinMana(PaladinArt.Judgment, 2, player));
                Check(!HasSunder(foe), "Judgment +2 leaves Sunder locked.");
                for (int attempt = 0; attempt < 8 && !HasSunder(foe); attempt++)
                    ReleasePaladinArt(player, foe, PaladinArt.Judgment, 4, PaladinMana(PaladinArt.Judgment, 4, player));
                Check(HasSunder(foe), "A landed Judgment +4 applied Sunder.");
                ApplyPaladinSunder(second, 10f, "Stunning Strike");
                ApplyPaladinMark(foe, true, 10f, "Moon Bolt");
                ApplyPaladinMark(foe, false, 8f, "Sunburst");
                Check(paladinMarks.TryGetValue(foe, out var solar) && !solar.Lunar,
                    "Sunburst replaced a longer remaining lunar mark.");
                foe.MyStats.CurrentHP = 100000;
                ReleasePaladinArt(player, foe, groundArt, 10, PaladinMana(groundArt, 10, player), arena);
                yield return new WaitForSecondsRealtime(1.7f);
                Check(foe.MyStats.CurrentHP < 100000 && second.MyStats.CurrentHP < 100000,
                    $"Consecration +10 hit both real targets on Heroic Tier {HeroicRewards.ActiveTier}.");
                var hits = new List<Character>();
                observeExpansionHit = (art, enemy) => { if (art == groundArt) hits.Add(enemy); };
                var outside = arena + side * 12f;
                second.transform.position = outside;
                Physics.SyncTransforms();
                float untilOutside = Time.realtimeSinceStartup + 3.8f;
                while (Time.realtimeSinceStartup < untilOutside)
                {
                    second.transform.position = outside;
                    Physics.SyncTransforms();
                    yield return null;
                }
                Check(hits.Contains(foe) && !hits.Contains(second),
                    "The field stayed on the ground and stopped ticking on the enemy that left it.");
                Check(HasSunder(foe) != HasSunder(second),
                    "The full Consecration cast consumed exactly one of two Sunder marks.");
                second.transform.position = secondStart;
                if (tracksAgent) agent.updatePosition = true;
                if (heroic != null && HeroicRewards.ActiveTier != 0) heroic.ChangeTier(player, 0);

                AscendantRealmsPlugin.OpenInventoryWorkspace(-1);
                yield return new WaitForSecondsRealtime(.8f);
                yield return new WaitForEndOfFrame();
                SavePaladinAtlasFrame("paladin-expansion-overview.png");
                select.Invoke(atlasPanel, new object[] { PaladinArt.Consecration, false });
                yield return new WaitForEndOfFrame();
                SavePaladinAtlasFrame("paladin-expansion-consecration.png");
            }
            finally
            {
                PaladinFixtureAnchor = false;
                observeExpansionHit = null;
                ResetPaladinSeals();
                foreach (var npc in paused) if (npc != null) npc.enabled = true;
                offhand.MyItem = originalShield;
                offhand.Quantity = originalQuality;
                player.MyInv.UpdatePlayerInventory();
                if (originalHotkey != null) assign.Invoke(hotbar, new object[] { originalHotkey });
                caster.Invulnerable = originalInvulnerability;
                caster.transform.position = start;
                currentMastery = originalMastery;
                ledger = originalLedger;
                PaladinFixtureAtlasStore.SetValue(worldroot, originalAtlas);
                RefreshKeystoneBook();
            }
        }
    }
}
#endif
