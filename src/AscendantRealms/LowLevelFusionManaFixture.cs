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
        private static int lowLevelManaDebit;
        private static int lowLevelManaInput;

        private static void ObserveLowLevelManaDebit(Stats __instance, int __0)
        {
            if (__instance == GameData.PlayerStats) lowLevelManaDebit += __0;
        }

        private static void ObserveLowLevelManaInput(Stats __instance, int __0)
        {
            if (__instance == GameData.PlayerStats) lowLevelManaInput += __0;
        }

        private IEnumerable<object> VerifyLowLevelFusionMana(Stats player)
        {
            var spells = SpellConstellations.CatalogForClass(player.CharacterClass)
                .Where(spell => !spell.WornEffect && !string.IsNullOrEmpty(spell.Id) && spell.Id.All(char.IsDigit)).ToArray();
            int priced = 0, repriced = 0;
            foreach (var spell in spells)
            {
                if (spell.ManaCost <= 0)
                {
                    if (WorldrootGameplay.CastingManaAtRank(spell, player, 10) != 0)
                        throw new InvalidOperationException(spell.SpellName + " no longer casts for free.");
                    continue;
                }
                int baseCost = Mathf.CeilToInt(spell.ManaCost * Mathf.Lerp(1.10f, 1.35f,
                    Mathf.InverseLerp(1f, 35f, spell.RequiredLevel)));
                int baseline = WorldrootGameplay.CastingManaAtRank(spell, player, 0);
                int last = baseline;
                for (int rank = 1; rank <= FusionLedger.MaxRank; rank++)
                {
                    int cost = WorldrootGameplay.CastingManaAtRank(spell, player, rank);
                    if (cost < last) throw new InvalidOperationException($"{spell.SpellName} became cheaper at +{rank}.");
                    last = cost;
                }
                int premium = WorldrootGameplay.LowLevelFusionManaPremium(spell, baseCost, 10);
                priced++;
                if (premium > 0) repriced++;
                if (premium > 0 || spell.SpellName == "Major Lightning")
                    PaladinLog($"MANA CURVE | {spell.SpellName} (level {spell.RequiredLevel}) | Base {baseline} | +5 {WorldrootGameplay.CastingManaAtRank(spell, player, 5)} | +10 {last - premium} -> {last}");
            }
            RequirePaladinTest(priced >= 50 && repriced >= 8,
                $"Checked Base through +10 for {priced} native Druid spells; {repriced} low-level damage or healing spells have a higher +10 cost");

            var owner = player.Myself;
            var control = GameData.PlayerControl;
            var known = owner.MySpells.KnownSpells;
            var added = new List<Spell>();
            var previous = GetLedger(player);
            var prevMastery = currentMastery;
            string scratch = PaladinFixtureOutput + ".low-level-fusion-mana";
            Vector3 home = owner.transform.position;
            int mana = player.CurrentMana, hp = player.CurrentHP;
            var previousTarget = control.CurrentTarget;
            bool invulnerable = owner.Invulnerable;
            var harmony = new Harmony("ascendant.fixture.low-level-mana-debit");
            try
            {
                var reduceMana = AccessTools.DeclaredMethod(typeof(Stats), "ReduceMana", new[] { typeof(int) });
                harmony.Patch(reduceMana,
                    prefix: new HarmonyMethod(AccessTools.DeclaredMethod(typeof(FusionGameplay), nameof(ObserveLowLevelManaInput))) { priority = Priority.First });
                harmony.Patch(reduceMana,
                    prefix: new HarmonyMethod(AccessTools.DeclaredMethod(typeof(FusionGameplay), nameof(ObserveLowLevelManaDebit))) { priority = Priority.Last });
                var heroic = HeroicProgression.Connect(out _);
                var bonus = AccessTools.Method(heroic.Provider, "GetAARankBonusValue", new[] { typeof(string), typeof(Character) });
                int preservation = (int)bonus.Invoke(null, new object[] { "Arcane Preservation", owner });
                float afterPreservation = Mathf.Clamp01(1f - preservation / 100f);
                PaladinLog($"AA | Arcane Preservation reduces the actual charge by {preservation}%");
                owner.Invulnerable = true;
                ledger = new FusionLedger(scratch);
                currentMastery = new SpellMasteryBook(scratch + ".xp");
                yield return new WaitForSeconds(2f);
                var candidates = UnityEngine.Object.FindObjectsOfType<NPC>().Select(AsCharacter)
                    .Where(enemy => enemy != null && enemy.IsAliveForFixture(owner) && enemy.MyStats.Level >= 6)
                    .OrderBy(enemy => Vector3.Distance(home, enemy.transform.position)).ToArray();
                PaladinLog($"LIVE TARGET SEARCH | {GameData.SceneName} | {candidates.Length} eligible enemies");
                foreach (string name in new[] { "Weak Poison", "Magic Bolt", "Minor Lightning", "Minor Healing", "Major Lightning" })
                {
                    var spell = spells.Single(entry => entry.SpellName == name);
                    if (!known.Contains(spell)) { known.Add(spell); added.Add(spell); }
                    var key = SpellKey(spell);
                    RequirePaladinTest(ledger.AddCopies(key, FusionLedger.MaxCopies) && ledger.UpgradeAll(key),
                        $"Prepared +10 {spell.SpellName} in temporary test fusion data");
                    Character target = owner;
                    if (name != "Minor Healing")
                    {
                        target = null;
                        foreach (var candidate in candidates.Where(enemy => enemy.Alive))
                        {
                            for (int angle = 0; angle < 360; angle += 45)
                            {
                                var offset = Quaternion.Euler(0, angle, 0) * Vector3.forward * 2.5f;
                                if (!NavMesh.SamplePosition(candidate.transform.position + offset, out var stand, 3f, NavMesh.AllAreas))
                                    continue;
                                owner.transform.position = stand.position + Vector3.up * .15f;
                                Physics.SyncTransforms();
                                if (!Near(owner, candidate, 7f) || !Visible(candidate)) continue;
                                target = candidate;
                                break;
                            }
                            if (target != null) break;
                        }
                        RequirePaladinTest(target != null, $"Found a live enemy in range for {name}");
                    }
                    else player.CurrentHP = Math.Max(1, player.CurrentMaxHP / 2);

                    control.CurrentTarget = target;
                    int expected = WorldrootGameplay.EffectiveCastingMana(spell, player);
                    player.CurrentMana = player.GetCurrentMaxMana();
                    int before = player.CurrentMana;
                    lowLevelManaDebit = 0;
                    lowLevelManaInput = 0;
                    var vessel = UnityEngine.Object.Instantiate(GameData.EffectDB.ParticleFXVessel).GetComponent<SpellVessel>();
                    try
                    {
                        vessel.CreateSpellChargeEffect(spell, target.transform, target.MyStats, owner.MySpells, 60f, true, false, 1f);
                        AccessTools.DeclaredMethod(typeof(SpellVessel), "ResolveSpell").Invoke(vessel, null);
                    }
                    finally { UnityEngine.Object.Destroy(vessel.gameObject); }
                    int net = before - player.CurrentMana;
                    RequirePaladinTest(lowLevelManaInput == expected && lowLevelManaDebit == Mathf.RoundToInt(expected * afterPreservation),
                        $"{name} +10 native resolution | displayed {expected} | input {lowLevelManaInput} | charged {lowLevelManaDebit} | net after any mana return {net}");
                    yield return new WaitForSeconds(.75f);
                }
            }
            finally
            {
                harmony.UnpatchSelf();
                foreach (var spell in added) known.Remove(spell);
                ledger = previous;
                currentMastery = prevMastery;
                control.CurrentTarget = previousTarget;
                owner.Invulnerable = invulnerable;
                owner.transform.position = home;
                player.CurrentMana = Math.Min(player.GetCurrentMaxMana(), mana);
                player.CurrentHP = Math.Min(player.CurrentMaxHP, hp);
                foreach (string suffix in new[] { "", ".lock", ".pending", ".xp", ".xp.lock", ".xp.pending" }) File.Delete(scratch + suffix);
            }
        }
    }
}
#endif
