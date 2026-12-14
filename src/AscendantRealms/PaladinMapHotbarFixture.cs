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
        private IEnumerable<object> VerifyPaladinMapAndHotbar(Stats player)
        {
            void Check(bool success, string detail)
            {
                if (!success) throw new InvalidOperationException(detail + " · " + Status);
                File.AppendAllText(PaladinReadyOutput, "PASS " + detail + Environment.NewLine);
            }

            var readOnly = new Harmony("ascendant.fixture.paladin-map-hotbar");
            readOnly.Patch(AccessTools.DeclaredMethod(typeof(GameManager), "SaveGameData", new[] { typeof(bool) }),
                prefix: new HarmonyMethod(AccessTools.DeclaredMethod(typeof(FusionGameplay), nameof(SkipPaladinMapFixtureSave))));
            var originalLedger = GetLedger(player);
            var owner = player.Myself;
            var inventory = GameData.PlayerInv;
            var primary = inventory.EquipmentSlots.First(item => EquipmentSlotType(item) == Item.SlotType.Primary);
            var offhand = inventory.EquipmentSlots.First(item => EquipmentSlotType(item) == Item.SlotType.Secondary);
            var gear = new[] { primary, offhand }.Select(slot => (Slot: slot, slot.MyItem, slot.Quantity)).ToArray();
            var shield = gear.Select(item => item.MyItem).FirstOrDefault(item => item != null && item.Shield)
                ?? inventory.StoredSlots.Select(slot => slot.MyItem).First(item => item != null && item.Shield);
            var sword = inventory.StoredSlots.Select(slot => slot.MyItem).First(item => item != null && item.ThisWeaponType == Item.WeaponType.TwoHandMelee);
            var atlas = AccessTools.Field(typeof(AscendantRealmsPlugin), "activeAtlas").GetValue(null);
            var select = AccessTools.DeclaredMethod(typeof(AscendantRealmsPlugin), "SelectPaladinMapNode");
            var allocateStar = AccessTools.DeclaredMethod(typeof(AscendantRealmsPlugin), "AllocateSelectedPaladinStar");
            var allocatePath = AccessTools.DeclaredMethod(typeof(AscendantRealmsPlugin), "AllocateSelectedPaladinPath");
            var hotbar = (IList)AccessTools.Field(typeof(HotkeyManager), "FirstHotkeys").GetValue(GameData.GM.HKManager);
            var assign = AccessTools.DeclaredMethod(typeof(Hotkeys), "AssignSpellFromBook", new[] { typeof(Spell) });
            var execute = AccessTools.DeclaredMethod(typeof(Hotkeys), "DoHotkeyTask", Type.EmptyTypes);
            var startPos = owner.transform.position;
            string scratch = PaladinReadyOutput + ".map-hotbar";
            var originalAtlas = UsePaladinFixtureAtlas(scratch + ".atlas");
            NPC[] paused = Array.Empty<NPC>();
            try
            {
                VerifySharedPaladinTopology(scratch, Check);
                ledger = new FusionLedger(scratch);
                RefreshKeystoneBook();
                AscendantRealmsPlugin.OpenInventoryWorkspace(-1);
                var book = GameData.PlayerSpellBook;
                book.Spellbook.SetActive(true);
                yield return new WaitForSecondsRealtime(.35f);
                int startingPoints = PaladinPointsAvailable();
                Check(startingPoints >= 40 && PaladinPrototypeArts.All(art => !OwnPaladinArt(art)),
                    $"All four paths are locked in the temporary Atlas with {startingPoints} unspent points");
                foreach (var art in PaladinPrototypeArts)
                {
                    int before = PaladinPointsAvailable();
                    if (art == PaladinArt.Rampart)
                    {
                        select.Invoke(atlas, new object[] { art, true });
                        Check((bool)allocateStar.Invoke(atlas, null) && PaladinPointsAvailable() == before - 1
                            && PaladinArtPointsRequired(art) == 9, "Bash and Brace from the map charged one point and left nine for Last Rampart");
                    }
                    select.Invoke(atlas, new object[] { art, false });
                    Check((bool)allocatePath.Invoke(atlas, null) && PaladinPointsAvailable() == before - 10
                        && OwnPaladinArt(art) && OwnPaladinStar(art), $"{PaladinBranchName(art)} allocated for 10 points total and unlocked {PaladinArtName(art)}");
                    var spell = PaladinSpell(art);
                    var listedSpells = (List<Spell>)AccessTools.Field(typeof(SpellBook), "DisplaySpells").GetValue(book);
                    Check(listedSpells.Contains(spell), $"{spell.SpellName} appeared in the live spellbook after allocation");
                    PrepareManaTrialFusion(PaladinKey(art), spell.SpellName);
                    assign.Invoke(hotbar[(int)art], new object[] { spell });
                    Check(HotbarSpell((Hotkeys)hotbar[(int)art])?.Id == spell.Id, $"Native hotbar slot {(int)art + 1} accepted {spell.SpellName} +10");
                }
                Check(PaladinPointsAvailable() == startingPoints - 40, "All four paths together charged exactly 40 points");
                book.Spellbook.SetActive(false);
                Check(Enumerable.Range(0, 9).Select(PaladinIcon).Where(icon => icon != null).Distinct().Count() == 9,
                    "Loaded all nine original Paladin Atlas icons");
                var openGroup = AccessTools.DeclaredMethod(typeof(AscendantRealmsPlugin), "OpenPaladinMapGroup");
                openGroup.Invoke(atlas, new object[] { -1 });
                yield return new WaitForEndOfFrame();
                SavePaladinAtlasFrame("paladin-shared-tree-overview.png");
                select.Invoke(atlas, new object[] { PaladinArt.Syzygy, false });
                yield return new WaitForEndOfFrame();
                SavePaladinAtlasFrame("paladin-shared-tree-detail.png");
                AccessTools.Field(typeof(AscendantRealmsPlugin), "open").SetValue(atlas, false);

                Character foe = null;
                foreach (var candidate in UnityEngine.Object.FindObjectsOfType<NPC>().Select(AsCharacter)
                    .Where(enemy => enemy != null && enemy.IsAliveForFixture(owner) && enemy.MyStats.Level == 35 && enemy.MyStats.CurrentMaxHP > 15000)
                    .OrderBy(enemy => Vector3.Distance(startPos, enemy.transform.position)))
                {
                    for (int angle = 0; angle < 360; angle += 45)
                    {
                        var offset = Quaternion.Euler(0, angle, 0) * Vector3.forward * 3f;
                        if (!NavMesh.SamplePosition(candidate.transform.position + offset, out var stand, 1f, NavMesh.AllAreas)) continue;
                        owner.transform.position = stand.position + Vector3.up * .15f;
                        Physics.SyncTransforms();
                        if (!Near(owner, candidate, 3.9f) || !Visible(candidate)) continue;
                        foe = candidate;
                        break;
                    }
                    if (foe != null) break;
                }
                Check(foe != null, $"Found a living level-35 target at melee range ({foe?.MyStats.MyName})");
                paused = UnityEngine.Object.FindObjectsOfType<NPC>().Where(npc => npc.enabled && !npc.SimPlayer).ToArray();
                foreach (var npc in paused) npc.enabled = false;
                PaladinFixtureAnchor = true;
                var control = GameData.PlayerControl;

                void Fire(PaladinArt art, Character target)
                {
                    control.CurrentTarget = target;
                    player.Stunned = false;
                    player.CurrentMana = player.GetCurrentMaxMana();
                    nextAbility = 0f;
                    abilityCooldown.Remove(PaladinKey(art));
                    execute.Invoke(hotbar[(int)art], null);
                }

                offhand.MyItem = shield;
                offhand.Quantity = 1;
                inventory.UpdatePlayerInventory();
                owner.transform.rotation = Quaternion.LookRotation(Vector3.ProjectOnPlane(foe.transform.position - owner.transform.position, Vector3.up));
                Check(HasPaladinShield, "Equipped a shield for Last Rampart");
                Fire(PaladinArt.Rampart, foe);
                Check(rampart.Owner == owner && rampart.Charges == 2, "Hotbar 1 activated Last Rampart with two brace charges");
                int budget = rampart.Remaining;
                for (int attempt = 0; attempt < 4 && rampart.Remaining == budget; attempt++)
                {
                    player.CurrentHP = player.CurrentMaxHP;
                    owner.DamageMe(400, false, GameData.DamageType.Physical, foe, false, false, 0);
                }
                Check(rampart.Remaining < budget, $"Last Rampart braced a frontal hit and absorbed {budget - rampart.Remaining} damage");
                rampart = default;

                primary.MyItem = sword;
                primary.Quantity = 1;
                offhand.MyItem = inventory.Empty;
                offhand.Quantity = 1;
                inventory.UpdatePlayerInventory();
                Check(HasPaladinTwoHander, "Equipped a two-hander for Soluna’s Verdict");
                int verdict = 0;
                for (int attempt = 0; attempt < 4 && verdict <= 0; attempt++)
                {
                    recentSpellDamage.Remove(PaladinKey(PaladinArt.Verdict));
                    Fire(PaladinArt.Verdict, foe);
                    if (recentSpellDamage.TryGetValue(PaladinKey(PaladinArt.Verdict), out var hit) && hit.Target == foe) verdict = hit.Amount;
                    if (verdict <= 0) yield return new WaitForSecondsRealtime(.5f);
                }
                Check(verdict > 0, $"Hotbar 2 landed Soluna’s Verdict for {verdict} physical damage");

                int synergy = 0;
                for (int attempt = 0; attempt < 4 && synergy <= 0; attempt++)
                {
                    recentSpellDamage.Remove(PaladinKey(PaladinArt.Syzygy));
                    Fire(PaladinArt.Syzygy, foe);
                    yield return new WaitForSecondsRealtime(1.3f);
                    if (recentSpellDamage.TryGetValue(PaladinKey(PaladinArt.Syzygy), out var hit) && hit.Target == foe) synergy = hit.Amount;
                }
                Check(synergy > 0, $"Hotbar 3 landed Syzygy for {synergy} magic damage");

                if (barriers.ContainsKey(owner)) ExpireWard(owner);
                Fire(PaladinArt.Dawnseal, null);
                yield return new WaitForSecondsRealtime(1.1f);
                Check(barriers.TryGetValue(owner, out var seal) && seal.Amount == DawnsealShield(owner),
                    $"Hotbar 4 applied Dawnseal’s {seal.Amount} HP ward");
                player.CurrentHP = player.CurrentMaxHP / 2;
                int beforeHeal = player.CurrentHP;
                int remainder = InterceptPaladinDamage(owner, foe, seal.Amount + 200, physical: false);
                yield return new WaitForSecondsRealtime(.2f);
                Check(remainder == 200 && !barriers.ContainsKey(owner) && player.CurrentHP > beforeHeal,
                    $"A hit broke Dawnseal’s ward and triggered {player.CurrentHP - beforeHeal} HP of healing");
                foreach (var step in VerifyPaladinStarterStars(player, foe)) yield return step;
                Check(true, "All four starter perk effects and their cooldowns passed on the rebuilt tree");
            }
            finally
            {
                PaladinFixtureAnchor = false;
                foreach (var npc in paused) if (npc != null) npc.enabled = true;
                foreach (var (slot, item, count) in gear) { slot.MyItem = item; slot.Quantity = count; }
                inventory.UpdatePlayerInventory();
                owner.transform.position = startPos;
                ledger = originalLedger;
                PaladinFixtureAtlasStore.SetValue(worldroot, originalAtlas);
                RefreshKeystoneBook();
                foreach (string suffix in new[] { "", ".lock", ".pending", ".atlas", ".atlas.lock", ".atlas.pending",
                    ".legacy", ".legacy.lock", ".migrated", ".migrated.lock" }) File.Delete(scratch + suffix);
            }
        }

        private static void VerifySharedPaladinTopology(string scratch, Action<bool, string> check)
        {
            var druid = new GrandAtlas();
            var paladin = new GrandAtlas(paladin: true);
            druid.SetBudget(GrandAtlas.Cap);
            paladin.SetBudget(GrandAtlas.Cap);
            check(Enumerable.Range(0, GrandAtlas.Specs.Length).All(branch =>
                    Enumerable.Range(0, GrandAtlas.NodeCount).All(node =>
                        druid.PurchasePath(branch, node).SequenceEqual(paladin.PurchasePath(branch, node)))),
                "The Paladin and Druid have identical purchase paths for all 640 nodes on an empty Atlas");

            const int bridgeBranch = 19;
            foreach (int node in new[] { 0, 31, 7, 8, 9, 10, 14, 1, 3, 2, 30 })
                check(paladin.Buy(bridgeBranch, node), $"Allocated bridge test node {node} for one point");
            check(!paladin.CanRefund(bridgeBranch, 3), "Refund blocks disconnecting already allocated bridge nodes");
            check(paladin.PurchasePath(bridgeBranch, 19).SequenceEqual(new[] { 27, 22, 23, 24, 19 }),
                "Crossing the bridge opens a five-point route to the opposite keystone");
            check(paladin.BuyPath(bridgeBranch, 19) && paladin.Spent == 16,
                "Allocate path followed the paid bridge route and charged five points");
            check(paladin.CanRefund(bridgeBranch, 19) && paladin.Refund(bridgeBranch, 19) && paladin.Spent == 15,
                "Refunding a leaf returns exactly one point");

            paladin.Reset();
            int[][] families = { new[] { 7, 9, 13 }, new[] { 19, 4 }, new[] { 0, 2 }, new[] { 1 } };
            foreach (var family in families)
            foreach (int branch in family)
                while (paladin.Count(branch) < GrandAtlas.NodeCount)
                {
                    int next = Enumerable.Range(0, GrandAtlas.NodeCount).First(node => paladin.CanBuy(branch, node));
                    if (!paladin.Buy(branch, next)) throw new InvalidOperationException("The budget test could not allocate a ready node.");
                }
            int[] used = Enumerable.Range(0, 4).Select(order => paladin.FamilySpent(paladin.FamilyAt(order))).ToArray();
            check(used.SequenceEqual(new[] { 96, 64, 64, 32 }) && paladin.Spent == 256 && !paladin.BuyPath(16, 0),
                "All four Paladin families filled to their exact 96/64/64/32 budgets using 256 points");

            var legacy = new FusionLedger(scratch + ".legacy");
            check(legacy.BuyPaladinNode(PaladinUnlockKey(PaladinArt.Rampart), _ => true)
                    && legacy.BuyPaladinNode(PaladinUnlockKey(PaladinArt.Verdict), _ => true)
                    && legacy.BuyPaladinNode(PaladinStarKey(PaladinArt.Dawnseal), _ => true)
                    && legacy.AddCopies(PaladinKey(PaladinArt.Rampart), 60) && legacy.UpgradeAll(PaladinKey(PaladinArt.Rampart)),
                "Prepared a legacy ledger with two unlocked arts, one starter-only perk and a +10 art");
            var store = new AtlasStore(scratch + ".migrated", paladin: true);
            store.ImportIfNew(MigratePaladinAtlas(legacy), GrandAtlas.XpPerPoint);
            var reloaded = new AtlasStore(scratch + ".migrated", paladin: true);
            var imported = reloaded.AtLevel(35);
            check(imported.Spent == 21 && imported.Earned == 69 && imported.Owned[0, 18] && imported.Owned[1, 18]
                && imported.Owned[7, 0] && !imported.Owned[7, 18] && legacy.Rank(PaladinKey(PaladinArt.Rampart)) == 10,
                "Migration preserves the exact points, existing starter and keystone unlocks, Atlas XP, and fusion rank");
            check(reloaded.Change(35, candidate => candidate.Refund(0, 18))
                && !new AtlasStore(scratch + ".migrated", paladin: true).AtLevel(35).Owned[0, 18],
                "A migrated keystone stays refunded after the Paladin Atlas is reloaded");
        }
    }
}
#endif
