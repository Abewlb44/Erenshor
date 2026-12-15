using System;
using System.Linq;
using UnityEngine;
using UnityEngine.AI;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private (PaladinArt Art, int Rank, int Charges, float Expires, float Ready, int Scene) paladinSeal;
#if PALADIN_FIXTURE
        private Action<PaladinArt, Character> observeExpansionHit;
#endif

        private static bool ExtendedPaladinArt(PaladinArt art) => art > PaladinArt.Dawnseal;
        private static int PaladinTier(int rank) => rank / 2;
        private static bool PaladinTicks(PaladinArt art) => art == PaladinArt.Consecration;
        private static bool PaladinHeals(PaladinArt art) =>
            art is PaladinArt.Dawnseal or PaladinArt.MeasuredMercy or PaladinArt.DawnsBlessing;
        private static GameData.DamageType PaladinElement(PaladinArt art) => art switch
        {
            PaladinArt.Verdict or PaladinArt.IronVigil or PaladinArt.Judgment => GameData.DamageType.Physical,
            PaladinArt.Consecration or PaladinArt.Daybreak => GameData.DamageType.Elemental,
            PaladinArt.EclipseFocus => GameData.DamageType.Void,
            _ => GameData.DamageType.Magic
        };

        internal static bool IsPaladinFire(Spell spell) =>
            DecodePaladin(spell?.Id, PaladinSpellPrefix, out var art) && art is PaladinArt.Consecration or PaladinArt.Daybreak;

        private static bool ExpansionTarget(Stats player, PaladinArt art, Character choice, out Character target)
        {
            target = player.Myself;
            if (art is PaladinArt.Consecration or PaladinArt.StandTheLine or PaladinArt.GraceUnderPressure
                or PaladinArt.SealOfDawn or PaladinArt.HallowedChalice) return true;
            bool friendly = art is PaladinArt.FaithAegis or PaladinArt.MeasuredMercy or PaladinArt.EnduringWard
                or PaladinArt.DawnsBlessing or PaladinArt.AstralOrder;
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
                PaladinArt.IronVigil => 2500,
                PaladinArt.MoonlitReach => 4100,
                PaladinArt.Judgment => 4500,
                PaladinArt.EclipseFocus => 3450,
                PaladinArt.Consecration => 650,
                PaladinArt.UnyieldingSentence => 3750,
                PaladinArt.Daybreak => 2850,
                PaladinArt.SealOfDawn => 620,
                _ => 0
            };
            if (budget == 0) return 0;
            var spell = PaladinSpell(art);
            float flat = MasteryBonus(MasteryPower(PaladinKey(art)), healing: false, periodic: periodic);
            bool physical = spell.MyDamageType == GameData.DamageType.Physical;
            if (physical) flat += PhysicalSpellFlat(player, periodic);
            float baseDamage = budget * Mathf.Clamp(player.Level, 1, 35) / 35f + flat;
            var (general, specific) = WorldrootGameplay.SpellDamageModifiers(player, spell, periodic);
            float physicalMultiplier = physical ? 1f + WorldrootGameplay.PhysicalDamagePercent(player) / 100f : 1f;
            return Mathf.Max(1, Mathf.RoundToInt(RankedDamage(baseDamage, rank) * share * physicalMultiplier
                * (1f + general / 100f) * (1f + specific / 100f) * (1f + RebirthBonuses.DamagePercent(player) / 100f)));
        }

        private int ExpansionHit(Stats player, Character enemy, PaladinArt art, int amount,
            KeystoneResonanceCast resonance = null, bool periodic = false, bool award = true)
        {
            var caster = player.Myself;
            var element = PaladinElement(art);
            string key = PaladinKey(art), name = PaladinArtName(art);
            float critical = RollKeystoneDamageCritical(caster, periodic);
            int dealt = Hit(caster, enemy, Mathf.RoundToInt(amount * critical), canOpen: true,
                type: element, spellName: name, periodic: periodic, masteryScaled: false);
            ConsiderKeystoneResonance(resonance, caster, enemy, dealt, element);
            if (dealt <= 0) return 0;
#if PALADIN_FIXTURE
            observeExpansionHit?.Invoke(art, enemy);
#endif
            RecordSpellDamage(key, enemy, dealt, periodic);
            if (award) AddMasteryExperience(caster, key);
            PresentKeystoneHit(enemy, AccentForHit(14, Technique.Quake, element), periodic, critical > 1f);
            return dealt;
        }

        private static int ExpansionWardPercent(PaladinArt art, int tier) => art switch
        {
            PaladinArt.FaithAegis => 11 + tier,
            PaladinArt.EnduringWard => 16 + tier,
            PaladinArt.GraceUnderPressure => 5 + tier,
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

        private bool ExpansionHeal(Character ally, PaladinArt art, int amount)
        {
            int before = ally.MyStats.CurrentHP;
            var caster = GameData.PlayerStats.Myself;
            float critical = HealingCriticals.Roll(caster, nativeHealingAscension: true);
            if (!Heal(ally, Mathf.RoundToInt(amount * critical))) return false;
            int restored = ally.MyStats.CurrentHP - before;
            string key = PaladinKey(art), name = PaladinArtName(art);
            RecordSpellHealing(key, restored, false);
            RecordMeter(key, name, restored, true);
            ReportSpellResult(name, $"heals {ally.MyStats.MyName} for {restored} HP.");
            return true;
        }

        private void ReleasePaladinExpansion(Stats player, Character target, PaladinArt art, int rank, int mana, Vector3? ground)
        {
            var caster = player.Myself;
            int tier = PaladinTier(rank);
            string key = PaladinKey(art), name = PaladinArtName(art);
            if (art is PaladinArt.SealOfDawn or PaladinArt.HallowedChalice)
            {
                ApplyPaladinSeal(caster, art, rank);
                return;
            }
            if (art == PaladinArt.Consecration)
            {
                CastConsecration(player, ground ?? target.transform.position, rank);
                return;
            }
            PlayKeystoneAccent(IsPaladinAttack(art) ? Technique.Quake : Technique.Grove, target.transform.position, charge: false);
            if (IsPaladinAttack(art))
            {
                CastPaladinStrike(player, target, art, rank, mana);
                return;
            }

            var nearby = Allies(caster).Where(ally => ally != null && ally.Alive && ally.MyStats != null
                && Near(ally, target, 8f) && Visible(ally)).Append(target).Distinct()
                .OrderBy(ally => ally == target ? -1f : (float)ally.MyStats.CurrentHP / ally.MyStats.CurrentMaxHP);
            KeystoneVisuals.RecipientBloom(target.transform);
            switch (art)
            {
                case PaladinArt.StandTheLine:
                    KeystoneVisuals.Wave(caster.transform.position, 6f, PaladinGold, .12f, .8f);
                    foreach (var ally in nearby.Take(ExpansionAllyCount(tier)))
                    {
                        FortifyRank(ally, 5 + tier, 7f + tier, 8 + 2 * tier, defenseKey: key);
                        if (tier >= 3) ExpansionWard(ally, art, tier, 5f);
                    }
                    break;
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
                        if (injured && tier >= 2) GrantRankResists(target, 3 + tier, 3 + tier, 0, 5f + tier, name);
                        if (injured && tier >= 5) ExpansionWard(target, art, tier, 5f);
                    }
                    break;
                case PaladinArt.EnduringWard:
                    ExpansionWard(target, art, tier, 9f + tier);
                    if (tier >= 2) FortifyRank(target, 0, 8f + tier, 8 + 2 * tier, defenseKey: key);
                    if (tier >= 5 && target != caster) Ward(caster, Pct(player.CurrentMaxHP, 5), 6f, spellName: name);
                    break;
                case PaladinArt.DawnsBlessing:
                    bool restored = false;
                    foreach (var ally in nearby.Take(ExpansionAllyCount(tier)))
                    {
                        restored |= ExpansionHeal(ally, art, ExpansionHealValue(ally, art, rank));
                        if (tier >= 3) GrantRankResists(ally, 0, 4 + tier, 3 + tier, 5f + tier, name);
                    }
                    if (restored) AddMasteryExperience(caster, key);
                    break;
                case PaladinArt.GraceUnderPressure:
                    foreach (var ally in nearby.Where(ally => ally.MyStats.CurrentHP <= ally.MyStats.CurrentMaxHP * (.65f + .035f * tier))
                        .Take(ExpansionAllyCount(tier)))
                    {
                        ExpansionWard(ally, art, tier, 5f + tier);
                        if (tier >= 3) GrantRankResists(ally, 3 + tier, 3 + tier, 0, 5f + tier, name);
                    }
                    break;
                case PaladinArt.AstralOrder:
                    int reserve = Math.Min(Pct(target.MyStats.GetCurrentMaxMana(), 4 + tier),
                        40 + 7 * player.Level + 12 * tier + Mathf.RoundToInt(MasteryPower(key)));
                    int targetMana = Math.Min(reserve, target == caster ? Pct(mana, 65) : reserve);
                    int restoredMana = RestoreMana(target.MyStats, targetMana, name);
                    if (tier >= 3 && target != caster) restoredMana += RestoreMana(player, Math.Min(Pct(reserve, 40), Pct(mana, 35)), name);
                    if (restoredMana > 0) AddMasteryExperience(caster, key);
                    if (tier >= 5) GrantRankResists(target, 8, 4, 0, 8f, name);
                    break;
            }
        }

        private void CastPaladinStrike(Stats player, Character target, PaladinArt art, int rank, int mana)
        {
            var caster = player.Myself;
            int tier = PaladinTier(rank);
            string key = PaladinKey(art), name = PaladinArtName(art);
            var resonance = BeginKeystoneResonance(player, key, name);
            Color color = art is PaladinArt.IronVigil or PaladinArt.MoonlitReach or PaladinArt.EclipseFocus ? PaladinSilver : PaladinGold;
            KeystoneVisuals.Bolt(Elevated(caster), Elevated(target), color, art == PaladinArt.IronVigil ? .2f : .09f);
            KeystoneVisuals.Wave(target.transform.position, art == PaladinArt.Daybreak ? 4.5f : 1.4f, color, .09f, .40f);
            bool marked = HasPaladinMark(target);
            float share = art == PaladinArt.EclipseFocus && marked ? 1.10f + .03f * tier : 1f;
            int dealt = ExpansionHit(player, target, art, ExpansionDamage(player, art, rank, share), resonance);
            if (dealt <= 0) return;
            switch (art)
            {
                case PaladinArt.IronVigil:
                    var from = target;
                    foreach (var neighbor in EnemiesNear(caster, target.transform.position, 6f + .3f * tier)
                        .Where(enemy => enemy != target).Take(1 + tier / 2))
                    {
                        KeystoneVisuals.Bolt(Elevated(from), Elevated(neighbor), color, .14f);
                        from = neighbor;
                        if (ExpansionHit(player, neighbor, art, ExpansionDamage(player, art, rank, .42f + .03f * tier),
                                resonance, award: false) > 0 && tier >= 3)
                            ApplyShortSlow(neighbor, 8 + tier, 3f);
                    }
                    if (tier >= 5) TryTierInterrupt(caster, target);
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
                case PaladinArt.Daybreak:
                    foreach (var enemy in TierEnemies(caster, target.transform.position, target, 1 + tier / 2, 4.5f + .3f * tier))
                        if (ExpansionHit(player, enemy, art, ExpansionDamage(player, art, rank, .44f + .03f * tier),
                            resonance, award: false) > 0 && tier >= 3) ArmorCrack(enemy, 3 + tier / 2, 5f);
                    if (tier >= 5) ArmorCrack(target, 6, 6f);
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
            PlayKeystoneAccent(Technique.Quake, center, charge: false);
            KeystoneVisuals.PaladinGroundSeal(center, radius, PaladinGold, 1.2f * pulses);
            bool spentSunder = false;
            for (int pulse = 0; pulse < pulses; pulse++)
                Schedule(player, .15f + pulse * 1.2f, () =>
                {
                    if (!OwnPaladinArt(art)) return;
                    KeystoneVisuals.Wave(center, radius, PaladinGold, .10f, .75f);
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
            int charges = PaladinSealCharges(rank);
            float duration = PaladinSealDuration(rank);
            paladinSeal = (art, rank, charges, Time.time + duration, 0, caster.gameObject.scene.handle);
            KeystoneVisuals.Ring(caster.transform.position, 2.2f, PaladinGold);
            PlayKeystoneAccent(Technique.Grove, caster.transform.position, charge: false);
        }

        private static int ExpansionAllyCount(int tier) => 2 + tier / 2;
        private static int PaladinSealCharges(int rank) => 2 + (PaladinTier(rank) + 1) / 2;
        private static float PaladinSealDuration(int rank) => ExtendBuff(13f + PaladinTier(rank));
        private static int ConsecrationPulses(int rank) => 4 + PaladinTier(rank) / 2;
        private static int ConsecrationSunderBonus(int rank) => 25 + rank;
        private void ResetPaladinSeals() => paladinSeal = default;
        private bool PaladinSealActive(Character caster) => caster != null && paladinSeal.Charges > 0
            && paladinSeal.Expires > Time.time && paladinSeal.Scene == caster.gameObject.scene.handle && OwnPaladinArt(paladinSeal.Art);

        private void SpendPaladinSeal(Character caster, Character target, bool healing)
        {
            var seal = paladinSeal;
            if (!PaladinSealActive(caster) || seal.Ready > Time.time
                || target != caster && !Visible(target) || healing && !Friendly(target, caster)
                || !healing && (!target.Alive || !CanOpenAgainst(target, caster))) return;
            if (healing != (seal.Art == PaladinArt.HallowedChalice)) return;
            int tier = PaladinTier(seal.Rank);
            string key = PaladinKey(seal.Art), name = PaladinArtName(seal.Art);
            paladinSeal = (seal.Art, seal.Rank, seal.Charges - 1, seal.Expires, Time.time + 2.5f, seal.Scene);
            if (healing)
            {
                int restored = RestoreMana(caster.MyStats, Math.Min(Pct(caster.MyStats.GetCurrentMaxMana(), 1 + tier / 2),
                    35 + 8 * caster.MyStats.Level), name);
                if (tier >= 3) Ward(target, Pct(target.MyStats.CurrentMaxHP, 2 + tier / 2), 5f, spellName: name);
                if (tier >= 5 && target != caster) RestoreMana(target.MyStats, restored / 2, name);
                if (restored > 0) AddMasteryExperience(caster, key);
            }
            else if (ExpansionHit(caster.MyStats, target, seal.Art, ExpansionDamage(caster.MyStats, seal.Art, seal.Rank)) > 0)
            {
                if (tier >= 3) ArmorCrack(target, 3 + tier / 2, 5f);
                if (tier >= 5) MarkTierExposure(target, 6);
            }
        }

        private string PaladinExpansionDescription(PaladinArt art, int rank, Stats player)
        {
            int t = PaladinTier(rank);
            int damage = ExpansionDamage(player, art, rank, periodic: PaladinTicks(art));
            int ward = ExpansionWardPercent(art, t);
            string text = art switch
            {
                PaladinArt.IronVigil => $"Throw your shield for {damage} physical damage before armor. Ricochets to up to {1 + t / 2} nearby enemies within {6 + .3f * t:0.#}m for {42 + 3 * t}% damage."
                    + (t >= 3 ? $"\nRicochets slow enemies by {8 + t}% for 3s." : "")
                    + (t >= 5 ? "\nThe first hit interrupts eligible spells." : ""),
                PaladinArt.StandTheLine => $"Fortify yourself and nearby allies, up to {ExpansionAllyCount(t)} total, for +{5 + t}% and +{ArmorBuffPreview(8 + 2 * t, PaladinKey(art))} flat AC for {7 + t}s."
                    + (t >= 3 ? $"\nAlso wards each ally for {ward}% maximum HP for 5s." : ""),
                PaladinArt.MoonlitReach => $"Smite a distant enemy for {damage} magic damage before resistance and apply a lunar mark for {6 + t}s. Syzygy and Eclipse Focus can consume it."
                    + (t >= 3 ? $"\nSlows the target by {8 + t}% for 4s." : "")
                    + (t >= 5 ? "\nHitting an already marked enemy refunds 12% of the mana cost." : ""),
                PaladinArt.Judgment => $"Deliver a close-range smite for {damage} physical damage and reduce armor by {3 + t}% for {5 + t}s."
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
                PaladinArt.EnduringWard => $"Ward one ally for {ward}% maximum HP for {9 + t}s."
                    + (t >= 2 ? $"\nAlso grants +{ArmorBuffPreview(8 + 2 * t, PaladinKey(art))} AC for {8 + t}s." : "")
                    + (t >= 5 ? "\nWarding someone else gives you a 5% maximum-HP ward for 6s." : ""),
                PaladinArt.UnyieldingSentence => $"Smite an enemy for {damage} magic damage before resistance. Interrupt an eligible cast or slow the target by {9 + t * 2}% for {3 + .5f * t:0.#}s."
                    + (t >= 3 ? $"\nThe next group hit against the enemy deals {3 + t}% more damage." : ""),
                PaladinArt.DawnsBlessing => $"Heal up to {ExpansionAllyCount(t)} allies near the chosen target for {ExpansionHealValue(player.Myself, art, rank)} each before criticals."
                    + (t >= 3 ? $"\nAlso grants +{4 + t} Elemental and +{3 + t} Poison resistance for {5 + t}s." : ""),
                PaladinArt.GraceUnderPressure => $"Ward up to {ExpansionAllyCount(t)} allies within 8m who are below {65 + 3.5f * t:0.#}% health. Absorbs {ward}% of each ally’s maximum HP for {5 + t}s."
                    + (t >= 3 ? $"\nAlso grants +{3 + t} Magic and Elemental resistance for {5 + t}s." : ""),
                PaladinArt.AstralOrder => $"Restore up to {4 + t}% of one ally’s maximum mana, limited by your level and mastery. Self-casts return up to 65% of their cost."
                    + (t >= 3 ? "\nCasting on an ally also returns 40% of the spell’s mana budget to you, up to 35% of the cast cost." : "")
                    + (t >= 5 ? "\nGrants the recipient +8 Magic and +4 Elemental resistance for 8s." : ""),
                PaladinArt.Daybreak => $"Hammer one enemy for {damage} elemental damage before resistance. Smoldering fragments hit up to {1 + t / 2} engaged neighbors within {4.5f + .3f * t:0.#}m for {44 + 3 * t}% damage."
                    + (t >= 3 ? $"\nFragments reduce armor by {3 + t / 2}% for 5s." : "")
                    + (t >= 5 ? "\nThe main hit reduces armor by 6% for 6s." : ""),
                PaladinArt.SealOfDawn => $"Apply an exclusive seal for {PaladinSealDuration(rank):0.#}s. Up to {PaladinSealCharges(rank)} successful native spell or combat skill hits trigger a {damage}-damage magic smite before resistance. Once every 2.5s."
                    + (t >= 3 ? $"\nSmite reduces armor by {3 + t / 2}% for 5s." : "")
                    + (t >= 5 ? "\nThe next group hit against the enemy deals 6% more damage." : ""),
                _ => $"Apply an exclusive seal for {PaladinSealDuration(rank):0.#}s. Up to {PaladinSealCharges(rank)} effective native direct heals return up to {1 + t / 2}% of your maximum mana. Once every 2.5s."
                    + (t >= 3 ? $"\nThe healed ally also gains a {2 + t / 2}% maximum-HP ward for 5s." : "")
                    + (t >= 5 ? "\nWhen you heal someone else, they receive half the mana you recovered." : "")
            };
            return text;
        }

        internal static string[] PaladinExpansionMilestones(PaladinArt art) => art switch
        {
            PaladinArt.IronVigil => new[] { "Longer, stronger ricochet.", "Ricochet can reach a third enemy.", "Ricochets slow.", "Ricochet can reach a fourth enemy.", "First hit interrupts eligible spells." },
            PaladinArt.StandTheLine => new[] { "Stronger and longer armor.", "Protect a third ally.", "Add a ward to protected allies.", "Protect a fourth ally.", "Strongest armor and wards, with the longest duration." },
            PaladinArt.MoonlitReach => new[] { "Extend the lunar mark.", "Extend it again.", "The hit now slows.", "Stronger slow and longer mark.", "Hitting an already marked enemy refunds mana." },
            PaladinArt.Judgment => new[] { "Stronger armor break.", "Extend the armor break and Sunder the target for 8s.", "Armor break reaches 6%.", "Sunder lasts 10s and the smite follows up against survivors below 30% health.", "Stronger finishing hit and armor break." },
            PaladinArt.FaithAegis => new[] { "Stronger ward and resists.", "Protection lasts longer.", "Further bolster resists.", "Shielding an ally shares a resistance buff with you.", "Strongest ward and resistances." },
            PaladinArt.EclipseFocus => new[] { "Larger marked hit.", "Marked hits refund mana.", "Increase the marked hit and refund.", "Expose the enemy to the next group hit.", "Stronger exposure and largest refund." },
            PaladinArt.MeasuredMercy => new[] { "Stronger critical-health healing.", "Rescues add magic and elemental resistance.", "Stronger resists and rescue healing.", "Extend the rescue buff.", "Rescues also ward the target." },
            PaladinArt.Consecration => new[] { "Wider field.", "Add a fifth pulse.", "Pulses slow enemies.", "Six pulses and up to four enemies per pulse.", "Pulses also reduce armor." },
            PaladinArt.EnduringWard => new[] { "Stronger, longer ward.", "The ward grants flat AC.", "Stronger and longer AC.", "More absorption and AC.", "Warding an ally also wards you." },
            PaladinArt.UnyieldingSentence => new[] { "Stronger fallback slow.", "The slow lasts longer.", "Expose the enemy to the next group hit.", "Stronger exposure and slow.", "Strongest exposure and longest slow." },
            PaladinArt.DawnsBlessing => new[] { "Fusion increases each ally's healing.", "Heal a third ally.", "Grant elemental and poison resistance.", "Heal a fourth ally.", "Strongest and longest resistance buff." },
            PaladinArt.GraceUnderPressure => new[] { "Higher rescue threshold and larger ward.", "Rescue a third ally.", "Wards add magic and elemental resistance.", "Rescue a fourth ally.", "Highest rescue threshold with the longest protection." },
            PaladinArt.AstralOrder => new[] { "Raise the mana budget and recovery rate.", "Raise both again.", "Restoring ally mana returns some to you.", "Raise the ally and caster budgets.", "Also grant magic and elemental resistance." },
            PaladinArt.Daybreak => new[] { "Wider and stronger fragments.", "Fragments reach a third enemy.", "Fragments reduce armor.", "Fragments reach a fourth enemy.", "The main hammer hit also reduces armor." },
            PaladinArt.SealOfDawn => new[] { "Add a third charge.", "Extend the seal.", "Add a fourth charge and reduce enemy armor.", "Extend the seal again.", "Add a fifth charge and expose the enemy to the next group hit." },
            PaladinArt.HallowedChalice => new[] { "Add a third charge.", "Restore more mana.", "Add a fourth charge and ward healed allies.", "Restore more mana and improve the ward.", "Add a fifth charge and share mana with healed allies." },
            _ => Array.Empty<string>()
        };
    }
}
