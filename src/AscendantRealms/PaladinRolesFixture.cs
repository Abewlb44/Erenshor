#if PALADIN_FIXTURE
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;
using UnityEngine.AI;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private IEnumerable<object> VerifyPaladinRoleCasts(Stats player, Character foe, Hotkeys hotbar,
            MethodInfo assign, MethodInfo execute, string scratch, Action<bool> equip, Action<bool, string> check, Action<string> measure)
        {
            var caster = player.Myself;
            var control = GameData.PlayerControl;
            ledger = new FusionLedger(scratch + ".roles");
            var roles = PaladinAvailableArts.Where(HasPaladinRole).ToArray();
            var start = caster.transform.position;
            foreach (var art in roles)
            {
                equip(art == PaladinArt.BladeOfConviction);
                string key = PaladinKey(art);
                string name = PaladinArtName(art);
                var spell = PaladinSpell(art);
                int baseline = PaladinRoleDamage(player, art, 0);
                int previous = 0;
                for (int rank = 0; rank <= 10; rank++)
                {
                    int amount = PaladinRoleDamage(player, art, rank);
                    if (amount <= previous || !PaladinDescription(art, rank, player).Contains("mana"))
                        throw new InvalidOperationException($"{name} +{rank} has invalid damage or description.");
                    previous = amount;
                }
                ChangePaladinAtlas(atlas => { atlas.Reset(); return true; });
                check(UnlockPaladinArt(art), $"Allocated the {name} endpoint");
                assign.Invoke(hotbar, new object[] { spell });
                foreach (int rank in new[] { 0, 10 })
                {
                    if (rank == 10)
                    {
                        ledger.AddCopies(key, FusionLedger.CopyLimit(key));
                        for (int step = 0; step < 10; step++)
                            if (!ledger.Upgrade(key)) throw new InvalidOperationException($"Could not fuse {name}.");
                    }
                    string variant = $"{name} +{rank}";
                    int hp = foe.MyStats.CurrentMaxHP;
                    int hits = 0;
                    for (int attempt = 0; attempt < 8 && hits == 0; attempt++)
                    {
                        caster.transform.position = start;
                        Physics.SyncTransforms();
                        if (!Near(caster, foe, 3.8f) || !Visible(foe))
                            for (int angle = 0; angle < 360; angle += 45)
                            {
                                var nearby = foe.transform.position + Quaternion.Euler(0, angle, 0) * Vector3.forward * 3f;
                                if (!NavMesh.SamplePosition(nearby, out var surface, 1.5f, NavMesh.AllAreas)) continue;
                                caster.transform.position = surface.position + .15f * Vector3.up;
                                Physics.SyncTransforms();
                                if (Near(caster, foe, 3.8f) && Visible(foe)) break;
                            }
                        player.CurrentHP = player.CurrentMaxHP / 3;
                        player.CurrentMana = Math.Max(player.GetCurrentMaxMana(), 5000);
                        player.Stunned = false;
                        foe.MyStats.CurrentHP = hp;
                        nextAbility = 0f;
                        abilityCooldown.Remove(key);
                        masteryCreditWindows.Clear();
                        recentSpellDamage.Remove(key);
                        paladinMarks.Clear();
                        if (art is PaladinArt.BalancedOrbit or PaladinArt.SilverSanctuary)
                            ApplyPaladinMark(foe, true, 12f, "Fixture");
                        if (art == PaladinArt.SolarReserve) ApplyPaladinSunder(foe, 12f, "Fixture");
                        control.CurrentTarget = art == PaladinArt.EnduringWard ? caster : foe;
                        execute.Invoke(hotbar, null);
                        float castDeadline = Time.realtimeSinceStartup + 3f;
                        while (paladinCast.HasValue && Time.realtimeSinceStartup < castDeadline) yield return null;
                        check(HotbarSpell(hotbar)?.Id == spell.Id && abilityCooldown.ContainsKey(key), $"{variant} cast from the native hotbar");
                        float delay = art switch
                        {
                            PaladinArt.CircleOfStone => rank >= 8 ? 4.4f : 2.4f,
                            PaladinArt.RestoringVow or PaladinArt.SolarReserve => 2.4f,
                            PaladinArt.EnduringWard or PaladinArt.SilverSanctuary or PaladinArt.PatientOrbit => 2.1f,
                            PaladinArt.BladeOfConviction => 1f,
                            _ => .12f
                        };
                        yield return new WaitForSecondsRealtime(delay);
                        hits = recentSpellDamage.TryGetValue(key, out var landed) ? PaladinTicks(art) ? landed.Tick : landed.Amount : 0;
                    }
                    check(hits > 0, $"{variant} landed {(PaladinTicks(art) ? "periodic" : "direct")} damage on a real level-{foe.MyStats.Level} mob");
                    if (art == PaladinArt.VowOfSteel)
                        check(HasSunder(foe) && rankArmor.ContainsKey(player), $"{variant} grants AC and leaves Sunder");
                    if (art == PaladinArt.BalancedOrbit)
                        check(paladinMarks.TryGetValue(foe, out var mark) && !mark.Lunar, $"{variant} flipped the lunar mark");
                    if (art == PaladinArt.SolarReserve)
                        check(!HasSunder(foe), $"{variant} spent Sunder on the delayed eruption");
                    if (art == PaladinArt.DawnsBlessing)
                        check(recentSpellHealing.ContainsKey(key), $"{variant} also returned health to an injured ally");
                    measure($"ROLE {variant} · {hits:N0} last attributed damage · {PaladinRoleDamage(player, art, rank):N0} preview budget · {PaladinMana(art, rank, player):N0} mana. Base preview {baseline:N0}.");
                }
            }
            check(roles.Length == 16 && InPaladinMarch(Vector3.zero, Vector3.forward * 10f, new Vector3(1.5f, 0, 5), 2f)
                && !InPaladinMarch(Vector3.zero, Vector3.forward * 10f, new Vector3(2.5f, 0, 5), 2f)
                && !InPaladinMarch(Vector3.zero, Vector3.forward * 10f, new Vector3(0, 0, 11), 2f),
                "The 16 redesigned attacks ran through the hotbar, and March checks the sides and end of its lane.");

            equip(false);
            foreach (var art in new[] { PaladinArt.ShelterOfSoluna, PaladinArt.SharedSanctuary, PaladinArt.UnbrokenPromise, PaladinArt.EverlastingLight })
            {
                string key = PaladinKey(art);
                var spell = PaladinSpell(art);
                ChangePaladinAtlas(atlas => { atlas.Reset(); return true; });
                check(UnlockPaladinArt(art), $"Allocated the {PaladinArtName(art)} support endpoint");
                if (art == PaladinArt.UnbrokenPromise)
                    check(UnlockPaladinArt(PaladinArt.SealOfDawn), "Allocated the seal alongside its related ward");
                assign.Invoke(hotbar, new object[] { spell });
                foreach (int rank in new[] { 0, 10 })
                {
                    if (rank == 10)
                    {
                        ledger.AddCopies(key, FusionLedger.CopyLimit(key));
                        for (int step = 0; step < 10; step++)
                            if (!ledger.Upgrade(key)) throw new InvalidOperationException($"Could not fuse {spell.SpellName}.");
                    }
                    string variant = $"{PaladinArtName(art)} +{rank}";
                    barriers.Remove(caster);
                    rankResists.Remove(player);
                    recentSpellHealing.Remove(key);
                    player.CurrentHP = player.CurrentMaxHP / 4;
                    player.CurrentMana = Math.Max(player.GetCurrentMaxMana(), 5000);
                    player.Stunned = false;
                    nextAbility = 0f;
                    abilityCooldown.Remove(key);
                    control.CurrentTarget = caster;
                    if (art == PaladinArt.UnbrokenPromise)
                    {
                        ApplyPaladinSeal(caster, PaladinArt.SealOfDawn, 0);
                        paladinSeal.Charges = 0;
                    }
                    execute.Invoke(hotbar, null);
                    float deadline = Time.realtimeSinceStartup + 3f;
                    while (paladinCast.HasValue && Time.realtimeSinceStartup < deadline) yield return null;
                    check(abilityCooldown.ContainsKey(key), $"{variant} cast from the native hotbar");
                    switch (art)
                    {
                        case PaladinArt.ShelterOfSoluna:
                            check(rankResists.ContainsKey(player) && (rank == 0 ? !barriers.ContainsKey(caster) : barriers.ContainsKey(caster)),
                                $"{variant} applied its spell resistance package");
                            break;
                        case PaladinArt.SharedSanctuary:
                            check(barriers.TryGetValue(caster, out var ward) && ward.Amount > 0,
                                $"{variant} protected the injured Paladin");
                            break;
                        case PaladinArt.UnbrokenPromise:
                            check(barriers.ContainsKey(caster) && paladinSeal.Charges == (rank >= 6 ? 2 : 1),
                                $"{variant} warded the target and replenished the active seal");
                            break;
                        case PaladinArt.EverlastingLight:
                            yield return new WaitForSecondsRealtime(1.1f);
                            check(recentSpellHealing.TryGetValue(key, out var amount) && amount.Tick > 0,
                                $"{variant} restored HP on a scheduled pulse");
                            break;
                    }
                }
            }
        }
    }
}
#endif
