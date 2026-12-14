using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private enum ControlStyle { None, Prison, Winter, Bramble, Canopy }

        private const float ControlRadius = 4.5f;
        private const int ControlTargetsPerWave = 3;
        private const float DreamPrisonDuration = 10f;
        private const float DreamPrisonSlowDuration = 20f;
        private const int DreamPrisonSlow = 35;
        private const int DreamBondPercent = 15;
        private const int DreamBondRank = 4;
        private readonly Dictionary<Stats, (Character Caster, float End, int Scene, float BondEnd)> dreamPrisonSlows =
            new Dictionary<Stats, (Character, float, int, float)>();

        private static string DreamBondDescription =>
            $"Bonds the enemy to you for {DreamPrisonDuration:0}s. Your damage to them increases by {DreamBondPercent}% and their damage to you falls by {DreamBondPercent}%.";

        private int DreamPrisonSlowFor(Stats target) => target != null && target.Myself != null && target.Myself.Alive
            && dreamPrisonSlows.TryGetValue(target, out var slow) && slow.End > Time.time && slow.Caster != null
            && slow.Caster.Alive && slow.Scene == UnityEngine.SceneManagement.SceneManager.GetActiveScene().handle ? DreamPrisonSlow : 0;

        private bool HasDreamBond(Character enemy, Character caster) => enemy != null && enemy.MyStats != null && caster != null && caster.Alive
            && dreamPrisonSlows.TryGetValue(enemy.MyStats, out var slow) && slow.Caster == caster && slow.BondEnd > Time.time
            && slow.Scene == UnityEngine.SceneManagement.SceneManager.GetActiveScene().handle;

        private int DreamBondDamage(Character source, Character target, int damage)
        {
            if (HasDreamBond(target, source)) return Scale(damage, DreamBondPercent);
            return HasDreamBond(source, target) ? Scale(damage, -DreamBondPercent) : damage;
        }

        private static float DreamPrisonAttackProgress(float frameProgress, Stats attacker)
        {
            int slow = active?.DreamPrisonSlowFor(attacker) ?? 0;
            return frameProgress * (1f - slow / 100f);
        }

        private static IEnumerable<CodeInstruction> SlowDreamPrisonAttack(IEnumerable<CodeInstruction> instructions)
        {
            var code = instructions.ToList();
            var main = AccessTools.Field(typeof(Stats), "ActualMHAtkDelay");
            var off = AccessTools.Field(typeof(Stats), "ActualOHAtkDelay");
            var adjust = AccessTools.DeclaredMethod(typeof(FusionGameplay), nameof(DreamPrisonAttackProgress));
            var sites = Enumerable.Range(1, code.Count - 1).Where(i =>
                (code[i].StoresField(main) || code[i].StoresField(off)) && code[i - 1].opcode == OpCodes.Sub).ToArray();
            if (sites.Length != 2) throw new InvalidOperationException("Dream Prison could not locate both native attack countdowns.");
            foreach (int i in Enumerable.Reverse(sites))
            {
                var load = new CodeInstruction(OpCodes.Ldarg_0).MoveLabelsFrom(code[i - 1]).MoveBlocksFrom(code[i - 1]);
                code.Insert(i - 1, new CodeInstruction(OpCodes.Call, adjust));
                code.Insert(i - 1, load);
            }
            return code;
        }
        private readonly Dictionary<Character, (Character Caster, int Rank, int Damage, float End)> dreamPrisons =
            new Dictionary<Character, (Character, int, int, float)>();
        private const int WinterImpact = 50;
        private const int WinterResisted = 31;
        private const float BrambleDamageMultiplier = 1.15f;
        private const int BramblePoisonChance = 15;
        private const int BramblePoisonSeconds = 4;
        private const int BrambleResistanceRank = 6;
        private const int BrambleResistanceLoss = 10;
        private const float BrambleResistanceSeconds = 6f;
        private const string BramblePoisonName = "Bramble Arrowstorm poison";
        private readonly Dictionary<Character, int> bramblePoisonMisses = new Dictionary<Character, int>();
        private Stats bramblePoisonCaster;
        private int bramblePoisonScene;
        private const int CanopyImpact = 47;
        private const float CanopyRadius = 7.5f;
        private const float CanopyDamageMultiplier = 4.45f;
        private const double CanopyHealingShare = 8d;
        private const float CanopyRetargetTime = 1.65f;
        private const float CanopyFlight = .4f;

        private static ControlStyle KeystoneControlStyle(int branch, int node)
        {
            if ((branch, node) == (15, 18)) return ControlStyle.Prison;
            if ((branch, node) == (12, 18)) return ControlStyle.Winter;
            if ((branch, node) == (3, 19)) return ControlStyle.Bramble;
            if ((branch, node) == (11, 19)) return ControlStyle.Canopy;
            return ControlStyle.None;
        }

        private static int DreamImpactPower(int rank) => 92 + rank * 2;
        private static float WinterFreeze(int rank) => rank >= 10 ? 1.85f : rank >= 6 ? 1.4f : rank >= 2 ? 1.25f : 1.1f;
        private static int WinterShatter(int rank) => rank >= 10 ? 67 : rank >= 8 ? 60 : rank >= 4 ? 54 : 50;
        private static int BrambleVolleys(int rank) => rank >= 8 ? 5 : rank >= 4 ? 4 : 3;
        private static int BrambleImpact(int rank) => rank >= 8 ? 39 : rank >= 4 ? 44 : 50;
        private static int BrambleVenom(int rank) => rank >= 10 ? 12 : 8;
        private static int CanopyRepeatImpact(int rank) => rank >= 8 ? 38 : rank >= 5 ? 34 : 30;
        private static float CanopyRetargetRange(int rank) => rank >= 8 ? 8f : rank >= 5 ? 7f : 6f;
        private static int BrambleVenomDamage(int damage, int rank, int level) =>
            Math.Min(Pct(damage, BrambleVenom(rank)), 4 + level + (rank >= 10 ? 8 : 0));

        private static string ControlTitle(ControlStyle style)
        {
            switch (style)
            {
                case ControlStyle.Prison: return "Single-target interruption and slowdown";
                case ControlStyle.Winter: return "Single-target freeze and shatter";
                case ControlStyle.Bramble: return "Rooting volleys and stacking poison";
                default: return "Redirectable volleys";
            }
        }

        private static string ControlHeadline(ControlStyle style, Func<int, int> hit, int rank)
        {
            switch (style)
            {
                case ControlStyle.Prison: return $"{DreamPrisonDuration:0}s interruption trap · {hit(DreamImpactPower(rank))} void damage on trigger · {DreamPrisonSlow}% slower attacks for {DreamPrisonSlowDuration:0}s";
                case ControlStyle.Winter: return $"{hit(WinterImpact)} elemental area damage · freeze and shatter";
                case ControlStyle.Bramble: return $"{BrambleVolleys(rank)} volleys · {hit(BrambleImpact(rank))} physical damage each · {BramblePoisonChance}% starting poison chance";
                default: return $"{hit(CanopyImpact)} physical damage to each fresh target · {CanopyHealingShare}% volley healing";
            }
        }

        private static string DescribeControl(ControlStyle style, int damage, int rank, Func<int, int> liveHit = null,
            (int Rooted, int Immune)? brambleVenom = null)
        {
            switch (style)
            {
                case ControlStyle.Prison:
                    liveHit ??= percent => Pct(damage, percent);
                    return $"For {DreamPrisonSlowDuration:0}s, one enemy attacks {DreamPrisonSlow}% less often and their new spell casts take {DreamPrisonSlow}% longer."
                        + $" The first spell or active combat skill they attempt within {DreamPrisonDuration:0}s is interrupted and deals {liveHit(DreamImpactPower(rank))} Void damage. The slowdown lasts its full duration after the interruption. Basic attacks do not trigger it."
                        + (rank >= DreamBondRank ? " " + DreamBondDescription : "");
                case ControlStyle.Winter:
                    liveHit ??= percent => Pct(damage, percent);
                    return $"Strike up to {ControlTargetsPerWave} enemies within {ControlRadius:0.0}m for {liveHit(WinterImpact)} elemental damage. Freeze one susceptible enemy already chilled by a cold attack for {WinterFreeze(rank):0.##}s and reduce its armor by 8% until thawed. While that freeze holds, a shatter deals {liveHit(WinterShatter(rank))} extra elemental damage. If nobody can be frozen, chill the targets and deal a smaller {liveHit(WinterResisted)} follow-up hit to one enemy.";
                case ControlStyle.Bramble:
                    string venom = brambleVenom.HasValue
                        ? $" A successful root deals {brambleVenom.Value.Rooted} additional poison damage. One immune enemy in that volley takes a smaller {brambleVenom.Value.Immune} poison hit."
                        : " A successful root deals extra poison damage. One immune enemy in that volley takes a smaller poison hit.";
                    int impact = BrambleImpact(rank);
                    return $"{BrambleVolleys(rank)} arrow volleys each strike up to {ControlTargetsPerWave} enemies inside {ControlRadius:0.0}m for {liveHit?.Invoke(impact) ?? Pct(damage, impact)} physical damage. Only the first volley roots up to two susceptible enemies for {BrambleArrowstormRootSeconds(rank):0.##}s."
                        + venom
                        + $" Each enemy starts at {BramblePoisonChance}% poison chance. Every damaging volley that fails to poison that enemy adds {BramblePoisonChance} percentage points to the next roll for that enemy, even across casts. A proc resets its chance and applies a separate {BramblePoisonSeconds}s stack based on HP lost to that volley, scaled by your Atlas poison damage."
                        + (rank >= BrambleResistanceRank ? $" Damaging volleys also reduce poison resistance by up to {BrambleResistanceLoss} points for {BrambleResistanceSeconds:0}s, refreshing the duration." : "");
                default:
                    liveHit ??= percent => Pct(damage, percent);
                    return $"Fire two arrow volleys, each striking up to {ControlTargetsPerWave} enemies within {CanopyRadius:0.0}m. The second volley can follow a newly selected, engaged enemy within {CanopyRetargetRange(rank):0}m of the first impact when you retarget during the first {CanopyRetargetTime:0.##}s. A redirected volley favors fresh targets. A volley that stays at the original impact favors enemies hit by the first volley. The first hit on each enemy deals {liveHit(CanopyImpact)} physical damage. Repeat hits deal {liveHit(CanopyRepeatImpact(rank))}."
                        + $" Each volley heals every injured ally in its impact area, including your companion, for {CanopyHealingShare}% of the total health that volley removed from enemies.";
            }
        }

        private string ReleaseControl(Stats player, ControlStyle style, Character selected, int rank, int damage)
        {
            var caster = player.Myself;
            if (style == ControlStyle.Prison) return CastDreamPrison(caster, selected, rank, damage);
            if (style == ControlStyle.Winter) OpenEternalWinter(player, selected, rank, damage);
            else if (style == ControlStyle.Bramble) StartBrambleVolley(player, selected, rank, damage);
            else StartCanopyVolley(player, selected, rank, damage);
            return null;
        }

        private string CastDreamPrison(Character caster, Character enemy, int rank, int damage)
        {
            if (!CanOpenAgainst(enemy, caster) || enemy.Invulnerable) return "Dream Prison found no valid target.";
            var site = enemy.transform.position;
            var tint = KeystoneVisuals.ColorFor("Drowse");
            KeystoneVisuals.GroundPulse(site, tint, 1.35f, KeystoneParticles.Motion.Spores);
            dreamPrisons[enemy] = (caster, rank, Pct(damage, DreamImpactPower(rank)), Time.time + DreamPrisonDuration);
            dreamPrisonSlows[enemy.MyStats] = (caster, Time.time + DreamPrisonSlowDuration,
                UnityEngine.SceneManagement.SceneManager.GetActiveScene().handle, rank >= DreamBondRank ? Time.time + DreamPrisonDuration : 0f);
            MarkEnemyDebuff(enemy, EnemyDebuff.DreamPrison, DreamPrisonDuration, "Dream Prison");
            MarkEnemyDebuff(enemy, EnemyDebuff.DreamPrisonSlow, DreamPrisonSlowDuration, "Dream Prison", announce: false);
            if (rank >= DreamBondRank) MarkEnemyDebuff(enemy, EnemyDebuff.DreamBond, DreamPrisonDuration, "Dream Prison");
            else ClearEnemyDebuff(enemy, EnemyDebuff.DreamBond);
            if (!Engaged(enemy, caster)) enemy.MyNPC.AggroOn(caster);
            return $"Dream Prison marked {enemy.MyStats.MyName}.";
        }

        private void InstallDreamPrisonHooks()
        {
            foreach (var method in AccessTools.GetDeclaredMethods(typeof(CastSpell)).Where(method =>
                (method.Name is "StartSpell" or "StartSpellNoAnim") && method.GetParameters().FirstOrDefault()?.ParameterType == typeof(Spell)))
                harmony.Patch(method, prefix: PatchMethod(nameof(AllowDreamPrisonSpell)));
            foreach (var method in AccessTools.GetDeclaredMethods(typeof(UseSkill)).Where(method => method.Name is "DoSkill" or "DoSkillNoChecks"))
                harmony.Patch(method, prefix: PatchMethod(nameof(AllowDreamPrisonSkill)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(NPC), "DoPowerAttack"), prefix: PatchMethod(nameof(AllowDreamPrisonPowerAttack)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Stats), "Update"), transpiler: PatchMethod(nameof(SlowDreamPrisonAttack)));
        }

        [HarmonyPriority(Priority.First)]
        private static bool AllowDreamPrisonSpell(CastSpell __instance, Spell __0) => __0 == null
            || active?.TriggerDreamPrison(__instance.MyChar, "spell") != true;

        [HarmonyPriority(Priority.First)]
        private static bool AllowDreamPrisonSkill(Character ___MyChar) => active?.TriggerDreamPrison(___MyChar, "skill") != true;

        private static bool AllowDreamPrisonPowerAttack(NPC __instance, ref float ___powerAttackTimer, float ___PowerAttackFreq)
        {
            if (active?.TriggerDreamPrison(AsCharacter(__instance), "power attack") != true) return true;
            ___powerAttackTimer = ___PowerAttackFreq;
            return false;
        }

        private bool TriggerDreamPrison(Character enemy, string attempt)
        {
            if (enemy == null || !dreamPrisons.TryGetValue(enemy, out var trap) || trap.End <= Time.time
                || !Engaged(enemy, trap.Caster) || !trap.Caster.Alive || enemy.Invulnerable) return false;
            dreamPrisons.Remove(enemy);
            ClearEnemyDebuff(enemy, EnemyDebuff.DreamPrison);
            ReportSpellResult("Dream Prison", $"interrupts {enemy.MyStats.MyName}'s {attempt}.");
            var tint = KeystoneVisuals.ColorFor("Drowse");
            KeystoneVisuals.Bolt(Elevated(trap.Caster), Elevated(enemy), tint, .09f);
            PlayKeystoneAccent(Technique.Drowse, enemy.transform.position, gain: .78f);
            Schedule(trap.Caster.MyStats, .08f, () => Hit(trap.Caster, enemy, trap.Damage,
                type: GameData.DamageType.Void, spellName: "Dream Prison"), origin: (15, 18, trap.Rank));
            return true;
        }

        private IOrderedEnumerable<Character> OrderedControlTargets(Character caster, Character selected, Vector3 center) =>
            EnemiesNear(caster, center, ControlRadius).OrderByDescending(enemy => enemy == selected);

        private static bool CanFreeze(Character target) => !target.MyStats.Unstunnable && !target.MyStats.Rooted
            && !target.MyStats.Stunned && target.MyStats.StunCooldown <= 0;

        private void OpenEternalWinter(Stats player, Character selected, int rank, int damage)
        {
            var caster = player.Myself;
            var center = selected.transform.position;
            var tint = KeystoneVisuals.ColorFor("Hail");
            KeystoneAreaEffect.Spawn(center, ControlRadius, 1.55f, KeystoneAreaEffect.Form.Hail, tint);
            PlayKeystoneAccent(Technique.Hail, center);
            var hit = new List<Character>(ControlTargetsPerWave);
            var targets = OrderedControlTargets(caster, selected, center).OrderByDescending(enemy => CanFreeze(enemy) && IsChilled(enemy))
                .Take(ControlTargetsPerWave).ToArray();
            foreach (var target in targets)
                if (Hit(caster, target, Pct(damage, WinterImpact), canOpen: true, type: GameData.DamageType.Elemental) > 0
                    && target.Alive) hit.Add(target);

            float freeze = WinterFreeze(rank);
            Character frozen = null;
            foreach (var target in hit.Where(IsChilled))
            {
                if (!TryRankFreeze(caster, target, freeze)) continue;
                frozen = target;
                break;
            }
            foreach (var target in hit)
                if (target != frozen) ObserveColdHit(target);
            var focus = frozen ?? hit.FirstOrDefault(target => target == selected) ?? hit.FirstOrDefault();
            if (focus == null) return;
            bool froze = frozen != null;
            float thaw = froze ? keystoneStuns[frozen.MyStats] : 0f;
            if (froze) KeystoneVisuals.GroundPulse(frozen.transform.position, tint, 1.35f, KeystoneParticles.Motion.Wisps);

            Schedule(player, freeze * .65f, () =>
            {
                if (!NearField(caster, center) || !Engaged(focus, caster) || focus.Invulnerable || !Near(caster, focus, KeystoneEffectReach(caster))
                    || !Visible(focus) || (focus.transform.position - center).sqrMagnitude > ControlRadius * ControlRadius) return;
                if (froze && (!keystoneStuns.TryGetValue(focus.MyStats, out float expiry) || expiry != thaw
                    || Time.time >= expiry || !focus.MyStats.Stunned || focus.MyStats.Unstunnable)) return;
                var point = focus.transform.position;
                KeystoneParticles.Emit(point, tint, KeystoneParticles.Motion.Ice, 16, 1.65f, .65f);
                KeystoneVisuals.GroundPulse(point, tint, 1.6f, KeystoneParticles.Motion.Ice);
                PlayKeystoneAccent(Technique.Hail, point, gain: .62f);
                Hit(caster, focus, Pct(damage, froze ? WinterShatter(rank) : WinterResisted),
                    type: GameData.DamageType.Elemental, spellName: froze ? "Eternal Winter shatter" : "Eternal Winter frostbite");
            });
        }

        private void StartBrambleVolley(Stats player, Character selected, int rank, int damage)
        {
            var caster = player.Myself;
            var center = selected.transform.position;
            var tint = KeystoneVisuals.ColorFor("Bramble");
            int volleys = BrambleVolleys(rank);
            KeystoneAreaEffect.Spawn(center, ControlRadius, .75f + (volleys - 1) * 1.05f, KeystoneAreaEffect.Form.Bramble, tint, pulse: false);
            for (int wave = 0; wave < volleys; wave++)
            {
                bool first = wave == 0;
                float fall = .35f + wave * 1.05f;
                Schedule(player, fall, () =>
                {
                    if (NearField(caster, center)) KeystoneVisuals.ArrowHail(center, tint, ControlRadius, true);
                });
                Schedule(player, fall + .4f, () =>
                {
                    if (!NearField(caster, center)) return;
                    KeystoneAreaEffect.Spawn(center, ControlRadius, 1.1f, KeystoneAreaEffect.Form.Bramble, tint);
                    PlayKeystoneAccent(Technique.Bramble, center, gain: .62f);
                    var targets = OrderedControlTargets(caster, selected, center).Take(ControlTargetsPerWave).ToArray();
                    int impact = Pct(damage, BrambleImpact(rank));
                    var damageTaken = new int[targets.Length];
                    for (int i = 0; i < targets.Length; i++)
                        damageTaken[i] = Hit(caster, targets[i], impact, canOpen: true);
                    for (int i = 0; i < targets.Length; i++)
                    {
                        var target = targets[i];
                        if (damageTaken[i] <= 0 || !target.Alive || target.MyStats.CurrentHP <= 0) continue;
                        if (rank >= BrambleResistanceRank)
                            MarkEnemyDebuff(target, EnemyDebuff.BrambleResistance, BrambleResistanceSeconds);
                        int roll = UnityEngine.Random.Range(0, 100);
#if PALADIN_FIXTURE
                        roll = BrambleFixtureRoll?.Invoke(target) ?? roll;
#endif
                        if (RollBramblePoison(target, roll))
                            ApplyBramblePoison(player, target, damageTaken[i]);
                    }
                    if (first) RootBrambleTargets(player, targets, rank, damage, tint);
                });
            }
        }

        private void StartCanopyVolley(Stats player, Character original, int rank, int damage)
        {
            var caster = player.Myself;
            var origin = original.transform.position;
            var tint = KeystoneVisuals.ColorFor("Volley");
            var struck = new HashSet<Character>();
            float reach = CanopyRetargetRange(rank);

            void Volley(Character focus, Vector3 center, bool redirected = false)
            {
                if (!NearField(caster, center)) return;
                KeystoneVisuals.ArrowHail(center, tint, CanopyRadius, false);
                KeystoneAreaEffect.Spawn(center, CanopyRadius, .75f, KeystoneAreaEffect.Form.Canopy, tint);
                Schedule(player, CanopyFlight, () =>
                {
                    if (!NearField(caster, center)) return;
                    PlayKeystoneAccent(Technique.Volley, center, gain: .62f);
                    var targets = EnemiesNear(caster, center, CanopyRadius)
                        .Where(enemy => enemy == original || Engaged(enemy, caster))
                        .OrderBy(enemy => redirected ? struck.Contains(enemy) : !struck.Contains(enemy))
                        .ThenByDescending(enemy => enemy == focus)
                        .Take(ControlTargetsPerWave).ToArray();
                    long totalDamage = 0;
                    foreach (var target in targets)
                    {
                        int power = struck.Contains(target) ? CanopyRepeatImpact(rank) : CanopyImpact;
                        int landed = Hit(caster, target, Pct(damage, power), canOpen: target == original, spellName: "Canopy Volley");
                        if (landed <= 0) continue;
                        struck.Add(target);
                        totalDamage += landed;
                    }
                    int healing = (int)Math.Min(int.MaxValue, Math.Round(totalDamage * (CanopyHealingShare / 100d)));
                    if (healing <= 0) return;
                    foreach (var ally in Allies(caster).Distinct().Where(ally => Friendly(ally, caster)
                        && (ally.transform.position - center).sqrMagnitude <= CanopyRadius * CanopyRadius))
                        if (Heal(ally, healing, fromDamage: true, damageHealLabel: "Volley Heal"))
                            KeystoneVisuals.RecipientBloom(ally.transform);
                });
            }

            Schedule(player, .35f, () => Volley(original, origin));
            Schedule(player, CanopyRetargetTime, () =>
            {
                var focus = AsCharacter(GameData.PlayerControl?.CurrentTarget);
                if (focus != original && Engaged(focus, caster) && !focus.Invulnerable && Visible(focus)
                    && Near(caster, focus, KeystoneEffectReach(caster)) && (focus.transform.position - origin).sqrMagnitude <= reach * reach)
                    Volley(focus, focus.transform.position, redirected: true);
                else
                    Volley(original, origin);
            });
        }

        private bool RollBramblePoison(Character target, int roll)
        {
            bramblePoisonMisses.TryGetValue(target, out int misses);
            if (roll < (misses + 1) * BramblePoisonChance)
            {
                bramblePoisonMisses.Remove(target);
                return true;
            }
            bramblePoisonMisses[target] = misses + 1;
            return false;
        }

        private void TrimBramblePoison(Stats player)
        {
            int scene = SceneManager.GetActiveScene().handle;
            if (bramblePoisonCaster != player || bramblePoisonScene != scene)
            {
                bramblePoisonMisses.Clear();
                bramblePoisonCaster = player;
                bramblePoisonScene = scene;
            }
            if (bramblePoisonMisses.Count == 0) return;
            foreach (var target in bramblePoisonMisses.Keys.Where(target => target == null || !target.Alive).ToArray())
                bramblePoisonMisses.Remove(target);
        }

        private static void ApplyPoisonResistanceDebuffs(Stats __instance, ref int __result)
        {
            if (__instance.Myself == null || active == null || __result <= 0) return;
            var target = __instance.Myself;
            int reduction = Math.Max(
                active.HasPoisonMarker(target, EnemyDebuff.BrambleResistance) ? BrambleResistanceLoss : 0,
                active.HasPoisonMarker(target, EnemyDebuff.TangleResistance) ? TangleResistanceLoss : 0);
            if (active.HasPoisonMarker(target, EnemyDebuff.ToxicityResistance)) reduction = Math.Max(reduction, ToxicityResistanceLoss);
            if (active.HasPoisonMarker(target, EnemyDebuff.MeltingBonesResistance)) reduction = Math.Max(reduction, MeltingBonesResistanceLoss);
            __result = Math.Max(0, __result - reduction);
        }

        private static int BramblePoisonTick(int damageTaken, int tickIndex) =>
            damageTaken / BramblePoisonSeconds + (tickIndex < damageTaken % BramblePoisonSeconds ? 1 : 0);

        private void ApplyBramblePoison(Stats player, Character target, int damageTaken)
        {
            var caster = player.Myself;
            int poisonDamage = Scale(damageTaken, WorldrootGameplay.SpellSchoolDamage(player, AtlasStat.PoisonDamage));
            MarkEnemyDebuff(target, EnemyDebuff.BramblePoison, BramblePoisonSeconds, announce: false);
            ReportSpellResult("Bramble Arrowstorm",
                $"poisons {target.MyStats.MyName} for {poisonDamage} damage over {BramblePoisonSeconds}s before resistance.");
            KeystoneParticles.Emit(target.transform.position + Vector3.up * .55f,
                KeystoneVisuals.ColorFor("Spores"), KeystoneParticles.Motion.Spores, 8, .65f, .4f);
            for (int tick = 0; tick < BramblePoisonSeconds; tick++)
            {
                int amount = BramblePoisonTick(poisonDamage, tick);
                if (amount > 0) Schedule(player, tick + 1, () =>
                {
                    if (!caster.Alive || !Engaged(target, caster) || target.Invulnerable || target.MyStats.CurrentHP <= 0) return;
                    // This secondary poison effect inherits the volley power and adds only its own school's bonus.
                    if (Hit(caster, target, amount, type: GameData.DamageType.Poison, spellName: BramblePoisonName,
                        periodic: true, masteryScaled: false, requireLineOfSight: false) > 0)
                        AddMasteryExperience(caster, AbilityKey(3, 19));
                });
            }
        }

        private void RootBrambleTargets(Stats player, Character[] targets, int rank, int damage, Color tint)
        {
            var caster = player.Myself;
            int poison = BrambleVenomDamage(damage, rank, player.Level);
            int roots = 0;
            bool immuneHit = false;
            for (int i = 0; i < targets.Length; i++)
            {
                var target = targets[i];
                if (!Engaged(target, caster)) continue;
                if (roots < 2 && TryBrambleRoot(caster, target, rank, tint, BrambleArrowstormRootSeconds(rank)))
                {
                    roots++;
                    Hit(caster, target, poison, type: GameData.DamageType.Poison,
                        spellName: "Bramble Arrowstorm venom", grantDirectMastery: false);
                }
                else if (!immuneHit && target.MyStats.Unstunnable)
                {
                    immuneHit = true;
                    Hit(caster, target, Pct(poison, 35), type: GameData.DamageType.Poison,
                        spellName: "Bramble Arrowstorm thorns", grantDirectMastery: false);
                }
            }
        }
    }
}
