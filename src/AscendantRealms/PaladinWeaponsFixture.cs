#if PALADIN_FIXTURE
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private IEnumerable<object> VerifyPaladinWeaponCombos(Character caster, Character foe, int rank, Action<bool> equip,
            Func<PaladinArt, Character, IEnumerable<object>> cast, Action<bool, string> check)
        {
            var player = caster.MyStats;
            var start = caster.transform.position;
            var position = foe.transform.position;
            foe.MyStats.CurrentHP = foe.MyStats.CurrentMaxHP = 1000000;
            try
            {
                equip(false);
                check(!HasPaladinWeaponFor(PaladinArt.Daybreak) && HasPaladinWeaponFor(PaladinArt.SlashAndBash),
                    "Sword and shield can Slash and Bash and cannot cast a two-handed cleave.");
                int strikes = 0;
                observeExpansionHit = (art, enemy) => { if (art == PaladinArt.SlashAndBash && enemy == foe) strikes++; };
                for (int attempt = 0; attempt < 8 && strikes != 2; attempt++)
                {
                    strikes = 0;
                    conviction = default;
                    ApplyPaladinMark(foe, true, 10f, "Fixture");
                    foreach (var step in cast(PaladinArt.SlashAndBash, foe)) yield return step;
                    yield return new WaitForSecondsRealtime(.32f);
                }
                check(strikes == 2 && ConvictionOrbs == (2, 0) && !paladinMarks[foe].Lunar,
                    $"Slash and Bash +{rank} landed two separate hits and flipped Moonlit into two Sun orbs.");
                foreach (var art in new[] { PaladinArt.CrescentRiposte, PaladinArt.Daybreak, PaladinArt.MoonfallCleave })
                {
                    equip(IsCelestialCleave(art));
                    bool lunar = IsLunarWeapon(art);
                    for (int attempt = 0; attempt < 8; attempt++)
                    {
                        conviction = default;
                        ApplyPaladinMark(foe, !lunar, 10f, "Fixture");
                        foreach (var step in cast(art, foe)) yield return step;
                        if (ConvictionStacks == 2) break;
                    }
                    check(ConvictionOrbs == (lunar ? 0 : 2, lunar ? 2 : 0) && paladinMarks[foe].Lunar == lunar,
                        $"{PaladinArtName(art)} +{rank} landed and converted the opposite mark into two matching orbs.");
                }
                equip(false);
                foreach (var step in cast(PaladinArt.GuardiansResolve, caster)) yield return step;
                int left = ResolveHolyGuard(caster, foe, 400, physical: false);
                check(left == (rank == 0 ? 288 : 232) && holyGuard.Charges == (rank == 0 ? 0 : 1),
                    $"Self-cast Intercession +{rank} mitigated a direct hit from 400 to {left}.");

                foreach (var step in cast(PaladinArt.SealOfDawn, caster)) yield return step;
                foreach (var step in cast(PaladinArt.SealOfTheWellspring, caster)) yield return step;
                player.CurrentMana = 0;
                TriggerPaladinSeal(caster, foe, 400);
                int mana = player.CurrentMana;
                TriggerPaladinSeal(caster, foe, 400);
                check(paladinSeal.Art == PaladinArt.SealOfTheWellspring && mana > 0 && player.CurrentMana == mana * 2,
                    $"Wellspring +{rank} replaced Dawn and restored {mana} mana on each of two consecutive confirmed hits.");
                ReleaseJudgedSeal(caster, foe);
                int restored = player.CurrentMana;
                check(!PaladinSealActive(caster) && restored > mana * 2 && paladinJudgment.Hits == (rank == 0 ? 2 : 3),
                    $"Judgment consumed Wellspring +{rank}, restored {restored - mana * 2} mana and marked the live target.");
                TriggerPaladinJudgment(caster, foe, 400, melee: true);
                check(player.CurrentMana > restored && paladinJudgment.Hits == (rank == 0 ? 1 : 2),
                    "A landed melee hit consumed one Wellspring Judgment charge and restored mana.");
                ClearPaladinJudgment();

                bool found = false;
                for (int angle = 0; angle < 360; angle += 20)
                {
                    var probe = position + Quaternion.Euler(0, angle, 0) * Vector3.forward * 7f;
                    if (!NavMesh.SamplePosition(probe, out var surface, 1.25f, NavMesh.AllAreas)) continue;
                    caster.transform.position = surface.position + Vector3.up * .15f;
                    Physics.SyncTransforms();
                    if ((caster.transform.position - position).sqrMagnitude >= 25f && Visible(foe)
                        && TryPaladinMarchLanding(caster, foe, out _)) { found = true; break; }
                }
                check(found, "Found a clear walkable lane to the live March target.");
                var origin = caster.transform.position;
                float hitDistance = 0f;
                observeExpansionHit = (art, enemy) =>
                {
                    if (art == PaladinArt.MarchOfTheResolute && enemy == foe)
                        hitDistance = Vector3.Distance(origin, caster.transform.position);
                };
                for (int attempt = 0; attempt < 6 && hitDistance == 0f; attempt++)
                {
                    caster.transform.position = origin;
                    Physics.SyncTransforms();
                    foreach (var step in cast(PaladinArt.MarchOfTheResolute, foe)) yield return step;
                    float deadline = Time.realtimeSinceStartup + 3f;
                    while (paladinMarch && Time.realtimeSinceStartup < deadline) yield return null;
                    if (!Visible(foe)) break;
                }
                check(Vector3.Distance(origin, caster.transform.position) >= 2.5f && hitDistance >= 2.5f && Near(caster, foe, 4f),
                    $"March +{rank} moved the Paladin {Vector3.Distance(origin, caster.transform.position):0.0}m and landed after {hitDistance:0.0}m. {PaladinChargeMotion.LastAttempt}; LoS {Visible(foe)}, engaged {CanOpenAgainst(foe, caster)}, distance {Vector3.Distance(caster.transform.position, foe.transform.position):0.0}.");
            }
            finally
            {
                observeExpansionHit = null;
                caster.transform.position = start;
                Physics.SyncTransforms();
            }
        }
    }
}
#endif
