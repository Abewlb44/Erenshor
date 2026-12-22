using System;
using System.Linq;
using UnityEngine;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private (Character Target, float Until, int Charges, int Rank, PaladinArt Art) holyGuard;
        private (Character Target, float Until, int Percent) absolutionGrace;
        private (Character Target, float Until, int Charges, int Rank, int Orbs) mercyJudgment;
        private bool redirectingIntercession;

        private static bool IsHolyJudgment(PaladinArt art) =>
            art is PaladinArt.Verdict or PaladinArt.IronVigil or PaladinArt.FaithAegis or PaladinArt.MeasuredMercy;
        private static bool IsHolyRework(PaladinArt art) => IsHolyJudgment(art)
            || art is PaladinArt.VowOfSteel or PaladinArt.GuardiansResolve or PaladinArt.KeepTheCandle or PaladinArt.RestoringVow;
        private static int HolyOrbBonus(PaladinArt art, int orbs) => orbs * (art == PaladinArt.MeasuredMercy ? 10 : 7);
        private static int HolyRicochets(int rank) => rank >= 8 ? 4 : rank >= 4 ? 3 : 2;
        // Judgment of Reckoning and Aegis Breaker: extra damage per Sunder stack spent (5 stacks = +75%, +100% from tier 2).
        private static int SunderStackPercent(int rank) => rank >= 4 ? 20 : 15;
        private static int SunspirePulses(int rank) => rank >= 8 ? 5 : 4;
        private static float SunspireRadius(int rank) => rank >= 4 ? 6f : 5f;

        private bool HolyArtTarget(Stats player, PaladinArt art, Character choice, out Character target)
        {
            var caster = player.Myself;
            target = choice;
            if (art == PaladinArt.VowOfSteel) { target = caster; return true; }
            if (art == PaladinArt.GuardiansResolve || art == PaladinArt.RestoringVow)
            {
                if (!Friendly(target, caster)) target = caster;
                return target.Alive && (target == caster || Near(caster, target, PaladinRange(art, player)) && Visible(target));
            }
            return CanOpenAgainst(target, caster) && Near(caster, target, PaladinRange(art, player)) && Visible(target);
        }

        private int HolyArtDamage(Stats player, PaladinArt art, int rank, bool physical = false)
        {
            bool periodic = art == PaladinArt.KeepTheCandle;
            float budget = art switch
            {
                PaladinArt.Verdict => physical ? 3800 : 1700,
                PaladinArt.IronVigil => 2500,
                PaladinArt.GuardiansResolve => 1050,
                PaladinArt.FaithAegis => 3150,
                PaladinArt.MeasuredMercy => 1150,
                PaladinArt.KeepTheCandle => 620,
                _ => 1150
            };
            float equipment = 0f;
            if (art == PaladinArt.Verdict)
                equipment = physical ? 0f : 1.8f * (PaladinPrimary?.WeaponDmg ?? 0);
            if (art is PaladinArt.IronVigil or PaladinArt.GuardiansResolve) equipment = 2f * PaladinShieldArmor() + .6f * player.GetCurrentEnd();
            if (physical) equipment += PhysicalSpellFlat(player, false);
            float flat = MasteryBonus(MasteryPower(PaladinKey(art)), healing: false, periodic: periodic);
            if (art == PaladinArt.Verdict) flat *= physical ? .7f : .3f;
            var school = physical ? GameData.DamageType.Physical : GameData.DamageType.Magic;
            flat += PaladinIntelligenceDamage(player, school, periodic);
            var (general, specific) = WorldrootGameplay.SpellDamageModifiers(player, PaladinSpell(art), periodic, school);
            float martial = physical ? WorldrootGameplay.PhysicalDamagePercent(player) : 0f;
            return Mathf.Max(1, Mathf.RoundToInt(RankedDamage(budget * (physical ? 1.08f : 1f) * Mathf.Clamp(player.Level, 1, 35) / 35f
                + equipment + flat, rank) * PaladinPace(art) * (1f + general / 100f) * (1f + specific / 100f)
                * (1f + martial / 100f) * (1f + RebirthBonuses.DamagePercent(player) / 100f)));
        }

        private void ReleaseHolyArt(Stats player, Character target, PaladinArt art, int rank)
        {
            var caster = player.Myself;
            string key = PaladinKey(art), name = PaladinArtName(art);
            if (art is PaladinArt.VowOfSteel or PaladinArt.GuardiansResolve)
            {
                holyGuard = (target, Time.time + ExtendBuff(rank >= 4 ? 9f : 6f),
                    art == PaladinArt.GuardiansResolve && rank >= 8 ? 2 : 1, rank, art);
                KeystoneVisuals.OathGuard(caster.transform, target.transform, art == PaladinArt.GuardiansResolve, struck: false);
                return;
            }
            if (art == PaladinArt.RestoringVow)
            {
                int cleansed = CleanseHolyAfflictions(caster, target, rank >= 8 ? 2 : 1);
                int basis = (rank >= 2 ? 31 : 27) * Mathf.Clamp(player.Level, 1, 35);
                int heal = SpellHealingValue(basis, MasteryPower(key), rank, player, false, PaladinSpell(art));
                bool restored = ExpansionHeal(target, art, heal);
                if (cleansed > 0)
                {
                    absolutionGrace = (target, Time.time + ExtendBuff(rank >= 6 ? 8f : 5f), rank >= 10 ? 22 : 12);
                    if (rank >= 4) GrantRankResists(target, 6, 0, 0, 5f, name);
                    ReportSpellResult(name, $"cleanses {cleansed} harmful effect{(cleansed == 1 ? "" : "s")} from {target.MyStats.MyName}.");
                }
                if (cleansed > 0 || restored) AddMasteryExperience(caster, key);
                if (cleansed > 0 || restored) KeystoneVisuals.AbsolutionBurst(target.transform, cleansed);
                return;
            }

            var resonance = BeginKeystoneResonance(player, key, name);
            int power = HolyArtDamage(player, art, rank);
            if (art == PaladinArt.KeepTheCandle)
            {
                Vector3 center = target.transform.position;
                float radius = SunspireRadius(rank);
                bool interrupted = false;
                KeystoneVisuals.SunspireGround(center, radius, SunspirePulses(rank));
                RegisterConsecration(center, radius, 1f + 1.5f * SunspirePulses(rank));
                for (int pulse = 0; pulse < SunspirePulses(rank); pulse++)
                {
                    bool first = pulse == 0;
                    Schedule(player, .15f + pulse, () =>
                    {
                        if (!caster.Alive || !OwnPaladinArt(art)) return;
                        KeystoneVisuals.SunspirePulse(center, radius, first);
                        bool credited = false;
                        foreach (var foe in EnemiesNear(caster, center, radius).Prepend(target).Distinct()
                            .Where(foe => CanOpenAgainst(foe, caster) && (foe.transform.position - center).sqrMagnitude <= radius * radius
                                && Visible(foe)).Take(rank >= 2 ? 4 : 3))
                        {
                            int hit = ExpansionHit(player, foe, art, power, resonance, periodic: true, award: !credited);
                            credited |= hit > 0;
                            if (hit > 0 && !interrupted) interrupted = TryTierInterrupt(caster, foe);
                            if (hit > 0 && rank >= 6) ApplyShortSlow(foe, rank >= 10 ? 22 : 12, 2f);
                        }
                    });
                }
                return;
            }

            int spent = SpendConviction(caster, art);
            bool marked = paladinMarks.TryGetValue(target, out var mark) && mark.Until > Time.time;
            if (art == PaladinArt.Verdict)
            {
                // Take every Sunder stack before the first hit lands, so the generic Finisher payoff cannot spend them first.
                int stacks = ConsumePaladinSunder(target);
                int sunderBonus = stacks * SunderStackPercent(rank);
                int opening = ExpansionHit(player, target, art, Scale(HolyArtDamage(player, art, rank, physical: true), sunderBonus),
                    resonance, school: GameData.DamageType.Physical);
                if (opening <= 0) return;
                if (stacks > 0) ReportSpellResult(PaladinArtName(art), $"shatters {stacks} Sunder stack{(stacks == 1 ? "" : "s")} for +{sunderBonus}% damage.");
                if (PaladinTargetSurvives(target))
                {
                    if (rank >= 2) ArmorCrack(target, 5, 6f);
                    int bonus = HolyOrbBonus(art, spent);
                    if (rank >= 6 && spent >= 4 && target.MyStats.CurrentHP * 100L <= target.MyStats.CurrentMaxHP * 35L)
                        bonus += rank >= 10 ? 25 : 15;
                    ExpansionHit(player, target, art, Scale(power, bonus + sunderBonus),
                        resonance, award: false, school: GameData.DamageType.Magic);
                    if (rank >= 8 && spent == MaxConviction)
                        foreach (var foe in EnemiesNear(caster, target.transform.position, 6f).Where(foe => foe != target && Visible(foe)).Take(rank >= 10 ? 2 : 1))
                            ExpansionHit(player, foe, art, Pct(power, 30), resonance, award: false, visualEcho: true);
                }
            }
            else
            {
                float travelTime = art switch
                {
                    PaladinArt.IronVigil => KeystoneVisuals.ShieldRicochet(caster.transform, target.transform),
                    PaladinArt.FaithAegis => KeystoneVisuals.TwinLightsPath(caster.transform, target.transform, marked ? mark.Lunar : (bool?)null),
                    _ => 0f
                };
                int bonus = art == PaladinArt.MeasuredMercy ? 0 : HolyOrbBonus(art, spent);
                if (art == PaladinArt.FaithAegis && marked && mark.Lunar) bonus += rank >= 6 ? 32 : 20;
                int opening = ExpansionHit(player, target, art, Scale(power, bonus), resonance, visualDelay: travelTime);
                if (opening <= 0) return;
                if (art == PaladinArt.IronVigil)
                {
                    if (target.Alive) target.MyNPC?.ManageAggro(Pct(opening, 25 + 10 * spent), caster);
                    var from = target;
                    foreach (var foe in EnemiesNear(caster, target.transform.position, rank >= 2 ? 8f : 6f)
                        .Where(foe => foe != target && Visible(foe)).Take(HolyRicochets(rank) - 1))
                    {
                        travelTime = KeystoneVisuals.ShieldRicochet(from.transform, foe.transform, travelTime);
                        from = foe;
                        int landed = ExpansionHit(player, foe, art, Pct(power, 45), resonance, award: false, visualDelay: travelTime);
                        if (landed <= 0 || !foe.Alive) continue;
                        foe.MyNPC?.ManageAggro(Pct(landed, 25 + 10 * spent), caster);
                        if (rank >= 6) ApplyShortSlow(foe, 18, 3f);
                        if (rank >= 10) ArmorCrack(foe, 5, 5f);
                    }
                }
                if (art == PaladinArt.FaithAegis && marked)
                {
                    if (!mark.Lunar)
                        foreach (var foe in EnemiesNear(caster, target.transform.position, rank >= 4 ? 9f : 7f)
                            .Where(foe => foe != target && Visible(foe)).Take(rank >= 10 && spent >= 3 ? 2 : 1))
                        {
                            float echoTravel = KeystoneVisuals.TwinLightsPath(target.transform, foe.transform, moon: false);
                            ExpansionHit(player, foe, art, Pct(power, rank >= 2 ? 60 : 48), resonance, award: false, visualDelay: echoTravel);
                        }
                    paladinMarks.Remove(target);
                    ClearEnemyDebuff(target, mark.Lunar ? EnemyDebuff.PaladinMoonlit : EnemyDebuff.PaladinSunlit);
                    if (rank >= 8 && spent >= 3 && PaladinTargetSurvives(target)) MarkTierExposure(target, 6);
                }
                if (art == PaladinArt.MeasuredMercy && PaladinTargetSurvives(target))
                {
                    ClearHolyMercy();
                    float duration = rank >= 4 ? 12f : 8f;
                    mercyJudgment = (target, Time.time + duration, rank >= 8 ? 5 : rank >= 2 ? 4 : 3, rank, spent);
                    MarkEnemyDebuff(target, EnemyDebuff.MercyJudgment, duration, name, announce: false);
                    KeystoneVisuals.MercyMark(target.transform);
                }
            }
            ReleaseJudgedSeal(caster, target);
        }

        private void ClearHolyMercy()
        {
            if (mercyJudgment.Target != null) ClearEnemyDebuff(mercyJudgment.Target, EnemyDebuff.MercyJudgment);
            mercyJudgment = default;
        }

        private void TriggerHolyMercy(Character ally, Character enemy)
        {
            var player = GameData.PlayerStats;
            var judgment = mercyJudgment;
            if (judgment.Target != enemy || player?.Myself?.Alive != true || judgment.Until <= Time.time
                || !Friendly(ally, player.Myself) || !Near(ally, player.Myself, 24f) || !ally.Alive
                || ally.MyStats.CurrentHP >= ally.MyStats.CurrentMaxHP) return;
            const PaladinArt art = PaladinArt.MeasuredMercy;
            string key = PaladinKey(art);
            int basis = (judgment.Rank >= 6 ? 15 : 12) * Mathf.Clamp(player.Level, 1, 35);
            int heal = Scale(SpellHealingValue(basis, MasteryPower(key), judgment.Rank, player, false, PaladinSpell(art)),
                HolyOrbBonus(art, judgment.Orbs));
            if (!ExpansionHeal(ally, art, heal)) return;
            KeystoneVisuals.MercyFlow(enemy.transform, ally.transform);
            if (--mercyJudgment.Charges == 0) ClearHolyMercy();
            if (judgment.Rank >= 10 && judgment.Orbs == MaxConviction) GrantRankResists(ally, 5, 5, 5, 5f, PaladinArtName(art));
            AddMasteryExperience(player.Myself, key);
        }

        private static int CleanseHolyAfflictions(Character caster, Character target, int limit)
        {
            int count = 0;
            var stats = target.MyStats;
            for (int i = stats.StatusEffects.Length - 1; i >= 0 && count < limit; i--)
            {
                var effect = stats.StatusEffects[i];
                var spell = effect?.Effect;
                if (spell == null || effect.Owner == null || Friendly(effect.Owner, caster) || spell.WornEffect || spell.HardcodedUseCase
                    || spell.Type != Spell.SpellType.StatusEffect && spell.TargetDamage <= 0 && spell.BleedDamagePercent <= 0
                    && spell.MovementSpeed >= 0f) continue;
                stats.RemoveStatusEffect(i);
                count++;
            }
            return count;
        }

        internal static int HolyHealingReceived(Stats target, int amount)
        {
            var grace = active?.absolutionGrace ?? default;
            return grace.Target != null && grace.Target.MyStats == target && grace.Until > Time.time
                ? Scale(amount, grace.Percent) : amount;
        }

        private static int SoloIntercessionPercent(int rank) => rank >= 6 ? 42 : rank >= 2 ? 35 : 28;

        private int ResolveHolyGuard(Character defender, Character attacker, int damage, bool physical)
        {
            var caster = GameData.PlayerStats.Myself;
            var guard = holyGuard;
            if (redirectingIntercession || periodicHitDepth != 0 || periodicKeystoneHit || !IsCombatNpc(attacker)
                || guard.Target != defender || guard.Until <= Time.time || guard.Charges <= 0) return damage;
            bool vow = guard.Art == PaladinArt.VowOfSteel;
            bool solo = !vow && defender == caster;
            if (vow ? !physical || !HasPaladinTwoHander
                : !caster.Alive || !HasPaladinWeaponFor(PaladinArt.GuardiansResolve) || !Near(caster, defender, 14f)) return damage;
            holyGuard.Charges--;
            var art = guard.Art;
            int diverted = Pct(damage, vow ? guard.Rank >= 2 ? 65 : 50 : solo ? SoloIntercessionPercent(guard.Rank) : guard.Rank >= 2 ? 85 : 70);
            if (diverted <= 0) return damage;
            KeystoneVisuals.OathGuard(caster.transform, defender.transform, intercession: !vow, struck: true);
            if (vow && PaladinTargetSurvives(attacker))
            {
                int counter = VowCounterDamage(caster.MyStats, guard.Rank);
                if (guard.Rank >= 10) ArmorCrack(attacker, 5, 5f);
                ExpansionHit(caster.MyStats, attacker, art, counter, award: false);
                if (guard.Rank >= 8 && guard.Rank < 10 && attacker.Alive) ArmorCrack(attacker, 5, 5f);
            }
            else if (solo)
            {
                if (PaladinTargetSurvives(attacker))
                    ExpansionHit(caster.MyStats, attacker, art, HolyArtDamage(caster.MyStats, art, guard.Rank, physical: true),
                        award: false, school: GameData.DamageType.Physical, visualEcho: true);
                if (guard.Rank >= 10 && caster.Alive) GrantRankResists(caster, 7, 7, 7, 6f);
            }
            else if (!vow)
            {
                int take = Pct(diverted, guard.Rank >= 6 ? 40 : 55);
                redirectingIntercession = true;
                try { caster.DamageMe(take, false, GameData.DamageType.Physical, attacker, false, false, 0); }
                finally { redirectingIntercession = false; }
                if (guard.Rank >= 10 && caster.Alive) GrantRankResists(caster, 7, 7, 7, 6f);
            }
            GainConviction(caster, inCombat: true);
            AddMasteryExperience(caster, PaladinKey(art));
            ReportSpellResult(PaladinArtName(art), $"intercepts {diverted:N0} damage aimed at {defender.MyStats.MyName}.");
            return damage - diverted;
        }

        private int VowCounterDamage(Stats player, int rank) =>
            Scale(HolyArtDamage(player, PaladinArt.VowOfSteel, rank), rank >= 6 ? 25 : 0);

        private string HolyArtDescription(PaladinArt art, int rank, Stats player)
        {
            string seal = IsHolyJudgment(art) ? "\nReleases your active seal on a landed hit. Holy damage checks Magic resistance." : "";
            int hit = IsPaladinAttack(art) ? HolyArtDamage(player, art, rank) : 0;
            return (art switch
            {
                PaladinArt.Verdict => $"Requires a two-handed weapon. Strike for {HolyArtDamage(player, art, rank, physical: true):N0} physical damage, then burst for {hit:N0} Holy damage. Each of up to five Conviction orbs adds 7% to the burst."
                    + $"\nSpends every Sunder stack on the target: each adds {SunderStackPercent(rank)}% to both hits (up to {MaxSunderStacks} stacks). While you own this, your two-handed auto-attacks add a Sunder stack to a Sundered enemy every 2.5s."
                    + (rank >= 6 ? $"\nSpending at least four orbs adds {(rank >= 10 ? 25 : 15)}% burst damage below 35% enemy health." : ""),
                PaladinArt.IronVigil => $"Requires a one-handed weapon and shield. Throw your shield for {hit:N0} Holy damage. Hits up to {HolyRicochets(rank)} enemies total. Each orb adds 7% primary damage and 10 percentage points of threat to the primary hit and ricochets.",
                PaladinArt.FaithAegis => $"Judge the target for {hit:N0} Holy damage, plus 7% per Conviction orb. Spend a Moon mark for {(rank >= 6 ? 32 : 20)}% more damage. A Sun mark sends an echo to a nearby enemy.",
                PaladinArt.MeasuredMercy => $"Strike for {hit:N0} Holy damage. Mark the enemy for {(rank >= 4 ? 12 : 8)}s. The next {(rank >= 8 ? 5 : rank >= 2 ? 4 : 3)} direct hits by injured allies nearby heal their attacker, with 10% more healing per orb spent.",
                PaladinArt.VowOfSteel => $"Ready a two-handed counter for {ExtendBuff(rank >= 4 ? 9f : 6f):0.#}s. Glance {(rank >= 2 ? 65 : 50)}% of the next hostile melee hit, counter for {VowCounterDamage(player, rank):N0} Holy damage before resists, and gain one Conviction.",
                PaladinArt.GuardiansResolve => $"Requires a one-handed weapon and shield. Protect an ally for {ExtendBuff(rank >= 4 ? 9f : 6f):0.#}s. Intercept {(rank >= 2 ? 85 : 70)}% of {(rank >= 8 ? "their next two direct hits" : "their next direct hit")} while within 14m. Take {(rank >= 6 ? 40 : 55)}% of the redirected damage as physical damage and gain Conviction."
                    + $"\nWithout an ally selected, brace yourself against {(rank >= 8 ? "two direct hits" : "one direct hit")}, absorbing {SoloIntercessionPercent(rank)}% and countering for {HolyArtDamage(player, art, rank, physical: true):N0} physical damage before armor.",
                PaladinArt.KeepTheCandle => $"Place a Sunspire on the target's position. It pulses {SunspirePulses(rank)} times for {hit:N0} Holy damage to up to {(rank >= 2 ? 4 : 3)} enemies within {SunspireRadius(rank):0.#}m. The first interruptible cast it catches is interrupted.",
                _ => $"Heal an ally and cleanse up to {(rank >= 8 ? 2 : 1)} harmful effects. A successful cleanse increases healing received by {(rank >= 10 ? 22 : 12)}% for {ExtendBuff(rank >= 6 ? 8f : 5f):0.#}s."
            }) + seal;
        }

        private static string[] HolyArtMilestones(PaladinArt art) => art switch
        {
            PaladinArt.Verdict => new[] { "The weapon strike reduces armor by 5%.", "Each Sunder stack spent adds 20% instead of 15%.", "Four or more orbs empower the burst below 35% enemy health.", "Five orbs splash Holy damage to one nearby enemy.", "The five-orb splash reaches two enemies and the wounded-target bonus grows." },
            PaladinArt.IronVigil => new[] { "Extend ricochet range to 8m.", "Ricochet to a third enemy.", "Ricochets slow enemies for 3s.", "Ricochet to a fourth enemy.", "Ricochets reduce armor by 5%." },
            PaladinArt.FaithAegis => new[] { "Sun echoes deal 60% of the base hit.", "Extend Sun echo range to 9m.", "A Moon mark adds 32% damage.", "Spend at least three orbs on a mark to expose the primary target.", "A Sun mark echoes to two enemies when spending at least three orbs." },
            PaladinArt.MeasuredMercy => new[] { "The mark heals up to four times.", "The mark lasts 12s.", "Increase healing per trigger.", "The mark heals up to five times.", "At five orbs, the heal also grants resistances." },
            PaladinArt.VowOfSteel => new[] { "Glance 65% of the incoming melee hit.", "Hold the counter for 9s before buff modifiers.", "The counter deals 25% more Holy damage.", "The counter also reduces armor by 5%.", "The counter applies the armor break before the retaliatory hit." },
            PaladinArt.GuardiansResolve => new[] { "Intercept 85% of the ally's hit or absorb 35% of your own.", "Hold Intercession for 9s before buff modifiers.", "Take only 40% of redirected damage, or absorb 42% when self-cast.", "Intercept two direct hits.", "Intercepting grants Magic, Elemental, and Poison resistance." },
            PaladinArt.KeepTheCandle => new[] { "Pulses can hit four enemies.", "Increase the radius to 6m.", "Pulses slow enemies.", "Add a fifth pulse.", "Increase the slow to 22%." },
            _ => new[] { "Increase the cleanse's heal.", "A cleanse also grants brief Magic resistance.", "Healing received bonus lasts 8s before modifiers.", "Cleanse a second harmful effect.", "Strongest healing received bonus at 22%." }
        };
    }
}
