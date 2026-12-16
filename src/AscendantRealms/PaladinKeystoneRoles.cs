using System;
using System.Linq;
using UnityEngine;
using School = GameData.DamageType;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private static bool HasPaladinRole(PaladinArt art) => PaladinRolePower(art) > 0;

        private static int PaladinRolePower(PaladinArt art) => art switch
        {
            PaladinArt.EnduringWard => 2340,
            PaladinArt.GraceUnderPressure => 2250,
            PaladinArt.DawnsBlessing => 2650,
            PaladinArt.AstralOrder => 3050,
            PaladinArt.BladeOfConviction => 3650,
            PaladinArt.MarchOfTheResolute => 2800,
            PaladinArt.PatientOrbit => 3240,
            PaladinArt.VowOfSteel => 3100,
            PaladinArt.SilverSanctuary => 2460,
            PaladinArt.RestoringVow => 1320,
            PaladinArt.SolarReserve => 3320,
            PaladinArt.CircleOfStone => 790,
            PaladinArt.PiercingLight => 3200,
            PaladinArt.LightForTheWounded => 2875,
            PaladinArt.MindOfTheFirmament => 3850,
            PaladinArt.BalancedOrbit => 2950,
            _ => 0
        };

        private static bool PaladinRoleTarget(Stats player, PaladinArt art, Character choice, out Character target)
        {
            var caster = player.Myself;
            target = caster;
            if (art == PaladinArt.GraceUnderPressure) return true;
            if (art == PaladinArt.EnduringWard && !Friendly(choice, caster)) return true;
            target = choice;
            return (art == PaladinArt.EnduringWard ? target != null && target.Alive : CanOpenAgainst(target, caster))
                && Near(caster, target, PaladinRange(art, player)) && Visible(target);
        }

        private static School PaladinRoleSchool(PaladinArt art) => art switch
        {
            PaladinArt.CircleOfStone or PaladinArt.MarchOfTheResolute or PaladinArt.VowOfSteel or PaladinArt.BladeOfConviction => School.Physical,
            PaladinArt.SolarReserve => School.Elemental,
            PaladinArt.SilverSanctuary => School.Void,
            _ => School.Magic
        };

        private static int PaladinRoleLimit(int tier) => tier < 2 ? 2 : tier < 4 ? 3 : 4;
        private static int PaladinRolePulseCount(PaladinArt art, int tier) => art == PaladinArt.CircleOfStone && tier >= 4 ? 5 : 3;
        private static float CircleRadius(int tier) => tier >= 1 ? 5f : 4.5f;
        private static float MarchWidth(int tier) => tier >= 1 ? 2f : 1.4f;
        private static int DawnDamageHealingPercent(int tier) => 16 + 2 * tier;
        private static int WoundedLightHealthThreshold(int tier) => tier >= 3 ? 55 : 45;
        private static int WoundedLightDamageBonus(int tier) => tier >= 5 ? 35 : 22;
        private static int OrbitMovementBonus(int tier) => tier >= 3 ? 28 : 18;

        private int PaladinRoleDamage(Stats player, PaladinArt art, int rank, float share = 1f)
        {
            bool periodic = PaladinTicks(art);
            bool physical = PaladinRoleSchool(art) == School.Physical;
            var (general, specific) = WorldrootGameplay.SpellDamageModifiers(player, PaladinSpell(art), periodic);
            float flat = MasteryBonus(MasteryPower(PaladinKey(art)), healing: false, periodic: periodic);
            if (physical) flat += PhysicalSpellFlat(player, periodic);
            float physicalBonus = physical ? WorldrootGameplay.PhysicalDamagePercent(player) : 0f;
            float baseDamage = PaladinRolePower(art) * Mathf.Clamp(player.Level, 1, 35) / 35f;
            baseDamage += flat;
            return Mathf.Max(1, Mathf.RoundToInt(RankedDamage(baseDamage, rank) * share * (1f + general / 100f)
                * (1f + specific / 100f) * (1f + physicalBonus / 100f) * (1f + RebirthBonuses.DamagePercent(player) / 100f)));
        }

        private void ReleasePaladinRole(Stats player, Character target, PaladinArt art, int rank, int mana)
        {
            var caster = player.Myself;
            string key = PaladinKey(art), name = PaladinArtName(art);
            int tier = PaladinTier(rank);
            int power = PaladinRoleDamage(player, art, rank);
            var resonance = BeginKeystoneResonance(player, key, name);
            PlayKeystoneAccent(art is PaladinArt.SolarReserve or PaladinArt.SilverSanctuary
                ? Technique.Comet : Technique.Quake, target.transform.position, charge: false);
            bool credited = false;
            bool tetherBroken = false;
            int Strike(Character foe, float share = 1f, bool pulse = false, bool newPulse = false)
            {
                if (!CanOpenAgainst(foe, caster) || !Visible(foe)) return 0;
                int landed = ExpansionHit(player, foe, art, Mathf.Max(1, Mathf.RoundToInt(power * share)),
                    resonance, pulse, award: newPulse || !credited);
                credited |= landed > 0;
                return landed;
            }
            void Later(float seconds, Action effect) => Schedule(player, seconds, () =>
            {
                if (caster.Alive && OwnPaladinArt(art) && !GameData.Zoning) effect();
            });
            Character[] Area(Vector3 center, int limit, float radius) =>
                EnemiesNear(caster, center, radius).Where(Visible).OrderBy(foe => (foe.transform.position - center).sqrMagnitude)
                    .Take(limit).ToArray();
            var center = target.transform.position;
            var color = PaladinRoleSchool(art) == School.Void ? PaladinSilver : PaladinGold;
            void Wave(Vector3 point, float radius) => KeystoneVisuals.Wave(point, radius, color, .10f, .65f);

            switch (art)
            {
                case PaladinArt.EnduringWard:
                    Ward(target, Pct(target.MyStats.CurrentMaxHP, tier >= 3 ? 11 : 7), 5f, defenseKey: key, spellName: name);
                    KeystoneVisuals.RecipientBloom(target.transform);
                    Later(tier >= 1 ? 1.2f : 1.8f, () =>
                    {
                        if (!target.Alive || !Near(caster, target, 34f)) return;
                        var point = target.transform.position;
                        float radius = tier >= 4 ? 6f : 5f;
                        Wave(point, radius);
                        var enemies = Area(point, tier >= 2 ? 3 : 2, radius);
                        for (int i = 0; i < enemies.Length; i++)
                        {
                            if (Strike(enemies[i], i == 0 ? 1f : .52f) > 0 && tier >= 5)
                                ApplyShortSlow(enemies[i], 22, 4f);
                        }
                    });
                    return;
                case PaladinArt.GraceUnderPressure:
                    float missing = 1f - (float)player.CurrentHP / Math.Max(1, player.CurrentMaxHP);
                    float surge = Mathf.Clamp01(missing / .65f) * (tier >= 3 ? .55f : .40f);
                    Wave(center, tier >= 1 ? 6f : 5f);
                    foreach (var foe in Area(center, PaladinRoleLimit(tier), tier >= 1 ? 6f : 5f))
                    {
                        if (Strike(foe, (1f + surge) * (credited ? .55f : 1f)) > 0 && tier >= 5 && missing >= .5f)
                            ArmorCrack(foe, 7, 5f);
                    }
                    return;
                case PaladinArt.MarchOfTheResolute:
                    var start = caster.transform.position;
                    var line = Vector3.ProjectOnPlane(center - start, Vector3.up);
                    KeystoneVisuals.Bolt(Elevated(caster), Elevated(target), color, .20f);
                    HitMarch(target, 1f);
                    foreach (var foe in EnemiesNear(caster, start + line * .5f, line.magnitude * .5f + MarchWidth(tier))
                        .Where(foe => foe != target && InPaladinMarch(start, line, foe.transform.position, MarchWidth(tier)))
                        .OrderBy(foe => (foe.transform.position - start).sqrMagnitude).Take(PaladinRoleLimit(tier) - 1))
                        HitMarch(foe, .55f);
                    void HitMarch(Character foe, float share)
                    {
                        int landed = Strike(foe, share);
                        if (landed <= 0 || !PaladinTargetSurvives(foe)) return;
                        foe.MyNPC?.ManageAggro(Pct(landed, tier >= 5 ? 75 : 40), caster);
                        if (tier >= 3) ApplyShortSlow(foe, 20, 4f);
                    }
                    return;
                case PaladinArt.SilverSanctuary:
                    float radius = tier >= 1 ? 5.5f : 4.5f;
                    KeystoneVisuals.PaladinGroundSeal(center, radius, color, 1.6f);
                    Later(1.6f, () =>
                    {
                        Wave(center, radius);
                        foreach (var foe in Area(center, PaladinRoleLimit(tier), radius))
                        {
                            bool marked = HasPaladinMark(foe);
                            if (Strike(foe, (credited ? .58f : 1f) * (marked ? tier >= 3 ? 1.25f : 1.15f : 1f)) > 0
                                && tier >= 5 && marked) ApplyShortSlow(foe, 24, 4f);
                        }
                    });
                    return;
                case PaladinArt.RestoringVow:
                case PaladinArt.CircleOfStone:
                    bool vow = art == PaladinArt.RestoringVow;
                    int pulses = PaladinRolePulseCount(art, tier);
                    float circle = CircleRadius(tier);
                    if (!vow) KeystoneVisuals.PaladinGroundSeal(center, circle, color, pulses);
                    for (int i = 0; i < pulses; i++)
                    {
                        bool last = i == pulses - 1;
                        Later(.1f + i * (vow && tier >= 1 ? .75f : 1f), () =>
                        {
                            if (vow)
                            {
                                if (!PaladinTargetSurvives(target) || !Near(caster, target, tier >= 2 ? 16f : 12f)
                                    || !Visible(target)) { tetherBroken = true; return; }
                                if (tetherBroken) return;
                                KeystoneVisuals.Bolt(Elevated(caster), Elevated(target), color, .09f);
                                int landed = Strike(target, last && tier >= 4 ? 1.20f : 1f, pulse: true, newPulse: true);
                                if (last && landed > 0)
                                {
                                    if (tier >= 5) MarkTierExposure(target, 5);
                                    HealFromRole(tier >= 3 ? 22 : 14, landed, caster, healingPercentCap: 8);
                                }
                            }
                            else
                            {
                                Wave(center, circle);
                                bool first = true;
                                foreach (var foe in Area(center, tier >= 2 ? 3 : 2, circle))
                                {
                                    bool rim = Vector3.ProjectOnPlane(foe.transform.position - center, Vector3.up).sqrMagnitude > circle * circle * .42f;
                                    if (Strike(foe, rim ? 1.25f : .85f, pulse: true, newPulse: first) <= 0) continue;
                                    first = false;
                                    if (rim && tier >= 3) ApplyShortSlow(foe, 18, 2f);
                                    if (last && tier >= 5) ArmorCrack(foe, 5, 5f);
                                }
                            }
                        });
                    }
                    return;
                case PaladinArt.SolarReserve:
                    KeystoneVisuals.RecipientBloom(target.transform);
                    Later(tier >= 1 ? 1.4f : 2f, () =>
                    {
                        if (!PaladinTargetSurvives(target) || !Near(caster, target, 34f)) return;
                        Wave(target.transform.position, 4f);
                        bool sundered = HasSunder(target);
                        int hit = Strike(target, sundered ? tier >= 3 ? 1.28f : 1.15f : 1f);
                        if (hit > 0 && sundered)
                        {
                            ConsumePaladinSunder(target);
                            if (tier >= 2) CapstoneSplash(player, target, art, Pct(hit, tier >= 4 ? 30 : 20), tier >= 5 ? 2 : 1);
                        }
                    });
                    return;
            }

            bool priorMark = HasPaladinMark(target);
            bool casting = art == PaladinArt.PiercingLight && target.GetComponent<CastSpell>()?.isCasting() == true;
            var injured = art is PaladinArt.LightForTheWounded or PaladinArt.DawnsBlessing
                ? LowestInjuredAlly(caster, tier >= 1 ? 14f : 10f, null) : null;
            if (injured == null && caster.MyStats.CurrentHP < caster.MyStats.CurrentMaxHP) injured = caster;
            bool rescue = art == PaladinArt.LightForTheWounded && injured != null
                && injured.MyStats.CurrentHP * 100L <= injured.MyStats.CurrentMaxHP * (long)WoundedLightHealthThreshold(tier);
            int spent = rescue ? SpendConviction(caster, art) : 0;
            int fragments = art == PaladinArt.MindOfTheFirmament ? 3 : 0;
            float direct = art switch
            {
                PaladinArt.PatientOrbit => .65f,
                PaladinArt.BladeOfConviction => .72f,
                PaladinArt.PiercingLight when casting => tier >= 3 ? 1.38f : 1.25f,
                PaladinArt.LightForTheWounded when rescue => 1f + (WoundedLightDamageBonus(tier) + 6 * spent) / 100f,
                PaladinArt.MindOfTheFirmament => .55f,
                _ => 1f
            };
            KeystoneVisuals.Bolt(Elevated(caster), Elevated(target), color, .14f);
            int dealt = Strike(target, direct);
            if (dealt <= 0) return;
            switch (art)
            {
                case PaladinArt.BladeOfConviction:
                    GainConviction(caster, inCombat: true);
                    if (tier >= 1) ArmorCrack(target, 5, 6f);
                    Later(.65f, () =>
                    {
                        if (!PaladinTargetSurvives(target) || !HasPaladinTwoHander
                            || !Near(caster, target, tier >= 2 ? 5.5f : 4f)) return;
                        int followThrough = Strike(target, tier >= 4 ? .35f : .28f);
                        if (followThrough <= 0) return;
                        if (tier >= 3) ApplyPaladinSunder(target, 8f, name);
                        if (tier >= 5) MarkTierExposure(target, 6);
                    });
                    break;
                case PaladinArt.PatientOrbit:
                    Later(tier >= 1 ? 1.3f : 1.8f, () =>
                    {
                        if (!PaladinTargetSurvives(target) || !Near(caster, target, 34f)) return;
                        bool moved = Vector3.Distance(target.transform.position, center) >= (tier >= 2 ? 1.8f : 2.7f);
                        int returned = Strike(target, .35f * (moved ? 1f + OrbitMovementBonus(tier) / 100f : 1f));
                        if (returned <= 0) return;
                        if (tier >= 4) ApplyPaladinMark(target, true, 7f, name);
                        if (moved && tier >= 5) ApplyShortSlow(target, 25, 4f);
                    });
                    break;
                case PaladinArt.VowOfSteel:
                    bool opening = HasSunder(target);
                    FortifyRank(caster, 0, tier >= 4 ? 8f : 5f, tier >= 2 ? 16 : 10, defenseKey: key, armorMasteryKey: key);
                    GainConviction(caster, inCombat: true);
                    ApplyPaladinSunder(target, tier >= 1 ? 8f : 5f, name);
                    if (opening && tier >= 3) ArmorCrack(target, 6, 6f);
                    if (tier >= 5) target.MyNPC?.ManageAggro(Pct(dealt, 40), caster);
                    break;
                case PaladinArt.AstralOrder:
                    int drain = Math.Min(Pct(target.MyStats.GetCurrentMaxMana(), 7 + tier), Pct(player.GetCurrentMaxMana(), 12 + tier));
                    drain = Math.Min(target.MyStats.CurrentMana, drain);
                    if (drain > 0)
                    {
                        target.MyStats.CurrentMana -= drain;
                        RestoreMana(player, Math.Min(Pct(drain, tier >= 3 ? 60 : 50), Pct(mana, 45)), name);
                        ReportSpellResult(name, $"drains {drain} mana from {target.MyStats.MyName}.");
                        if (tier >= 4) ApplyShortSlow(target, 16, 3f);
                    }
                    else if (tier >= 5 && PaladinTargetSurvives(target)) MarkTierExposure(target, 6);
                    break;
                case PaladinArt.PiercingLight:
                    if (tier >= 1) MarkTierExposure(target, casting ? 8 : 4);
                    if (casting && tier >= 2) ApplyShortSlow(target, 16, 4f);
                    if (casting && tier >= 4 && PaladinTargetSurvives(target)) RestoreMana(player, Pct(mana, 12), name);
                    if (casting && tier >= 5) ApplyPaladinSunder(target, 7f, name);
                    break;
                case PaladinArt.DawnsBlessing:
                    HealFromRole(DawnDamageHealingPercent(tier), dealt, injured, healingPercentCap: 12);
                    if (tier >= 3 && injured != null && injured != caster)
                        HealFromRole(8, dealt, caster, healingPercentCap: 6);
                    if (tier >= 5 && injured != null)
                        GrantRankResists(injured, 0, 7, 5, 7f, name);
                    break;
                case PaladinArt.LightForTheWounded:
                    if (rescue && tier >= 2)
                        Ward(injured, Pct(injured.MyStats.CurrentMaxHP, tier >= 4 ? 7 : 4), 5f, spellName: name);
                    break;
                case PaladinArt.MindOfTheFirmament:
                    var prisms = TierEnemies(caster, center, target, tier >= 2 ? 2 : 1, tier >= 1 ? 8f : 6f);
                    for (int index = 0; index < fragments - 1; index++)
                    {
                        var recipient = index < prisms.Length ? prisms[index] : target;
                        float share = recipient == target ? .225f : tier >= 4 ? .35f : .28f;
                        KeystoneVisuals.Bolt(Elevated(target), Elevated(recipient), color, .12f);
                        if (Strike(recipient, share) > 0 && recipient != target && tier >= 3)
                            ApplyPaladinMark(recipient, true, 5f, name);
                    }
                    if (tier >= 5 && prisms.Length == 0) MarkTierExposure(target, 7);
                    break;
                case PaladinArt.BalancedOrbit:
                    ApplyPaladinOppositeMark(target, name, tier >= 2 ? 9f : 6f);
                    if (!priorMark) break;
                    var partner = TierEnemies(caster, center, target, 4, tier >= 4 ? 9f : 6f)
                        .FirstOrDefault(HasPaladinMark);
                    if (partner != null)
                    {
                        KeystoneVisuals.Bolt(Elevated(target), Elevated(partner), color, .14f);
                        if (Strike(partner, tier >= 3 ? .49f : .36f) > 0 && tier >= 5)
                            ApplyPaladinOppositeMark(partner, name, 9f);
                    }
                    else if (tier >= 1) ApplyShortSlow(target, 16, 4f);
                    break;
            }

            void HealFromRole(int percent, int landed, Character ally, int healingPercentCap)
            {
                if (ally == null || !ally.Alive) return;
                int baseHeal = Math.Min(Pct(landed, percent), Pct(ally.MyStats.CurrentMaxHP, healingPercentCap));
                ExpansionHeal(ally, art, SpellHealingValue(baseHeal, MasteryPower(key), rank, player, false));
            }
        }

        private static bool InPaladinMarch(Vector3 start, Vector3 span, Vector3 point, float width)
        {
            var offset = Vector3.ProjectOnPlane(point - start, Vector3.up);
            float along = Vector3.Dot(offset, span) / Mathf.Max(.01f, span.sqrMagnitude);
            return along >= 0f && along <= 1f && (offset - span * along).sqrMagnitude <= width * width;
        }

        private void ApplyPaladinOppositeMark(Character target, string name, float seconds)
        {
            if (PaladinTargetSurvives(target))
                ApplyPaladinMark(target, !HasPaladinMark(target) || !paladinMarks[target].Lunar, seconds, name);
        }

        private string PaladinRoleDescription(PaladinArt art, int rank, Stats player)
        {
            int tier = PaladinTier(rank);
            int power = PaladinRoleDamage(player, art, rank);
            string hit = $"{power:N0} {PaladinRoleSchool(art).ToString().ToLowerInvariant()} damage before mitigation";
            string effect = art switch
            {
                PaladinArt.EnduringWard => $"Ward a chosen ally or yourself for {(tier >= 3 ? 11 : 7)}% of maximum HP. After {(tier >= 1 ? 1.2 : 1.8):0.0}s, the ward flares around the ally’s current position for {hit} to the nearest enemy and 52% to the others.",
                PaladinArt.BladeOfConviction => $"Requires a two-handed melee weapon. Carve the target for {Pct(power, 72):N0} physical damage before armor and build 1 Conviction when a spender is unlocked. Keep your weapon and stay in reach to follow through after 0.65s for {Pct(power, tier >= 4 ? 35 : 28):N0} more.",
                PaladinArt.GraceUnderPressure => $"Send out a shockwave for {hit} to the closest enemy and 55% to the others. Missing health raises damage by up to {(tier >= 3 ? 55 : 40)}%, peaking at 35% health.",
                PaladinArt.DawnsBlessing => $"Smite a selected enemy for {hit}. Heal the lowest-health injured ally in range for {DawnDamageHealingPercent(tier)}% of landed damage before healing modifiers, with a base limit of 12% of the ally’s maximum HP.",
                PaladinArt.AstralOrder => $"Strike for {hit}. Drain up to {7 + tier}% of the enemy’s maximum mana, limited to {12 + tier}% of yours. Recover {(tier >= 3 ? 60 : 50)}% of mana drained, up to 45% of this cast’s cost.",
                PaladinArt.MarchOfTheResolute => $"Drive a line from yourself to the target, striking it for {hit}. Up to {PaladinRoleLimit(tier) - 1} enemies in the line take 55% damage. Hits generate {(tier >= 5 ? 75 : 40)}% extra threat.",
                PaladinArt.PatientOrbit => $"Send a moving crescent for {Pct(power, 65):N0} magic damage. It returns after {(tier >= 1 ? 1.3 : 1.8):0.0}s for {Pct(power, 35):N0} before resistance. The return is {OrbitMovementBonus(tier)}% stronger if the target has moved at least {(tier >= 2 ? 1.8 : 2.7):0.0}m.",
                PaladinArt.VowOfSteel => $"Strike for {hit}, then Sunder the enemy, gain +{ArmorBuffPreview(tier >= 2 ? 16 : 10, PaladinKey(art))} AC and build 1 Conviction when a spender is unlocked.",
                PaladinArt.SilverSanctuary => $"Mark the ground beneath the target. After 1.6s, deal {hit} to the nearest enemy and 58% to others in range. Solar and lunar marks amplify the damage by {(tier >= 3 ? 25 : 15)}% and remain active.",
                PaladinArt.RestoringVow => $"Tether the target for three ticks of {hit}. Keep it within {(tier >= 2 ? 16 : 12)}m and line of sight. The final landed tick heals you for {(tier >= 3 ? 22 : 14)}% of its damage before healing modifiers, with a base limit of 8% of your maximum HP.",
                PaladinArt.SolarReserve => $"After {(tier >= 1 ? 1.4 : 2):0.0}s, erupt on the selected enemy for {power:N0} fire damage before resistance. Sunder increases the damage by {(tier >= 3 ? 28 : 15)}% and is consumed on a landed hit.",
                PaladinArt.CircleOfStone => $"Draw a fixed ring around the selected enemy. It pulses {PaladinRolePulseCount(art, tier)} times. Each pulse hits for {Pct(power, 125):N0} physical damage at the rim or {Pct(power, 85):N0} toward the center before armor.",
                PaladinArt.PiercingLight => $"Strike for {hit}, with {(tier >= 3 ? 38 : 25)}% bonus damage if the enemy is casting.",
                PaladinArt.LightForTheWounded => $"Strike for {hit}. If an ally within range is below {WoundedLightHealthThreshold(tier)}% HP, deal {WoundedLightDamageBonus(tier)}% bonus damage and spend up to 3 Conviction for 6% more damage per stack.",
                PaladinArt.MindOfTheFirmament => $"Strike for {Pct(power, 55):N0} magic damage before resistance, then release two prisms. A prism hits a different nearby engaged enemy for {(tier >= 4 ? 35 : 28)}% of the damage budget, or returns to the first target for 22.5%.",
                PaladinArt.BalancedOrbit => $"Strike for {hit} and flip the enemy’s solar or lunar mark. If the first target was already marked, the hit can arc to one other marked enemy for {(tier >= 3 ? 49 : 36)}% damage.",
                _ => throw new ArgumentOutOfRangeException(nameof(art))
            };
            return effect;
        }

        private static string[] PaladinRoleMilestones(PaladinArt art) => art switch
        {
            PaladinArt.EnduringWard => new[] { "The ward flares after 1.2s.", "The flare can hit a third enemy.", "The ward rises to 11% maximum HP.", "The flare reaches 6m.", "Landed flares slow enemies by 22% for 4s." },
            PaladinArt.BladeOfConviction => new[] { "The opening hit cuts armor by 5% for 6s.", "Follow through from up to 5.5m away.", "The landed follow-through Sunders for 8s.", "The follow-through rises from 28% to 35% of the spell’s damage budget.", "The follow-through exposes the enemy to 6% more damage from the next group hit." },
            PaladinArt.GraceUnderPressure => new[] { "The shockwave reaches 6m.", "The shockwave can hit a third enemy.", "The missing-health bonus reaches 55%.", "The shockwave can hit a fourth enemy.", "Casting at half health or lower reduces struck enemies’ armor by 7% for 5s." },
            PaladinArt.DawnsBlessing => new[] { "Reach injured allies within 14m. Base healing share rises to 18%.", "Base healing share rises to 20%.", "Healing someone else also heals you for 8% of the landed damage before modifiers.", "The ally’s base healing share rises to 24%.", "The ally also gains +7 Elemental and +5 Poison resistance for 7s. Base healing share reaches 26%." },
            PaladinArt.AstralOrder => new[] { "Drain up to 8% of enemy maximum mana, limited to 13% of your own.", "Raise the drain and caster limit to 9% and 14%.", "Recover 60% of drained mana.", "A successful drain slows the enemy by 16% for 3s.", "Hitting a dry target exposes it to 6% more damage on the next group hit." },
            PaladinArt.MarchOfTheResolute => new[] { "The line widens to 2m on each side.", "Reach a third enemy in the line.", "Landed hits slow by 20% for 4s.", "Reach a fourth enemy in the line.", "Landed hits generate 75% extra threat." },
            PaladinArt.PatientOrbit => new[] { "The crescent returns after 1.3s.", "A move of 1.8m empowers the returning crescent.", "Movement gives the returning crescent 28% more damage.", "A landed return applies a lunar mark for 7s.", "A return empowered by movement slows by 25% for 4s." },
            PaladinArt.VowOfSteel => new[] { "Sunder lasts 8s.", "Gain +16 base AC.", "Striking an already Sundered target reduces its armor by 6% for 6s.", "AC lasts 8s before buff duration modifiers.", "The strike generates 40% extra threat." },
            PaladinArt.SilverSanctuary => new[] { "The explosion reaches 5.5m.", "The explosion can hit a third enemy.", "Marked enemies take 25% more damage.", "The explosion can hit a fourth enemy.", "Marked enemies struck by the blast are slowed by 24% for 4s." },
            PaladinArt.RestoringVow => new[] { "Ticks are 0.75s apart.", "The tether reaches 16m.", "The final tick’s healing share reaches 22%.", "The final tick hits 20% harder.", "The final tick exposes the target to 5% more damage from the next group hit." },
            PaladinArt.SolarReserve => new[] { "The eruption lands after 1.4s.", "Spending Sunder splashes 20% of landed damage to one engaged enemy.", "A Sundered target takes 28% extra damage from the eruption.", "The splash deals 30% of landed damage.", "The splash can reach two engaged enemies." },
            PaladinArt.CircleOfStone => new[] { "The ring reaches 5m.", "Each pulse can hit a third enemy.", "Rim hits slow by 18% for 2s.", "Add two more pulses.", "The last pulse reduces armor by 5% for 5s." },
            PaladinArt.PiercingLight => new[] { "Expose the enemy to 4% extra damage from the next group hit, or 8% if they were casting.", "Hitting during a cast slows by 16% for 4s.", "The bonus against a casting enemy reaches 38%.", "A landed hit against a surviving caster refunds 12% of this cast’s mana.", "Punishing a cast also Sunders the enemy for 7s." },
            PaladinArt.LightForTheWounded => new[] { "Look for wounded allies within 14m.", "A qualifying ally gains a 4% maximum-HP ward for 5s.", "The qualifying health threshold rises to 55%.", "The ally’s ward rises to 7% maximum HP.", "The damage bonus for defending a wounded ally reaches 35%, before Conviction." },
            PaladinArt.MindOfTheFirmament => new[] { "Prisms seek enemies within 8m.", "The two prisms can seek two different enemies.", "Prisms that split off mark their targets for 5s.", "A prism that changes targets deals 35% of the damage budget.", "If both prisms return, expose the first target to 7% more damage from the next group hit." },
            PaladinArt.BalancedOrbit => new[] { "Slow the first target by 16% for 4s if a marked hit has nobody to arc to.", "The mark lasts 9s.", "The arc rises to 49% damage.", "The arc can reach a marked enemy within 9m.", "A landed arc also flips the recipient’s mark." },
            _ => Array.Empty<string>()
        };
    }
}
