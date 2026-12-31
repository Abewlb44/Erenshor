using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private enum TierStyle
        {
            Strike, Chain, Area, Affliction, Shatter, Cinder, Frost, Void, Venom, Siphon,
            Mend, Renewal, Group, Companion, Focus, Control, Ward
        }
        private enum AfflictionKind { Contagion, Smolder, Rime, Wound, Wither }
        private const string MagicBoltId = "27243775";
        private const float OffensiveTierCooldown = 7f;
        private const float SupportTierCooldown = 9f;
        private const float SpreadCooldown = 15f;
        private float nextOffensiveTier, nextSupportTier, nextSpread;
        private (Character Pet, Spell Source, float End, int Power) companionSurge;
        private (Spell Source, float End, int Percent) focusCharge;
        private readonly Dictionary<Stats, (float End, int Percent)> tierCastSlows =
            new Dictionary<Stats, (float, int)>();
        private readonly Dictionary<Character, AfflictionMark> markedAfflictions = new Dictionary<Character, AfflictionMark>();

        internal static int TierGrade(int rank) => rank >= 8 ? 3 : rank >= 4 ? 2 : rank >= 2 ? 1 : 0;
        private static int TierPower(int rank, bool linked) =>
            (rank >= 10 ? 25 : rank >= 8 ? 21 : rank >= 6 ? 17 : rank >= 4 ? 14 : 11) + (linked ? 2 : 0);
        private static int ScatterRate(int rank) => rank < 2 ? 0 : Math.Min(rank, FusionLedger.MaxRank) * 55;
        private static int ScatterDamage(int damage, int rank) => (int)((long)damage * ScatterRate(rank) / 1000);

        private static bool IsTravelSpell(Spell spell) =>
            spell.Line.ToString().IndexOf("teleport", StringComparison.OrdinalIgnoreCase) >= 0
            || spell.SpellName.IndexOf("recall", StringComparison.OrdinalIgnoreCase) >= 0
            || spell.SpellName.IndexOf("teleport", StringComparison.OrdinalIgnoreCase) >= 0;

        private static TierStyle GetTierStyle(Spell spell, SpellConstellations.Route route)
        {
            if (IsDamageSpell(spell)) return OffensiveStyleFor(spell, route);
            if (route.Nature == SpellNature.Utility && IsRetaliatoryDefence(spell)) return TierStyle.Ward;
            switch (route.Nature)
            {
                case SpellNature.Heal: return TierStyle.Mend;
                case SpellNature.Regenerate: return TierStyle.Renewal;
                case SpellNature.GroupHeal: return TierStyle.Group;
                case SpellNature.Companion: return TierStyle.Companion;
            }
            if (spell.RootTarget || spell.StunTarget || spell.FearTarget || spell.CrowdControlSpell || route.Branch == 15)
                return TierStyle.Control;
            if (route.Branch == 6 || IsRetaliatoryDefence(spell)) return TierStyle.Ward;
            if (route.Branch == 4 || spell.Mana > 0 || spell.PercentManaRestoration > 0 || IsTravelSpell(spell) || spell.GrantInvisibility) return TierStyle.Focus;
            return TierStyle.Ward;
        }

        private static TierStyle OffensiveStyleFor(Spell spell, SpellConstellations.Route route)
        {
            if (spell.Id == MagicBoltId) return TierStyle.Shatter;
            if (spell.Lifetap) return TierStyle.Siphon;
            if (route.Nature == SpellNature.Periodic) return TierStyle.Affliction;
            if (route.Branch == 1) return TierStyle.Chain;
            if (route.Branch == 5) return TierStyle.Cinder;
            if (route.Branch == 12) return TierStyle.Frost;
            if (spell.MyDamageType == GameData.DamageType.Void || route.Branch == 10) return TierStyle.Void;
            if (spell.MyDamageType == GameData.DamageType.Poison || route.Branch == 17) return TierStyle.Venom;
            if (spell.GroupEffect || spell.Type == Spell.SpellType.AE || spell.Type == Spell.SpellType.PBAE)
                return TierStyle.Area;
            return TierStyle.Strike;
        }

        private static bool OffensiveTier(TierStyle style) => style <= TierStyle.Siphon;

        private static AfflictionKind GetAfflictionKind(Spell spell, int branch) =>
            GetAfflictionKind(spell.SpellName, spell.MyDamageType, branch);

        private static AfflictionKind GetAfflictionKind(string name, GameData.DamageType element, int branch)
        {
            if (element == GameData.DamageType.Poison || HasTierName(name, "poison", "venom", "blight", "plague", "spore", "contagion"))
                return AfflictionKind.Contagion;
            if (branch == 5 || HasTierName(name, "fire", "flame", "scorch", "burn", "ember")) return AfflictionKind.Smolder;
            if (branch == 12) return AfflictionKind.Rime;
            if (element == GameData.DamageType.Physical || HasTierName(name, "bleed", "wound")) return AfflictionKind.Wound;
            return AfflictionKind.Wither;
        }

        private static bool HasTierName(string name, params string[] words) => !string.IsNullOrEmpty(name)
            && words.Any(word => name.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0);

        private void ApplySpellTier(Stats player, SpellEvent effect)
        {
            string previousName = damageSpellName;
            damageSpellName = effect.Spell?.SpellName;
            try { ApplySpellTierCore(player, effect); }
            finally { damageSpellName = previousName; }
        }

        private void ApplySpellTierCore(Stats player, SpellEvent effect)
        {
            if (effect.Caster != player.Myself || effect.Spell == null || IsNativeSummon(effect.Spell) || effect.Target == null
                || !SpellConstellations.IsForClass(effect.Spell, player.CharacterClass)) return;

            string key = SpellKey(effect.Spell);
            if (!effect.Periodic && effect.Amount > 0 && effect.Spell.ManaCost > 0 && focusCharge.End > Time.time
                && SpellKey(focusCharge.Source) != key)
            {
                int mana = Math.Min(Pct(effect.Spell.ManaCost, focusCharge.Percent), Pct(player.GetCurrentMaxMana(), 2));
                if (OwnTierSource(focusCharge.Source)) RestoreMana(player, mana);
                focusCharge = default;
            }

            if (IsWeatherTierSpell(effect.Spell)) return;
            int rank = ledger.Rank(key);
            var route = SpellConstellations.For(effect.Spell);
            bool nodeOwned = worldroot.CurrentAtlas.Owned[route.Branch, route.Node];
            var target = effect.Target.Myself;
            if (effect.Periodic && !effect.Healing && effect.Amount > 0 && IsColdElement(effect.Spell, route.Branch))
                ObserveColdSpellHit(player, target, effect.Spell, rank >= 10 && nodeOwned);
            int grade = TierGrade(rank);
            if (grade == 0 || !nodeOwned) return;
            if (IsPaladin(player) && ApplyPaladinNativeSpellTier(player, effect, rank)) return;
            if (IsReaver(player) && ApplyReaverNativeSpellTier(player, effect, rank)) return;
            if (WorldrootGameplay.IsDruid(player) && ApplyDruidNativeSpellTier(player, effect, rank)) return;
            if (IsTangle(effect.Spell))
            {
                if (!effect.Periodic) ApplyTangleTier(player, target, rank);
                return;
            }
            var style = GetTierStyle(effect.Spell, route);
            bool offense = OffensiveTier(style);
            if (Time.time < (offense ? nextOffensiveTier : nextSupportTier)) return;

            if (offense && (effect.Healing || effect.Amount <= 0 || !Engaged(target, player.Myself))) return;
            bool recovery = style == TierStyle.Mend || style == TierStyle.Group || style == TierStyle.Renewal;
            if (recovery && (!effect.Healing || effect.Amount <= 0 || !Friendly(target, player.Myself))) return;
            if (style == TierStyle.Affliction && !effect.Periodic) return;
            if (style == TierStyle.Renewal && !effect.Periodic) return;
            if (effect.Periodic && offense && style != TierStyle.Affliction && style != TierStyle.Siphon) return;

            int power = TierPower(rank, linked: true) + SpellLineProgression.PerkPower(effect.Spell, rank);
            int payload = Math.Min(6 + player.Level + 4 * SpellLineProgression.PerkStrength(effect.Spell), Pct(effect.Amount, power));
            bool triggered = TriggerTierEffect(player, effect, style, grade, power, payload, rank);
            bool milestone = ApplyRankMilestones(player, effect, style, rank, payload);
            if (!triggered && !milestone) return;
            if (offense) nextOffensiveTier = Time.time + OffensiveTierCooldown;
            else nextSupportTier = Time.time + SupportTierCooldown;
        }

        private bool TriggerTierEffect(Stats player, SpellEvent effect, TierStyle style, int grade, int power, int payload, int rank)
        {
            var caster = player.Myself;
            var target = effect.Target.Myself;
            switch (style)
            {
                case TierStyle.Strike:
                    if (grade == 3 && effect.Target.CurrentHP < effect.Target.CurrentMaxHP * .35f)
                        TierDamage(caster, target, payload, effect.Spell, "finisher");
                    else MarkTierExposure(target, grade + 2);
                    return true;
                case TierStyle.Chain:
                    var jumps = TierEnemies(caster, target.transform.position, target, grade == 3 ? 2 : 1);
                    bool starlight = effect.Spell.Id == KeystoneSpellId(8, 19);
                    for (int i = 0; i < jumps.Length; i++)
                    {
                        var from = i == 0 ? target : jumps[i - 1];
                        if (starlight)
                            KeystoneVisuals.StarlightTrail(Elevated(from), Elevated(jumps[i]), AtlasNodeArt.Tint(8), ricochet: true);
                        else
                            KeystoneVisuals.Bolt(from.transform.position + Vector3.up, jumps[i].transform.position + Vector3.up,
                                new Color(.65f, .78f, 1f), .045f);
                        int landed = TierDamage(caster, jumps[i], SplitTierPayload(payload, jumps.Length, i, 70), effect.Spell, "arc");
                        if (starlight && landed > 0) DrainStarlightMana(player, jumps[i], rank);
                    }
                    return jumps.Length != 0;
                case TierStyle.Area:
                    var center = target.transform.position;
                    float radius = grade >= 2 ? 7f : 6f;
                    var victims = TierEnemies(caster, center, null, grade == 3 ? 2 : 1, radius);
                    for (int i = 0; i < victims.Length; i++)
                    {
                        var victim = victims[i];
                        int amount = SplitTierPayload(payload, victims.Length, i);
                        ScheduleTier(player, effect.Spell, 1.5f, () =>
                        {
                            if (victim != null && (victim.transform.position - center).sqrMagnitude <= radius * radius)
                                TierDamage(caster, victim, amount, effect.Spell, "aftershock");
                        });
                    }
                    return victims.Length != 0;
                case TierStyle.Affliction:
                    TriggerAfflictionTier(player, target, effect.Spell, grade, payload);
                    return true;
                case TierStyle.Shatter:
                    int scatter = ScatterDamage(effect.Amount, rank);
                    if (scatter > 0) ShatterMagicBolt(player, target, effect.Spell, grade, scatter);
                    return scatter > 0;
                case TierStyle.Cinder:
                    LeaveCinderTrail(player, target, effect.Spell, grade, payload);
                    return true;
                case TierStyle.Frost:
                    KeystoneParticles.Emit(target.transform.position + Vector3.up * .45f, KeystoneVisuals.ColorFor("Hail"),
                        KeystoneParticles.Motion.Ice, 9, .8f, .5f);
                    TierDamage(caster, target, payload, effect.Spell, "cold snap");
                    if (grade >= 2) ApplyShortSlow(target, grade == 3 ? 9f : 6f, grade == 3 ? 4f : 3f);
                    return true;
                case TierStyle.Void:
                    if (target.BossXp < 1f)
                        tierCastSlows[target.MyStats] = (Time.time + 2f + grade, 1 + grade * 3);
                    else
                        MarkTierExposure(target, grade + 1);
                    return true;
                case TierStyle.Venom:
                    ScheduleTier(player, effect.Spell, 1.25f, () =>
                    {
                        if (!Engaged(target, caster)) return;
                        TierDamage(caster, target, payload, effect.Spell, "venom splash");
                        if (grade >= 2 && target.Alive) ApplyShortSlow(target, grade == 3 ? 10 : 6, 3f);
                    });
                    return true;
                case TierStyle.Siphon:
                    return Heal(caster, Math.Min(Pct(player.CurrentMaxHP, grade), payload))
                        || grade == 3 && GrantTierWard(caster, 2, 4f);
                case TierStyle.Focus:
                    focusCharge = (effect.Spell, Time.time + 10f, power - 4);
                    return true;
                case TierStyle.Control:
                    if (!Engaged(target, caster)) return false;
                    ApplyShortSlow(target, (grade == 3 ? 15 : grade == 2 ? 10 : 6)
                        + 2 * SpellLineProgression.PerkStrength(effect.Spell), grade == 3 ? 5f : 3f);
                    if (grade == 3) MarkTierExposure(target, 4);
                    return true;
                default:
                    return ApplySupportRank(player, effect, style, rank, payload);
            }
        }

        private bool ApplyRankMilestones(Stats player, SpellEvent effect, TierStyle style, int rank, int payload)
        {
            if (rank < 6) return false;
            var caster = player.Myself;
            var target = effect.Target.Myself;
            bool capstone = rank >= 10;
            switch (style)
            {
                case TierStyle.Strike:
                    int succession = SpellLineProgression.PerkStrength(effect.Spell);
                    ArmorCrack(target, (capstone ? 5 : 3) + succession, 5f);
                    if (capstone) MarkTierExposure(target, 5 + succession);
                    return true;
                case TierStyle.Chain:
                    var arc = TierEnemies(caster, target.transform.position, target, 1).FirstOrDefault();
                    if (arc == null)
                    {
                        if (capstone) TierDamage(caster, target, Pct(payload, 25), effect.Spell, "return arc");
                        return capstone;
                    }
                    ApplyShortSlow(arc, capstone ? 12 : 7, 3f);
                    if (capstone) TryTierInterrupt(caster, arc);
                    return true;
                case TierStyle.Area:
                    var center = target.transform.position;
                    ScheduleTier(player, effect.Spell, 1.5f, () =>
                    {
                        foreach (var victim in TierEnemies(caster, center, null, 2))
                        {
                            ApplyShortSlow(victim, 8, 3f);
                            if (capstone && HasTierName(effect.Spell.SpellName, "bramble", "thorn", "root", "vine"))
                                TryBrambleRoot(caster, victim, 6, KeystoneVisuals.ColorFor("Grove"));
                            else if (capstone) ArmorCrack(victim, 3, 5f);
                        }
                    });
                    return true;
                case TierStyle.Shatter:
                    MarkTierExposure(target, 3);
                    if (capstone)
                        ScheduleTier(player, effect.Spell, .55f, () =>
                        {
                            if (Engaged(target, caster)) TierDamage(caster, target, Pct(payload, 25), effect.Spell, "shard recall");
                        });
                    return true;
                case TierStyle.Cinder:
                    ScheduleRankTicks(player, target, effect.Spell, Pct(payload, capstone ? 45 : 25),
                        capstone ? 2 : 1, "scorch");
                    return true;
                case TierStyle.Frost:
                    ApplyShortSlow(target, capstone ? 15 : 10, capstone ? 5f : 4f);
                    if (rank >= 8 && (effect.Target.Rooted || effect.Target.Stunned)) ArmorCrack(target, 4, 4f);
                    return true;
                case TierStyle.Affliction:
                    switch (GetAfflictionKind(effect.Spell, SpellConstellations.For(effect.Spell).Branch))
                    {
                        case AfflictionKind.Contagion:
                            ApplyShortSlow(target, 8, 3f);
                            return true;
                        case AfflictionKind.Smolder:
                            ScheduleRankTicks(player, target, effect.Spell, Pct(payload, capstone ? 45 : 25),
                                capstone ? 2 : 1, "scorch");
                            return true;
                        case AfflictionKind.Rime:
                            ApplyShortSlow(target, capstone ? 16 : 12, capstone ? 5f : 4f);
                            return true;
                        case AfflictionKind.Wound:
                            ScheduleRankTicks(player, target, effect.Spell, Pct(payload, capstone ? 45 : 25),
                                capstone ? 2 : 1, "open wound");
                            return true;
                        default:
                            MarkTierExposure(target, capstone ? 6 : 4);
                            return true;
                    }
                case TierStyle.Void:
                    int drained = Math.Min(effect.Target.CurrentMana, Math.Min(4, Pct(effect.Target.GetCurrentMaxMana(), 2)));
                    if (drained > 0) effect.Target.CurrentMana -= drained;
                    if (drained == 0) MarkTierExposure(target, capstone ? 5 : 3);
                    else if (capstone) RestoreMana(player, Math.Max(1, drained / 2));
                    return true;
                case TierStyle.Venom:
                    var impact = target.transform.position;
                    ScheduleTier(player, effect.Spell, 2.5f, () =>
                    {
                        var victim = Engaged(target, caster) ? target : capstone
                            ? TierEnemies(caster, impact, target, 1).FirstOrDefault() : null;
                        if (victim == null) return;
                        TierDamage(caster, victim, Pct(payload, 30), effect.Spell, "venom runoff");
                        if (capstone && victim.Alive) MarkTierExposure(victim, 4);
                    });
                    return true;
                case TierStyle.Siphon:
                    return capstone ? GrantTierWard(caster, 3, 5f)
                        : Heal(caster, Math.Min(Pct(player.CurrentMaxHP, 1), Pct(payload, 25)));
                case TierStyle.Focus:
                    focusCharge = (effect.Spell, Time.time + (capstone ? 15f : rank >= 8 ? 13f : 12f),
                        FocusRefund(effect.Spell, rank));
                    if (capstone && PrimesQuickcast(effect.Spell)) quickcast = (effect.Spell, Time.time + 8f);
                    return true;
                case TierStyle.Control:
                    if (!Engaged(target, caster)) return false;
                    if (capstone && !TryTierInterrupt(caster, target))
                        ArmorCrack(target, 4, 5f);
                    else if (!capstone)
                        FortifyRank(caster, 6, 4f);
                    return true;
                default:
                    return false;
            }
        }

        private void ScheduleRankTicks(Stats player, Character target, Spell spell, int budget, int count, string label)
        {
            if (budget > 0 && label == "scorch")
                MarkEnemyDebuff(target, EnemyDebuff.Scorch, 3.2f + Math.Min(count - 1, budget - 1) * 2f);
            for (int i = 0; i < count; i++)
            {
                int amount = SplitTierPayload(budget, count, i);
                if (amount <= 0) continue;
                ScheduleTier(player, spell, 3f + i * 2f, () =>
                {
                    if (Near(target, player.Myself, 22f)) TierDamage(player.Myself, target, amount, spell, label);
                });
            }
        }

        private static bool TryTierInterrupt(Character caster, Character target)
        {
            if (!Engaged(target, caster)) return false;
            if (DangerSpells.Interrupt(target)) return true;
            if (target.BossXp >= 1f || target.MyStats.Unstunnable) return false;
            var cast = target.GetComponent<CastSpell>();
            if (cast == null || !cast.isCasting()) return false;
            cast.InterruptCast();
            bool interrupted = !cast.isCasting();
            if (interrupted) ReportSpellResult(active?.CombatSpellName(), $"interrupts {target.MyStats.MyName}.");
            return interrupted;
        }

        private bool TryRankFreeze(Character caster, Character target, float seconds = .75f)
        {
            if (target.BossXp >= 1f || !CanFreeze(target) || !Stun(caster, target, seconds, showMarker: false)) return false;
            coldHits.Remove(target.MyStats);
            ClearEnemyDebuff(target, EnemyDebuff.Chill);
            ArmorCrack(target, 8, seconds, showMarker: false);
            MarkEnemyDebuff(target, EnemyDebuff.Freeze, seconds);
            KeystoneParticles.Emit(target.transform.position + Vector3.up * .45f, KeystoneVisuals.ColorFor("Hail"),
                KeystoneParticles.Motion.Ice, 7, .55f, .32f);
            return true;
        }

        private void ArmorCrack(Character target, int percent, float duration, bool showMarker = true)
        {
            var stats = target?.MyStats;
            if (stats == null || !target.Alive) return;
            if (!armorCracks.TryGetValue(stats, out var old) || old.End <= Time.time || old.Percent <= percent)
            {
                armorCracks[stats] = (Time.time + duration, percent);
                if (showMarker) MarkEnemyDebuff(target, EnemyDebuff.ArmorCrack, duration);
            }
        }

        private static Character[] TierEnemies(Character caster, Vector3 center, Character skip, int limit, float radius = 6f) =>
            UnityEngine.Object.FindObjectsOfType<NPC>().Select(AsCharacter)
                .Where(enemy => enemy != skip && Engaged(enemy, caster) && Near(enemy, caster, 22f)
                    && (enemy.transform.position - center).sqrMagnitude <= radius * radius && Visible(enemy))
                .OrderBy(enemy => (enemy.transform.position - center).sqrMagnitude).Take(limit).ToArray();

        private bool OwnTierSource(Spell spell) => spell != null && (Decode(spell.Id, KeystonePrefix, out int branch, out int node)
            ? OwnAbility(branch, node) : HasSpellTierNode(spell));

        private void ScheduleTier(Stats player, Spell spell, float seconds, Action action) =>
            Schedule(player, seconds, () =>
            {
                if (!OwnTierSource(spell)) return;
                string previousName = damageSpellName;
                damageSpellName = spell.SpellName;
                try { action(); }
                finally { damageSpellName = previousName; }
            });

        private void ShatterMagicBolt(Stats player, Character target, Spell spell, int grade, int payload)
        {
            var caster = player.Myself;
            var origin = target.transform.position + Vector3.up * .85f;
            var others = grade > 1 ? TierEnemies(caster, target.transform.position, target, grade - 1) : Array.Empty<Character>();
            int count = grade == 3 ? 3 : 2;
            int remaining = payload;
            for (int i = 0; i < count; i++)
            {
                var recipient = i > 0 && i <= others.Length ? others[i - 1] : target;
                int damage = i == count - 1 ? remaining : Math.Min(remaining, Pct(payload, i == 0 ? 50 : 25));
                remaining -= damage;
                Vector3 end = (recipient == target ? origin + Vector3.right * (i % 2 == 0 ? .4f : -.4f)
                    : recipient.transform.position + Vector3.up * .85f);
                KeystoneVisuals.ArcaneFragment(origin, end, i);
                if (damage > 0)
                    ScheduleTier(player, spell, .14f * (i + 1), () =>
                    {
                        if (Near(recipient, caster, 22f)) TierDamage(caster, recipient, damage, spell, "fragment");
                    });
            }
        }

        private void LeaveCinderTrail(Stats player, Character target, Spell spell, int grade, int payload)
        {
            var caster = player.Myself;
            var center = target.transform.position;
            int count = grade >= 2 ? 2 : 1;
            for (int i = 0; i < count; i++)
            {
                bool seek = i > 0 && grade == 3;
                int damage = SplitTierPayload(payload, count, i);
                ScheduleTier(player, spell, 1.25f * (i + 1), () =>
                {
                    var recipient = Engaged(target, caster) && Near(target, caster, 22f) ? target
                        : seek ? TierEnemies(caster, center, target, 1).FirstOrDefault() : null;
                    if (recipient == null) return;
                    KeystoneParticles.Emit(recipient.transform.position + Vector3.up * .35f,
                        KeystoneVisuals.ColorFor("Ash"), KeystoneParticles.Motion.Embers, 8, .75f, .55f);
                    TierDamage(caster, recipient, damage, spell, "cinder");
                });
            }
        }

        private void TriggerAfflictionTier(Stats player, Character target, Spell spell, int grade, int payload)
        {
            var kind = GetAfflictionKind(spell, SpellConstellations.For(spell).Branch);
            if (kind == AfflictionKind.Smolder)
            {
                LeaveCinderTrail(player, target, spell, grade, payload);
                return;
            }
            if (kind == AfflictionKind.Wither && grade == 3)
            {
                MarkTierExposure(target, 5);
                return;
            }
            if (kind == AfflictionKind.Rime && grade >= 2)
            {
                ApplyShortSlow(target, grade == 3 ? 9f : 6f, 3f);
                payload = Pct(payload, 70);
            }
            if (kind == AfflictionKind.Wound && grade == 3 && target.MyStats.CurrentHP < target.MyStats.CurrentMaxHP * .35f)
            {
                TierDamage(player.Myself, target, payload, spell, "rupture");
                return;
            }
            TierDamage(player.Myself, target, kind == AfflictionKind.Wound ? Pct(payload, 70) : payload, spell, "echo");
        }

        private void ApplyShortSlow(Character target, float percent, float duration, bool showMarker = true)
        {
            if (!target.Alive || target.BossXp >= 1f || target.MyStats.Rooted) return;
            // Share the movement slow with Hamstring. Overlapping sources never add together.
            if (!gearSlows.TryGetValue(target.MyStats, out var existing) || existing.End <= Time.time || existing.Percent <= percent)
            {
                gearSlows[target.MyStats] = (Time.time + duration, percent);
                if (showMarker) MarkEnemyDebuff(target, EnemyDebuff.Slow, duration);
            }
        }

        private static Character[] InjuredTierAllies(Character caster, Character anchor, int limit) =>
            Allies(caster).Distinct().Where(ally => ally != anchor && Friendly(ally, caster) && Near(ally, anchor, 8f)
                && Near(ally, caster, 20f) && ally.MyStats.CurrentHP < ally.MyStats.CurrentMaxHP)
                .OrderBy(ally => (float)ally.MyStats.CurrentHP / Math.Max(1, ally.MyStats.CurrentMaxHP)).Take(limit).ToArray();

        private static bool TierHeal(Character target, int amount, int grade) =>
            Heal(target, Math.Min(amount, Pct(target.MyStats.CurrentMaxHP, grade + 1)));

        private static int SplitTierPayload(int amount, int count, int index, int firstShare = 50)
        {
            if (count < 2) return amount;
            int first = Math.Min(amount, Pct(amount, firstShare));
            return index == 0 ? first : amount - first;
        }

        private bool GrantTierWard(Character target, int percent, float duration)
        {
            if (target == null || !target.Alive || target.MyStats == null) return false;
            Ward(target, Pct(target.MyStats.CurrentMaxHP, percent), duration);
            return true;
        }

        private int TierDamage(Character caster, Character target, int amount, Spell spell, string suffix) =>
            Hit(caster, target, amount, type: spell.MyDamageType, spellName: spell.SpellName + " " + suffix);

        private void MarkTierExposure(Character target, int percent)
        {
            if (!exposures.TryGetValue(target, out var old) || old.Expires <= Time.time || old.Percent < percent)
                exposures[target] = (percent, Time.time + 5f);
        }

        private int ConsumeCompanionTierSurge(Character source)
        {
            if (companionSurge.Pet != source || companionSurge.End <= Time.time || !OwnTierSource(companionSurge.Source)) return 0;
            int power = companionSurge.Power;
            companionSurge = default;
            return power;
        }

        private sealed class AfflictionMark
        {
            internal Spell Spell, Effect;
            internal StatusEffect Status;
            internal Character Source;
            internal int Tick;
            internal int Rank;
        }

        private void RememberAffliction(Spell spell, StatusEffect status, Character caster, Stats target, int amount, int rank)
        {
            if (rank < 8 || spell == null || target?.Myself == null || caster != GameData.PlayerStats?.Myself
                || !HasSpellTierNode(spell)
                || !Engaged(target.Myself, caster) || status.Owner != caster || status.Duration <= 0) return;
            var route = SpellConstellations.For(spell);
            if (GetTierStyle(spell, route) != TierStyle.Affliction || GetAfflictionKind(spell, route.Branch) != AfflictionKind.Contagion) return;
            if (!markedAfflictions.TryGetValue(target.Myself, out var old) || old.Status == status
                || !AfflictionActive(target.Myself, old) || old.Tick <= amount)
                markedAfflictions[target.Myself] = new AfflictionMark
                { Spell = spell, Effect = status.Effect, Status = status, Source = caster, Tick = amount, Rank = rank };
        }

        private static bool AfflictionActive(Character target, AfflictionMark mark) =>
            target != null && target.MyStats != null && target.MyStats.StatusEffects != null
            && mark.Status.Duration > 0 && mark.Status.Effect == mark.Effect && mark.Status.Owner == mark.Source
            && Array.IndexOf(target.MyStats.StatusEffects, mark.Status) >= 0;

        private static void SpreadAfflictionOnDeath(Character __instance)
        {
            var game = active;
            var player = GameData.PlayerStats;
            if (game == null || __instance == null || !game.markedAfflictions.TryGetValue(__instance, out var mark)) return;
            game.markedAfflictions.Remove(__instance);
            if (Time.time < game.nextSpread || !AfflictionActive(__instance, mark) || player == null
                || !HasSpellTierNode(mark.Spell) || mark.Source != player.Myself || !player.Myself.Alive
                || !Near(__instance, player.Myself, 22f)) return;
            var recipient = TierEnemies(player.Myself, __instance.transform.position, __instance, 1).FirstOrDefault();
            if (recipient == null) return;

            game.nextSpread = Time.time + SpreadCooldown;
            int amount = Math.Min(4 + player.Level / 2, Pct(mark.Tick, 25));
            int ticks = mark.Rank >= 10 ? 4 : 3;
            if (amount > 0 && mark.Effect.MyDamageType == GameData.DamageType.Poison)
                game.MarkEnemyDebuff(recipient, EnemyDebuff.SpreadingPoison, .2f + (ticks - 1) * 2f, announce: false);
            for (int i = 0; i < ticks; i++)
                game.ScheduleTier(player, mark.Spell, .2f + i * 2f, () =>
                {
                    if (Near(recipient, player.Myself, 22f))
                        game.Hit(player.Myself, recipient, amount, type: mark.Effect.MyDamageType,
                            spellName: mark.Spell.SpellName + " spread");
                });
        }

        private int TierCastSlow(Stats caster)
        {
            if (caster == null || !tierCastSlows.TryGetValue(caster, out var slow)) return 0;
            if (slow.End > Time.time) return slow.Percent;
            tierCastSlows.Remove(caster);
            return 0;
        }

        private void TrimTierAfflictions()
        {
            if (markedAfflictions.Count == 0) return;
            foreach (var target in markedAfflictions.Where(pair => !AfflictionActive(pair.Key, pair.Value)).Select(pair => pair.Key).ToArray())
                markedAfflictions.Remove(target);
        }

        private void ResetSpellTiers()
        {
            rankArmor.Clear();
            TrimRankResists(clear: true);
            rankCountercast.Clear();
            rankThorns.Clear();
            quickcast = default;
            coldHits.Clear();
            ignitionReady.Clear();
            markedAfflictions.Clear();
            tierCastSlows.Clear();
            focusCharge = default;
            companionSurge = default;
            nextOffensiveTier = nextSupportTier = nextSpread = 0f;
            nextPoisonEcho = 0f;
            tickLeechRemainder = 0;
        }

        private static string SpellTierEffect(TierStyle style, AfflictionKind affliction, int rank, bool atlasBoost, Spell spell)
        {
            int grade = TierGrade(rank);
            int power = TierPower(rank, linked: atlasBoost) + SpellLineProgression.PerkPower(spell, rank);
            string effect;
            switch (style)
            {
                case TierStyle.Strike:
                    effect = $"A hit exposes the enemy to one group hit for {grade + 2}% more damage."
                        + (grade == 3 ? " Below 35% health, it triggers a small finisher instead." : "");
                    break;
                case TierStyle.Chain:
                    effect = $"A hit jumps to {(grade == 3 ? "up to two" : "one")} nearby engaged {(grade == 3 ? "enemies" : "enemy")} for up to {power}% total bonus damage.";
                    break;
                case TierStyle.Area:
                    effect = $"After 1.5 seconds, an aftershock hits {(grade == 3 ? "up to two enemies" : "one enemy")} within {(grade >= 2 ? 7 : 6)}m of impact.";
                    break;
                case TierStyle.Affliction:
                    effect = DescribeAfflictionTier(affliction, grade, power);
                    break;
                case TierStyle.Cinder:
                    effect = DescribeCinderTier(grade);
                    break;
                case TierStyle.Frost:
                    effect = $"The impact cracks into a cold snap for up to {power}% bonus damage."
                        + (grade >= 2 ? $" Slows movable enemies by { (grade == 3 ? 9 : 6) }% for { (grade == 3 ? 4 : 3) }s." : "");
                    break;
                case TierStyle.Void:
                    effect = $"A hit can slow enemy casting by {1 + grade * 3}% for {2 + grade}s. On bosses, it leaves a weaker exposure instead.";
                    break;
                case TierStyle.Venom:
                    effect = $"A hit splashes venom onto the same enemy after 1.25s for up to {power}% bonus damage."
                        + (grade >= 2 ? $" The splash slows eligible targets by {(grade == 3 ? 10 : 6)}% for 3s." : "");
                    break;
                case TierStyle.Siphon:
                    effect = $"A damaging hit returns up to {grade}% of your max health."
                        + (grade == 3 ? " If you are full, gain a small ward instead." : "");
                    break;
                case TierStyle.Focus:
                    effect = $"Your next different spell that damages or heals refunds up to {power - 4}% of its base mana cost within 10s.";
                    break;
                case TierStyle.Control:
                    int extra = 2 * SpellLineProgression.PerkStrength(spell);
                    effect = grade == 3 ? $"Slow by {15 + extra}% for 5s and expose the enemy to 4% more damage on the next hit."
                        : $"Slow eligible enemies by {(grade == 2 ? 10 : 6) + extra}% for 3s.";
                    break;
                default: throw new ArgumentOutOfRangeException(nameof(style));
            }
            return effect;
        }

        private static string DescribeAfflictionTier(AfflictionKind kind, int grade, int power)
        {
            switch (kind)
            {
                case AfflictionKind.Contagion:
                    return $"A damaging tick echoes for up to {power}%."
                        + (grade == 3 ? " On death, the affliction can spread once to a nearby engaged enemy at 25% of the original tick. Share a 15s spread cooldown."
                            : "");
                case AfflictionKind.Smolder: return "A burning tick releases embers. " + DescribeCinderTier(grade);
                case AfflictionKind.Rime:
                    return grade >= 2 ? $"A tick cracks the frost for a small hit and chills movable enemies by {(grade == 3 ? 9 : 6)}% for 3s."
                        : $"A cold tick cracks the frost for up to {power}% bonus damage.";
                case AfflictionKind.Wound:
                    return grade == 3 ? "Bleeding ticks echo. Below 35% health, the wound ruptures for a stronger echo."
                        : "A bleeding tick tears the wound for a small echo.";
                default: return grade == 3 ? "A damaging tick weakens the enemy. Its next group hit takes 5% more damage."
                    : $"A damaging tick leaves a faint echo for up to {power}% of its damage.";
            }
        }

        private static int FocusRefund(Spell spell, int rank) =>
            (rank >= 10 ? 20 : rank >= 8 ? 17 : 14) + SpellLineProgression.PerkStrength(spell);

        private static string DescribeCinderTier(int grade) =>
            (grade == 1 ? "One ember flares after 1.25s." : "Two embers flare after 1.25s and 2.5s, splitting the bonus damage.")
            + (grade == 3 ? " If the target falls, the second ember can reach a nearby engaged enemy." : "");

        private static (string AtSix, string AtTen) AdditionalMilestones(TierStyle style, AfflictionKind affliction)
        {
            switch (style)
            {
                case TierStyle.Strike: return ("Crack the target's armor by 3% for 5s.", "Crack armor by 5% and leave an exposure even when the finisher lands.");
                case TierStyle.Chain: return ("The nearest possible jump target is slowed by 7% for 3s.", "Slow by 12% and interrupt an eligible cast on the jump target. With no jump target, a small return arc hits the original enemy.");
                case TierStyle.Area: return ("The aftershock briefly slows up to two enemies near the impact.", "The aftershock also cracks those enemies' armor by 3%.");
                case TierStyle.Shatter: return ("Fragments expose the impact target to a follow-up hit.", "A small delayed shard returns to the original target.");
                case TierStyle.Cinder: return ("A lingering scorch ticks once after the embers.", "Scorch ticks twice, splitting a slightly larger damage budget.");
                case TierStyle.Frost: return ("The cold snap chills by 10% for 4s.", "A cold hit on an already chilled enemy can freeze it for 0.75s. Frozen enemies lose 8% armor until thawed.");
                case TierStyle.Affliction:
                    switch (affliction)
                    {
                        case AfflictionKind.Contagion: return ("Poison ticks can briefly slow their target.", "A transferred poison deals four ticks instead of three.");
                        case AfflictionKind.Smolder: return ("Burning ticks can leave a lingering scorch.", "Scorch ticks twice, splitting a slightly larger damage budget.");
                        case AfflictionKind.Rime: return ("A frost tick can slow by 12% for 4s.", "A cold tick on an already chilled enemy can freeze it for 0.75s and reduce its armor by 8% until thawed.");
                        case AfflictionKind.Wound: return ("A bleed echo leaves a delayed open-wound tick.", "The open wound ticks twice, splitting a slightly larger damage budget.");
                        default: return ("A withering tick can expose the enemy to 4% more damage on the next hit.", "That exposure reaches 6%.");
                    }
                case TierStyle.Void: return ("Drain up to 4 enemy mana. A target with no mana is exposed to 3% more damage on the next hit.",
                    "Recover half the mana drained. An enemy with no mana is instead exposed to 5% more damage on the next hit.");
                case TierStyle.Venom: return ("A small second pulse follows the initial venom splash.",
                    "If the original enemy dies, the second pulse can reach a nearby enemy. It exposes its victim to 4% more damage on the next hit.");
                case TierStyle.Siphon: return ("Add a small supplemental life return.", "Replace the supplemental return with a 3% maximum-health ward.");
                case TierStyle.Focus: return ("Prime a 14% base mana refund for your next successful different spell within 12s.", "Refund up to 20% within 15s.");
                case TierStyle.Control: return ("Successful control grants you +6% armor for 4s.", "Interrupt an eligible cast. Otherwise crack the enemy's armor by 4%.");
                default: return ("", "");
            }
        }

        private static AtlasTextSection MilestoneSection(TierStyle style, AfflictionKind affliction, int rank,
            bool nodeOwned, bool atlasBoost = false, Spell spell = null)
        {
            var support = SupportRankStyle(style) ? SupportMilestoneText(style, spell) : null;
            var (six, ten) = AdditionalMilestones(style, affliction);
            if (style == TierStyle.Focus && PrimesQuickcast(spell))
                ten += " Your next different native damage or healing spell with a base cast of 2s or less is instant within 8s.";
            return new AtlasTextSection("Rank milestones", Enumerable.Range(1, 5).Select(grade =>
            {
                int milestone = grade * 2;
                string effect = support != null ? support[grade - 1] : style == TierStyle.Shatter
                    ? $"Split {ScatterRate(milestone) / 10}% of the hit's damage across {(grade >= 4 ? "three" : "two")} fragments. "
                        + (grade == 1 ? "Both hit the original target." : grade == 3 ? six : grade == 5 ? ten
                            : grade == 2 ? "One can seek a nearby engaged enemy." : "Up to two can seek nearby engaged enemies.")
                    : grade == 3 ? six : grade == 5 && style == TierStyle.Area && spell != null
                        && HasTierName(spell.SpellName, "bramble", "thorn", "root", "vine")
                        ? "The aftershock can root up to two eligible enemies for 1.15s." : grade == 5 ? ten
                    : grade == 4 && style == TierStyle.Focus ? $"Prime a {FocusRefund(spell, milestone)}% base mana refund within 13s."
                    : grade == 4 && style == TierStyle.Frost ? "Cold snaps crack the armor of already rooted or stunned enemies."
                    : SpellTierEffect(style, affliction, milestone, atlasBoost, spell);
                int succession = SpellLineProgression.PerkStrength(spell);
                if (style == TierStyle.Focus && succession > 0 && (grade == 3 || grade == 5))
                    effect = $"Prime a {FocusRefund(spell, milestone)}% base mana refund for your next successful different spell within {(grade == 5 ? 15 : 12)}s."
                        + (grade == 5 && PrimesQuickcast(spell) ? " Your next different native damage or healing spell with a base cast of 2s or less is instant within 8s." : "");
                if (grade >= 3 && UsesTierDamageBudget(style, affliction))
                    effect += $" Base proc damage budget rises to {TierPower(milestone, atlasBoost) + SpellLineProgression.PerkPower(spell, milestone)}% of the triggering hit.";
                if (succession > 0 && style == TierStyle.Strike && (grade == 3 || grade == 5))
                    effect = grade == 5
                        ? $"Crack armor by {5 + succession}% for 5s and expose the enemy to {5 + succession}% more damage on the next hit."
                        : $"Crack armor by {3 + succession}% for 5s.";
                effect += SelectedDotMilestoneText(spell, milestone);
                return $"+{milestone} {(!nodeOwned || rank < milestone ? "(locked) " : "")}{effect}";
            }).ToArray());
        }

        private static bool UsesTierDamageBudget(TierStyle style, AfflictionKind kind) =>
            style == TierStyle.Chain || style == TierStyle.Area || style == TierStyle.Cinder || style == TierStyle.Frost
                || style == TierStyle.Venom || style == TierStyle.Affliction && kind != AfflictionKind.Wither;

        private static AtlasTextSection SummonMilestones(int rank, Spell spell = null, bool guardian = false, bool nodeOwned = true)
        {
            var (four, ten) = DescribeSummonSkills(RankSummonRole(spell, guardian), spell == null ? AbilityKey(18, guardian ? 18 : 19) : MasteryKey(spell));
            if (spell == null)
                return KeystoneMilestoneRows(new[] { $"Summon reaches level {GroveSummonLevel(2)}.",
                    $"Summon reaches level {GroveSummonLevel(4)}. " + four, $"Summon reaches level {GroveSummonLevel(6)}.",
                    $"Summon reaches level {GroveSummonLevel(8)}.",
                    $"Summon reaches level {GroveSummonLevel(10)}. " + ten + " Summon skills have a 14s cooldown." }, rank, nodeOwned);
            return KeystoneMilestoneRows(new[] { "+10% maximum health.",
                "+10% armor. " + four, "+10% attack damage.", "+8 magic and elemental resistance.",
                "+6% maximum health and +6% attack damage. " + ten + " Summon skills share a 14s cooldown." }, rank, nodeOwned);
        }

        internal static AtlasTextSection[] SpellTierSections(Spell spell, int rank)
        {
            var route = SpellConstellations.For(spell);
            bool nodeOwned = HasSpellTierNode(spell);
            bool paladin = IsPaladin(GameData.PlayerStats), reaver = IsReaver(GameData.PlayerStats), druid = WorldrootGameplay.IsDruid(GameData.PlayerStats);
            string branch = paladin ? PaladinConstellations.Name(route.Branch) : reaver ? ReaverConstellations.Name(route.Branch) : GrandAtlas.Specs[route.Branch];
            string node = paladin ? PaladinConstellations.NodeName(route.Branch, route.Node)
                : reaver ? ReaverConstellations.NodeName(route.Branch, route.Node) : GrandAtlas.Name(route.Branch, route.Node);
            var requirement = new AtlasTextSection("Atlas tier unlock",
                $"{branch} · {node} · {(nodeOwned ? "Allocated" : "Allocate to unlock tier perks")}");
            if (IsWeatherTierSpell(spell)) return new[]
            {
                requirement,
                new AtlasTextSection("Weather spell", $"Works indoors and outdoors. Zone rain changes where supported. The linked node reduces base mana cost by {5 + Mathf.Min(rank, 5)}%."),
                WeatherTierText(spell, GameData.PlayerStats, rank, nodeOwned)
            };
            if (IsTangle(spell)) return new[] { requirement, TangleMilestones(rank, nodeOwned) };
            if (IsNativeSummon(spell))
            {
                if (rank == 0)
                    return new[] { requirement, new AtlasTextSection("Summon rank bonuses", "Each rank adds max health, armor, attack damage, and magic and elemental resistance."), SummonMilestones(rank, spell, nodeOwned: nodeOwned) };
                var growth = FusionLedger.NativeSummonGrowth(rank, nodeOwned);
                return new[] { requirement, new AtlasTextSection("Summon rank bonuses", $"+{growth.Health}% maximum health.",
                    nodeOwned && rank >= 4 ? $"+{growth.Armor} AC and +{FusionLedger.SummonMilestoneArmor(rank)}% armor." : $"+{growth.Armor} AC.",
                    $"+{growth.Attack}% attack damage.", $"+{growth.Resistance} magic and elemental resistance."), SummonMilestones(rank, spell, nodeOwned: nodeOwned) };
            }
            var style = GetTierStyle(spell, route);
            var affliction = style == TierStyle.Affliction ? GetAfflictionKind(spell, route.Branch) : default;
            int grade = TierGrade(rank);
            var sections = new List<AtlasTextSection>
            {
                requirement, (paladin ? PaladinNativeSpellMilestones(spell, rank, nodeOwned) : null)
                    ?? (reaver ? ReaverNativeSpellMilestones(spell, rank, nodeOwned) : null)
                    ?? (druid ? DruidNativeSpellMilestones(spell, rank, nodeOwned) : null)
                    ?? MilestoneSection(style, affliction, rank, nodeOwned, atlasBoost: true, spell: spell)
            };
            if (spell.Lifetap)
                sections.Add(new AtlasTextSection("Lifetap", "Health returned by the lifetap follows the damage it deals."));
            if (IsDamageSpell(spell) && IsColdElement(spell, route.Branch))
                sections.Add(new AtlasTextSection("Chill", "Cold hits chill for 5s. If either of two separate cold hits has its +10 freeze perk unlocked, the second can freeze and reduce armor."));
            if (IsNativeFire(spell))
                sections.Add(new AtlasTextSection("Ignition", IgnitionDescription));
            if (WorldrootGameplay.IsTimedStatBuff(spell) || WorldrootGameplay.IsTimedStatBuff(spell.StatusEffectToApply))
            {
                if (BuffModifierSection() is AtlasTextSection buffs) sections.Add(buffs);
            }
            if (WorldrootGameplay.HasRankedStatBuff(spell) || WorldrootGameplay.HasRankedStatBuff(spell.StatusEffectToApply))
                sections.Add(new AtlasTextSection("Stat buff rank bonus", rank == 0
                    ? $"Eligible stats gain up to +{20 + SpellLineProgression.BuffPotency(spell, 10)}% potency at +10."
                    : $"Eligible stats gain +{2 * rank + SpellLineProgression.BuffPotency(spell, rank)}% potency from fusion."));
            if (style == TierStyle.Shatter && grade > 0)
                sections.Add(new AtlasTextSection("Scatter damage", $"{ScatterRate(rank) / 10f:0.#}% of the initial hit, split across the fragments."));
            if (IsHealingSpell(spell))
                sections.Insert(0, new AtlasTextSection("Healing rank bonus", rank == 0
                    ? $"Healing increases at every rank, up to +{SpellLineProgression.HealingPercent(spell, 10)}% at +10. Applies to healing over time."
                    : $"+{SpellLineProgression.HealingPercent(spell, rank)}% healing, including healing over time."));
            if (spell.Id == MinorRegenerationSpellId)
                sections.Insert(1, new AtlasTextSection("Regeneration per rank", rank == 0
                    ? "Adds 1 base HP to every healing tick per rank before healing bonuses."
                    : $"+{NativeRankHealingPerTick(spell, rank)} base HP per healing tick before healing bonuses."));
            if (IsDamageSpell(spell) && !DealsNoDamage(spell))
                sections.Insert(0, new AtlasTextSection("Damage rank bonus", rank == 0
                    ? $"Damage increases by +{SpellLineProgression.DamagePercent(spell, 1):0.#}% per rank, up to +{SpellLineProgression.DamagePercent(spell, 10):0.#}% at +10."
                    : $"+{SpellLineProgression.DamagePercent(spell, rank):0.#}% damage, including any damage over time."));
            if (IsUtilitySpell(spell))
            {
                var timing = rank == 0 ? "Each rank adds 1% shorter cast and recovery times before diminishing returns."
                    : $"{rank}% shorter cast and recovery times before diminishing returns.";
                sections.Insert(0, new AtlasTextSection("Utility rank bonus", timing));
            }
            if (spell.Type == Spell.SpellType.Heal && spell.MyDamageType == GameData.DamageType.Magic
                && (spell.Mana > 0 || spell.PercentManaRestoration > 0))
                sections.Insert(0, new AtlasTextSection("Mana restoration per rank",
                    "Each rank adds 2% mana restored, with at least 1 additional mana per rank."));
            if (grade > 0 && !(reaver && ReaverKindOf(spell) != ReaverSpellKind.None) && !(paladin && PaladinKindOf(spell) != PaladinSpellKind.None)
                && !(druid && DruidKindOf(spell) != DruidSpellKind.None))
            {
                bool offensive = OffensiveTier(style);
                sections.Add(new AtlasTextSection("Proc cooldown",
                    $"Shared across {(offensive ? "offensive" : "support")} spell perks for {(offensive ? OffensiveTierCooldown : SupportTierCooldown):0}s."));
            }
            if (rank == 0 || !nodeOwned) return sections.ToArray();

            int linkedRank = Math.Min(5, rank);
            var linked = RoutedRiders[(int)route.Nature, route.Step];
            var nodeBonuses = new List<string> { $"−{(linked == Rider.Recovery ? linkedRank * 3 : linkedRank)}% shared recovery." };
            if (spell.ManaCost > 0) nodeBonuses.Add($"−{linkedRank}% base mana cost.");
            if (linked == Rider.Tempo) nodeBonuses.Add($"−{linkedRank + (linkedRank >= 4 ? 3 : 1)}% remaining cast time.");
            sections.Add(new AtlasTextSection("Linked Atlas node bonuses", nodeBonuses.ToArray()));
            string duration = DescribeNativeDurationPerk(spell, rank);
            if (duration.Length > 0) sections.Add(new AtlasTextSection("Duration", duration));
            return sections.ToArray();
        }

    }
}
