#if PALADIN_FIXTURE
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using School = GameData.DamageType;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private static int extraPaladinTestIntelligence;
        private Action<PaladinArt, School, int> observePaladinIntelligenceHit;

        private static void AddIntelligenceForFixture(Stats __instance, ref int __result)
        {
            if (__instance == GameData.PlayerStats) __result += extraPaladinTestIntelligence;
        }

        private IEnumerable<object> VerifyPaladinIntelligence(Stats player, Character enemy, Action<bool> equip,
            Func<PaladinArt, Character, IEnumerable<object>> cast, Action<bool, string> check, Action<string> log)
        {
            var hooks = new Harmony("ascendant.fixture.paladin-intelligence");
            var getter = AccessTools.DeclaredMethod(typeof(Stats), nameof(Stats.GetCurrentInt));
            hooks.Patch(getter, postfix: new HarmonyMethod(AccessTools.DeclaredMethod(typeof(FusionGameplay), nameof(AddIntelligenceForFixture)))
                { priority = Priority.Last });
            var regressionLedger = ledger;
            ledger = new FusionLedger(Path.Combine(Path.GetDirectoryName(PaladinReadyOutput), Path.GetRandomFileName() + ".fusion"));
            var regressionMastery = currentMastery;
            try
            {
                equip(true);
                check(player.IntScaleMod > 0, $"The native Paladin Intelligence coefficient is {player.IntScaleMod}%.");
                int measure(Func<int> formula, int statBonus)
                {
                    extraPaladinTestIntelligence = statBonus;
                    return formula();
                }

                int damage(PaladinArt art, int rank)
                {
                    if (art == PaladinArt.VowOfSteel) return VowCounterDamage(player, rank);
                    if (IsHolyRework(art)) return HolyArtDamage(player, art, rank);
                    if (HasPaladinRole(art)) return PaladinRoleDamage(player, art, rank);
                    if (IsPaladinCapstone(art)) return CapstoneDamage(player, art, rank);
                    if (art == PaladinArt.Syzygy) return PaladinDamage(player, art, rank, false);
                    return ExpansionDamage(player, art, rank, periodic: PaladinTicks(art));
                }

                foreach (var art in PaladinAvailableArts.Where(art => IsPaladinAttack(art) || art == PaladinArt.VowOfSteel))
                    foreach (int rank in new[] { 0, 10 })
                    {
                        int before = measure(() => damage(art, rank), 0);
                        int after = measure(() => damage(art, rank), 100);
                        var school = PaladinElement(art);
                        check(before > 0 && (school == School.Physical ? before == after : after > before),
                            $"{PaladinArtName(art)} +{rank} · {school} · {before} → {after} with +100 INT.");
                    }

                var native = SpellConstellations.CatalogForClass(player.CharacterClass).Where(spell => IsDamageSpell(spell)
                    && (spell.TargetDamage > 0 && spell.MyDamageType != School.Physical
                        || AttachedEffect(spell) is Spell effect && effect.TargetDamage > 0 && effect.MyDamageType != School.Physical)).ToArray();
                foreach (var spell in native)
                {
                    int before = measure(() => NativeDamageBeforeAtlas(spell, player), 0);
                    int after = measure(() => NativeDamageBeforeAtlas(spell, player), 100);
                    log($"NATIVE {spell.SpellName} · {spell.Type} · {spell.MyDamageType} · {before} → {after} with +100 INT.");
                    check(after > before, $"{spell.SpellName} retains the native Intelligence formula and damage limits.");
                }
                check(native.Length > 0, $"Compared all {native.Length} native offensive Paladin spells at both INT settings.");

                foreach (int rank in new[] { 0, 10 })
                {
                    if (rank == 10)
                    {
                        PrepareManaTrialFusion(PaladinKey(PaladinArt.Verdict), PaladinArtName(PaladinArt.Verdict));
                        PrepareManaTrialFusion(PaladinKey(PaladinArt.KeepTheCandle), PaladinArtName(PaladinArt.KeepTheCandle));
                    }
                    var observed = new List<(PaladinArt Art, School School, int Amount)>();
                    observePaladinIntelligenceHit = (art, school, amount) => observed.Add((art, school, amount));
                    var hits = new Dictionary<(int Bonus, School School), int>();
                    foreach (int bonus in new[] { 0, 100 })
                    {
                        extraPaladinTestIntelligence = bonus;
                        currentMastery = new SpellMasteryBook(Path.Combine(Path.GetDirectoryName(PaladinReadyOutput), Path.GetRandomFileName() + ".spellxp"));
                        for (int attempt = 0; attempt < 8; attempt++)
                        {
                            observed.Clear();
                            ResetPaladinSeals();
                            conviction = default;
                            ArmorCrack(enemy, 0, 0f);
                            ConsumePaladinSunder(enemy);
                            enemy.MyStats.CurrentHP = enemy.MyStats.CurrentMaxHP = 1000000;
                            foreach (var step in cast(PaladinArt.Verdict, enemy)) yield return step;
                            if (observed.Any(hit => hit.Art == PaladinArt.Verdict && hit.School == School.Magic)) break;
                        }
                        foreach (var hit in observed.Where(hit => hit.Art == PaladinArt.Verdict)) hits[(bonus, hit.School)] = hit.Amount;
                        observed.Clear();
                        int expectedTick = HolyArtDamage(player, PaladinArt.KeepTheCandle, rank);
                        foreach (var step in cast(PaladinArt.KeepTheCandle, enemy)) yield return step;
                        yield return new WaitForSecondsRealtime(SunspirePulses(rank) + .25f);
                        int tick = observed.First(hit => hit.Art == PaladinArt.KeepTheCandle).Amount;
                        check(tick == expectedTick,
                            $"Sunspire +{rank} used its displayed damage before resists ({tick}, expected {expectedTick}) with +{bonus} INT.");
                    }
                    check(hits[(0, School.Physical)] == hits[(100, School.Physical)] && hits[(100, School.Magic)] > hits[(0, School.Magic)],
                        $"Reckoning +{rank} on {enemy.MyStats.MyName} · physical {hits[(0, School.Physical)]} → {hits[(100, School.Physical)]} · Holy {hits[(0, School.Magic)]} → {hits[(100, School.Magic)]} before resists.");
                }
                int healing = DawnsealHealing(player, player.Myself, 10);
                check(healing > 0 && healing == measure(() => DawnsealHealing(player, player.Myself, 10), 0),
                    "Increasing INT did not add offensive damage scaling to a healing calculation.");
            }
            finally
            {
                extraPaladinTestIntelligence = 0;
                observePaladinIntelligenceHit = null;
                ledger = regressionLedger;
                currentMastery = regressionMastery;
                hooks.UnpatchSelf();
            }
        }
    }
}
#endif
