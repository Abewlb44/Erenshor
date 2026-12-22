using System;
using System.Linq;
using UnityEngine;
using UnityEngine.AI;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private (Character Owner, PaladinArt Art, int Rank, float Expires, int Scene) paladinSeal;
        private (Character Owner, Character Enemy, PaladinArt Art, int Rank, int Hits, float Expires, float Ready) paladinJudgment;
#if PALADIN_FIXTURE
        private Action<PaladinArt, Character> observeExpansionHit;
#endif

        private static bool ExtendedPaladinArt(PaladinArt art) => art > PaladinArt.Dawnseal;
        private static int PaladinTier(int rank) => rank / 2;
        private static bool IsPaladinSeal(PaladinArt art) =>
            art is PaladinArt.SealOfDawn or PaladinArt.HallowedChalice or PaladinArt.SealOfTheWellspring;
        private static bool PaladinTicks(PaladinArt art) =>
            art is PaladinArt.Consecration or PaladinArt.CircleOfStone or PaladinArt.KeepTheCandle;
        private static bool PaladinHealTicks(PaladinArt art) => art == PaladinArt.EverlastingLight;
        private static bool PaladinHeals(PaladinArt art) =>
            art is PaladinArt.Dawnseal or PaladinArt.MeasuredMercy or PaladinArt.DawnsBlessing or PaladinArt.RestoringVow
                || !HasPaladinRole(art) && IsPaladinCapstone(art) && CapstoneHeals(art);
        private static GameData.DamageType PaladinElement(PaladinArt art) => art switch
        {
            _ when IsHolyRework(art) => GameData.DamageType.Magic,
            _ when IsBladeArt(art) => BladeArtElement(art),
            _ when IsCelestialWeaponArt(art) => GameData.DamageType.Physical,
            PaladinArt.Judgment => GameData.DamageType.Physical,
            PaladinArt.SealOfTheWellspring => GameData.DamageType.Magic,
            PaladinArt.Consecration => GameData.DamageType.Elemental,
            PaladinArt.EclipseFocus => GameData.DamageType.Void,
            _ when HasPaladinRole(art) => PaladinRoleSchool(art),
            _ when IsPaladinCapstone(art) => CapstoneOf(art).Element,
            _ => GameData.DamageType.Magic
        };

        internal static bool IsPaladinFire(Spell spell) =>
            DecodePaladin(spell?.Id, PaladinSpellPrefix, out var art) && PaladinElement(art) == GameData.DamageType.Elemental;

        private static bool ExpansionTarget(Stats player, PaladinArt art, Character choice, out Character target)
        {
            target = player.Myself;
            if (art == PaladinArt.Consecration)
                return true;
            bool friendly = art is PaladinArt.FaithAegis or PaladinArt.MeasuredMercy;
            if (friendly && (choice == null || choice == target || !Friendly(choice, target))) return true;
            if (art == PaladinArt.IronVigil && !HasPaladinShield) return false;
            target = choice;
            return (friendly ? Friendly(target, player.Myself) && target.Alive : CanOpenAgainst(target, player.Myself))
                && Near(player.Myself, target, PaladinRange(art, player)) && Visible(target);
        }

        private static Vector3 ConsecrationPoint(Stats player, Character choice)
        {
            var caster = player.Myself;
            float range = PaladinRange(PaladinArt.Consecration, player);
            if (CanOpenAgainst(choice, caster) && Near(caster, choice, range) && Visible(choice))
                return choice.transform.position;
            var camera = Camera.main;
            if (camera != null)
            {
                var ray = camera.ScreenPointToRay(Input.mousePosition);
                var hit = Physics.RaycastAll(ray, range + 35f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
                    .OrderBy(result => result.distance).FirstOrDefault(result => result.collider != null
                        && result.collider.GetComponentInParent<Character>() == null);
                if (hit.collider != null && Vector3.Distance(hit.point, caster.transform.position) <= range
                    && NavMesh.SamplePosition(hit.point, out var surface, 1.25f, NavMesh.AllAreas))
                    return surface.position;
            }
            return caster.transform.position;
        }

        private int ExpansionDamage(Stats player, PaladinArt art, int rank, float share = 1f, bool periodic = false)
        {
            int budget = art switch
            {
                _ when IsBladeArt(art) => BladeArtBudget(art),
                PaladinArt.IronVigil => 2500,
                PaladinArt.MoonlitReach => 4100,
                PaladinArt.Judgment => 4500,
                PaladinArt.EclipseFocus => 3450,
                PaladinArt.Consecration => 650,
                PaladinArt.UnyieldingSentence => 3750,
                PaladinArt.SealOfDawn => 620,
                PaladinArt.SealOfTheWellspring => 420,
                _ => CelestialWeaponBudget(art)
            };
            if (budget == 0) return 0;
            var spell = PaladinSpell(art);
            float flat = MasteryBonus(MasteryPower(PaladinKey(art)), healing: false, periodic: periodic);
            bool physical = spell.MyDamageType == GameData.DamageType.Physical;
            if (physical) flat += PhysicalSpellFlat(player, periodic);
            flat += PaladinIntelligenceDamage(player, spell.MyDamageType, periodic);
            if (art == PaladinArt.IronVigil) flat += 2.2f * PaladinShieldArmor() + .6f * player.GetCurrentEnd();
            if (art == ShieldQuakeArt) flat += 1.4f * PaladinShieldArmor() + .5f * player.GetCurrentEnd();
            if (IsCelestialWeaponArt(art) && !IsCelestialCleave(art)) flat += 1.65f * PaladinShieldArmor() + .55f * player.GetCurrentEnd();
            float baseDamage = budget * (physical ? 1.08f : 1f) * Mathf.Clamp(player.Level, 1, 35) / 35f + flat;
            var (general, specific) = WorldrootGameplay.SpellDamageModifiers(player, spell, periodic);
            float physicalMultiplier = physical ? 1f + WorldrootGameplay.PhysicalDamagePercent(player) / 100f : 1f;
            return Mathf.Max(1, Mathf.RoundToInt(RankedDamage(baseDamage, rank) * PaladinPace(art) * share * physicalMultiplier
                * (1f + general / 100f) * (1f + specific / 100f) * (1f + RebirthBonuses.DamagePercent(player) / 100f)));
        }

        private int ExpansionHit(Stats player, Character enemy, PaladinArt art, int amount,
            KeystoneResonanceCast resonance = null, bool periodic = false, bool award = true,
            GameData.DamageType? school = null, bool visualEcho = false, float visualDelay = 0f, float bonusCritical = 0f)
        {
            var caster = player.Myself;
            var element = school ?? PaladinElement(art);
            string key = PaladinKey(art), name = PaladinArtName(art);
#if PALADIN_FIXTURE
            observePaladinIntelligenceHit?.Invoke(art, element, amount);
#endif
            float critical = RollKeystoneDamageCritical(caster, periodic);
            if (critical > 1f) critical += bonusCritical;
            int dealt = Hit(caster, enemy, Mathf.RoundToInt(amount * critical), canOpen: true,
                type: element, spellName: name, periodic: periodic, masteryScaled: false,
                damageLabelOverride: element == GameData.DamageType.Magic && (IsHolyRework(art) || art == PaladinArt.SealOfDawn || art == HallowedEdgeArt || IsTwinLightsArt(art) || IsAegisBreakerArt(art)) ? "Holy" : null);
            ConsiderKeystoneResonance(resonance, caster, enemy, dealt, element);
            if (dealt <= 0) return 0;
#if PALADIN_FIXTURE
            observeExpansionHit?.Invoke(art, enemy);
#endif
            RecordSpellDamage(key, enemy, dealt, periodic);
            if (award) AddMasteryExperience(caster, key);
            if (art == PaladinArt.Verdict) KeystoneVisuals.ReckoningImpact(enemy.transform, caster.transform,
                holy: element != GameData.DamageType.Physical, critical: critical > 1f, echo: visualEcho);
            else if (art == PaladinArt.IronVigil)
                KeystoneSpellEffects.After(visualDelay, enemy.transform, KeystoneVisuals.ShieldContact);
            else if (art == PaladinArt.FaithAegis)
            {
                bool? lunar = paladinMarks.TryGetValue(enemy, out var mark) ? mark.Lunar : null;
                KeystoneSpellEffects.After(visualDelay, enemy.transform, target => KeystoneVisuals.TwinLightsContact(target, lunar));
            }
            else if (art == PaladinArt.VowOfSteel) KeystoneVisuals.ReckoningImpact(enemy.transform, caster.transform, holy: false, critical: critical > 1f);
            else if (!IsBladeArt(art) && art is not (PaladinArt.MeasuredMercy or PaladinArt.KeepTheCandle))
                KeystoneVisuals.PaladinLanded(art, caster.transform, enemy.transform, periodic, critical > 1f);
            return dealt;
        }

        private static int ExpansionWardPercent(PaladinArt art, int tier) => art switch
        {
            PaladinArt.FaithAegis => 11 + tier,
            _ => 6 + tier
        };

        private bool ExpansionWard(Character ally, PaladinArt art, int tier, float duration)
        {
            string key = PaladinKey(art);
            return Ward(ally, StrengthenBuff(Pct(ally.MyStats.CurrentMaxHP, ExpansionWardPercent(art, tier)))
                + DefensiveMasteryShield(key), ExtendBuff(duration), scaleBuff: false, defenseKey: key,
                spellName: PaladinArtName(art));
        }

        private int ExpansionHealValue(Character ally, PaladinArt art, int rank, bool? criticalHealth = null)
        {
            int level = Mathf.Clamp(GameData.PlayerStats.Level, 1, 35);
            float basePower = art == PaladinArt.MeasuredMercy ? 47 * level : 22 * level;
            if (art == PaladinArt.MeasuredMercy && (criticalHealth ?? ally.MyStats.CurrentHP < ally.MyStats.CurrentMaxHP * .35f))
                basePower *= 1.18f + .04f * PaladinTier(rank);
            return SpellHealingValue(Mathf.RoundToInt(basePower), MasteryPower(PaladinKey(art)), rank, GameData.PlayerStats, false);
        }

        private bool ExpansionHeal(Character ally, PaladinArt art, int amount, bool periodic = false)
        {
            int before = ally.MyStats.CurrentHP;
            var caster = GameData.PlayerStats.Myself;
            float critical = HealingCriticals.Roll(caster, nativeHealingAscension: true);
            if (!Heal(ally, Mathf.RoundToInt(amount * critical))) return false;
            int restored = ally.MyStats.CurrentHP - before;
            string key = PaladinKey(art), name = PaladinArtName(art);
            RecordSpellHealing(key, restored, periodic);
            RecordMeter(key, name, restored, true);
            ReportSpellResult(name, periodic ? $"healing echo restores {restored} HP to {ally.MyStats.MyName}."
                : $"heals {ally.MyStats.MyName} for {restored} HP.");
            KeystoneVisuals.PaladinHeal(art, ally.transform, periodic);
            return true;
        }

        private void ReleasePaladinExpansion(Stats player, Character target, PaladinArt art, int rank, int mana, Vector3? ground)
        {
            var caster = player.Myself;
            int tier = PaladinTier(rank);
            string key = PaladinKey(art), name = PaladinArtName(art);
            if (art == PaladinArt.Consecration)
            {
                CastConsecration(player, ground ?? target.transform.position, rank);
                return;
            }
            if (IsPaladinAttack(art))
            {
                CastPaladinStrike(player, target, art, rank, mana);
                return;
            }

            switch (art)
            {
                case PaladinArt.FaithAegis:
                    ExpansionWard(target, art, tier, 7f + tier);
                    GrantRankResists(target, 6 + 2 * tier, 4 + tier, 2 + tier, 7f + tier, name);
                    if (tier >= 4 && target != caster) GrantRankResists(caster, 3 + tier, 2 + tier, 2, 6f, name);
                    break;
                case PaladinArt.MeasuredMercy:
                    bool injured = target.MyStats.CurrentHP < target.MyStats.CurrentMaxHP * .35f;
                    if (ExpansionHeal(target, art, ExpansionHealValue(target, art, rank)))
                    {
                        AddMasteryExperience(caster, key);
                        GainConviction(caster, GameData.InCombat, CelestialMark.Moon);
                        if (injured && tier >= 2) GrantRankResists(target, 3 + tier, 3 + tier, 0, 5f + tier, name);
                        if (injured && tier >= 5) ExpansionWard(target, art, tier, 5f);
                    }
                    break;
            }
        }

        private void CastPaladinStrike(Stats player, Character target, PaladinArt art, int rank, int mana)
        {
            var caster = player.Myself;
            int tier = PaladinTier(rank);
            string key = PaladinKey(art), name = PaladinArtName(art);
            var resonance = BeginKeystoneResonance(player, key, name);
            bool marked = HasPaladinMark(target);
            float share = art == PaladinArt.EclipseFocus && marked ? 1.10f + .03f * tier : 1f;
            int dealt = ExpansionHit(player, target, art, ExpansionDamage(player, art, rank, share), resonance);
            if (dealt <= 0) return;
            if (art is PaladinArt.IronVigil or PaladinArt.Judgment or PaladinArt.MoonlitReach)
                GainConviction(caster, inCombat: true, art == PaladinArt.MoonlitReach ? CelestialMark.Moon : CelestialMark.Sun);
            if (art == PaladinArt.Judgment) ReleaseJudgedSeal(caster, target);
            switch (art)
            {
                case PaladinArt.IronVigil:
                    var from = target;
                    foreach (var neighbor in EnemiesNear(caster, target.transform.position, 6f + .3f * tier)
                        .Where(enemy => enemy != target).Take(1 + tier / 2))
                    {
                        float travel = KeystoneVisuals.ShieldRicochet(from.transform, neighbor.transform);
                        from = neighbor;
                        if (ExpansionHit(player, neighbor, art, ExpansionDamage(player, art, rank, .42f + .03f * tier),
                                resonance, award: false, visualDelay: travel) > 0 && tier >= 3)
                            ApplyShortSlow(neighbor, 8 + tier, 3f);
                    }
                    if (tier >= 4 && target.Alive) target.MyNPC?.ManageAggro(Pct(dealt, 30), caster);
                    if (tier >= 5 && target.Alive)
                    {
                        TryTierInterrupt(caster, target);
                        ArmorCrack(target, 6, 6f);
                    }
                    break;
                case PaladinArt.MoonlitReach:
                    if (target.Alive) ApplyPaladinMark(target, true, 6f + tier, name);
                    if (tier >= 3) ApplyShortSlow(target, 8 + tier, 4f);
                    if (tier >= 5 && marked) RestoreMana(player, Pct(mana, 12), name);
                    break;
                case PaladinArt.Judgment:
                    ArmorCrack(target, 3 + tier, 5f + tier);
                    if (target.Alive && tier >= 2) ApplyPaladinSunder(target, tier >= 4 ? 10f : 8f, name);
                    if (tier >= 4 && (target.Alive && target.MyStats.CurrentHP < target.MyStats.CurrentMaxHP * .3f))
                        ExpansionHit(player, target, art, Pct(dealt, 8 + 2 * tier), resonance, award: false);
                    break;
                case PaladinArt.EclipseFocus:
                    if (marked)
                    {
                        if (paladinMarks.TryGetValue(target, out var mark))
                            ClearEnemyDebuff(target, mark.Lunar ? EnemyDebuff.PaladinMoonlit : EnemyDebuff.PaladinSunlit);
                        paladinMarks.Remove(target);
                        if (tier >= 2) RestoreMana(player, Pct(mana, 5 + 2 * tier), name);
                    }
                    if (tier >= 4) MarkTierExposure(target, 3 + tier);
                    break;
                case PaladinArt.UnyieldingSentence:
                    if (!TryTierInterrupt(caster, target)) ApplyShortSlow(target, 9 + tier * 2, 3f + .5f * tier);
                    if (tier >= 3) MarkTierExposure(target, 3 + tier);
                    break;

            }
        }

        private void CastConsecration(Stats player, Vector3 center, int rank)
        {
            const PaladinArt art = PaladinArt.Consecration;
            int tier = PaladinTier(rank), pulses = ConsecrationPulses(rank);
            float radius = 4.4f + .32f * tier;
            int damage = ExpansionDamage(player, art, rank, periodic: true);
            string key = PaladinKey(art), name = PaladinArtName(art);
            var resonance = BeginKeystoneResonance(player, key, name);
            KeystoneVisuals.PaladinField(art, center, radius, 1.2f * pulses);
            RegisterConsecration(center, radius, .5f + 1.2f * pulses);
            bool spentSunder = false;
            for (int pulse = 0; pulse < pulses; pulse++)
                Schedule(player, .15f + pulse * 1.2f, () =>
                {
                    if (!OwnPaladinArt(art)) return;
                    KeystoneVisuals.PaladinPulse(art, center, radius);
                    int hits = 0;
                    foreach (var enemy in EnemiesNear(player.Myself, center, radius).Take(3 + (tier >= 4 ? 1 : 0)))
                    {
                        bool empowered = !spentSunder && HasSunder(enemy);
                        int pulseDamage = empowered ? damage + Pct(damage, ConsecrationSunderBonus(rank)) : damage;
                        if (ExpansionHit(player, enemy, art, pulseDamage, resonance, periodic: true, award: false) <= 0) continue;
                        if (empowered)
                        {
                            spentSunder = true;
                            ConsumePaladinSunder(enemy);
                            ReportSpellResult(name, $"ignites the Sunder on {enemy.MyStats.MyName}.");
                        }
                        hits++;
                        if (tier >= 3) ApplyShortSlow(enemy, 8 + tier, 2f);
                        if (tier >= 5) ArmorCrack(enemy, 4, 3f);
                    }
                    if (hits > 0) AddMasteryExperience(player.Myself, key);
                });
        }

        private void ApplyPaladinSeal(Character caster, PaladinArt art, int rank)
        {
            float duration = PaladinSealDuration(rank);
            paladinSeal = (caster, art, rank, Time.time + duration, caster.gameObject.scene.handle);
            if (art != PaladinArt.SealOfTheWellspring)
                KeystoneVisuals.SealInscription(caster.transform, art == PaladinArt.HallowedChalice, released: false);
        }

        private static float PaladinSealDuration(int rank) => ExtendBuff(30f + 2f * PaladinTier(rank));
        private static int ConsecrationPulses(int rank) => 4 + PaladinTier(rank) / 2;
        private static int ConsecrationSunderBonus(int rank) => 25 + rank;
        private void ResetPaladinSeals() => paladinSeal = default;
        private bool PaladinSealActive(Character caster) => caster != null && paladinSeal.Owner == caster && caster.Alive
            && paladinSeal.Expires > Time.time && paladinSeal.Scene == caster.gameObject.scene.handle && OwnPaladinArt(paladinSeal.Art);

        private static int DawnSealMeleeShare(int tier) => 24 + 3 * tier;
        private static int ChaliceHealShare(int tier) => tier >= 4 ? 12 : tier >= 1 ? 10 : 8;

        private void TriggerPaladinSeal(Character caster, Character target, int landedDamage)
        {
            if (!PaladinSealActive(caster) || landedDamage <= 0 || !IsCombatNpc(target) || Friendly(target, caster)
                || PaladinPrimary?.ThisWeaponType is not (Item.WeaponType.OneHandMelee or Item.WeaponType.TwoHandMelee))
                return;
            var seal = paladinSeal;
            int tier = PaladinTier(seal.Rank);
            var player = caster.MyStats;
            if (seal.Art == PaladinArt.SealOfDawn)
            {
                if (!PaladinTargetSurvives(target)) return;
                int power = ExpansionDamage(player, seal.Art, seal.Rank);
                int smite = Math.Min(power, Pct(landedDamage, DawnSealMeleeShare(tier)) + Pct(power, 12));
                ExpansionHit(player, target, seal.Art, smite);
            }
            else if (seal.Art == PaladinArt.SealOfTheWellspring) TryWellspringOnHit(caster, target);
            else if (seal.Art == PaladinArt.HallowedChalice
                && ExpansionHeal(caster, seal.Art, SealChaliceHealing(player, seal.Rank, landedDamage)))
                AddMasteryExperience(caster, PaladinKey(seal.Art));
        }

        private int SealChaliceHealing(Stats player, int rank, int landed) =>
            SpellHealingValue(Math.Min(Pct(player.CurrentMaxHP, 4),
                Pct(landed, ChaliceHealShare(PaladinTier(rank))) + player.Level),
                MasteryPower(PaladinKey(PaladinArt.HallowedChalice)), rank, player, false);

        private static string JudgmentName(PaladinArt art) =>
            art == PaladinArt.SealOfDawn ? "Judgment of Dawn" : art == PaladinArt.SealOfTheWellspring ? "Judgment of the Wellspring" : "Judgment of the Chalice";

        private static EnemyDebuff JudgmentMarker(PaladinArt art) =>
            art == PaladinArt.SealOfDawn ? EnemyDebuff.JudgmentOfDawn : art == PaladinArt.SealOfTheWellspring
                ? EnemyDebuff.JudgmentOfTheWellspring : EnemyDebuff.JudgmentOfTheChalice;

        private void ClearPaladinJudgment()
        {
            if (paladinJudgment.Enemy != null)
                ClearEnemyDebuff(paladinJudgment.Enemy, JudgmentMarker(paladinJudgment.Art));
            paladinJudgment = default;
        }

        private void MarkPaladinJudgment(Character caster, Character target, PaladinArt art, int rank)
        {
            if (!PaladinTargetSurvives(target)) return;
            ClearPaladinJudgment();
            int tier = PaladinTier(rank);
            int hits = art == PaladinArt.SealOfDawn ? tier >= 4 ? 2 : 1 : art == PaladinArt.SealOfTheWellspring ? WellspringJudgmentHits(rank) : tier >= 5 ? 4 : 3;
            float duration = art == PaladinArt.SealOfDawn ? 6f : 8f;
            paladinJudgment = (caster, target, art, rank, hits, Time.time + duration, 0);
            MarkEnemyDebuff(target, JudgmentMarker(art), duration, JudgmentName(art), announce: false);
        }

        private void TriggerPaladinJudgment(Character attacker, Character enemy, int landed, bool melee)
        {
            var mark = paladinJudgment;
            if (mark.Owner == null || !mark.Owner.Alive || mark.Enemy != enemy || mark.Expires <= Time.time
                || !PaladinTargetSurvives(enemy) || attacker == null || !attacker.Alive || mark.Ready > Time.time) return;
            if (mark.Art == PaladinArt.SealOfTheWellspring)
            {
                if (attacker != mark.Owner || !melee || !HasWellspringWeapon()
                    || !RestoreWellspring(attacker, WellspringMana(attacker.MyStats, mark.Rank), JudgmentName(mark.Art))) return;
                paladinJudgment.Hits--;
                paladinJudgment.Ready = Time.time + 1.5f;
                if (paladinJudgment.Hits == 0) ClearPaladinJudgment();
                return;
            }
            const PaladinArt dawn = PaladinArt.SealOfDawn;
            if (mark.Art == dawn ? attacker != mark.Owner || !melee : !Friendly(attacker, mark.Owner)
                || !Near(attacker, mark.Owner, 24f) || attacker.MyStats.CurrentHP >= attacker.MyStats.CurrentMaxHP) return;
            paladinJudgment.Hits--;
            paladinJudgment.Ready = Time.time + .6f;
            if (paladinJudgment.Hits == 0) ClearPaladinJudgment();

            var player = mark.Owner.MyStats;
            if (mark.Art == dawn)
            {
                KeystoneVisuals.PaladinImpact(PaladinArt.SealOfDawn, enemy.transform.position, .68f, secondary: false);
                int amount = Pct(ExpansionDamage(player, dawn, mark.Rank), 24 + 3 * PaladinTier(mark.Rank));
                if (ExpansionHit(player, enemy, dawn, amount) > 0)
                    ReportSpellResult(JudgmentName(dawn), $"detonates on {enemy.MyStats.MyName}.");
            }
            else if (ExpansionHeal(attacker, mark.Art, SealChaliceHealing(player, mark.Rank, landed)))
            {
                KeystoneVisuals.PaladinImpact(PaladinArt.HallowedChalice, attacker.transform.position, .68f, secondary: false);
                AddMasteryExperience(mark.Owner, PaladinKey(mark.Art));
            }
        }

        private void ReleaseJudgedSeal(Character caster, Character target)
        {
            if (!PaladinSealActive(caster)) return;
            var seal = paladinSeal;
            int tier = PaladinTier(seal.Rank);
            string name = PaladinArtName(seal.Art);
            ResetPaladinSeals();
            ClearPaladinJudgment();
            if (seal.Art == PaladinArt.SealOfDawn)
            {
                if (!PaladinTargetSurvives(target)) return;
                var player = caster.MyStats;
                int bonus = Pct(ExpansionDamage(player, seal.Art, seal.Rank), 42 + 3 * tier);
                if (ExpansionHit(player, target, seal.Art, bonus) <= 0) return;
                KeystoneVisuals.SealInscription(target.transform, chalice: false, released: true);
                if (tier >= 3 && PaladinTargetSurvives(target)) ArmorCrack(target, 3 + tier / 2, 5f);
                if (tier >= 5 && PaladinTargetSurvives(target)) MarkTierExposure(target, 6);
            }
            else if (seal.Art == PaladinArt.SealOfTheWellspring)
            {
                ReleaseWellspringJudgment(caster, target, seal.Rank);
            }
            else
            {
                ReleaseChaliceJudgment(caster, seal.Rank);
            }
            MarkPaladinJudgment(caster, target, seal.Art, seal.Rank);
            ReportSpellResult(JudgmentName(seal.Art), $"releases {name}.");
        }

        private string PaladinExpansionDescription(PaladinArt art, int rank, Stats player)
        {
            if (art == PaladinArt.SealOfTheWellspring) return WellspringDescription(rank, player);
            int t = PaladinTier(rank);
            int damage = ExpansionDamage(player, art, rank, periodic: PaladinTicks(art));
            int ward = ExpansionWardPercent(art, t);
            string text = art switch
            {
                PaladinArt.IronVigil => $"Requires a one-handed melee weapon and shield. Throw your shield for {damage} physical damage before armor, scaling with shield AC and Endurance. Ricochets to up to {1 + t / 2} nearby enemies within {6 + .3f * t:0.#}m for {42 + 3 * t}% damage."
                    + (t >= 3 ? $"\nRicochets slow enemies by {8 + t}% for 3s." : "")
                    + (t >= 4 ? "\nThe first hit generates 30% more threat." : "")
                    + (t >= 5 ? "\nThe first hit interrupts eligible spells and reduces armor by 6% for 6s." : ""),
                PaladinArt.MoonlitReach => $"Smite a distant enemy for {damage} magic damage before resistance and apply a lunar mark for {6 + t}s. Eclipse Focus can consume it."
                    + (t >= 3 ? $"\nSlows the target by {8 + t}% for 4s." : "")
                    + (t >= 5 ? "\nHitting an already marked enemy refunds 12% of the mana cost." : ""),
                PaladinArt.Judgment => $"Deliver a close-range smite for {damage} physical damage and reduce armor by {3 + t}% for {5 + t}s. A landed hit releases your active seal."
                    + (t >= 2 ? $"\nSunders a surviving target for {(t >= 4 ? 10 : 8)}s. Soluna’s Verdict +4 or Consecration can spend the mark." : "")
                    + (t >= 4 ? $"\nIf the target survives below 30% health, follow with a strike based on {8 + 2 * t}% of the landed hit." : ""),
                PaladinArt.FaithAegis => $"Ward one ally for {ward}% maximum HP. Grant +{6 + 2 * t} Magic, +{4 + t} Elemental, and +{2 + t} Poison resistance for {7 + t}s."
                    + (t >= 4 ? "\nCasting on an ally also grants you a smaller resistance buff for 6s." : ""),
                PaladinArt.EclipseFocus => $"Deal {damage} void damage before resistance. Consume a lunar or solar mark for {10 + 3 * t}% more damage."
                    + (t >= 2 ? $"\nA landed marked hit refunds {5 + 2 * t}% of the mana cost." : "")
                    + (t >= 4 ? $"\nThe next group hit against the enemy deals {3 + t}% more damage." : ""),
                PaladinArt.MeasuredMercy => $"Heal an ally for {ExpansionHealValue(player.Myself, art, rank, criticalHealth: false)} before criticals. Healing is {18 + 4 * t}% stronger below 35% health."
                    + (t >= 2 ? $"\nA rescue below 35% grants +{3 + t} Magic and Elemental resistance for {5 + t}s." : "")
                    + (t >= 5 ? $"\nA rescue also wards for {ward}% maximum HP for 5s." : ""),
                PaladinArt.Consecration => $"Consecrate a fixed patch of ground around your target or cursor. Pulses {ConsecrationPulses(rank)} times for {damage} elemental damage before resistance to up to {(t >= 4 ? 4 : 3)} enemies per pulse within {4.4f + .32f * t:0.#}m."
                    + $"\nOnce per cast, a landed pulse spends one Sunder for {ConsecrationSunderBonus(rank)}% bonus damage on that enemy."
                    + (t >= 3 ? $"\nPulses slow enemies by {8 + t}% for 2s." : "")
                    + (t >= 5 ? "\nPulses also reduce armor by 4% for 3s." : ""),
                PaladinArt.UnyieldingSentence => $"Smite an enemy for {damage} magic damage before resistance. Interrupt an eligible cast or slow the target by {9 + t * 2}% for {3 + .5f * t:0.#}s."
                    + (t >= 3 ? $"\nThe next group hit against the enemy deals {3 + t}% more damage." : ""),

                PaladinArt.SealOfDawn => $"Seal your melee weapon for {PaladinSealDuration(rank):0.#}s. Each landed melee hit smites for {DawnSealMeleeShare(t)}% of its damage plus {Pct(damage, 12):N0}, up to {damage:N0} magic damage before resistance. Only one seal can be active."
                    + $"\nJudgment of Dawn releases the seal for a {Pct(damage, 42 + 3 * t):N0}-damage smite and brands the enemy for 6s. Your next {(t >= 4 ? "two melee hits each detonate" : "melee hit detonates")} it for {Pct(damage, 24 + 3 * t):N0} magic damage."
                    + (t >= 3 ? $" The release reduces armor by {3 + t / 2}% for 5s." : "")
                    + (t >= 5 ? " The next group hit deals 6% more damage." : ""),
                _ => $"Seal your melee weapon for {PaladinSealDuration(rank):0.#}s. Each landed melee hit restores HP based on {ChaliceHealShare(t)}% of damage dealt plus caster level, capped at 4% of your max HP before healing bonuses. Only one seal can be active."
                    + $"\nJudgment of the Chalice heals you, your group, and companions within {ChaliceJudgmentRadius:0}m for {ChaliceJudgmentPercent(rank)}% of each recipient’s max HP before healing bonuses, then marks the enemy for 8s. The next {(t >= 5 ? 4 : 3)} direct hits by injured allies nearby heal their attacker."
                    + (t >= 3 ? $" The most injured ally in range also gains a {2 + t / 2}% maximum-HP ward for 5s." : "")
            };
            return text;
        }

        internal static string[] PaladinExpansionMilestones(PaladinArt art) => IsBladeArt(art) ? BladeArtMilestones(art) : IsCelestialWeaponArt(art) ? CelestialWeaponMilestones(art)
            : art == PaladinArt.SealOfTheWellspring ? WellspringMilestones()
            : IsHolyRework(art) ? HolyArtMilestones(art)
            : HasPaladinRole(art) ? PaladinRoleMilestones(art)
            : IsPaladinCapstone(art) ? CapstoneMilestones(art) : art switch
        {
            PaladinArt.Verdict => new[] { "Reduce armor and extend Stunning Strike’s Sunder.", "Spend Sunder on hit and deal bonus damage to wounded targets.", "A sundered kill refunds mana.", "Stronger criticals and a refund against sundered higher-level enemies.", "A finishing blow sends a shockwave to nearby engaged enemies." },
            PaladinArt.IronVigil => new[] { "Longer, stronger ricochet.", "Ricochet can reach a third enemy.", "Ricochets slow.", "Ricochet reaches a fourth enemy and the first hit gains threat.", "First hit interrupts eligible spells and breaks armor." },
            PaladinArt.MoonlitReach => new[] { "Extend the lunar mark.", "Extend it again.", "The hit now slows.", "Stronger slow and longer mark.", "Hitting an already marked enemy refunds mana." },
            PaladinArt.Judgment => new[] { "Stronger armor break.", "Extend the armor break and Sunder the target for 8s.", "Armor break reaches 6%.", "Sunder lasts 10s and the smite follows up against survivors below 30% health.", "Stronger finishing hit and armor break." },
            PaladinArt.FaithAegis => new[] { "Stronger ward and resists.", "Protection lasts longer.", "Further bolster resists.", "Shielding an ally shares a resistance buff with you.", "Strongest ward and resistances." },
            PaladinArt.EclipseFocus => new[] { "Larger marked hit.", "Marked hits refund mana.", "Increase the marked hit and refund.", "Expose the enemy to the next group hit.", "Stronger exposure and largest refund." },
            PaladinArt.MeasuredMercy => new[] { "Stronger critical-health healing.", "Rescues add magic and elemental resistance.", "Stronger resists and rescue healing.", "Extend the rescue buff.", "Rescues also ward the target." },
            PaladinArt.Consecration => new[] { "Wider field.", "Add a fifth pulse.", "Pulses slow enemies.", "Six pulses and up to four enemies per pulse.", "Pulses also reduce armor." },
            PaladinArt.UnyieldingSentence => new[] { "Stronger fallback slow.", "The slow lasts longer.", "Expose the enemy to the next group hit.", "Stronger exposure and slow.", "Strongest exposure and longest slow." },

            PaladinArt.SealOfDawn => new[] { "Increase melee smite damage.", "Extend the seal and strengthen the release smite.", "Judgment releases also reduce armor.", "Judgment of Dawn can detonate twice.", "Judgment exposes the enemy to the next group hit." },
            PaladinArt.HallowedChalice => new[] { "Raise the group burst to 12% max HP and on-hit healing from 8% to 10% of damage dealt.", "Extend the seal.", "Judgment also wards the healed ally.", "Raise the group burst to 14% max HP and on-hit healing to 12% of damage dealt.", "Judgment gains a fourth mark trigger." },
            _ => Array.Empty<string>()
        };
    }
}
