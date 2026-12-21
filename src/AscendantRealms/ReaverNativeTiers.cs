using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace AscendantRealms
{
    // The Reaver's own (vanilla) spells: their spell-tier perks feed the Reaver's Corruption and Souls and spend them for damage,
    // in place of the generic perks every class shares. Milestones at +2, +4, +6, +8 and +10 with the spell's Atlas node allocated.
    internal sealed partial class FusionGameplay
    {
        internal enum ReaverSpellKind { None, Nuke, Drain, Mutual, Blight, Dread, Offering, Suffering, Hex }

        private readonly Dictionary<Character, (Spell Spell, float Until, int Rank, Vector3 Seen)> reaverBlighted =
            new Dictionary<Character, (Spell, float, int, Vector3)>();
        private readonly Dictionary<string, float> reaverSoulGates = new Dictionary<string, float>(StringComparer.Ordinal);

        internal static ReaverSpellKind ReaverKindOf(Spell spell)
        {
            if (spell == null || spell.WornEffect) return ReaverSpellKind.None;
            string name = spell.SpellName ?? "", line = spell.Line.ToString();
            if (name.StartsWith("Aura:", StringComparison.Ordinal)) return ReaverSpellKind.None;
            if (line == "Reav_Fear") return ReaverSpellKind.Dread;
            if (line == "Reav_Suffering") return ReaverSpellKind.Suffering;
            if (name.StartsWith("Dark ", StringComparison.Ordinal) && spell.Type == Spell.SpellType.Heal || name == "Emit Vitae")
                return ReaverSpellKind.Offering;
            if (spell.Lifetap || name == "Theft of Life" || name == "Soul Tap" || name == "Devour") return ReaverSpellKind.Drain;
            if (name.StartsWith("Mutual ", StringComparison.Ordinal)) return ReaverSpellKind.Mutual;
            if (spell.Type == Spell.SpellType.Damage && spell.MyDamageType == GameData.DamageType.Void) return ReaverSpellKind.Nuke;
            if (spell.SpellDurationInTicks > 0 && spell.TargetDamage > 0) return ReaverSpellKind.Blight;
            if (name == "Atonic Howl" || name == "Sivakaya's Dismay"
                || spell.Type == Spell.SpellType.StatusEffect && spell.TargetDamage == 0) return ReaverSpellKind.Hex;
            return ReaverSpellKind.None;
        }

        private static string[] ReaverNativeMilestoneText(ReaverSpellKind kind) => kind switch
        {
            ReaverSpellKind.Nuke => new[]
            {
                "A landed hit Corrupts the target (1 stack).",
                "Void echo: 10% of the hit, plus 4% for each Corruption on the target.",
                "Corrupts for 2 stacks. Hitting a target that already had 3 or more stacks gives you 1 Soul.",
                "Echo rises to 14% plus 5% per Corruption.",
                "At 5 Corruption the hit consumes every stack in a Void Collapse: 50% of the hit to the target and 25% to up to 3 enemies within 5m."
            },
            ReaverSpellKind.Drain => new[]
            {
                "A landed drain Corrupts the target (1 stack).",
                "Each Soul you hold adds 3% of the drain as void damage, and heals you for as much.",
                "Draining a target at or below 35% health gives you 1 Soul.",
                "4% per Soul held. Healing past full health becomes a ward (up to 10% of your maximum health, 6s).",
                "Consumes the target's Corruption: each stack adds a further 10% of the drain to the damage and the heal."
            },
            ReaverSpellKind.Mutual => new[]
            {
                "A landed hit Corrupts the target (2 stacks).",
                "Shared agony: a void echo for 5% of the hit for every 10% of your missing health.",
                "Gives you 1 Soul.",
                "The echo also strikes the nearest other enemy within 6m for half.",
                "Echo rises to 7% per 10% missing health, and you heal for 15% of the echo damage."
            },
            ReaverSpellKind.Blight => new[]
            {
                "Each tick has a 35% chance to Corrupt the target (1 stack).",
                "Each tick deals 3% more for every Corruption on the target, as bonus damage.",
                "If the target dies afflicted, you gain 1 Soul and the nearest enemy within 8m is Corrupted (2 stacks).",
                "5% per Corruption, and the Corruption chance rises to 60%.",
                "At 5 Corruption each tick ruptures for 20% of the tick against the target and up to 2 enemies within 4m."
            },
            ReaverSpellKind.Dread => new[]
            {
                "The terrified target is Corrupted (2 stacks).",
                "The target is exposed: your next hit on it deals 8% more.",
                "Gives you 1 Soul.",
                "Up to 2 other enemies within 6m are Corrupted (1 stack) and slowed by 15% for 4s.",
                "Consumes the target's Corruption in a Terror Burst: 30 void damage plus 8 per level for each stack."
            },
            ReaverSpellKind.Offering => new[]
            {
                "Cast in combat, gives you 1 Soul.",
                "Ward yourself for 4% of your maximum health for 6s.",
                "Every enemy fighting you within 8m is Corrupted (1 stack).",
                "The ward rises to 7% of your maximum health.",
                "Gives you 2 Souls instead, and restores 1% of your maximum mana for each Soul you hold."
            },
            ReaverSpellKind.Suffering => new[]
            {
                "Cast in combat, gives you 1 Soul.",
                "Ward yourself for 5% of your maximum health for 8s.",
                "Gain 10% armor for 10s.",
                "Gives you 2 Souls instead.",
                "Gain +10 magic, elemental and poison resistance for 10s, and every enemy fighting you within 8m is Corrupted (1 stack)."
            },
            ReaverSpellKind.Hex => new[]
            {
                "Each enemy affected is Corrupted (1 stack).",
                "Reduce their armor by 5% for 8s.",
                "Gives you 1 Soul per cast.",
                "Corrupts for 2 stacks.",
                "Each enemy affected is exposed: your next hit on it deals 8% more."
            },
            _ => null
        };

        private static AtlasTextSection ReaverNativeSpellMilestones(Spell spell, int rank, bool nodeOwned)
        {
            var text = ReaverNativeMilestoneText(ReaverKindOf(spell));
            if (text == null) return null;
            return KeystoneMilestoneRows(text, rank, nodeOwned);
        }

        private bool ReaverSoulGate(Spell spell, float seconds = 1f)
        {
            string key = SpellKey(spell);
            if (reaverSoulGates.TryGetValue(key, out float until) && until > Time.time) return false;
            reaverSoulGates[key] = Time.time + seconds;
            return true;
        }

        private int ReaverEcho(Character caster, Character target, int amount, Spell spell, string label)
        {
            if (amount <= 0 || target == null || !target.Alive) return 0;
            KeystoneVisuals.Bolt(Elevated(caster), Elevated(target), VoidViolet, .09f);
            return Hit(caster, target, amount, type: GameData.DamageType.Void, spellName: spell.SpellName + " " + label, masteryScaled: false);
        }

        // Returns true when the spell is one of the Reaver's own and its tier perks were handled here.
        private bool ApplyReaverNativeSpellTier(Stats player, SpellEvent effect, int rank)
        {
            var kind = ReaverKindOf(effect.Spell);
            if (kind == ReaverSpellKind.None) return false;
            var caster = player.Myself;
            var target = effect.Target?.Myself;
            if (target == null) return true;
            var spell = effect.Spell;
            switch (kind)
            {
                case ReaverSpellKind.Nuke:
                {
                    if (effect.Periodic || effect.Healing || effect.Amount <= 0 || !Engaged(target, caster)) return true;
                    int before = CorruptionOn(target);
                    if (rank >= 10 && before >= MaxCorruption)
                    {
                        ConsumeCorruption(target);
                        KeystoneVisuals.Ring(target.transform.position, 1.6f, VoidViolet);
                        ReaverEcho(caster, target, Pct(effect.Amount, 50), spell, "void collapse");
                        foreach (var other in TierEnemies(caster, target.transform.position, target, 3, 5f))
                            ReaverEcho(caster, other, Pct(effect.Amount, 25), spell, "void collapse");
                        return true;
                    }
                    if (rank >= 4)
                        ReaverEcho(caster, target, Pct(effect.Amount, rank >= 8 ? 14 + 5 * before : 10 + 4 * before), spell, "void echo");
                    Corrupt(target, rank >= 6 ? 2 : 1);
                    if (rank >= 6 && before >= 3) GainSouls(1);
                    return true;
                }
                case ReaverSpellKind.Drain:
                {
                    if (effect.Periodic || effect.Healing || effect.Amount <= 0 || !Engaged(target, caster)) return true;
                    int percent = rank >= 4 ? reaverSouls * (rank >= 8 ? 4 : 3) : 0;
                    if (rank >= 10) percent += 10 * ConsumeCorruption(target);
                    if (percent > 0)
                    {
                        int dealt = ReaverEcho(caster, target, Pct(effect.Amount, percent), spell, "soul drain");
                        if (dealt > 0)
                            Heal(caster, dealt, fromDamage: true, damageHealLabel: "Soul Drain", onOverheal: rank >= 8
                                ? over => Ward(caster, Math.Min(over, Pct(player.CurrentMaxHP, 10)), 6f, spellName: spell.SpellName)
                                : (Action<int>)null);
                    }
                    if (rank < 10 || CorruptionOn(target) == 0) Corrupt(target, 1);
                    if (rank >= 6 && effect.Target.CurrentHP * 100L <= effect.Target.CurrentMaxHP * 35L && ReaverSoulGate(spell)) GainSouls(1);
                    return true;
                }
                case ReaverSpellKind.Mutual:
                {
                    if (effect.Periodic || effect.Healing || effect.Amount <= 0 || !Engaged(target, caster)) return true;
                    Corrupt(target, 2);
                    int missingTenths = Mathf.Clamp((int)((player.CurrentMaxHP - player.CurrentHP) * 10L / Math.Max(1, player.CurrentMaxHP)), 0, 9);
                    if (rank >= 4 && missingTenths > 0)
                    {
                        int unusedTenths = Mathf.Clamp((int)((player.CurrentMaxHP - player.CurrentHP) * 10L / Math.Max(1, player.CurrentMaxHP)), 0, 9);
                        int echo = Pct(effect.Amount, missingTenths * (rank >= 10 ? 7 : 5));
                        int dealt = ReaverEcho(caster, target, echo, spell, "shared agony");
                        if (rank >= 8 && echo > 0 && TierEnemies(caster, target.transform.position, target, 1, 6f).FirstOrDefault() is Character other)
                            dealt += ReaverEcho(caster, other, echo / 2, spell, "shared agony");
                        if (rank >= 10 && dealt > 0) Heal(caster, Pct(dealt, 15), fromDamage: true, damageHealLabel: "Shared Agony");
                    }
                    if (rank >= 6) GainSouls(1);
                    return true;
                }
                case ReaverSpellKind.Blight:
                {
                    if (!effect.Periodic || effect.Healing || effect.Amount <= 0 || !Engaged(target, caster)) return true;
                    int stacks = CorruptionOn(target);
                    reaverBlighted[target] = (spell, Time.time + 8f, rank, target.transform.position);
                    if (rank >= 4 && stacks > 0)
                        Hit(caster, target, Pct(effect.Amount, stacks * (rank >= 8 ? 5 : 3)), type: GameData.DamageType.Void,
                            spellName: spell.SpellName + " corruption", periodic: true, masteryScaled: false);
                    if (rank >= 10 && stacks >= MaxCorruption)
                    {
                        KeystoneParticles.Emit(target.transform.position + Vector3.up * .5f, VoidViolet, KeystoneParticles.Motion.Embers, 7, .6f, .45f);
                        ReaverEcho(caster, target, Pct(effect.Amount, 20), spell, "rupture");
                        foreach (var other in TierEnemies(caster, target.transform.position, target, 2, 4f))
                            ReaverEcho(caster, other, Pct(effect.Amount, 20), spell, "rupture");
                    }
                    if (UnityEngine.Random.value < (rank >= 8 ? .60f : .35f)) Corrupt(target, 1);
                    return true;
                }
                case ReaverSpellKind.Dread:
                {
                    // The fear lands as an applied status (no damage) on a living enemy.
                    if (effect.Amount > 0 || !target.Alive || !IsCombatNpc(target) || Friendly(target, caster)) return true;
                    if (rank >= 10 && CorruptionOn(target) > 0)
                    {
                        int stacks = ConsumeCorruption(target);
                        ReaverEcho(caster, target, stacks * (30 + 8 * player.Level), spell, "terror burst");
                    }
                    Corrupt(target, 2);
                    if (rank >= 4) MarkTierExposure(target, 8);
                    if (rank >= 6 && ReaverSoulGate(spell)) GainSouls(1);
                    if (rank >= 8)
                        foreach (var other in TierEnemies(caster, target.transform.position, target, 2, 6f))
                        {
                            Corrupt(other, 1);
                            ApplyShortSlow(other, 15, 4f);
                        }
                    return true;
                }
                case ReaverSpellKind.Hex:
                {
                    if (!target.Alive || !IsCombatNpc(target) || Friendly(target, caster)) return true;
                    Corrupt(target, rank >= 8 ? 2 : 1);
                    if (rank >= 4) ArmorCrack(target, 5, 8f);
                    if (rank >= 6 && ReaverSoulGate(spell)) GainSouls(1);
                    if (rank >= 10) MarkTierExposure(target, 8);
                    return true;
                }
                case ReaverSpellKind.Offering:
                case ReaverSpellKind.Suffering:
                {
                    if (!GameData.InCombat || !ReaverSoulGate(spell, 2f)) return true;
                    bool offering = kind == ReaverSpellKind.Offering;
                    GainSouls(rank >= (offering ? 10 : 8) ? 2 : 1);
                    if (rank >= 4)
                        Ward(caster, Pct(player.CurrentMaxHP, offering ? (rank >= 8 ? 7 : 4) : 5), offering ? 6f : 8f, spellName: spell.SpellName);
                    if (!offering && rank >= 6) FortifyRank(caster, 10, 10f);
                    if (!offering && rank >= 10) GrantRankResists(caster, 10, 10, 10, 10f, spell.SpellName);
                    if (offering && rank >= 10)
                        RestoreMana(player, Pct(player.GetCurrentMaxMana(), reaverSouls), spell.SpellName);
                    if (offering ? rank >= 6 : rank >= 10)
                        foreach (var enemy in EnemiesNear(caster, caster.transform.position, 8f).Where(enemy => Engaged(enemy, caster)))
                            Corrupt(enemy, 1);
                    return true;
                }
            }
            return true;
        }

        // A blighted enemy dying hands its affliction on (+6 and up).
        private void UpdateReaverBlight()
        {
            if (reaverBlighted.Count == 0) return;
            foreach (var entry in reaverBlighted.ToArray())
            {
                var foe = entry.Key;
                // The game may remove a slain enemy's object at once: its last state still says whether it died.
                bool removed = foe == null;
                if (!removed && foe.Alive) { reaverBlighted[foe] = (entry.Value.Spell, entry.Value.Until, entry.Value.Rank, foe.transform.position); continue; }
                reaverBlighted.Remove(foe);
                if (foe.Alive || entry.Value.Rank < 6 || !ReaverActive) continue;
                GainSouls(1);
                var caster = GameData.PlayerStats?.Myself;
                if (caster != null && EnemiesNear(caster, entry.Value.Seen, 8f).FirstOrDefault(enemy => enemy != foe && enemy.Alive) is Character next)
                    Corrupt(next, 2);
            }
        }
    }
}
