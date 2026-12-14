#if PALADIN_FIXTURE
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
    internal sealed partial class FusionGameplay
    {
        private static bool DisableEarlyFixtureAAs(ref int __result)
        {
            __result = 0;
            return false;
        }

        private IEnumerable<object> VerifyEarlyAndEndgameMana(Stats player)
        {
            foreach (var step in VerifyEarlyManaBudget(player)) yield return step;
            if (Environment.GetEnvironmentVariable("AR_MANA_EARLY_ONLY") == "1") yield break;
            GameData.SceneChange.ChangeSceneSafe("Azynthi", new Vector3(0f, 4f, 0f), true, 0f);
            float deadline = Time.time + 35f;
            while ((GameData.Zoning || SceneManager.GetActiveScene().name != "Azynthi") && Time.time < deadline) yield return null;
            yield return new WaitForSeconds(3f);
            RequirePaladinTest(!GameData.Zoning && SceneManager.GetActiveScene().name == "Azynthi", "Loaded the native endgame benchmark zone");
            foreach (var step in CompareLiveDruidMana(GameData.PlayerStats)) yield return step;
        }

        private IEnumerable<object> VerifyEarlyManaBudget(Stats player)
        {
            const int pool = 250;
            var profile = HeroicProgression.Connect(out _);
            RequirePaladinTest(profile != null && profile.EnsureProfile(player), "Loaded the isolated progression profile");
            int tier = profile.Difficulty;
            if (tier != 0) RequirePaladinTest(profile.ChangeTier(player, 0), "Set Normal difficulty for the early-game sample");
            var owner = player.Myself;
            var ranks = (Dictionary<string, int>)AccessTools.Field(profile.Provider, "PurchasedAARanks").GetValue(null);
            var aaBefore = ranks.ToArray();
            var atlasField = AccessTools.Field(typeof(WorldrootGameplay), "store");
            var mastery = currentMastery;
            var oldAtlas = atlasField.GetValue(worldroot);
            var oldLedger = GetLedger(player);
            var maxManaField = AccessTools.Field(typeof(Stats), "CurrentMaxMana");
            var oldPosition = owner.transform.position;
            var oldTarget = GameData.PlayerControl.CurrentTarget;
            var inventory = GameData.PlayerInv;
            var gear = inventory.EquipmentSlots.Select(slot => (Slot: slot, slot.MyItem, slot.Quantity)).ToArray();
            int oldLevel = player.Level, oldMana = player.CurrentMana;
            int oldHealth = player.CurrentHP;
            bool invulnerable = owner.Invulnerable;
            string scratch = PaladinFixtureOutput + ".early-mana";
            var noAAs = new Harmony("ascendant.fixture.early-mana-aa");
            try
            {
                ranks.Clear();
                var bonus = AccessTools.DeclaredMethod(profile.Provider, "GetAARankBonusValue",
                    new[] { typeof(string), typeof(Dictionary<string, int>) });
                noAAs.Patch(bonus, prefix: new HarmonyMethod(AccessTools.DeclaredMethod(typeof(FusionGameplay), nameof(DisableEarlyFixtureAAs))));
                atlasField.SetValue(worldroot, new AtlasStore(scratch + ".atlas"));
                ledger = new FusionLedger(scratch);
                currentMastery = new SpellMasteryBook(scratch + ".xp");
                player.Level = 6;
                foreach (var (slot, _, _) in gear)
                {
                    slot.MyItem = inventory.Empty;
                    slot.Quantity = 1;
                }
                inventory.UpdatePlayerInventory();
                maxManaField.SetValue(player, pool);
                owner.Invulnerable = true;
                yield return new WaitForSeconds(2f);
                var candidates = UnityEngine.Object.FindObjectsOfType<NPC>().Select(AsCharacter)
                    .Where(enemy => enemy != null && enemy.IsAliveForFixture(owner) && enemy.MyStats.Level is >= 6 and <= 8)
                    .OrderBy(enemy => Vector3.Distance(oldPosition, enemy.transform.position)).ToArray();
                var catalog = SpellConstellations.CatalogForClass(player.CharacterClass);
                var bolt = catalog.Single(spell => spell.SpellName == "Magic Bolt");
                var lightning = catalog.Single(spell => spell.SpellName == "Minor Lightning");
                var heal = catalog.Single(spell => spell.SpellName == "Minor Healing");
                PaladinLog($"EARLY STATS | naked level-6 baseline | minor lightning base damage {lightning.TargetDamage}, type {lightning.Type}");
                foreach (int rank in new[] { 0, 2, 10 })
                {
                    if (rank > 0)
                        foreach (var spell in new[] { bolt, lightning, heal })
                        {
                            string key = SpellKey(spell);
                            int copies = rank == 2 ? 6 : FusionLedger.MaxCopies - 6;
                            RequirePaladinTest(ledger.AddCopies(key, copies) && ledger.UpgradeAll(key) && SpellRank(spell) == rank,
                                $"Prepared {spell.SpellName} +{rank} without endgame progress");
                        }
                    var target = candidates.FirstOrDefault(enemy => enemy.Alive && PositionForManaTest(owner, enemy));
                    RequirePaladinTest(target != null, "Found a native level 6–8 enemy for the early-game sample");
                    maxManaField.SetValue(player, pool);
                    player.CurrentMana = pool;
                    int hp = target.MyStats.CurrentHP;
                    int boltCost = WorldrootGameplay.EffectiveCastingMana(bolt, player);
                    int lightningCost = WorldrootGameplay.EffectiveCastingMana(lightning, player);
                    int healCost = WorldrootGameplay.EffectiveCastingMana(heal, player);
                    int boltBefore = player.CurrentMana;
                    ResolveManaTestSpell(player, bolt, target);
                    int boltSpent = boltBefore - player.CurrentMana;
                    yield return new WaitForSeconds(1.5f);
                    int afterBolt = target.MyStats.CurrentHP;
                    if (!target.Alive) target = candidates.First(enemy => enemy.Alive && PositionForManaTest(owner, enemy));
                    int beforeLightning = target.MyStats.CurrentHP;
                    GameData.PlayerControl.CurrentTarget = target;
                    player.CurrentMana = pool;
                    var areaVessel = CreateManaTestVessel(player, lightning, target);
                    try
                    {
                        // Minor Lightning uses a native trigger to collect targets during the cast.
                        // Resolve only after the collector has had time to register nearby enemies.
                        yield return new WaitForFixedUpdate();
                        yield return new WaitForFixedUpdate();
                        AccessTools.DeclaredMethod(typeof(SpellVessel), "ResolveSpell").Invoke(areaVessel, null);
                    }
                    finally { UnityEngine.Object.Destroy(areaVessel.gameObject); }
                    int lightningSpent = pool - player.CurrentMana;
                    yield return new WaitForSeconds(1.5f);
                    int lightningDamage = beforeLightning - target.MyStats.CurrentHP;
                    int beforeHeal = player.CurrentHP = Math.Max(1, player.CurrentMaxHP / 2);
                    player.CurrentMana = pool;
                    ResolveManaTestSpell(player, heal, owner);
                    int healSpent = pool - player.CurrentMana;
                    int rotationCost = 2 * boltCost + lightningCost + healCost;
                    PaladinLog($"EARLY MANA | level 6 | rank {rank} | pool {pool} | bolt {boltSpent}/{boltCost} mana, {hp - afterBolt} damage | lightning {lightningSpent}/{lightningCost} mana, {lightningDamage} damage | heal {healSpent}/{healCost} mana, {player.CurrentHP - beforeHeal} HP | 2 bolts + lightning + heal = {rotationCost} | {pool / rotationCost} full rotations without regen");
                    RequirePaladinTest(boltSpent <= boltCost && boltSpent > 0 && lightningSpent <= lightningCost && lightningSpent > 0
                        && healSpent <= healCost && healSpent > 0 && player.CurrentHP > beforeHeal
                        && (rank == 10 ? rotationCost > pool : rotationCost < pool),
                        "All three spell resolutions charge mana, and the budget distinguishes early ranks from +10");
                }
            }
            finally
            {
                noAAs.UnpatchSelf();
                owner.Invulnerable = invulnerable;
                owner.transform.position = oldPosition;
                GameData.PlayerControl.CurrentTarget = oldTarget;
                player.Level = oldLevel;
                ranks.Clear();
                foreach (var pair in aaBefore) ranks[pair.Key] = pair.Value;
                atlasField.SetValue(worldroot, oldAtlas);
                ledger = oldLedger;
                currentMastery = mastery;
                if (tier != profile.Difficulty) profile.ChangeTier(player, tier);
                foreach (var (slot, item, count) in gear)
                {
                    slot.MyItem = item;
                    slot.Quantity = count;
                }
                inventory.UpdatePlayerInventory();
                player.CurrentHP = Math.Min(oldHealth, player.CurrentMaxHP);
                player.CurrentMana = Math.Min(oldMana, player.GetCurrentMaxMana());
                foreach (string suffix in new[] { "", ".lock", ".pending", ".atlas", ".xp", ".xp.lock", ".xp.pending" }) File.Delete(scratch + suffix);
            }
        }

        private static bool PositionForManaTest(Character owner, Character enemy)
        {
            for (int angle = 0; angle < 360; angle += 45)
            {
                var offset = Quaternion.Euler(0, angle, 0) * Vector3.forward * 3f;
                if (!NavMesh.SamplePosition(enemy.transform.position + offset, out var stand, 3f, NavMesh.AllAreas)) continue;
                owner.transform.position = stand.position + Vector3.up * .15f;
                Physics.SyncTransforms();
                if (Near(owner, enemy, 7f) && Visible(enemy)) return true;
            }
            return false;
        }

        private static void ResolveManaTestSpell(Stats caster, Spell spell, Character target)
        {
            var vessel = CreateManaTestVessel(caster, spell, target);
            try { AccessTools.DeclaredMethod(typeof(SpellVessel), "ResolveSpell").Invoke(vessel, null); }
            finally { UnityEngine.Object.Destroy(vessel.gameObject); }
        }

        private static SpellVessel CreateManaTestVessel(Stats caster, Spell spell, Character target)
        {
            var vessel = UnityEngine.Object.Instantiate(GameData.EffectDB.ParticleFXVessel).GetComponent<SpellVessel>();
            vessel.CreateSpellChargeEffect(spell, target.transform, target.MyStats, caster.Myself.MySpells, 60f, true, false, 1f);
            return vessel;
        }
    }
}
#endif
