using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private enum Technique { Grove, Seed, Arc, Spear, Pounce, Briars, Spores, Moonwell, Ash, Sunburst, Quake, Wisps,
            Comet, Hail, Drowse, Arrow, Volley, Cloud, Geyser, Bark, Hunt, Blood, Sun, Bramble, Cosmic, Guardian, SpiritMage }

        private static readonly Technique[,] KeystoneTechniques =
        {
            { Technique.Bark, Technique.Grove }, { Technique.Cloud, Technique.Spear }, { Technique.Pounce, Technique.Hunt },
            { Technique.Briars, Technique.Bramble }, { Technique.Moonwell, Technique.Geyser }, { Technique.Ash, Technique.Sunburst },
            { Technique.Quake, Technique.Bark }, { Technique.Drowse, Technique.Wisps }, { Technique.Comet, Technique.Arrow },
            { Technique.Pounce, Technique.Hunt }, { Technique.Spores, Technique.Comet }, { Technique.Seed, Technique.Volley },
            { Technique.Hail, Technique.Geyser }, { Technique.Briars, Technique.Blood }, { Technique.Quake, Technique.Geyser },
            { Technique.Drowse, Technique.Moonwell }, { Technique.Sun, Technique.Ash }, { Technique.Spores, Technique.Arc },
            { Technique.Guardian, Technique.SpiritMage }, { Technique.Comet, Technique.Cosmic }
        };

        private readonly Dictionary<Stats, float> keystoneStuns = new Dictionary<Stats, float>();
        private Action<Stats> recalculateStatusEffects;

        private static void AnimateKeystone(int branch, int node, Character caster, Character focused)
        {
            var animator = caster.GetMyAnim();
            if (animator != null) animator.SetTrigger("CastAtk");
            var release = focused ?? caster;
            if (!WorldrootGameplay.IsDruid(GameData.PlayerStats))
            {
                KeystoneVisuals.NamedRelease(branch, node, release.transform.position, caster.transform.forward);
                if (release == caster)
                    KeystoneSpellEffects.Impact(KeystoneSpellEffects.DruidFamily(branch, node), caster.transform.position,
                        caster.transform.forward, .72f, light: false);
                return;
            }
            KeystoneVisuals.DruidKeystoneRelease(branch, node, caster, release);
        }

        private static int TechniqueDamage(int damage, int percent, int rank) =>
            Pct(damage, rank >= 3 ? percent + 3 : percent);

        private static GameData.DamageType DamageTypeFor(Technique technique)
        {
            switch (technique)
            {
                case Technique.Arc:
                case Technique.Spear:
                case Technique.Ash:
                case Technique.Sunburst:
                case Technique.Cloud:
                case Technique.Geyser:
                case Technique.Hail: return GameData.DamageType.Elemental;
                case Technique.Briars:
                case Technique.Spores: return GameData.DamageType.Poison;
                case Technique.Drowse: return GameData.DamageType.Void;
                case Technique.Comet: return GameData.DamageType.Magic;
                default: return GameData.DamageType.Physical;
            }
        }

        private static string DescribeTechnique(Technique technique, int damage, int rank)
        {
            int Damage(int percent) => TechniqueDamage(damage, percent, rank);
            int targets = rank >= 3 ? 3 : 2;
            switch (technique)
            {
                case Technique.Spores: return $"A spore patch pulses twice for {Damage(12)} damage to up to {targets} enemies every two seconds."
                    + DescribePulseTail(rank, Damage(12));
                case Technique.Quake: return $"A ground shock hits up to {targets} enemies for {Damage(23)} each. Only the nearest susceptible enemy is briefly stunned.";
                case Technique.Drowse: return $"Dream pollen hits the selected enemy for {Damage(16)} damage and briefly stuns it.";
                default: return DescribeDruidTechnique(technique, damage, rank);
            }
        }

        private static GameData.DamageType KeystoneElement(int branch, int node)
        {
            if (IsStonebreak(branch, node) || KeystoneWoundStyle(branch, node) == WoundStyle.Harvest) return GameData.DamageType.Physical;
            if (branch == 10) return GameData.DamageType.Void;
            if (branch == 8 || branch == 19 || (branch, node) == (15, 19)) return GameData.DamageType.Magic;
            if (branch == 18 && node == 19) return GameData.DamageType.Elemental;
            if (branch == 16 && node == 18) return GameData.DamageType.Elemental;
            return DamageTypeFor(KeystoneTechniques[branch, node - 18]);
        }

        private static KeystoneAreaEffect.Form? AreaForm(Technique technique, int branch, int node)
        {
            switch (technique)
            {
                case Technique.Grove: return KeystoneAreaEffect.Form.Spring;
                case Technique.Seed: return KeystoneAreaEffect.Form.Seed;
                case Technique.Briars: return KeystoneAreaEffect.Form.Briars;
                case Technique.Spores: return branch == 10 ? KeystoneAreaEffect.Form.Eclipse
                    : branch == 17 ? KeystoneAreaEffect.Form.Venom : KeystoneAreaEffect.Form.Blight;
                case Technique.Cosmic: return KeystoneAreaEffect.Form.Cosmic;
                case Technique.Moonwell: return branch == 15 ? KeystoneAreaEffect.Form.Dream : KeystoneAreaEffect.Form.Moon;
                case Technique.Ash: return branch == 16 ? KeystoneAreaEffect.Form.PhoenixAsh : KeystoneAreaEffect.Form.Ash;
                case Technique.Sunburst: return KeystoneAreaEffect.Form.Solar;
                case Technique.Quake: return branch == 14 ? KeystoneAreaEffect.Form.Mountain : KeystoneAreaEffect.Form.Quake;
                case Technique.Comet: return branch == 10 ? KeystoneAreaEffect.Form.Eclipse
                    : branch == 19 ? KeystoneAreaEffect.Form.Dominion : KeystoneAreaEffect.Form.Convergence;
                case Technique.Hail: return KeystoneAreaEffect.Form.Hail;
                case Technique.Geyser: return branch == 12 ? KeystoneAreaEffect.Form.IceGeyser
                    : branch == 14 ? KeystoneAreaEffect.Form.StoneGeyser : KeystoneAreaEffect.Form.MoonGeyser;
                case Technique.Cloud: return KeystoneAreaEffect.Form.Cloud;
                case Technique.Bramble: return KeystoneAreaEffect.Form.Bramble;
                case Technique.Volley: return KeystoneAreaEffect.Form.Canopy;
                default: return null;
            }
        }

        private void ApplyTechnique(Technique technique, int branch, int node, Stats player, Character ally, Character enemy, Character pet,
            int damage, int rank, GameData.DamageType type)
        {
            var caster = player.Myself;
            bool aroundAlly = technique == Technique.Seed || technique == Technique.Bark;
            Vector3 center = aroundAlly || enemy == null ? ally.transform.position : enemy.transform.position;
            int targets = rank >= 3 ? 3 : 2;
            int Damage(int percent) => TechniqueDamage(damage, percent, rank);
            Color color = KeystoneVisuals.ColorFor(technique.ToString());
            float brief = rank >= 3 ? 1.5f : 1f;
            var form = AreaForm(technique, branch, node);
            switch (technique)
            {
                case Technique.Spores:
                    PlacePulses(player, center, color, 4f, 2 + ExtraDamagePulses(rank), 2f, technique, form.Value,
                        pulse => AreaHit(caster, center, 4f, targets, TailPulseDamage(Damage(12), pulse, 2), type, enemy));
                    break;
                case Technique.Quake:
                    KeystoneAreaEffect.Spawn(center, 5f, 1.58f, form.Value, color);
                    PlayKeystoneAccent(technique, center);
                    AreaHit(caster, center, 5f, targets, Damage(23), type, enemy, brief);
                    break;
                case Technique.Drowse:
                    KeystoneVisuals.GroundPulse(center, color, 2f, KeystoneParticles.Motion.Spores);
                    PlayKeystoneAccent(technique, center);
                    if (enemy == null) break;
                    Hit(caster, enemy, Damage(16), canOpen: true, type: type);
                    Stun(caster, enemy, brief);
                    break;
                default:
                    ApplyDruidTechnique(technique, branch, node, player, ally, enemy, pet, center, damage, rank, type, form);
                    break;
            }
        }

        private void PlacePulses(Stats player, Vector3 center, Color color, float radius, int count,
            float interval, Technique technique, KeystoneAreaEffect.Form form, Action<int> apply)
        {
            KeystoneAreaEffect.Spawn(center, radius, interval * count + .28f, form, color, pulse: false);
            for (int pulse = 1; pulse <= count; pulse++)
            {
                int index = pulse;
                Schedule(player, pulse * interval, () =>
                {
                    if (!NearField(player.Myself, center)) return;
                    KeystoneAreaEffect.Spawn(center, radius, 1.24f, form, color);
                    PlayKeystoneAccent(technique, center, gain: .66f);
                    apply(index);
                });
            }
        }

        private void BounceKeystone(Character caster, Character primary, int damage, int jumps, float span,
            GameData.DamageType type, Action<Character, Character, int> showJump)
        {
            var first = primary.transform.position;
            var candidates = EnemiesNear(caster, first, 18f).Where(candidate => candidate != primary).ToList();
            var previous = primary;
            for (int jump = 0; jump < jumps; jump++)
            {
                var next = candidates.Where(candidate => Near(previous, candidate, span) && ClearJump(previous, candidate))
                    .OrderBy(candidate => (candidate.transform.position - previous.transform.position).sqrMagnitude).FirstOrDefault();
                if (next == null) break;
                showJump(previous, next, jump);
                Hit(caster, next, damage, canOpen: true, type: type);
                candidates.Remove(next);
                damage = Math.Max(1, damage * 2 / 3);
                previous = next;
            }
        }

        private static bool ClearJump(Character from, Character to)
        {
            var direction = Elevated(to) - Elevated(from);
            return !Physics.RaycastAll(Elevated(from), direction.normalized, direction.magnitude,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore).Any(hit => hit.collider != null
                    && hit.collider.GetComponentInParent<Character>() == null && !hit.collider.CompareTag("Lifebar"));
        }

        private static Vector3 Elevated(Character target) => target.transform.position + Vector3.up * 1.2f;

        private static IEnumerable<Character> EnemiesNear(Character caster, Vector3 center, float radius)
        {
            float range = KeystoneEffectReach(caster);
            return UnityEngine.Object.FindObjectsOfType<NPC>().Select(AsCharacter)
                .Where(enemy => CanOpenAgainst(enemy, caster) && !enemy.Invulnerable && Near(enemy, caster, range)
                    && (enemy.transform.position - center).sqrMagnitude <= radius * radius && Visible(enemy))
                .Distinct()
                .OrderBy(enemy => (enemy.transform.position - center).sqrMagnitude);
        }

        private void AreaHit(Character caster, Vector3 center, float radius, int maximum, int damage,
            GameData.DamageType type, Character selected, float stun = 0, Action<Character> afterHit = null)
        {
            var nearby = EnemiesNear(caster, center, radius);
            if (CanOpenAgainst(selected, caster) && !selected.Invulnerable && Near(selected, caster, KeystoneEffectReach(caster)) && Visible(selected)
                && (selected.transform.position - center).sqrMagnitude <= radius * radius)
                nearby = new[] { selected }.Concat(nearby.Where(target => target != selected));
            var targets = nearby.Take(maximum).ToArray();
            for (int i = 0; i < targets.Length; i++)
            {
                int landed = Hit(caster, targets[i], damage, canOpen: true, type: type);
                if (i == 0 && stun > 0) Stun(caster, targets[i], stun);
                if (landed > 0) afterHit?.Invoke(targets[i]);
            }
        }

        private bool Stun(Character caster, Character enemy, float seconds, bool showMarker = true)
        {
            if (!Engaged(enemy, caster) || !Visible(enemy)) return false;
            var stats = enemy.MyStats;
            if (stats.Unstunnable || stats.Stunned || stats.StunCooldown > 0) return false;
            stats.Stunned = true;
            stats.StunCooldown = 8f * 60f;
            keystoneStuns[stats] = Time.time + seconds;
            if (showMarker) MarkEnemyDebuff(enemy, EnemyDebuff.Stun, seconds);
            return true;
        }

        private static void RetainKeystoneStun(Stats __instance)
        {
            if (!__instance.Unstunnable && active != null && active.keystoneStuns.TryGetValue(__instance, out float expiry)
                && Time.time < expiry) __instance.Stunned = true;
            if (active != null && active.keystoneRoots.TryGetValue(__instance, out var root) && root.Until > Time.time)
                __instance.Rooted = true;
        }

        private void RefreshKeystoneStuns()
        {
            if (keystoneStuns.Count == 0) return;
            foreach (var effect in keystoneStuns.Where(effect => effect.Key == null || effect.Value <= Time.time).ToArray())
            {
                keystoneStuns.Remove(effect.Key);
                if (effect.Key != null && effect.Key.Myself != null && effect.Key.Myself.Alive) recalculateStatusEffects(effect.Key);
            }
        }

        private void ClearKeystoneStuns()
        {
            var targets = keystoneStuns.Keys.ToArray();
            keystoneStuns.Clear();
            foreach (var target in targets)
                if (target != null && target.Myself != null && target.Myself.Alive) recalculateStatusEffects(target);
        }
    }
}
