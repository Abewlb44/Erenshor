using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AscendantRealms
{
    // The Paladin rotation: every keystone, native spell and native skill has a job and a colour.
    //   Openers build two orbs of their colour, Builders and Guardians one. A neutral cast builds the colour you hold fewer of.
    //   Finishers spend every orb: each orb adds the same damage, each Sun orb also Sunders the enemies struck
    //   (they take more damage from you) and each Moon orb heals you and restores mana.
    //   Eclipse: a Finisher that spends at least 3 Sun and 3 Moon orbs costs no mana and adds a Holy burst.
    // Small extras: a stunned enemy or hallowed ground raises Builder and Finisher damage, and Guardians shorten your
    // Builder and Opener keystone cooldowns.
    internal sealed partial class FusionGameplay
    {
        internal enum PaladinRole { Opener, Builder, Finisher, Guardian }
        private enum OpenerState { None, Stun, Consecrated }

        private const CelestialMark NoAspect = CelestialMark.None, SunAspect = CelestialMark.Sun, MoonAspect = CelestialMark.Moon;
        private const PaladinRole Opener = PaladinRole.Opener, Builder = PaladinRole.Builder,
            Finisher = PaladinRole.Finisher, Guardian = PaladinRole.Guardian;

        // Index = (int)PaladinArt.
        private static readonly (PaladinRole Role, CelestialMark Aspect, OpenerState State)[] KeystoneJobs =
        {
            /* 0 Last Rampart */            (Guardian, NoAspect, OpenerState.None),
            /* 1 Judgment of Reckoning */   (Finisher, SunAspect, OpenerState.None),
            /* 2 Solstice Whirl */          (Finisher, MoonAspect, OpenerState.None),
            /* 3 Dawnseal */                (Guardian, SunAspect, OpenerState.None),
            /* 4 Judgment of the Bulwark */ (Opener, SunAspect, OpenerState.None),
            /* 5 Slash and Bash */          (Builder, SunAspect, OpenerState.None),
            /* 6 Threefold Dawnblade */     (Builder, SunAspect, OpenerState.None),
            /* 7 Weight of Judgment */      (Opener, SunAspect, OpenerState.None),
            /* 8 Twin Lights */             (Finisher, MoonAspect, OpenerState.None),
            /* 9 Hallowed Edge */           (Builder, SunAspect, OpenerState.None),
            /* 10 Judgment of Mercy */      (Guardian, MoonAspect, OpenerState.None),
            /* 11 Consecration */           (Opener, SunAspect, OpenerState.Consecrated),
            /* 12 Enduring Ward */          (Guardian, MoonAspect, OpenerState.None),
            /* 13 Sundering Tide */         (Finisher, MoonAspect, OpenerState.None),
            /* 14 Dawn's Blessing */        (Guardian, SunAspect, OpenerState.None),
            /* 15 Silver Vigil */           (Guardian, MoonAspect, OpenerState.None),
            /* 16 Bulwark Quake */          (Opener, SunAspect, OpenerState.Stun),
            /* 17 Hammer of Daybreak */     (Finisher, SunAspect, OpenerState.None),
            /* 18 Seal of the Dawn */       (Builder, SunAspect, OpenerState.None),
            /* 19 Hallowed Chalice */       (Guardian, SunAspect, OpenerState.None),
            /* 20 Crescent Riposte */       (Opener, MoonAspect, OpenerState.None),
            /* 21 Moonfall Cleave */        (Finisher, MoonAspect, OpenerState.None),
            /* 22 Intercession */           (Guardian, NoAspect, OpenerState.None),
            /* 23 Banner of Conviction */   (Guardian, NoAspect, OpenerState.None),
            /* 24 Patient Orbit */          (Builder, MoonAspect, OpenerState.None),
            /* 25 Vow of Steel */           (Guardian, SunAspect, OpenerState.None),
            /* 26 Aegis Breaker */          (Finisher, MoonAspect, OpenerState.None),
            /* 27 Sunspire */               (Opener, SunAspect, OpenerState.Consecrated),
            /* 28 Silver Sanctuary */       (Guardian, MoonAspect, OpenerState.None),
            /* 29 Absolution */             (Guardian, NoAspect, OpenerState.None),
            /* 30 Aura of Dawn */           (Guardian, SunAspect, OpenerState.None),
            /* 31 Circle of Stone */        (Opener, NoAspect, OpenerState.Stun),
            /* 32 Piercing Light */         (Finisher, SunAspect, OpenerState.None),
            /* 33 Light for the Wounded */  (Guardian, SunAspect, OpenerState.None),
            /* 34 Shared Sanctuary */       (Guardian, NoAspect, OpenerState.None),
            /* 35 Mind of the Firmament */  (Finisher, MoonAspect, OpenerState.None),
            /* 36 Radiant Arsenal */        (Builder, SunAspect, OpenerState.None),
            /* 37 Seal of the Wellspring */ (Builder, MoonAspect, OpenerState.None),
            /* 38 Everlasting Light */      (Guardian, MoonAspect, OpenerState.None),
            /* 39 Eclipse Parry */          (Opener, MoonAspect, OpenerState.None)
        };

        private sealed class RoleCast
        {
            internal float Expires;
            internal bool OrbGranted, Eclipse, Kept;
            // What a Finisher spent; Orbs is what its damage counts, with the Banner's extra one.
            internal int Sun, Moon, Orbs;
            internal readonly HashSet<Character> Touched = new HashSet<Character>();
        }

        private readonly Dictionary<PaladinArt, RoleCast> roleCasts = new Dictionary<PaladinArt, RoleCast>();
        private ResolveFrame nativeRoleFrame;
        private RoleCast nativeRoleCast;
        private bool applyingRole;
        private float nextNativeRefund, nextPassiveOrb;
        private readonly List<(Vector3 Center, float Radius, float Until, int Scene)> consecratedGround =
            new List<(Vector3, float, float, int)>();

        internal const int OrbDamagePercent = 12, SunderStackPercent = 4, EclipseOrbs = 3;
        private const int MoonHealPercent = 2, MoonManaPercent = 1;
        private const float SunderSeconds = 10f, MissedFinisherSeconds = 2.5f;
        private static bool EclipseWith(int sun, int moon) => sun >= EclipseOrbs && moon >= EclipseOrbs;
        internal bool EclipseReady => PaladinPrototypeActive && EclipseWith(ConvictionOrbs.Sun, ConvictionOrbs.Moon);

        // ---- payoff numbers (tier 0-5) --------------------------------------------------------------------------

        private static int ExploitPercent(int tier) => 25 + 5 * tier;
        private static int ShatterPercent(int tier) => 35 + 5 * tier;
        private static int EclipseBurstPercent(int tier) => 40 + 5 * tier;
        private static int GroundPercent(PaladinRole role, int tier) => (role == Finisher ? 20 : 12) + 3 * tier;
        private static float GuardianRefund(int tier) => 2f + .5f * tier;

        // ---- keystone side -------------------------------------------------------------------------------------

        // Called on release, before the keystone's own effect.
        private void BeginRotationCast(Stats player, PaladinArt art, int rank)
        {
            if ((int)art >= KeystoneJobs.Length) return;
            var job = KeystoneJobs[(int)art];
            string name = PaladinArtName(art);
            var cast = roleCasts[art] = new RoleCast { Expires = Time.time + 10f };
            if (job.Role == Finisher)
            {
                SpendOrbs(player, cast, name);
                // Moon orbs have already paid out; Sun orbs only work on a hit, so a complete miss returns them.
                if (cast.Sun > 0) Schedule(player, MissedFinisherSeconds, () =>
                {
                    if (cast.Touched.Count > 0 || cast.Kept) return;
                    GainConviction(player.Myself, inCombat: true, SunAspect, cast.Sun);
                    ReportSpellResult(name, "missed: your Sun orbs return.");
                });
            }
            else if (OrbOnCast(art) && GameData.InCombat)
            {
                cast.OrbGranted = true;
                GainConviction(player.Myself, inCombat: true, job.Aspect, OrbsBuilt(job.Role));
            }
            if (job.Role == Guardian) GuardianPayoff(PaladinTier(rank), name);
        }

        private static int OrbsBuilt(PaladinRole role) => role == Opener ? 2 : role == Finisher ? 0 : 1;

        // Keystones that prepare something rather than strike at once build their orbs when they are cast.
        private static bool OrbOnCast(PaladinArt art) => KeystoneJobs[(int)art].Role == Guardian || IsPaladinSeal(art)
            || art is HallowedEdgeArt or PaladinArt.RadiantArsenal or EclipseParryArt;

        // A Finisher takes every orb you hold. Moon orbs pay out at once; Sun orbs Sunder what it strikes.
        private void SpendOrbs(Stats player, RoleCast cast, string name)
        {
            (cast.Sun, cast.Moon) = ConvictionOrbs;
            int held = cast.Sun + cast.Moon;
            if (held == 0) return;
            bool kept = cast.Kept = ClassCombos.KeepOrbs();
            if (!kept) conviction.Sun = conviction.Moon = 0;
            cast.Orbs = CountedOrbs(held);
            cast.Eclipse = EclipseWith(cast.Sun, cast.Moon);
            if (cast.Eclipse) BossBoons.EclipseSpent();
            if (cast.Moon > 0)
            {
                Heal(player.Myself, Mathf.Max(1, Pct(player.CurrentMaxHP, MoonHealPercent * cast.Moon)));
                RestoreMana(player, Mathf.Max(1, Pct(player.GetCurrentMaxMana(), MoonManaPercent * cast.Moon)), name + " · Moon orbs");
            }
            KeystoneVisuals.OrbRelease(player.Myself.transform, cast.Sun, cast.Moon);
            ReportSpellResult(name, $"{(kept ? "keeps" : "spends")} {cast.Sun} Sun and {cast.Moon} Moon orb{(held == 1 ? "" : "s")} for +{OrbDamagePercent * cast.Orbs}% damage."
                + (cast.Eclipse ? " Eclipse!" : ""));
        }

        private int CountedOrbs(int held) => held > 0 && BannerEmpowersFinishers ? held + 1 : held;

        // The orbs this Finisher keystone spent on its current cast.
        private RoleCast FinisherCast(PaladinArt art) =>
            roleCasts.TryGetValue(art, out var cast) && cast.Orbs > 0 && cast.Expires > Time.time ? cast : null;
        private int OrbsSpent(PaladinArt art) => FinisherCast(art) is RoleCast cast ? cast.Sun + cast.Moon : 0;
        private int FinisherOrbPercent(PaladinArt art) => OrbDamagePercent * (FinisherCast(art)?.Orbs ?? 0);

        private void GuardianPayoff(int tier, string name)
        {
            if (!GameData.InCombat) return;
            float refund = GuardianRefund(tier);
            int shortened = 0;
            foreach (PaladinArt other in PaladinAvailableArts)
            {
                var job = KeystoneJobs[(int)other];
                if (job.Role is not (Builder or Opener) || !abilityCooldown.TryGetValue(PaladinKey(other), out float ready)
                    || ready <= Time.time) continue;
                abilityCooldown[PaladinKey(other)] = ready - refund;
                shortened++;
            }
            if (shortened > 0) ReportSpellResult(name, $"steadies your blade: Builder and Opener keystones recover {refund:0.#}s sooner.");
        }

        private void ObserveRotationDamage(string key, Character enemy, int dealt)
        {
            if (applyingRole || dealt <= 0 || enemy == null || roleCasts.Count == 0 || !DecodePaladin(key, "paladin_", out var art)
                || !roleCasts.TryGetValue(art, out var cast)) return;
            if (cast.Expires <= Time.time) { roleCasts.Remove(art); return; }
            var job = KeystoneJobs[(int)art];
            ApplyRoleHit(job.Role, job.Aspect, job.State, PaladinTier(PaladinRank(art)), enemy, dealt, PaladinArtName(art), cast);
        }

        // ---- native side -----------------------------------------------------------------------------------------

        private static CelestialMark NativePaladinAspect(Spell spell)
        {
            string name = spell.SpellName ?? "";
            if (spell.Type == Spell.SpellType.Heal || name.StartsWith("Moon", StringComparison.Ordinal) || name.StartsWith("Lunar", StringComparison.Ordinal)) return MoonAspect;
            return name.Contains("Soluna") || name.StartsWith("Sun", StringComparison.Ordinal) || name.StartsWith("Solar", StringComparison.Ordinal) ? SunAspect : NoAspect;
        }

        private static (PaladinRole Role, CelestialMark Aspect, OpenerState State) NativeSpellJob(Spell spell)
        {
            var aspect = NativePaladinAspect(spell);
            if (spell.Type is Spell.SpellType.Heal or Spell.SpellType.Beneficial or Spell.SpellType.Misc) return (Guardian, aspect, OpenerState.None);
            return (spell.SpellName switch
            {
                "Lunar Madness" or "Glare of Soluna" => Opener,
                "Moonburst" or "Moon Bolt II" => Finisher,
                _ => Builder
            }, aspect, OpenerState.None);
        }

        private static (PaladinRole Role, CelestialMark Aspect, OpenerState State) NativeSkillJob(Skill skill) => skill.SkillName switch
        {
            "Shield Bash" => (Opener, MoonAspect, OpenerState.Stun),
            "Stunning Strike" => (Opener, SunAspect, OpenerState.None),
            _ when IsCelestialSmite(skill) => (Finisher, SunAspect, OpenerState.None),
            _ => (PaladinNativeSkillRole(skill) == PaladinSkillRole.Support ? Guardian : Builder, NoAspect, OpenerState.None)
        };

        private int NativeTier(string key) => Mathf.Clamp(MasteryLevel(key) / 10, 0, 5);

        private static bool OrbSpell(ResolveFrame frame) => frame != null && frame.IsPlayerCast && frame.UsesMana && !frame.ItemProc
            && !frame.EquipmentSource.HasValue && !frame.Spell.WornEffect && IsNativePaladinSpell(frame.Spell);

        // The orb bonus of a native Finisher, read while its damage is on the way; the orbs are spent once it lands.
        private int NativeOrbPercent()
        {
            if (addedDamage || periodicHitDepth != 0) return 0;
            bool finisher = resolver != null ? OrbSpell(resolver) && NativeSpellJob(resolver.Spell).Role == Finisher
                : nativePaladinSkill != null && NativeSkillJob(nativePaladinSkill.Skill).Role == Finisher;
            if (!finisher) return 0;
            return OrbDamagePercent * (resolver != null && resolver == nativeRoleFrame ? nativeRoleCast.Orbs : CountedOrbs(ConvictionStacks));
        }

        // Orbs and Sunder on everything the player deals, after their other bonuses and before the enemy's defenses.
        private int BoostPaladinDamage(Character enemy, int amount)
        {
            amount = Scale(amount, NativeOrbPercent());
            return Scale(amount, SunderedPercent(enemy));
        }

        internal int SunderedPercent(Character enemy) => SunderStackPercent * SunderStacks(enemy);

        // A native Paladin spell landed on an enemy (once per hit).
        private void ObserveNativeRotationHit(ResolveFrame frame, Character enemy, int damage)
        {
            if (!PaladinPrototypeActive || frame?.Spell == null || damage <= 0) return;
            var spell = frame.Spell;
            var job = NativeSpellJob(spell);
            if (frame != nativeRoleFrame)
            {
                nativeRoleFrame = frame;
                nativeRoleCast = new RoleCast { Expires = Time.time + 5f, OrbGranted = frame.PaladinOrbCredited };
                frame.PaladinOrbCredited = true;
                if (job.Role == Finisher)
                {
                    SpendOrbs(GameData.PlayerStats, nativeRoleCast, spell.SpellName);
                    if (nativeRoleCast.Eclipse) RestoreMana(GameData.PlayerStats, Mathf.Max(1, spell.ManaCost), spell.SpellName + " · Eclipse");
                }
                // Soluna's Touch strikes by itself on weapon hits.
                if (frame.SolunasTouchPassive)
                {
                    if (Time.time < nextPassiveOrb) nativeRoleCast.OrbGranted = true;
                    else nextPassiveOrb = Time.time + 3f;
                }
            }
            ApplyRoleHit(job.Role, job.Aspect, job.State, NativeTier(MasteryKey(spell)), enemy, damage, spell.SpellName, nativeRoleCast);
        }

        // Heals, buffs, taunts and debuffs build their orbs when they land in combat; damage builds them on the hit.
        private void ObserveNativeOrbs(ResolveFrame frame, SpellEvent result, bool landed)
        {
            if (!PaladinPrototypeActive || !GameData.InCombat || frame.PaladinOrbCredited || !OrbSpell(frame)) return;
            var spell = frame.Spell;
            var job = NativeSpellJob(spell);
            bool heal = spell.Type == Spell.SpellType.Heal;
            if (job.Role == Finisher || heal && (result == null || result.Amount <= 0)
                || result == null && !landed && PaladinKindOf(spell) != PaladinSpellKind.Challenge) return;
            frame.PaladinOrbCredited = true;
            GainConviction(frame.Caster, inCombat: true, job.Aspect, OrbsBuilt(job.Role));
            if (job.Role != Guardian || Time.time < nextNativeRefund) return;
            nextNativeRefund = Time.time + SupportTierCooldown;
            GuardianPayoff(NativeTier(MasteryKey(spell)), spell.SpellName);
        }

        private void ObserveNativeSkillRotation(Skill skill, Character enemy, int damage)
        {
            if (!PaladinPrototypeActive || skill == null || damage <= 0 || enemy == null) return;
            var job = NativeSkillJob(skill);
            var cast = new RoleCast { Expires = Time.time + 1f };
            if (job.Role == Finisher) SpendOrbs(GameData.PlayerStats, cast, skill.SkillName);
            ApplyRoleHit(job.Role, job.Aspect, job.State, NativeTier(PaladinNativeSkillKey(skill)), enemy, damage, skill.SkillName, cast);
        }

        // ---- shared payoffs --------------------------------------------------------------------------------------

        private void ApplyRoleHit(PaladinRole role, CelestialMark aspect, OpenerState state, int tier, Character enemy, int dealt,
            string name, RoleCast cast)
        {
            var player = GameData.PlayerStats;
            var caster = player?.Myself;
            if (caster == null || !caster.Alive || Friendly(enemy, caster)) return;
            bool first = cast.Touched.Add(enemy);
            applyingRole = true;
            try
            {
                switch (role)
                {
                    case Opener:
                        GrantCastOrbs(caster, role, aspect, cast);
                        if (first) ApplyOpenerState(caster, enemy, state, tier);
                        break;
                    case Builder:
                        GrantCastOrbs(caster, role, aspect, cast);
                        if (first) BuilderPayoff(player, enemy, dealt, tier, name);
                        break;
                    case Finisher:
                        if (first) FinisherPayoff(player, enemy, dealt, tier, name, cast);
                        break;
                }
            }
            finally { applyingRole = false; }
        }

        private void GrantCastOrbs(Character caster, PaladinRole role, CelestialMark aspect, RoleCast cast)
        {
            if (cast.OrbGranted) return;
            cast.OrbGranted = true;
            GainConviction(caster, inCombat: true, aspect, OrbsBuilt(role));
        }

        private void ApplyOpenerState(Character caster, Character enemy, OpenerState state, int tier)
        {
            if (state == OpenerState.Stun && PaladinTargetSurvives(enemy) && enemy.BossXp < 1f && !enemy.MyStats.Stunned)
                Stun(caster, enemy, 1f + .1f * tier);
        }

        private void BuilderPayoff(Stats player, Character enemy, int dealt, int tier, string name)
        {
            var caster = player.Myself;
            if (!PaladinTargetSurvives(enemy)) return;
            if (IsStunned(enemy)) RotationHit(caster, enemy, Pct(dealt, ExploitPercent(tier)), GameData.DamageType.Physical, name + " · exploit", null);
            if (InConsecration(enemy)) RotationHit(caster, enemy, Pct(dealt, GroundPercent(Builder, tier)), GameData.DamageType.Elemental, name + " · hallowed ground", null);
        }

        private void FinisherPayoff(Stats player, Character enemy, int dealt, int tier, string name, RoleCast cast)
        {
            var caster = player.Myself;
            if (!PaladinTargetSurvives(enemy)) return;
            if (cast.Sun > 0)
            {
                ApplyPaladinSunder(enemy, SunderSeconds, name, cast.Sun);
                KeystoneVisuals.OrbSpark(enemy.transform, lunar: false);
            }
            if (IsStunned(enemy))
            {
                RotationHit(caster, enemy, Pct(dealt, ShatterPercent(tier)), GameData.DamageType.Physical, name + " · shatter", null);
                KeystoneVisuals.RotationBurst(enemy.transform, new Color(.85f, .9f, 1f));
            }
            if (cast.Eclipse)
            {
                RotationHit(caster, enemy, Pct(dealt, EclipseBurstPercent(tier)), GameData.DamageType.Magic, name + " · Eclipse", "Holy");
                KeystoneVisuals.RotationBurst(enemy.transform, new Color(.9f, .85f, 1f));
            }
            if (InConsecration(enemy))
                RotationHit(caster, enemy, Pct(dealt, GroundPercent(Finisher, tier)), GameData.DamageType.Elemental, name + " · hallowed ground", null);
        }

        private void RotationHit(Character caster, Character enemy, int amount, GameData.DamageType type, string name, string label)
        {
            if (amount <= 0 || !PaladinTargetSurvives(enemy)) return;
            Hit(caster, enemy, amount, type: type, spellName: name, masteryScaled: false, damageLabelOverride: label);
        }

        private static bool IsStunned(Character enemy) => enemy?.MyStats != null && enemy.MyStats.Stunned;

        // ---- consecrated ground --------------------------------------------------------------------------------

        private void RegisterConsecration(Vector3 center, float radius, float seconds)
        {
            int scene = SceneManager.GetActiveScene().handle;
            consecratedGround.RemoveAll(field => field.Until <= Time.time || field.Scene != scene);
            consecratedGround.Add((center, radius, Time.time + seconds, scene));
        }

        private bool InConsecration(Character enemy)
        {
            if (enemy == null || consecratedGround.Count == 0) return false;
            int scene = SceneManager.GetActiveScene().handle;
            var position = enemy.transform.position;
            return consecratedGround.Any(field => field.Until > Time.time && field.Scene == scene
                && Vector3.ProjectOnPlane(position - field.Center, Vector3.up).sqrMagnitude <= field.Radius * field.Radius);
        }

        // Sundering Tide's push lands an enemy on consecrated ground: root it and burn it.
        private void CheckPushedIntoConsecration(Stats player, Character enemy, int landed, int tier)
        {
            var caster = player.Myself;
            if (!PaladinTargetSurvives(enemy) || !InConsecration(enemy)) return;
            if (TryKeystoneRoot(caster, enemy, 1.5f + .1f * tier, EnemyDebuff.Root))
                KeystoneVisuals.RotationBurst(enemy.transform, new Color(1f, .62f, .3f));
            RotationHit(caster, enemy, Pct(landed, 15 + 3 * tier), GameData.DamageType.Elemental, PaladinArtName(TideArt) + " · hallowed ground", null);
        }

        // Keystone mana with Eclipse taken into account.
        private int KeystoneManaNow(PaladinArt art, int rank, Stats player) =>
            EclipseReady && KeystoneJobs[(int)art].Role == Finisher ? 0 : PaladinMana(art, rank, player);

        private void ResetPaladinRotation()
        {
            roleCasts.Clear();
            nativeRoleFrame = null;
            nativeRoleCast = null;
            nextNativeRefund = nextPassiveOrb = 0f;
            consecratedGround.Clear();
        }

        // ---- text ----------------------------------------------------------------------------------------------

        private static string AspectGlyph(CelestialMark aspect) => aspect == SunAspect ? "☀ Sun" : aspect == MoonAspect ? "☾ Moon" : "Neutral";

        private static string OrbCount(int count, CelestialMark aspect) => aspect == NoAspect
            ? $"{(count == 1 ? "an orb" : "two orbs")} of the colour you hold fewer of"
            : $"{(count == 1 ? "a" : "two")} {aspect} orb{(count == 1 ? "" : "s")}";

        private string RoleText(PaladinRole role, CelestialMark aspect, OpenerState state, int tier, bool onCast)
        {
            string text = $"Role: {role} · {AspectGlyph(aspect)}\n";
            if (role != Finisher) text += $"Builds {OrbCount(OrbsBuilt(role), aspect)} {(onCast ? "when cast in combat" : "when it lands")}.";
            switch (role)
            {
                case Opener:
                    if (state == OpenerState.Stun) text += $" Stuns each non-boss enemy it hits for {1f + .1f * tier:0.#}s.";
                    if (state == OpenerState.Consecrated) text += $" Builders deal +{GroundPercent(Builder, tier)}% and Finishers +{GroundPercent(Finisher, tier)}% to enemies on its hallowed ground, and Sundering Tide roots and burns enemies pushed into it.";
                    break;
                case Builder:
                    text += $" Deals {ExploitPercent(tier)}% more to a stunned enemy and {GroundPercent(Builder, tier)}% more on hallowed ground.";
                    break;
                case Guardian:
                    text += $" Your Builder and Opener keystones recover {GuardianRefund(tier):0.#}s sooner.";
                    break;
                default:
                    var (sun, moon) = ConvictionOrbs;
                    text += $"Spends all your orbs. Each orb: +{OrbDamagePercent}% damage. Each Sun orb: a Sunder stack, so the enemy takes {SunderStackPercent}% more damage from you for {SunderSeconds:0}s (up to {MaxSunderStacks} stacks). Each Moon orb: restores {MoonHealPercent}% health and {MoonManaPercent}% mana."
                        + $"\nEclipse: with {EclipseOrbs} Sun and {EclipseOrbs} Moon orbs it costs no mana and adds a {EclipseBurstPercent(tier)}% Holy burst."
                        + (onCast ? "\nA Finisher keystone that misses completely returns its Sun orbs." : "")
                        + $"\nDeals {ShatterPercent(tier)}% more to a stunned enemy and {GroundPercent(Finisher, tier)}% more on hallowed ground."
                        + (sun + moon == 0 ? "" : EclipseWith(sun, moon) ? $"\nEclipse is ready: {sun} Sun and {moon} Moon orbs, +{OrbDamagePercent * CountedOrbs(sun + moon)}% damage."
                            : $"\nYou hold {sun} Sun and {moon} Moon orb{(sun + moon == 1 ? "" : "s")}: +{OrbDamagePercent * CountedOrbs(sun + moon)}% damage.");
                    break;
            }
            return text;
        }

        internal string PaladinRotationDescription(PaladinArt art, int rank)
        {
            if ((int)art >= KeystoneJobs.Length) return "";
            var job = KeystoneJobs[(int)art];
            return "\n\n" + RoleText(job.Role, job.Aspect, job.State, PaladinTier(rank), OrbOnCast(art) || job.Role == Finisher);
        }

        internal static bool IsNativePaladinSpell(Spell spell) => spell != null && GameData.ClassDB?.Paladin != null
            && spell.UsedBy?.Contains(GameData.ClassDB.Paladin) == true && !IsPaladinKeystoneSpell(spell) && !IsPaladinSkillKey(spell.Id);

        internal string NativeSpellRotationLine(Spell spell)
        {
            if (spell == null || !IsPaladin(GameData.PlayerStats)) return null;
            var job = NativeSpellJob(spell);
            // Food, relics and passive auras are not casts.
            if (job.Role == Guardian && spell.ManaCost <= 0) return null;
            return RoleText(job.Role, job.Aspect, job.State, NativeTier(MasteryKey(spell)), onCast: false);
        }

        internal string NativeSkillRotationLine(Skill skill)
        {
            var job = NativeSkillJob(skill);
            return RoleText(job.Role, job.Aspect, job.State, NativeTier(PaladinNativeSkillKey(skill)), onCast: false);
        }
    }

    internal static partial class KeystoneVisuals
    {
        private static readonly Color MoonSilver = new Color(.62f, .76f, 1f);

        internal static void OrbRelease(Transform caster, int sun, int moon)
        {
            var chest = caster.position + Vector3.up * 1.05f;
            if (sun > 0) KeystoneParticles.Emit(chest, new Color(1f, .8f, .35f), KeystoneParticles.Motion.Stars, 6 + 3 * sun, .7f, .55f, caster);
            if (moon > 0) KeystoneParticles.Emit(chest, MoonSilver, KeystoneParticles.Motion.Wisps, 6 + 3 * moon, .7f, .55f, caster);
        }

        internal static void OrbSpark(Transform target, bool lunar) =>
            KeystoneParticles.Emit(target.position + Vector3.up * 1.05f, lunar ? MoonSilver : new Color(1f, .82f, .4f),
                KeystoneParticles.Motion.Impact, 8, .4f, .22f);

        internal static void RotationBurst(Transform target, Color color)
        {
            var chest = target.position + Vector3.up * 1.05f;
            KeystoneParticles.Emit(chest, color, KeystoneParticles.Motion.Impact, 16, .6f, .3f);
            KeystoneParticles.Emit(chest, color, KeystoneParticles.Motion.Stars, 8, .8f, .45f);
        }

        internal static void EclipseReady(Transform caster)
        {
            var chest = caster.position + Vector3.up * 1.05f;
            KeystoneParticles.Emit(chest, new Color(1f, .8f, .35f), KeystoneParticles.Motion.Stars, 14, .9f, .8f, caster);
            KeystoneParticles.Emit(chest, new Color(.62f, .76f, 1f), KeystoneParticles.Motion.Wisps, 14, .9f, .8f, caster);
            PaladinImpact(FusionGameplay.PaladinArt.EclipseFocus, caster.position, .7f, sound: true, secondary: false);
        }
    }
}
