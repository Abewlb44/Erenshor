using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Art = AscendantRealms.FusionGameplay.PaladinArt;

namespace AscendantRealms
{
    // Sun and Moon combos. Casting a Paladin keystone spends your stored Conviction: Sun orbs fire that keystone's
    // Sun combo, Moon orbs its Moon combo, and holding both fires both. A combo's main effect scales with the orbs
    // it spent; spending 3+ adds a second effect and 5 a third. Keystones that already spend Conviction for their own
    // bonus (Verdict, Solstice Whirl, ...) keep doing so, and their combos use the same orbs.
    // Effects that touch enemies apply when that keystone's damage lands during the next 10 seconds; effects on you or
    // an ally apply when it is cast. These stack on top of the mastery and fusion tiers.
    internal sealed partial class FusionGameplay
    {
        internal enum ComboEffect
        {
            Holy, Burn, ArmorBreak, Slow, Stun, Interrupt, Expose, MarkSun, MarkMoon, Splash, Lifesteal, Threat,
            Ward, Resist, Armor, Heal, Mana
        }

        private readonly struct ComboStep
        {
            internal readonly ComboEffect Effect;
            internal readonly float Value;
            internal ComboStep(ComboEffect effect, float value) { Effect = effect; Value = value; }
        }

        private sealed class ComboSpec
        {
            internal readonly ComboStep PerOrb, AtThree, AtFive;
            internal ComboSpec(ComboStep perOrb, ComboStep atThree, ComboStep atFive) { PerOrb = perOrb; AtThree = atThree; AtFive = atFive; }

            internal IEnumerable<ComboStep> Active(int orbs)
            {
                if (orbs <= 0) yield break;
                yield return new ComboStep(PerOrb.Effect, PerOrb.Value * orbs);
                if (orbs >= 3) yield return AtThree;
                if (orbs >= 5) yield return AtFive;
            }
        }

        private sealed class ComboCast
        {
            internal Art Art;
            internal string Name;
            internal ComboSpec SunSpec, MoonSpec;
            internal int Sun, Moon;
            internal float Expires;
            internal bool Splashed, Stunned;
            internal readonly HashSet<Character> Touched = new HashSet<Character>();
        }

        private static ComboStep S(ComboEffect effect, float value = 0f) => new ComboStep(effect, value);
        private static ComboSpec C(ComboEffect perOrb, float value, ComboStep three, ComboStep five) =>
            new ComboSpec(S(perOrb, value), three, five);

        private const ComboEffect Holy = ComboEffect.Holy, Burn = ComboEffect.Burn, Break = ComboEffect.ArmorBreak,
            Slow = ComboEffect.Slow, StunFx = ComboEffect.Stun, Kick = ComboEffect.Interrupt, Expose = ComboEffect.Expose,
            SunMark = ComboEffect.MarkSun, MoonMark = ComboEffect.MarkMoon, Splash = ComboEffect.Splash,
            Leech = ComboEffect.Lifesteal, Threat = ComboEffect.Threat, WardFx = ComboEffect.Ward, Resist = ComboEffect.Resist,
            ArmorFx = ComboEffect.Armor, HealFx = ComboEffect.Heal, ManaFx = ComboEffect.Mana;

        // Index = (int)PaladinArt. Each row: Sun combo, Moon combo.
        private static readonly (ComboSpec Sun, ComboSpec Moon)[] CelestialCombos =
        {
            /* 0 Last Rampart */            (C(ArmorFx, 3, S(WardFx, 5), S(HealFx, 8)),   C(Resist, 2, S(WardFx, 4), S(ManaFx, 5))),
            /* 1 Judgment of Reckoning */   (C(Holy, 4, S(Break, 8), S(Burn, 30)),        C(Leech, 3, S(ManaFx, 3), S(StunFx, 1f))),
            /* 2 Solstice Whirl */          (C(Holy, 3, S(Splash, 30), S(Break, 5)),      C(Slow, 4, S(Expose, 5), S(HealFx, 6))),
            /* 3 Dawnseal */                (C(WardFx, 2, S(ArmorFx, 8), S(HealFx, 8)),   C(Resist, 2, S(WardFx, 4), S(ManaFx, 4))),
            /* 4 Judgment of the Bulwark */ (C(Holy, 5, S(Splash, 35), S(Break, 5)),     C(Threat, 10, S(Slow, 25), S(WardFx, 5))),
            /* 5 Slash and Bash */          (C(Holy, 4, S(Burn, 20), S(StunFx, .8f)),     C(Slow, 5, S(Kick), S(ArmorFx, 8))),
            /* 6 Threefold Dawnblade */     (C(Holy, 5, S(Splash, 25), S(Burn, 25)),      C(ManaFx, 1, S(Slow, 15), S(MoonMark))),
            /* 7 Weight of Judgment */      (C(Break, 1, S(Burn, 20), S(Holy, 25)),       C(Holy, 3, S(Kick), S(ManaFx, 4))),
            /* 8 Twin Lights */             (C(Holy, 6, S(Splash, 40), S(SunMark)),       C(Leech, 4, S(Expose, 4), S(HealFx, 6))),
            /* 9 Hallowed Edge */           (C(Holy, 5, S(Splash, 30), S(Burn, 20)),      C(Leech, 3, S(ManaFx, 3), S(Slow, 25))),
            /* 10 Judgment of Mercy */      (C(Holy, 4, S(HealFx, 6), S(WardFx, 5)),      C(Resist, 2, S(Leech, 10), S(ManaFx, 4))),
            /* 11 Consecration */           (C(Holy, 4, S(Burn, 15), S(Break, 6)),        C(Slow, 4, S(HealFx, 4), S(ManaFx, 4))),
            /* 12 Enduring Ward */          (C(WardFx, 3, S(ArmorFx, 8), S(HealFx, 8)),   C(Resist, 2, S(ArmorFx, 6), S(WardFx, 6))),
            /* 13 Sundering Tide */         (C(Holy, 4, S(Burn, 20), S(Splash, 30)),      C(Slow, 5, S(Expose, 5), S(Kick))),
            /* 14 Dawn's Blessing */        (C(HealFx, 2, S(WardFx, 5), S(ArmorFx, 8)),   C(Resist, 2, S(ManaFx, 3), S(HealFx, 6))),
            /* 15 Silver Vigil */           (C(HealFx, 2, S(ArmorFx, 10), S(WardFx, 8)),  C(Resist, 3, S(WardFx, 5), S(ManaFx, 5))),
            /* 16 Bulwark Quake */          (C(Holy, 5, S(Burn, 20), S(Break, 6)),        C(Slow, 5, S(ArmorFx, 10), S(WardFx, 6))),
            /* 17 Hammer of Daybreak */     (C(Holy, 4, S(Burn, 20), S(SunMark)),         C(Leech, 2, S(Slow, 20), S(MoonMark))),
            /* 18 Seal of the Dawn */       (C(Holy, 2, S(Burn, 15), S(Break, 5)),        C(ManaFx, 1, S(Slow, 15), S(Leech, 8))),
            /* 19 Hallowed Chalice */       (C(HealFx, 2, S(WardFx, 4), S(Resist, 6)),    C(ManaFx, 1, S(HealFx, 4), S(WardFx, 6))),
            /* 20 Crescent Riposte */       (C(Holy, 4, S(Burn, 20), S(Splash, 30)),      C(Slow, 3, S(Break, 3), S(StunFx, 1.5f))),
            /* 21 Moonfall Cleave */        (C(Holy, 4, S(Splash, 30), S(SunMark)),       C(Slow, 4, S(Leech, 8), S(ManaFx, 5))),
            /* 22 Intercession */           (C(ArmorFx, 3, S(WardFx, 5), S(HealFx, 6)),   C(Resist, 2, S(WardFx, 6), S(ManaFx, 4))),
            /* 23 Banner of Conviction */   (C(ArmorFx, 2, S(HealFx, 5), S(WardFx, 6)),   C(Resist, 2, S(ManaFx, 3), S(WardFx, 5))),
            /* 24 Patient Orbit */          (C(Holy, 4, S(Burn, 15), S(Splash, 30)),      C(Slow, 4, S(ManaFx, 3), S(Expose, 5))),
            /* 25 Vow of Steel */           (C(Holy, 6, S(Break, 6), S(Splash, 40)),      C(ArmorFx, 3, S(WardFx, 5), S(Leech, 15))),
            /* 26 Shelter of Soluna */      (C(HealFx, 2, S(ArmorFx, 8), S(WardFx, 6)),   C(Resist, 2, S(WardFx, 4), S(ManaFx, 4))),
            /* 27 Sunspire */               (C(Holy, 4, S(Burn, 15), S(Expose, 5)),       C(Slow, 3, S(Kick), S(HealFx, 5))),
            /* 28 Silver Sanctuary */       (C(Holy, 2, S(Expose, 6), S(Burn, 20)),       C(Resist, 2, S(Slow, 20), S(ManaFx, 4))),
            /* 29 Absolution */             (C(HealFx, 2, S(WardFx, 5), S(ArmorFx, 8)),   C(Resist, 3, S(ManaFx, 3), S(HealFx, 5))),
            /* 30 Aura of Dawn */           (C(HealFx, 2, S(WardFx, 5), S(ArmorFx, 8)),   C(Resist, 2, S(ManaFx, 3), S(WardFx, 6))),
            /* 31 Circle of Stone */        (C(Holy, 4, S(Burn, 15), S(Break, 6)),        C(ArmorFx, 2, S(Slow, 20), S(StunFx, 1f))),
            /* 32 Piercing Light */         (C(Holy, 4, S(Splash, 35), S(SunMark)),       C(ManaFx, 1, S(Slow, 20), S(Expose, 6))),
            /* 33 Light for the Wounded */  (C(HealFx, 3, S(WardFx, 5), S(ArmorFx, 8)),   C(Resist, 2, S(HealFx, 5), S(ManaFx, 4))),
            /* 34 Shared Sanctuary */       (C(WardFx, 2, S(HealFx, 5), S(ArmorFx, 8)),   C(Resist, 2, S(ArmorFx, 6), S(WardFx, 6))),
            /* 35 Mind of the Firmament */  (C(Holy, 4, S(Splash, 30), S(Burn, 20)),      C(ManaFx, 1, S(Slow, 20), S(Kick))),
            /* 36 Radiant Arsenal */        (C(Holy, 5, S(Burn, 20), S(Splash, 30)),      C(Leech, 2, S(ManaFx, 3), S(Slow, 25))),
            /* 37 Seal of the Wellspring */ (C(Holy, 2, S(Burn, 15), S(Splash, 25)),      C(ManaFx, 1, S(Resist, 6), S(HealFx, 5))),
            /* 38 Everlasting Light */      (C(HealFx, 2, S(WardFx, 5), S(ArmorFx, 8)),   C(Resist, 2, S(ManaFx, 3), S(WardFx, 6))),
            /* 39 Eclipse Parry */          (C(WardFx, 3, S(ArmorFx, 8), S(Holy, 25)),    C(Resist, 2, S(Leech, 6), S(MoonMark)))
        };

        private const float ComboWindow = 10f;
        private readonly Dictionary<Art, ComboCast> comboCasts = new Dictionary<Art, ComboCast>();
        private bool applyingCombo;

        private static bool OnCast(ComboEffect effect) =>
            effect is ComboEffect.Ward or ComboEffect.Resist or ComboEffect.Armor or ComboEffect.Heal or ComboEffect.Mana;

        // Called as a keystone is released, after its mana is paid and before its effect runs.
        private void BeginCelestialCombo(Stats player, Character target, Art art, bool eclipse = false)
        {
            if ((int)art >= CelestialCombos.Length) return;
            var (sun, moon) = ConvictionOrbs;
            if (sun + moon <= 0 && !eclipse) return;
            // Finishers use the orbs: they spend every Sun and Moon orb and fire both combos. Builders, Openers and Guardians
            // make orbs instead; their combos fire at the strength of the orbs you hold and leave them for your Finisher.
            // Keystones that spend Conviction for their own bonus empty the pool themselves.
            bool finisher = KeystoneJobs[(int)art].Role == PaladinRole.Finisher;
            if (finisher && !ConvictionSpenders.Contains(art)) conviction.Sun = conviction.Moon = 0;
            // Eclipse: each firing combo counts one orb higher; with no orbs it fires a one-orb combo of the keystone's aspect.
            if (eclipse)
            {
                if (sun > 0) sun++;
                if (moon > 0) moon++;
                if (sun + moon == 0) { if (KeystoneJobs[(int)art].Aspect == CelestialMark.Moon) moon = 1; else sun = 1; }
            }
            if (finisher && BannerEmpowersFinishers)
            {
                if (sun > 0) sun++;
                if (moon > 0) moon++;
            }
            var (sunSpec, moonSpec) = CelestialCombos[(int)art];
            var cast = new ComboCast { Art = art, Name = PaladinArtName(art), SunSpec = sunSpec, MoonSpec = moonSpec,
                Sun = sun, Moon = moon, Expires = Time.time + ComboWindow };
            comboCasts[art] = cast;

            var caster = player.Myself;
            var recipient = target != null && target != caster && Friendly(target, caster) && target.Alive ? target : caster;
            string name = PaladinArtName(art);
            // Group buffs share their combo with every group member in range.
            var recipients = IsAuraArt(art) ? AuraGroup(caster, art).ToArray() : new[] { recipient };
            foreach (var step in sunSpec.Active(sun).Concat(moonSpec.Active(moon)).Where(step => OnCast(step.Effect)))
                foreach (var member in recipients) ApplyComboToAlly(player, member, step, name, PaladinKey(art));
            KeystoneVisuals.CelestialCombo(caster.transform, sun, moon);
            ReportSpellResult(name, ComboReport(sun, moon) + (finisher || ConvictionSpenders.Contains(art) ? "" : " Your orbs are kept for a Finisher."));
        }

        private static string ComboReport(int sun, int moon) =>
            (sun > 0 ? $"Sun combo ({sun} orb{(sun == 1 ? "" : "s")})" : "")
            + (sun > 0 && moon > 0 ? " and " : "")
            + (moon > 0 ? $"Moon combo ({moon} orb{(moon == 1 ? "" : "s")})" : "") + "!";

        private void ApplyComboToAlly(Stats player, Character ally, ComboStep step, string name, string masteryKey = null)
        {
            var stats = ally.MyStats;
            int value = Mathf.RoundToInt(step.Value);
            switch (step.Effect)
            {
                case ComboEffect.Ward:
                    Ward(ally, StrengthenBuff(Pct(stats.CurrentMaxHP, value)), ExtendBuff(8f), scaleBuff: false, defenseKey: masteryKey, spellName: name + " combo");
                    break;
                case ComboEffect.Resist:
                    GrantRankResists(ally, value, value, value, 8f, name + " combo");
                    break;
                case ComboEffect.Armor:
                    FortifyRank(ally, 0, 8f, value, defenseKey: masteryKey, armorMasteryKey: masteryKey);
                    break;
                case ComboEffect.Heal:
                    Heal(ally, Pct(stats.CurrentMaxHP, value));
                    break;
                case ComboEffect.Mana:
                    RestoreMana(stats, Mathf.Max(1, Pct(stats.GetCurrentMaxMana(), value)), name + " combo");
                    break;
            }
        }

        // Called for every landed keystone hit (through RecordSpellDamage).
        private void ObserveComboDamage(string key, Character enemy, int dealt)
        {
            if (applyingCombo || dealt <= 0 || enemy == null || comboCasts.Count == 0 || !DecodePaladin(key, "paladin_", out var art)
                || !comboCasts.TryGetValue(art, out var cast)) return;
            if (cast.Expires <= Time.time) { comboCasts.Remove(art); return; }
            var player = GameData.PlayerStats;
            if (player == null || !player.Myself.Alive) return;
            ApplyComboHits(player, enemy, dealt, cast);
        }

        private void ApplyComboHits(Stats player, Character enemy, int dealt, ComboCast cast)
        {
            var sunSpec = cast.SunSpec;
            var moonSpec = cast.MoonSpec;
            bool first = cast.Touched.Add(enemy);
            applyingCombo = true;
            try
            {
                foreach (var step in sunSpec.Active(cast.Sun)) if (!OnCast(step.Effect)) ApplyComboHit(player, enemy, dealt, step, cast, first, lunar: false);
                foreach (var step in moonSpec.Active(cast.Moon)) if (!OnCast(step.Effect)) ApplyComboHit(player, enemy, dealt, step, cast, first, lunar: true);
            }
            finally { applyingCombo = false; }
        }

        private void ApplyComboHit(Stats player, Character enemy, int dealt, ComboStep step, ComboCast cast, bool first, bool lunar)
        {
            var caster = player.Myself;
            string name = cast.Name + (lunar ? " · Moon combo" : " · Sun combo");
            int value = Mathf.RoundToInt(step.Value);
            bool alive = PaladinTargetSurvives(enemy);
            switch (step.Effect)
            {
                case ComboEffect.Holy:
                    if (alive && Hit(caster, enemy, Mathf.Max(1, Pct(dealt, value)), type: GameData.DamageType.Magic, spellName: name,
                            masteryScaled: false, damageLabelOverride: "Holy") > 0)
                        KeystoneVisuals.ComboSpark(enemy.transform, lunar);
                    break;
                case ComboEffect.Lifesteal:
                    Heal(caster, Mathf.Max(1, Pct(dealt, value)), fromDamage: true, damageHealLabel: name);
                    break;
                case ComboEffect.Threat:
                    if (alive) enemy.MyNPC?.ManageAggro(Pct(dealt, value), caster);
                    break;
                case ComboEffect.Splash:
                    if (cast.Splashed) break;
                    cast.Splashed = true;
                    foreach (var other in EnemiesNear(caster, enemy.transform.position, 5f).Where(other => other != enemy).Take(2))
                    {
                        KeystoneVisuals.Bolt(Elevated(enemy), Elevated(other), lunar ? new Color(.6f, .75f, 1f) : PaladinGold, .09f);
                        Hit(caster, other, Mathf.Max(1, Pct(dealt, value)), type: GameData.DamageType.Magic, spellName: name,
                            masteryScaled: false, damageLabelOverride: "Holy");
                    }
                    break;
                case ComboEffect.Stun:
                    if (!cast.Stunned && alive && enemy.BossXp < 1f && Stun(caster, enemy, step.Value)) cast.Stunned = true;
                    break;
                default:
                    if (!first || !alive) break;
                    switch (step.Effect)
                    {
                        case ComboEffect.Burn:
                            int tick = Mathf.Max(1, Pct(dealt, value) / 2);
                            for (int i = 1; i <= 2; i++)
                                Schedule(player, i, () =>
                                {
                                    if (PaladinTargetSurvives(enemy) && caster.Alive)
                                        Hit(caster, enemy, tick, type: GameData.DamageType.Elemental, spellName: name + " burn",
                                            periodic: true, masteryScaled: false);
                                });
                            break;
                        case ComboEffect.ArmorBreak: ArmorCrack(enemy, value, 6f); break;
                        case ComboEffect.Slow: ApplyShortSlow(enemy, value, 3f); break;
                        case ComboEffect.Interrupt: TryTierInterrupt(caster, enemy); break;
                        case ComboEffect.Expose: MarkTierExposure(enemy, value); break;
                        case ComboEffect.MarkSun: ApplyPaladinMark(enemy, lunar: false, 8f, name); break;
                        case ComboEffect.MarkMoon: ApplyPaladinMark(enemy, lunar: true, 8f, name); break;
                    }
                    break;
            }
        }

        private void ResetCelestialCombos() => comboCasts.Clear();

        // ---- tooltip text ---------------------------------------------------------------------------------------

        private static string ComboStepText(ComboStep step, bool perOrb)
        {
            string v = perOrb ? $"{step.Value:0.##}" : $"{step.Value:0.##}";
            string orb = perOrb ? " per orb" : "";
            return step.Effect switch
            {
                ComboEffect.Holy => $"+{v}%{orb} of each hit as Holy damage",
                ComboEffect.Burn => $"burns for {v}% of the hit over 2s",
                ComboEffect.ArmorBreak => $"−{v}%{orb} armor for 6s",
                ComboEffect.Slow => $"{v}%{orb} slow for 3s",
                ComboEffect.Stun => $"stuns a non-boss for {v}s",
                ComboEffect.Interrupt => "interrupts eligible casts",
                ComboEffect.Expose => $"next group hit deals +{v}%",
                ComboEffect.MarkSun => "marks enemies Sunlit",
                ComboEffect.MarkMoon => "marks enemies Moonlit",
                ComboEffect.Splash => $"splashes {v}% Holy to two nearby enemies",
                ComboEffect.Lifesteal => $"heals you for {v}%{orb} of damage dealt",
                ComboEffect.Threat => $"+{v}%{orb} threat",
                ComboEffect.Ward => $"wards for {v}%{orb} max HP",
                ComboEffect.Resist => $"+{v}{orb} Magic, Elemental and Poison resist",
                ComboEffect.Armor => $"+{v}{orb} armor for 8s",
                ComboEffect.Heal => $"heals for {v}%{orb} max HP",
                ComboEffect.Mana => $"restores {v}%{orb} max mana",
                _ => ""
            };
        }

        private static string ComboSpecText(ComboSpec spec) =>
            $"{ComboStepText(spec.PerOrb, perOrb: true)} · 3+: {ComboStepText(spec.AtThree, false)} · 5: {ComboStepText(spec.AtFive, false)}";

        internal string CelestialComboDescription(Art art)
        {
            if ((int)art >= CelestialCombos.Length) return "";
            var (sun, moon) = ConvictionOrbs;
            var (sunSpec, moonSpec) = CelestialCombos[(int)art];
            return $"\n\n☀ Sun combo{(sun > 0 ? $" (you hold {sun})" : "")}: {ComboSpecText(sunSpec)}."
                + $"\n☾ Moon combo{(moon > 0 ? $" (you hold {moon})" : "")}: {ComboSpecText(moonSpec)}."
                + (KeystoneJobs[(int)art].Role == PaladinRole.Finisher
                    ? "\nAs a Finisher, casting spends all your Sun and Moon orbs and fires both combos."
                    : "\nCombos fire at the strength of the orbs you hold; this keystone makes orbs rather than spending them.");
        }
    }

    internal static partial class KeystoneVisuals
    {
        private static readonly Color MoonSilver = new Color(.62f, .76f, 1f);

        internal static void CelestialCombo(Transform caster, int sun, int moon)
        {
            var chest = caster.position + Vector3.up * 1.05f;
            if (sun > 0) KeystoneParticles.Emit(chest, new Color(1f, .8f, .35f), KeystoneParticles.Motion.Stars, 6 + 3 * sun, .7f, .55f, caster);
            if (moon > 0) KeystoneParticles.Emit(chest, MoonSilver, KeystoneParticles.Motion.Wisps, 6 + 3 * moon, .7f, .55f, caster);
        }

        internal static void ComboSpark(Transform target, bool lunar) =>
            KeystoneParticles.Emit(target.position + Vector3.up * 1.05f, lunar ? MoonSilver : new Color(1f, .82f, .4f),
                KeystoneParticles.Motion.Impact, 8, .4f, .22f);
    }
}
