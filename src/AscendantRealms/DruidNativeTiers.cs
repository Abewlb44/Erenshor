using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace AscendantRealms
{
    // The Druid's own (vanilla) spells: their spell-tier perks make rots feed each other and the Druid's
    // Ascension resources (Primal Essence, Predatory Instinct, Lunar and Solar Energy) strengthen them,
    // in place of the generic perks every class shares. Milestones at +2, +4, +6, +8 and +10 with the spell's Atlas node allocated.
    internal sealed partial class FusionGameplay
    {
        internal enum DruidSpellKind { None, Rot, Thorn, Moon, Storm, Mend, Grove, Bloom }

        private sealed class DruidRot
        {
            internal readonly Dictionary<string, float> Spells = new Dictionary<string, float>(StringComparer.Ordinal);
            internal Spell Last;
            internal int LastTick, Ticks, Rank;
            internal float Until;
            internal Vector3 Seen;
        }

        private readonly Dictionary<Character, DruidRot> druidRots = new Dictionary<Character, DruidRot>();
        private (int Count, float Until) druidStormCharge;
        private float nextThornCull, nextStormMana;
        private static readonly Color DruidGreen = new Color(.45f, .92f, .38f);
        private static readonly Color DruidMoon = new Color(.71f, .86f, 1f);
        private static readonly Color DruidSun = new Color(1f, .81f, .42f);

        internal static DruidSpellKind DruidKindOf(Spell spell)
        {
            if (spell == null || spell.WornEffect) return DruidSpellKind.None;
            string name = spell.SpellName ?? "";
            if (name.StartsWith("Aura:", StringComparison.Ordinal)) return DruidSpellKind.None;
            if (name.Contains("Regrowth")) return DruidSpellKind.Bloom;
            if (name is "Group Heal" or "Group Revitalize" or "Major Group Heal") return DruidSpellKind.Grove;
            if (name is "Minor Healing" or "Light Healing" or "Healing" or "Major Healing" or "Supreme Healing"
                or "Gift of Vitae" or "Florablast" or "Planar Healing") return DruidSpellKind.Mend;
            if (name.Contains("Lightning") || name is "Jolt" or "Concuss") return DruidSpellKind.Storm;
            if (spell.TargetDamage <= 0) return DruidSpellKind.None;
            if (spell.SpellDurationInTicks > 0 && spell.Type == Spell.SpellType.StatusEffect) return DruidSpellKind.Rot;
            if (spell.Type != Spell.SpellType.Damage) return DruidSpellKind.None;
            if (spell.MyDamageType == GameData.DamageType.Poison) return DruidSpellKind.Thorn;
            if (spell.MyDamageType == GameData.DamageType.Void || name == "Magic Bolt") return DruidSpellKind.Moon;
            return DruidSpellKind.None;
        }

        private static string[] DruidNativeMilestoneText(DruidSpellKind kind) => kind switch
        {
            DruidSpellKind.Rot => new[]
            {
                "Each tick deals 4% more, plus 3% for each other of your damage-over-time spells on the target.",
                "If the target dies while rotting, the rot spreads: the nearest enemy within 8m takes twice the last tick.",
                "Rises to 6% plus 4% per other rot, and 2% more for each Primal Essence you hold.",
                "Each tick heals you for 8% of its damage.",
                "Every 4th tick on the same target bursts into bloom: 50% of the tick to it and 25% to up to 2 enemies within 4m."
            },
            DruidSpellKind.Thorn => new[]
            {
                "A target below 50% health takes 10% more from the hit.",
                "Thorn echo: 8% of the hit, plus 4% for each of your rots on the target.",
                "Reduces the target's armor by 6% for 8s, and the echo gains 3% per Predatory Instinct you hold.",
                "Below 30% health the bonus from +2 rises to 30%.",
                "Cull: if the hit kills the target or leaves it below 20% health, thorns burst for 35% of the hit into up to 3 enemies within 5m (once every 4s)."
            },
            DruidSpellKind.Moon => new[]
            {
                "The target is moonlit: your next hit on it deals 6% more.",
                "Lunar echo: 8% of the hit, plus 3% for each Lunar Energy you hold.",
                "Restores mana equal to 5% of the hit, up to 2% of your maximum mana.",
                "Echo rises to 12% plus 4% per Lunar Energy, and is 50% stronger against a rotting target.",
                "Eclipse: the echo also strikes the nearest other enemy within 6m for half, and moonlights it."
            },
            DruidSpellKind.Storm => new[]
            {
                "The target is static-charged: your next hit on it deals 6% more.",
                "Storm echo: 8% of the hit, plus 3% for each Solar Energy you hold, arcing into the nearest other enemy within 6m.",
                "Each hit restores 1% of your maximum mana (once every 2s).",
                "Echo rises to 12% plus 4% per Solar Energy.",
                "Overcharge: every 3rd storm hit within 10s calls down a strike for 60% of the hit on the target and 30% on up to 2 enemies within 5m."
            },
            DruidSpellKind.Mend => new[]
            {
                "Ward the healed ally for 8% of the heal for 6s.",
                "Lifebloom: 3s later the ally is healed again for 15% of the heal.",
                "Ward rises to 14% and grants +5 Magic, Elemental and Poison resistance for 6s.",
                "An ally below 35% health is healed 25% more.",
                "Overgrowth: the most injured other ally within 10m is healed for 25% of the heal, and Lifebloom rises to 25%."
            },
            DruidSpellKind.Grove => new[]
            {
                "Each ally healed is warded for 6% of their heal for 6s.",
                "Allies healed gain +5 Magic, Elemental and Poison resistance for 6s.",
                "An ally below 50% health is healed 20% more.",
                "Ward rises to 10%.",
                "Allies healed gain 8% armor for 8s."
            },
            DruidSpellKind.Bloom => new[]
            {
                "Each tick has a 20% chance to blossom for an extra 50% of the tick.",
                "Ticks on an ally below 50% health heal 20% more.",
                "Blossom chance rises to 30%, and a blossom wards the ally for its amount for 5s.",
                "A blossom also heals the most injured other ally within 8m for the same amount.",
                "Blossom chance rises to 40%, and each tick also heals you for 15% of the tick."
            },
            _ => null
        };

        private static AtlasTextSection DruidNativeSpellMilestones(Spell spell, int rank, bool nodeOwned)
        {
            var text = DruidNativeMilestoneText(DruidKindOf(spell));
            return text == null ? null : KeystoneMilestoneRows(text, rank, nodeOwned);
        }

        private int DruidResourceHeld(AscensionResource resource) => Math.Max(0, ResourceValue(resource));

        private int DruidEcho(Character caster, Character target, int amount, Spell spell, string label, Color color, bool periodic = false)
        {
            if (amount <= 0 || target == null || !target.Alive) return 0;
            if (!periodic) KeystoneVisuals.Bolt(Elevated(caster), Elevated(target), color, .09f);
            var type = spell.MyDamageType == GameData.DamageType.Physical ? GameData.DamageType.Poison : spell.MyDamageType;
            return Hit(caster, target, amount, type: type, spellName: spell.SpellName + " " + label, periodic: periodic, masteryScaled: false);
        }

        private int DruidRotsOn(Character target)
        {
            if (target == null || !druidRots.TryGetValue(target, out var rot)) return 0;
            return rot.Spells.Count(entry => entry.Value > Time.time);
        }

        private Character MostInjuredAlly(Character caster, Character near, Character except, float range) =>
            Allies(caster).Where(ally => ally != null && ally != except && ally.Alive && ally.MyStats != null
                    && Friendly(ally, caster) && Near(near, ally, range) && ally.MyStats.CurrentHP < ally.MyStats.CurrentMaxHP)
                .OrderBy(ally => (float)ally.MyStats.CurrentHP / ally.MyStats.CurrentMaxHP).FirstOrDefault();

        // Returns true when the spell is one of the Druid's own and its tier perks were handled here.
        private bool ApplyDruidNativeSpellTier(Stats player, SpellEvent effect, int rank)
        {
            var kind = DruidKindOf(effect.Spell);
            if (kind == DruidSpellKind.None) return false;
            var caster = player.Myself;
            var target = effect.Target?.Myself;
            var spell = effect.Spell;
            if (target == null || effect.Amount <= 0) return true;
            bool healing = kind is DruidSpellKind.Mend or DruidSpellKind.Grove or DruidSpellKind.Bloom;
            if (healing != effect.Healing) return true;
            if (healing ? !Friendly(target, caster) : !Engaged(target, caster)) return true;
            var stats = target.MyStats;
            switch (kind)
            {
                case DruidSpellKind.Rot:
                {
                    if (!effect.Periodic) return true;
                    if (!druidRots.TryGetValue(target, out var rot)) druidRots[target] = rot = new DruidRot();
                    int others = rot.Spells.Count(entry => entry.Value > Time.time && entry.Key != SpellKey(spell));
                    rot.Spells[SpellKey(spell)] = Time.time + 4f;
                    rot.Last = spell; rot.LastTick = effect.Amount; rot.Rank = rank; rot.Until = Time.time + 8f;
                    rot.Seen = target.transform.position;
                    rot.Ticks++;
                    int percent = rank >= 6 ? 6 + 4 * others + 2 * DruidResourceHeld(AscensionResource.Essence) : 4 + 3 * others;
                    int dealt = DruidEcho(caster, target, Pct(effect.Amount, percent), spell, "festering", DruidGreen, periodic: true);
                    if (rank >= 8) Heal(caster, Pct(effect.Amount + dealt, 8), fromDamage: true, damageHealLabel: spell.SpellName);
                    if (rank >= 10 && rot.Ticks % 4 == 0)
                    {
                        KeystoneVisuals.Ring(target.transform.position, 1.2f, DruidGreen);
                        DruidEcho(caster, target, Pct(effect.Amount, 50), spell, "bloom", DruidGreen);
                        foreach (var other in TierEnemies(caster, target.transform.position, target, 2, 4f))
                            DruidEcho(caster, other, Pct(effect.Amount, 25), spell, "bloom", DruidGreen);
                    }
                    return true;
                }
                case DruidSpellKind.Thorn:
                {
                    if (effect.Periodic) return true;
                    long hp = stats.CurrentHP, max = Math.Max(1, stats.CurrentMaxHP);
                    int percent = hp * 100 < max * 30 && rank >= 8 ? 30 : hp * 100 < max * 50 ? 10 : 0;
                    if (rank >= 4) percent += 8 + 4 * DruidRotsOn(target) + (rank >= 6 ? 3 * DruidResourceHeld(AscensionResource.Instinct) : 0);
                    if (percent > 0) DruidEcho(caster, target, Pct(effect.Amount, percent), spell, "thorns", DruidGreen);
                    if (rank >= 6) ArmorCrack(target, 6, 8f);
                    if (rank >= 10 && Time.time >= nextThornCull && (!target.Alive || stats.CurrentHP * 100L < stats.CurrentMaxHP * 20L))
                    {
                        nextThornCull = Time.time + 4f;
                        KeystoneVisuals.Ring(target.transform.position, 1.5f, DruidGreen);
                        foreach (var other in TierEnemies(caster, target.transform.position, target, 3, 5f))
                            DruidEcho(caster, other, Pct(effect.Amount, 35), spell, "cull", DruidGreen);
                    }
                    return true;
                }
                case DruidSpellKind.Moon:
                {
                    if (effect.Periodic) return true;
                    int lunar = DruidResourceHeld(AscensionResource.Lunar);
                    if (rank >= 4)
                    {
                        int percent = rank >= 8 ? 12 + 4 * lunar : 8 + 3 * lunar;
                        if (rank >= 8 && DruidRotsOn(target) > 0) percent = percent * 3 / 2;
                        int echo = Pct(effect.Amount, percent);
                        DruidEcho(caster, target, echo, spell, "lunar echo", DruidMoon);
                        if (rank >= 10 && TierEnemies(caster, target.transform.position, target, 1, 6f).FirstOrDefault() is Character other)
                        {
                            DruidEcho(caster, other, echo / 2, spell, "eclipse", DruidMoon);
                            MarkTierExposure(other, 6);
                        }
                    }
                    if (rank >= 6) RestoreMana(player, Math.Min(Pct(effect.Amount, 5), Pct(player.GetCurrentMaxMana(), 2)));
                    if (target.Alive) MarkTierExposure(target, 6);
                    return true;
                }
                case DruidSpellKind.Storm:
                {
                    if (effect.Periodic) return true;
                    if (rank >= 4)
                    {
                        int solar = DruidResourceHeld(AscensionResource.Solar);
                        int echo = Pct(effect.Amount, rank >= 8 ? 12 + 4 * solar : 8 + 3 * solar);
                        DruidEcho(caster, target, echo, spell, "storm echo", DruidSun);
                        if (TierEnemies(caster, target.transform.position, target, 1, 6f).FirstOrDefault() is Character arc)
                            DruidEcho(caster, arc, echo, spell, "storm arc", DruidSun);
                    }
                    if (rank >= 6 && Time.time >= nextStormMana)
                    {
                        nextStormMana = Time.time + 2f;
                        RestoreMana(player, Pct(player.GetCurrentMaxMana(), 1));
                    }
                    if (rank >= 10)
                    {
                        druidStormCharge = druidStormCharge.Until > Time.time ? (druidStormCharge.Count + 1, Time.time + 10f) : (1, Time.time + 10f);
                        if (druidStormCharge.Count >= 3)
                        {
                            druidStormCharge = default;
                            KeystoneVisuals.Ring(target.transform.position, 1.6f, DruidSun);
                            DruidEcho(caster, target, Pct(effect.Amount, 60), spell, "overcharge", DruidSun);
                            foreach (var other in TierEnemies(caster, target.transform.position, target, 2, 5f))
                                DruidEcho(caster, other, Pct(effect.Amount, 30), spell, "overcharge", DruidSun);
                        }
                    }
                    if (target.Alive) MarkTierExposure(target, 6);
                    return true;
                }
                case DruidSpellKind.Mend:
                {
                    if (effect.Periodic) return true;
                    if (rank >= 8 && stats.CurrentHP * 100L < stats.CurrentMaxHP * 35L) Heal(target, Pct(effect.Amount, 25));
                    Ward(target, Pct(effect.Amount, rank >= 6 ? 14 : 8), 6f, spellName: spell.SpellName);
                    if (rank >= 6) GrantRankResists(target, 5, 5, 5, 6f, spell.SpellName);
                    if (rank >= 4)
                    {
                        int bloom = Pct(effect.Amount, rank >= 10 ? 25 : 15);
                        Schedule(player, 3f, () =>
                        {
                            if (target != null && target.Alive && Heal(target, bloom, periodic: true))
                                KeystoneVisuals.RecipientBloom(target.transform);
                        });
                    }
                    if (rank >= 10 && MostInjuredAlly(caster, target, target, 10f) is Character other)
                        Heal(other, Pct(effect.Amount, 25));
                    return true;
                }
                case DruidSpellKind.Grove:
                {
                    if (effect.Periodic) return true;
                    if (rank >= 6 && stats.CurrentHP * 100L < stats.CurrentMaxHP * 50L) Heal(target, Pct(effect.Amount, 20));
                    Ward(target, Pct(effect.Amount, rank >= 8 ? 10 : 6), 6f, spellName: spell.SpellName);
                    if (rank >= 4) GrantRankResists(target, 5, 5, 5, 6f, spell.SpellName);
                    if (rank >= 10) FortifyRank(target, 8, 8f);
                    return true;
                }
                case DruidSpellKind.Bloom:
                {
                    if (!effect.Periodic) return true;
                    if (rank >= 4 && stats.CurrentHP * 100L < stats.CurrentMaxHP * 50L) Heal(target, Pct(effect.Amount, 20), periodic: true);
                    if (rank >= 10) Heal(caster, Pct(effect.Amount, 15), periodic: true);
                    int chance = rank >= 10 ? 40 : rank >= 6 ? 30 : 20;
                    if (UnityEngine.Random.Range(0, 100) >= chance) return true;
                    int blossom = Pct(effect.Amount, 50);
                    if (Heal(target, blossom, periodic: true)) KeystoneVisuals.RecipientBloom(target.transform);
                    if (rank >= 6) Ward(target, blossom, 5f, spellName: spell.SpellName);
                    if (rank >= 8 && MostInjuredAlly(caster, target, target, 8f) is Character other)
                        Heal(other, blossom, periodic: true);
                    return true;
                }
            }
            return true;
        }

        // A rotting enemy that dies passes its rot on (Rot +4).
        private void UpdateDruidRot()
        {
            if (druidRots.Count == 0) return;
            foreach (var entry in druidRots.ToArray())
            {
                var foe = entry.Key;
                var rot = entry.Value;
                if (ReferenceEquals(foe, null) || rot.Until <= Time.time) { druidRots.Remove(foe); continue; }
                if (foe != null && foe.Alive) { rot.Seen = foe.transform.position; continue; }
                druidRots.Remove(foe);
                var player = GameData.PlayerStats;
                if (rot.Rank < 4 || rot.Last == null || player == null || !WorldrootGameplay.IsDruid(player)) continue;
                var caster = player.Myself;
                if (caster == null || !caster.Alive) continue;
                var next = EnemiesNear(caster, rot.Seen, 8f).Where(enemy => enemy != foe && enemy != null && enemy.Alive)
                    .OrderBy(enemy => (enemy.transform.position - rot.Seen).sqrMagnitude).FirstOrDefault();
                if (next == null) continue;
                KeystoneVisuals.Bolt(rot.Seen + Vector3.up, Elevated(next), DruidGreen, .12f);
                DruidEcho(caster, next, rot.LastTick * 2, rot.Last, "spreading rot", DruidGreen);
                if (!druidRots.TryGetValue(next, out var spread)) druidRots[next] = spread = new DruidRot();
                spread.Spells[SpellKey(rot.Last)] = Time.time + 4f;
                spread.Last = rot.Last; spread.LastTick = rot.LastTick; spread.Rank = rot.Rank;
                spread.Until = Time.time + 8f; spread.Seen = next.transform.position;
            }
        }
    }
}
