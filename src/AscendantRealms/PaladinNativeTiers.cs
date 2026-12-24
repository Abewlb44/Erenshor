using System;
using System.Linq;
using UnityEngine;

namespace AscendantRealms
{
    // The Paladin's own (vanilla) spells: their spell-tier perks use Sun and Moon orbs and Sunder
    // in place of the generic perks every class shares. Milestones at +2, +4, +6, +8 and +10 with the spell's Atlas node allocated.
    internal sealed partial class FusionGameplay
    {
        internal enum PaladinSpellKind { None, Celestial, Challenge, Radiance, Mending }

        private (float At, int Count) paladinChallengeCast = (-1f, 0);
        private float nextCelestialEruption, nextNativeBonusOrb;

        internal static PaladinSpellKind PaladinKindOf(Spell spell)
        {
            if (spell == null || spell.WornEffect) return PaladinSpellKind.None;
            string name = spell.SpellName ?? "";
            switch (name)
            {
                case "Lunar Madness": case "Glimpse of Truth": case "Impending Doom": case "Moonlit Frenzy":
                case "Celestial Pull": case "Celestial Pull II":
                    return PaladinSpellKind.Challenge;
                case "Glare of Soluna": case "Solar Winds": case "Spectrum": case "Theft of Vigor": case "Sunburst":
                    return PaladinSpellKind.Radiance;
                case "Minor Healing": case "Healing": case "Major Healing": case "Supreme Healing":
                    return PaladinSpellKind.Mending;
            }
            if (name.StartsWith("Aura:", StringComparison.Ordinal)) return PaladinSpellKind.None;
            return spell.TargetDamage > 0 && spell.SpellDurationInTicks == 0
                && spell.Type is Spell.SpellType.Damage or Spell.SpellType.PBAE or Spell.SpellType.AE
                ? PaladinSpellKind.Celestial : PaladinSpellKind.None;
        }

        private static string[] PaladinNativeMilestoneText(PaladinSpellKind kind) => kind switch
        {
            PaladinSpellKind.Celestial => new[]
            {
                "A landed hit keeps your orbs from fading. Hits on a Sundered enemy echo for 6%.",
                "Orb echo: 10% of the hit, plus 3% for each orb you hold or spend.",
                "Hits add a Sunder stack for 12s.",
                "Echo rises to 14% plus 4% per orb, and Sundered enemies take 10% instead of 6%.",
                "Celestial Eruption: while you hold or spend 5 Sun or 5 Moon orbs, a hit erupts for 40% to the target and 20% to up to 3 enemies within 5m (once every 6s)."
            },
            PaladinSpellKind.Challenge => new[]
            {
                "Taunting an enemy builds one extra Moon orb.",
                "The taunted enemy gains a Sunder stack for 8s.",
                "Ward yourself for 5% of your maximum health per enemy taunted by the cast (up to 15%) for 6s.",
                "The taunted enemy is exposed: your next hit on it deals 10% more.",
                "Rebuke: the taunted enemy takes 40 holy damage plus 10 per level, 50% more if it was already Sundered."
            },
            PaladinSpellKind.Radiance => new[]
            {
                "Afflicting an enemy builds one extra Sun orb.",
                "Its armor is reduced by 6% for 8s.",
                "It gains a Sunder stack for 10s.",
                "It is exposed: your next hit on it deals 8% more.",
                "Radiant Burst: 30 holy damage plus 8 per level to the enemy and up to 2 others within 4m."
            },
            PaladinSpellKind.Mending => new[]
            {
                "An effective combat heal keeps your orbs from fading.",
                "Ward the healed ally for 15% of the health restored for 6s.",
                "The ward lasts 8s and grants +5 Magic, Elemental and Poison resistance. An ally below 40% health is healed 20% more.",
                "Ward rises to 22% of the health restored.",
                "Retribution: the nearest enemy fighting the healed ally takes holy damage equal to 25% of the heal plus 5% per orb you hold. With 3 or more orbs the ward also reaches one nearby injured ally."
            },
            _ => null
        };

        private static AtlasTextSection PaladinNativeSpellMilestones(Spell spell, int rank, bool nodeOwned)
        {
            var text = PaladinNativeMilestoneText(PaladinKindOf(spell));
            return text == null ? null : KeystoneMilestoneRows(text, rank, nodeOwned);
        }

        private int PaladinEcho(Character caster, Character target, int amount, Spell spell, string label)
        {
            if (amount <= 0 || target == null || !target.Alive) return 0;
            KeystoneVisuals.Bolt(Elevated(caster), Elevated(target), PaladinGold, .11f);
            return Hit(caster, target, amount, type: GameData.DamageType.Magic, spellName: spell.SpellName + " " + label, masteryScaled: false);
        }

        // Returns true when the spell is one of the Paladin's own and its tier perks were handled here.
        private bool ApplyPaladinNativeSpellTier(Stats player, SpellEvent effect, int rank)
        {
            var kind = PaladinKindOf(effect.Spell);
            if (kind == PaladinSpellKind.None) return false;
            var caster = player.Myself;
            var target = effect.Target?.Myself;
            var spell = effect.Spell;
            if (target == null || effect.Periodic) return true;
            string name = spell.SpellName;
            switch (kind)
            {
                case PaladinSpellKind.Celestial:
                {
                    if (effect.Healing || effect.Amount <= 0 || !Engaged(target, caster) || !PaladinTargetSurvives(target)) return true;
                    nextOffensiveTier = Time.time + OffensiveTierCooldown;
                    if (ConvictionStacks > 0) conviction.Expires = Mathf.Max(conviction.Expires, Time.time + ConvictionLifetime);
                    bool judged = HasSunder(target);
                    // A Finisher has spent its orbs by now; they still count for its own perks.
                    var (sun, moon) = ConvictionOrbs;
                    if (nativeRoleFrame?.Spell == spell && nativeRoleCast.Orbs > 0) (sun, moon) = (nativeRoleCast.Sun, nativeRoleCast.Moon);
                    int held = sun + moon;
                    int percent = judged ? (rank >= 8 ? 10 : 6) : 0;
                    if (rank >= 4) percent += rank >= 8 ? 14 + 4 * held : 10 + 3 * held;
                    if (percent > 0) PaladinEcho(caster, target, Pct(effect.Amount, percent), spell, "orb echo");
                    if (rank >= 6)
                        ApplyPaladinSunder(target, 12f, name);
                    if (rank >= 10 && (sun >= MaxConviction || moon >= MaxConviction) && Time.time >= nextCelestialEruption)
                    {
                        nextCelestialEruption = Time.time + 6f;
                        KeystoneVisuals.Ring(target.transform.position, 1.6f, PaladinGold);
                        PaladinEcho(caster, target, Pct(effect.Amount, 40), spell, "celestial eruption");
                        foreach (var other in TierEnemies(caster, target.transform.position, target, 3, 5f))
                            PaladinEcho(caster, other, Pct(effect.Amount, 20), spell, "celestial eruption");
                    }
                    return true;
                }
                case PaladinSpellKind.Challenge:
                case PaladinSpellKind.Radiance:
                {
                    // Taunts and debuffs land without damage; count the landing on a living enemy.
                    if (effect.Healing && effect.Amount > 0 || !target.Alive || !IsCombatNpc(target) || Friendly(target, caster)) return true;
                    bool challenge = kind == PaladinSpellKind.Challenge;
                    // One extra orb for the whole cast, however many enemies it reaches.
                    if (Time.time >= nextNativeBonusOrb)
                    {
                        nextNativeBonusOrb = Time.time + .5f;
                        GainConviction(caster, true, challenge ? CelestialMark.Moon : CelestialMark.Sun);
                    }
                    if (challenge)
                    {
                        bool wasSundered = HasSunder(target);
                        if (rank >= 4) ApplyPaladinSunder(target, 8f, name);
                        if (rank >= 6)
                        {
                            paladinChallengeCast = Time.time - paladinChallengeCast.At < .5f
                                ? (paladinChallengeCast.At, paladinChallengeCast.Count + 1) : (Time.time, 1);
                            Ward(caster, Pct(player.CurrentMaxHP, 5 * Math.Min(3, paladinChallengeCast.Count)), 6f, spellName: name);
                        }
                        if (rank >= 8) MarkTierExposure(target, 10);
                        if (rank >= 10)
                        {
                            int rebuke = 40 + 10 * player.Level;
                            PaladinEcho(caster, target, wasSundered ? rebuke * 3 / 2 : rebuke, spell, "rebuke");
                        }
                        return true;
                    }
                    if (rank >= 4) ArmorCrack(target, 6, 8f);
                    if (rank >= 6) ApplyPaladinSunder(target, 10f, name);
                    if (rank >= 8) MarkTierExposure(target, 8);
                    if (rank >= 10)
                    {
                        int burst = 30 + 8 * player.Level;
                        KeystoneVisuals.Ring(target.transform.position, 1.2f, PaladinGold);
                        PaladinEcho(caster, target, burst, spell, "radiant burst");
                        foreach (var other in TierEnemies(caster, target.transform.position, target, 2, 4f))
                            PaladinEcho(caster, other, burst, spell, "radiant burst");
                    }
                    return true;
                }
                case PaladinSpellKind.Mending:
                {
                    if (!effect.Healing || effect.Amount <= 0 || !GameData.InCombat || !Friendly(target, caster)) return true;
                    nextSupportTier = Time.time + SupportTierCooldown;
                    if (ConvictionStacks > 0) conviction.Expires = Mathf.Max(conviction.Expires, Time.time + ConvictionLifetime);
                    if (rank >= 6 && target.MyStats.CurrentHP * 100L < target.MyStats.CurrentMaxHP * 40L)
                        Heal(target, Pct(effect.Amount, 20));
                    if (rank < 4) return true;
                    int amount = Pct(effect.Amount, rank >= 8 ? 22 : 15);
                    float duration = rank >= 6 ? 8f : 6f;
                    Ward(target, amount, duration, spellName: name);
                    if (rank >= 6) GrantRankResists(target, 5, 5, 5, duration, name);
                    if (rank >= 10)
                    {
                        if (ConvictionStacks >= 3 && Allies(caster).FirstOrDefault(other => other != target && other != null && other.Alive
                            && other.MyStats != null && Friendly(other, caster) && Near(target, other, 8f)
                            && other.MyStats.CurrentHP < other.MyStats.CurrentMaxHP) is Character ally)
                            Ward(ally, amount, duration, spellName: name);
                        var foe = EnemiesNear(caster, target.transform.position, 10f)
                            .Where(enemy => enemy != null && enemy.Alive && enemy.MyNPC != null && enemy.MyNPC.CurrentAggroTarget == target)
                            .OrderBy(enemy => (enemy.transform.position - target.transform.position).sqrMagnitude).FirstOrDefault();
                        if (foe != null) PaladinEcho(caster, foe, Pct(effect.Amount, 25 + 5 * ConvictionStacks), spell, "retribution");
                    }
                    return true;
                }
            }
            return true;
        }
    }
}
