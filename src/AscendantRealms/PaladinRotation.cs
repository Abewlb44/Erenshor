using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AscendantRealms
{
    // The Paladin rotation: every keystone, native spell and native skill has a job.
    //   Openers put a state on the enemy (Stun, Sunder, Sunlit, Moonlit, or Consecrated ground).
    //   Builders make orbs and hit harder against an opened enemy.
    //   Finishers cash in those states for a burst, consuming them.
    //   Guardians protect, and in return shorten your Builder and Opener keystone cooldowns and build an orb.
    // Eclipse: a Sun cast followed by a Moon cast (or the reverse) within 6s makes your next keystone free and its
    // combos one orb stronger; a native damage spell can take the Eclipse instead for a mana refund and a Holy burst.
    // Payoffs scale with the keystone's fusion tier or, for native spells and skills, their mastery tier (level / 10).
    internal sealed partial class FusionGameplay
    {
        internal enum PaladinRole { Opener, Builder, Finisher, Guardian }
        private enum OpenerState { None, Stun, Sunder, Sunlit, Moonlit, Consecrated }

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
            /* 4 Judgment of the Bulwark */ (Opener, SunAspect, OpenerState.Sunder),
            /* 5 Slash and Bash */          (Builder, SunAspect, OpenerState.None),
            /* 6 Threefold Dawnblade */     (Builder, SunAspect, OpenerState.None),
            /* 7 Weight of Judgment */      (Opener, SunAspect, OpenerState.Sunder),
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
            /* 20 Crescent Riposte */       (Opener, MoonAspect, OpenerState.Moonlit),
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
            /* 39 Eclipse Parry */          (Opener, MoonAspect, OpenerState.Moonlit)
        };

        private sealed class RoleCast
        {
            internal float Expires;
            internal bool OrbGranted;
            internal readonly HashSet<Character> Touched = new HashSet<Character>();
        }

        private readonly Dictionary<PaladinArt, RoleCast> roleCasts = new Dictionary<PaladinArt, RoleCast>();
        private ResolveFrame nativeRoleFrame;
        private RoleCast nativeRoleCast;
        private bool applyingRole;
        private (CelestialMark Last, float At) eclipseTrail;
        private float eclipseReadyUntil;
        private readonly List<(Vector3 Center, float Radius, float Until, int Scene)> consecratedGround =
            new List<(Vector3, float, float, int)>();

        private const float EclipseWindow = 6f, EclipseHold = 12f;
        internal bool EclipseReady => PaladinPrototypeActive && Time.time < eclipseReadyUntil;

        // ---- payoff numbers (tier 0-5) --------------------------------------------------------------------------

        private static int ExploitPercent(int tier) => 25 + 5 * tier;
        private static int ShatterPercent(int tier) => 35 + 5 * tier;
        private static int SunderCashPercent(int tier) => 30 + 5 * tier;
        private static int EclipseBurstPercent(int tier) => 35 + 5 * tier;
        private static int GroundPercent(PaladinRole role, int tier) => (role == Finisher ? 20 : 12) + 3 * tier;
        private static float OpenerSeconds(int tier) => 8f + tier;
        private static float GuardianRefund(int tier) => 2f + .5f * tier;

        // ---- keystone side -------------------------------------------------------------------------------------

        // Called on release, before the combo and the keystone's own effect.
        private void BeginRotationCast(Stats player, PaladinArt art, int rank)
        {
            if ((int)art >= KeystoneJobs.Length) return;
            var job = KeystoneJobs[(int)art];
            roleCasts[art] = new RoleCast { Expires = Time.time + 10f };
            if (job.Role == Guardian) GuardianPayoff(player, job.Aspect, PaladinTier(rank), PaladinArtName(art));
        }

        private void GuardianPayoff(Stats player, CelestialMark aspect, int tier, string name)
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
            GainConviction(player.Myself, inCombat: true, aspect == NoAspect ? SunAspect : aspect);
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

        private static (PaladinRole Role, CelestialMark Aspect, OpenerState State) NativeSpellJob(Spell spell)
        {
            string name = spell.SpellName;
            if (spell.Type is Spell.SpellType.Heal or Spell.SpellType.Beneficial or Spell.SpellType.Misc)
                return (Guardian, NativePaladinAspect(name), OpenerState.None);
            switch (name)
            {
                case "Lunar Madness": return (Opener, MoonAspect, OpenerState.Moonlit);
                case "Glare of Soluna": return (Opener, SunAspect, OpenerState.Sunlit);
                case "Smite": case "Celestial Smite": return (Finisher, SunAspect, OpenerState.None);
                case "Moonburst": case "Moon Bolt II": return (Finisher, MoonAspect, OpenerState.None);
            }
            var aspect = NativePaladinAspect(name);
            return (Builder, aspect == NoAspect ? SunAspect : aspect, OpenerState.None);
        }

        private static (PaladinRole Role, CelestialMark Aspect, OpenerState State) NativeSkillJob(Skill skill) => skill.SkillName switch
        {
            "Shield Bash" => (Opener, SunAspect, OpenerState.Stun),
            "Stunning Strike" => (Opener, SunAspect, OpenerState.Sunder),
            _ => (Builder, SunAspect, OpenerState.None)
        };

        // Native finishers spend every Sun and Moon orb, like finisher keystones, and fire these combos.
        private static readonly ComboSpec NativeSunCombo = C(ComboEffect.Holy, 5, S(ComboEffect.Burn, 20), S(ComboEffect.Splash, 30));
        private static readonly ComboSpec NativeMoonCombo = C(ComboEffect.Lifesteal, 3, S(ComboEffect.Slow, 20), S(ComboEffect.Mana, 4));
        private ComboCast nativeComboCast;

        private ComboCast BeginNativeCombo(Stats player, Spell spell)
        {
            var (sun, moon) = ConvictionOrbs;
            if (player == null || sun + moon <= 0) return null;
            conviction.Sun = conviction.Moon = 0;
            string name = spell.SpellName;
            var cast = new ComboCast { Name = name, SunSpec = NativeSunCombo, MoonSpec = NativeMoonCombo, Sun = sun, Moon = moon,
                Expires = Time.time + 5f };
            foreach (var step in NativeSunCombo.Active(sun).Concat(NativeMoonCombo.Active(moon)).Where(step => OnCast(step.Effect)))
                ApplyComboToAlly(player, player.Myself, step, name, MasteryKey(spell));
            KeystoneVisuals.CelestialCombo(player.Myself.transform, sun, moon);
            ReportSpellResult(name, ComboReport(sun, moon));
            return cast;
        }

        private int NativeTier(string key) => Mathf.Clamp(MasteryLevel(key) / 10, 0, 5);

        // A native Paladin spell landed on an enemy (once per hit).
        private void ObserveNativeRotationHit(ResolveFrame frame, Character enemy, int damage)
        {
            if (!PaladinPrototypeActive || frame?.Spell == null || damage <= 0) return;
            var spell = frame.Spell;
            if (frame != nativeRoleFrame)
            {
                nativeRoleFrame = frame;
                nativeRoleCast = new RoleCast { Expires = Time.time + 5f };
                var aspect = NativePaladinAspect(spell.SpellName);
                if (EclipseReady && IsDamageSpell(spell)) SpendEclipseOnNative(frame, enemy, damage);
                RegisterAspect(aspect == NoAspect ? NativeSpellJob(spell).Aspect : aspect, spell.SpellName);
                nativeComboCast = NativeSpellJob(spell).Role == Finisher ? BeginNativeCombo(GameData.PlayerStats, spell) : null;
            }
            if (nativeComboCast != null && !applyingCombo) ApplyComboHits(GameData.PlayerStats, enemy, damage, nativeComboCast);
            var job = NativeSpellJob(spell);
            ApplyRoleHit(job.Role, job.Aspect, job.State, NativeTier(MasteryKey(spell)), enemy, damage, spell.SpellName, nativeRoleCast);
        }

        // A native Paladin heal or buff resolved on an ally (rate-limited by the support tier cooldown).
        private void ObserveNativeGuardian(Spell spell)
        {
            if (!PaladinPrototypeActive || spell == null) return;
            var job = NativeSpellJob(spell);
            if (job.Role == Guardian) GuardianPayoff(GameData.PlayerStats, job.Aspect, NativeTier(MasteryKey(spell)), spell.SpellName);
        }

        private void ObserveNativeSkillRotation(Skill skill, Character enemy, int damage)
        {
            if (!PaladinPrototypeActive || skill == null || damage <= 0 || enemy == null) return;
            var job = NativeSkillJob(skill);
            ApplyRoleHit(job.Role, job.Aspect, job.State, NativeTier(PaladinNativeSkillKey(skill)), enemy, damage, skill.SkillName,
                new RoleCast { Expires = Time.time + 1f });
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
                        if (first) ApplyOpenerState(caster, enemy, state, tier, name);
                        break;
                    case Builder:
                        if (!cast.OrbGranted) { cast.OrbGranted = true; GainConviction(caster, inCombat: true, aspect); }
                        if (first) BuilderPayoff(player, enemy, dealt, aspect, tier, name);
                        break;
                    case Finisher:
                        if (first) FinisherPayoff(player, enemy, dealt, aspect, tier, name);
                        break;
                }
            }
            finally { applyingRole = false; }
        }

        private void ApplyOpenerState(Character caster, Character enemy, OpenerState state, int tier, string name)
        {
            if (!PaladinTargetSurvives(enemy)) return;
            float seconds = OpenerSeconds(tier);
            switch (state)
            {
                case OpenerState.Stun:
                    if (enemy.BossXp < 1f && !enemy.MyStats.Stunned) Stun(caster, enemy, 1f + .1f * tier);
                    break;
                case OpenerState.Sunder: ApplyPaladinSunder(enemy, seconds, name, stacks: 2); break;
                case OpenerState.Sunlit: ApplyPaladinMark(enemy, lunar: false, seconds, name); break;
                case OpenerState.Moonlit: ApplyPaladinMark(enemy, lunar: true, seconds, name); break;
            }
        }

        private void BuilderPayoff(Stats player, Character enemy, int dealt, CelestialMark aspect, int tier, string name)
        {
            var caster = player.Myself;
            if (!PaladinTargetSurvives(enemy)) return;
            int orbs = 0;
            if (IsStunned(enemy)) RotationHit(caster, enemy, Pct(dealt, ExploitPercent(tier)), GameData.DamageType.Physical, name + " · exploit", null);
            if (HasSunder(enemy))
            {
                orbs++;
                ApplyPaladinSunder(enemy, OpenerSeconds(tier), name); // builders deepen an existing Sunder by one stack
            }
            if (OppositeMark(enemy, aspect)) orbs++;
            if (InConsecration(enemy)) RotationHit(caster, enemy, Pct(dealt, GroundPercent(Builder, tier)), GameData.DamageType.Elemental, name + " · hallowed ground", null);
            if (orbs > 0)
                Schedule(player, ConvictionGainInterval + .05f, () => GainConviction(caster, inCombat: true, aspect, orbs));
        }

        private void FinisherPayoff(Stats player, Character enemy, int dealt, CelestialMark aspect, int tier, string name)
        {
            var caster = player.Myself;
            if (enemy == null) return;
            if (IsStunned(enemy))
            {
                RotationHit(caster, enemy, Pct(dealt, ShatterPercent(tier)), GameData.DamageType.Physical, name + " · shatter", null);
                KeystoneVisuals.RotationBurst(enemy.transform, new Color(.85f, .9f, 1f));
            }
            if (HasSunder(enemy))
            {
                int stacks = ConsumePaladinSunder(enemy);
                // One stack pays the base amount; each further stack adds half again (5 stacks = 3x).
                RotationHit(caster, enemy, Pct(dealt, SunderCashPercent(tier) * (1 + stacks) / 2), GameData.DamageType.Physical,
                    name + $" · sunder x{stacks}", null);
                if (PaladinTargetSurvives(enemy)) ArmorCrack(enemy, 8, 6f);
                KeystoneVisuals.RotationBurst(enemy.transform, new Color(1f, .6f, .3f));
            }
            if (paladinMarks.TryGetValue(enemy, out var mark) && mark.Until > Time.time)
            {
                bool opposite = aspect == NoAspect || (mark.Lunar ? aspect == SunAspect : aspect == MoonAspect);
                if (opposite)
                {
                    ClearEnemyDebuff(enemy, mark.Lunar ? EnemyDebuff.PaladinMoonlit : EnemyDebuff.PaladinSunlit);
                    paladinMarks.Remove(enemy);
                    RotationHit(caster, enemy, Pct(dealt, EclipseBurstPercent(tier)), GameData.DamageType.Magic, name + " · eclipse burst", "Holy");
                    KeystoneVisuals.RotationBurst(enemy.transform, mark.Lunar ? new Color(.62f, .76f, 1f) : new Color(1f, .8f, .35f));
                }
                else
                    foreach (var other in EnemiesNear(caster, enemy.transform.position, 6f).Where(other => other != enemy).Take(2))
                        ApplyPaladinMark(other, mark.Lunar, 8f, name);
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

        private bool OppositeMark(Character enemy, CelestialMark aspect) =>
            aspect != NoAspect && paladinMarks.TryGetValue(enemy, out var mark) && mark.Until > Time.time
            && mark.Lunar == (aspect == SunAspect);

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

        // ---- Eclipse -------------------------------------------------------------------------------------------

        private void RegisterAspect(CelestialMark aspect, string source)
        {
            if (aspect == NoAspect || !PaladinPrototypeActive) return;
            float now = Time.time;
            if (eclipseTrail.Last != NoAspect && eclipseTrail.Last != aspect && now - eclipseTrail.At <= EclipseWindow)
            {
                eclipseReadyUntil = now + EclipseHold;
                eclipseTrail = (NoAspect, 0f);
                var caster = GameData.PlayerStats?.Myself;
                if (caster != null) KeystoneVisuals.EclipseReady(caster.transform);
                ReportSpellResult(source, "aligns Sun and Moon: Eclipse! Your next keystone is free and its combos are one orb stronger.");
                return;
            }
            eclipseTrail = (aspect, now);
        }

        private bool ConsumeEclipse()
        {
            if (!EclipseReady) return false;
            eclipseReadyUntil = 0f;
            return true;
        }

        private void SpendEclipseOnNative(ResolveFrame frame, Character enemy, int damage)
        {
            if (!ConsumeEclipse()) return;
            var player = GameData.PlayerStats;
            int tier = NativeTier(MasteryKey(frame.Spell));
            RestoreMana(player, Mathf.Max(1, frame.Spell.ManaCost), frame.Spell.SpellName + " · Eclipse");
            RotationHit(player.Myself, enemy, Pct(damage, 30 + 5 * tier), GameData.DamageType.Magic, frame.Spell.SpellName + " · Eclipse", "Holy");
            KeystoneVisuals.RotationBurst(enemy.transform, new Color(.9f, .85f, 1f));
        }

        // Keystone mana with Eclipse taken into account.
        private int KeystoneManaNow(PaladinArt art, int rank, Stats player) => EclipseReady ? 0 : PaladinMana(art, rank, player);

        private void ResetPaladinRotation()
        {
            nativeComboCast = null;
            roleCasts.Clear();
            nativeRoleFrame = null;
            nativeRoleCast = null;
            eclipseTrail = default;
            eclipseReadyUntil = 0f;
            consecratedGround.Clear();
        }

        // ---- text ----------------------------------------------------------------------------------------------

        private static string AspectGlyph(CelestialMark aspect) => aspect == SunAspect ? "☀ Sun" : aspect == MoonAspect ? "☾ Moon" : "Neutral";

        private static string StateName(OpenerState state) => state switch
        {
            OpenerState.Stun => "a stun",
            OpenerState.Sunder => "Sunder",
            OpenerState.Sunlit => "Sunlit",
            OpenerState.Moonlit => "Moonlit",
            OpenerState.Consecrated => "hallowed ground",
            _ => "nothing"
        };

        private static string RoleText(PaladinRole role, CelestialMark aspect, OpenerState state, int tier, bool keystone)
        {
            string head = $"Role: {role} · {AspectGlyph(aspect)}";
            string body = role switch
            {
                Opener => state == OpenerState.Consecrated
                    ? $"Its ground counts as hallowed: Builders deal +{GroundPercent(Builder, tier)}% and Finishers +{GroundPercent(Finisher, tier)}% to enemies standing in it, and Sundering Tide roots and burns enemies pushed into it."
                    : $"Its first hit on each enemy applies {(state == OpenerState.Sunder ? "two Sunder stacks" : StateName(state))}{(state == OpenerState.Stun ? $" ({1f + .1f * tier:0.#}s, non-boss)" : $" for {OpenerSeconds(tier):0}s")}, ready for your Builders and Finishers.",
                Builder => $"Builds a {(aspect == MoonAspect ? "Moon" : "Sun")} orb on landing. Against a stunned enemy it adds {ExploitPercent(tier)}% damage; a Sundered or opposite-marked enemy gives extra orbs, and a Sundered enemy gains a Sunder stack (up to {MaxSunderStacks}); hallowed ground adds {GroundPercent(Builder, tier)}%.",
                Finisher => $"Cashes in states: a stun shatters for +{ShatterPercent(tier)}%, every Sunder stack is consumed for +{SunderCashPercent(tier)}% (each extra stack adds half again) and 8% armor break,an opposite mark is consumed for a +{EclipseBurstPercent(tier)}% Holy burst (a matching mark spreads to two enemies instead), and hallowed ground adds {GroundPercent(Finisher, tier)}%.",
                _ => (keystone ? "In combat, " : "In combat (once per few seconds), ") + $"shortens your Builder and Opener keystone cooldowns by {GuardianRefund(tier):0.#}s and builds an orb."
            };
            return head + "\n" + body;
        }

        private const string EclipseRule = "Eclipse: a Sun cast followed by a Moon cast (or the reverse) within 6s makes your next keystone free and its combos one orb stronger. A native damage spell can take it instead for a mana refund and a Holy burst.";

        internal string PaladinRotationDescription(PaladinArt art, int rank)
        {
            if ((int)art >= KeystoneJobs.Length) return "";
            var job = KeystoneJobs[(int)art];
            return "\n\n" + RoleText(job.Role, job.Aspect, job.State, PaladinTier(rank), keystone: true)
                + (EclipseReady ? "\nEclipse is ready: this cast is free." : "")
                + "\n" + EclipseRule;
        }

        internal static bool IsNativePaladinSpell(Spell spell) => spell != null && GameData.ClassDB?.Paladin != null
            && spell.UsedBy?.Contains(GameData.ClassDB.Paladin) == true && !IsPaladinKeystoneSpell(spell) && !IsPaladinSkillKey(spell.Id);

        internal string NativeSpellRotationLine(Spell spell)
        {
            if (spell == null || !IsPaladin(GameData.PlayerStats)) return null;
            var job = NativeSpellJob(spell);
            return RoleText(job.Role, job.Aspect, job.State, NativeTier(MasteryKey(spell)), keystone: false)
                + (job.Role == Finisher ? $"\nSpends all your Sun and Moon orbs. ☀ {ComboSpecText(NativeSunCombo)}. ☾ {ComboSpecText(NativeMoonCombo)}." : "")
                + "\nPayoffs grow with this spell's mastery tier.";
        }

        internal string NativeSkillRotationLine(Skill skill)
        {
            var job = NativeSkillJob(skill);
            return RoleText(job.Role, job.Aspect, job.State, NativeTier(PaladinNativeSkillKey(skill)), keystone: false)
                + "\nPayoffs grow with this skill's mastery tier.";
        }
    }

    internal static partial class KeystoneVisuals
    {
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
