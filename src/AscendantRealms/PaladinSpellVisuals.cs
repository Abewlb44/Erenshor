using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Art = AscendantRealms.FusionGameplay.PaladinArt;

namespace AscendantRealms
{
    internal static partial class KeystoneVisuals
    {
        private enum Delivery { Ward, Strike, Bolt, Field, Scripted }

        private readonly struct PaladinCue
        {
            internal readonly string Charge, Impact, Layer, Skill;
            internal readonly float Scale;
            internal readonly Delivery Delivery;
            // A plain weapon blow: the swing starts at once, without a spell's glow, blast or sounds. The game's own hit sound remains.
            internal readonly bool Plain;

            internal PaladinCue(string charge, string impact, string layer, Delivery delivery, float scale = 1f, string skill = null, bool plain = false)
            {
                Plain = plain;
                Charge = charge;
                Impact = impact;
                Layer = layer;
                Delivery = delivery;
                Scale = scale;
                Skill = skill;
            }
        }

        // Each entry uses an Erenshor spell for timing and audio and one complementary native particle prefab.
        private static PaladinCue Cue(Art art) => art switch
        {
            Art.Rampart => new("Minor Protection", "Indestructability", "MagicShield", Delivery.Ward, 1.18f),
            Art.Verdict => new("Brax's Fury", "Smite", "FX_SwordSlash_01", Delivery.Scripted, 1.15f, "Stunning Strike"),
            Art.Syzygy => new("Moon Bolt", "Moonburst", "FX_SwordSlash_01", Delivery.Strike, 1.2f, "Sever"),
            Art.Dawnseal => new("Healing", "Protection", "Magic circle Stars", Delivery.Ward),
            Art.IronVigil => new("Concuss", "Mithril Shards", "MagicShield", Delivery.Scripted, 1f, "Shield Bash"),
            Art.SlashAndBash => new("Sever", "Concuss", "FX_SwordSlash_01", Delivery.Strike, 1.14f, "Sever"),
            Art.MoonlitReach => new("Sunburst", "Smite", "FX_SwordSlash_01", Delivery.Strike, 1.1f, "Sever"),
            Art.Judgment => new("Concuss", "Smite", "Hit Yellow", Delivery.Strike, .92f, "Stunning Strike"),
            Art.FaithAegis => new("Moon Bolt", "Soluna's Touch", "FX_SunBlast", Delivery.Scripted, 1.14f),
            Art.EclipseFocus => new("Sunburst", "Smite", "Hit Yellow", Delivery.Ward, .9f),
            Art.MeasuredMercy => new("Healing", "Planar Healing", "HeartFX", Delivery.Scripted),
            Art.Consecration => new("Sunburst", "Brax's Rage", "Magic circle Fire", Delivery.Field, 1.15f),
            Art.EnduringWard => new("Protection", "Minor Protection", "Magic shield Air", Delivery.Ward),
            Art.UnyieldingSentence => new("Brax's Rage", "Brax's Fury", "FX_SwordSlash_01", Delivery.Strike, 1.3f, "Stunning Strike"),
            Art.DawnsBlessing => new("Soluna's Solar Blessing", "Healing", "FX Gold", Delivery.Ward),
            Art.GraceUnderPressure => new("Glimpse of Truth", "Celestial Pull", "Magic shield Flames", Delivery.Field, 1.05f),
            Art.AstralOrder => new("Concuss", "Mithril Shards", "MagicShield", Delivery.Strike, 1.2f, "Shield Bash"),
            Art.Daybreak => new("Brax's Rage", "Brax's Fury", "FX_SwordSlash_01", Delivery.Strike, 1.20f, "Stunning Strike"),
            Art.SealOfDawn => new("Sunburst", "Soluna's Solar Blessing", "Fire_Swirls_FX", Delivery.Scripted),
            Art.HallowedChalice => new("Minor Healing", "Healing", "FX_Sparkle_Orbit_01_Blue", Delivery.Scripted),
            Art.CrescentRiposte => new("Moon Bolt", "Moon Bolt", "FX_SwordSlash_01", Delivery.Strike, 1.05f, "Sever"),
            Art.MoonfallCleave => new("Moon Bolt", "Moon Bolt", "FX_SwordSlash_01", Delivery.Strike, 1.08f, "Stunning Strike"),
            Art.GuardiansResolve => new("Protection", "Universe's Will", "MagicShield", Delivery.Scripted, .98f),
            Art.MarchOfTheResolute => new("Vithean Wind", "Concuss", "Wind", Delivery.Scripted),
            Art.MoonlitOath => new("Moon Bolt", "Moonlit Frenzy", "FX_SwordSlash_01", Delivery.Strike, 1.12f, "Sever"),
            Art.VowOfSteel => new("Concuss", "Gladiator's Blessing", "FX_SwordSlash_01", Delivery.Scripted, .90f),
            Art.ShelterOfSoluna => new("Concuss", "Moonburst", "FX_SwordSlash_01", Delivery.Strike, 1.15f, "Shield Bash"),
            Art.KeepTheCandle => new("Sunburst", "Brax's Fury", "FX_ArtilleryStrike_01", Delivery.Scripted, 1.22f),
            Art.SilverSanctuary => new("Winter's Bite", "Frozen Breath", "Magic circle Blue", Delivery.Field, 1.02f),
            Art.RestoringVow => new("Antidote", "Miraculous Healing", "FX_Absorb", Delivery.Scripted),
            Art.SolarReserve => new("Mana Burst", "Brax's Touch", "FX_PowerDraw_01", Delivery.Field, .9f),
            Art.CircleOfStone => new("Gladiator's Blessing", "Mithril Shards", "Magic circle Runes", Delivery.Field, .96f),
            Art.PiercingLight => new("Concuss", "Concuss", "Hit Sparks", Delivery.Strike, .4f, "Stunning Strike", plain: true),
            Art.LightForTheWounded => new("Light Healing", "Miraculous Healing", "FX_GlowSpot_01", Delivery.Ward),
            Art.SharedSanctuary => new("Universe's Will", "Group Heal", "Magic shield Air", Delivery.Ward, .95f),
            Art.MindOfTheFirmament => new("Mana Burst", "Aetherstorm", "FX_Sparkle_Orbit_01_Blue", Delivery.Bolt, .92f),
            Art.RadiantArsenal => new("Soluna's Solar Invigoration", "Sunburst", "RedOrbit", Delivery.Ward, .92f),
            Art.SealOfTheWellspring => new("Windblessed", "Windblessed", "Wind", Delivery.Ward, 1.04f),
            Art.EverlastingLight => new("Group Regrowth", "Planar Healing", "FX_Healing", Delivery.Ward, 1.1f),
            Art.BalancedOrbit => new("Minor Protection", "Moonburst", "MagicShield", Delivery.Ward, 1.1f),
            _ => throw new ArgumentOutOfRangeException(nameof(art))
        };

        private static SpellDB catalogSource;
        private static SpellEffectDB effectCatalogSource;
        private static GameObject[] prefabCatalog;
        private static Dictionary<string, Spell> nativeSpells;
        private static Dictionary<string, GameObject> nativePrefabs;
        private static float nextPaladinImpactSound;

        private static void ResolvePaladinAssets()
        {
            var database = GameData.SpellDatabase;
            if (catalogSource != database || nativeSpells == null)
            {
                catalogSource = database;
                nativeSpells = database?.SpellDatabase?.Where(spell => spell && !string.IsNullOrEmpty(spell.Id)
                    && char.IsDigit(spell.Id[0]) && !string.IsNullOrEmpty(spell.SpellName)).GroupBy(spell => spell.SpellName, StringComparer.Ordinal)
                    .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal)
                    ?? new Dictionary<string, Spell>(StringComparer.Ordinal);
            }
            var effectDatabase = GameData.EffectDB;
            var effects = effectDatabase?.SpellEffects;
            if (effects != null && (effectCatalogSource != effectDatabase || prefabCatalog?.Length != effects.Count))
            {
                effectCatalogSource = effectDatabase;
                prefabCatalog = effects.ToArray();
                nativePrefabs = prefabCatalog.Where(prefab => prefab).GroupBy(prefab => prefab.name, StringComparer.Ordinal)
                    .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);
            }
        }

        private static Spell PaladinNativeSpell(string spellName)
        {
            ResolvePaladinAssets();
            return nativeSpells.TryGetValue(spellName, out var spell) ? spell : null;
        }

        private static GameObject PaladinNativePrefab(Spell spell, bool charge = false)
        {
            if (!spell || prefabCatalog == null) return null;
            int index = charge ? spell.SpellChargeFXIndex : spell.SpellResolveFXIndex;
            return index >= 0 && index < prefabCatalog.Length ? prefabCatalog[index] : null;
        }

        private static GameObject PaladinNativePrefab(string effectName)
        {
            ResolvePaladinAssets();
            return nativePrefabs != null && nativePrefabs.TryGetValue(effectName, out var prefab) ? prefab : null;
        }

        private static Skill PaladinNativeSkill(string skillName) =>
            skillName == null ? null : GameData.SkillDatabase?.SkillDatabase?.FirstOrDefault(skill => skill && skill.SkillName == skillName);

        private static Vector3 Chest(Transform actor) => actor.position + Vector3.up * 1.05f;

        private static GameObject DrawPaladinEffect(GameObject prefab, Vector3 position, Quaternion facing, float scale, float duration,
            Transform parent = null) =>
            KeystoneSpellEffects.NativeLayer(prefab, position, facing, scale, duration, parent);

        private static GameObject DrawPaladinSpell(string name, Vector3 position, float scale, float duration, bool charge = false,
            Transform parent = null) =>
            DrawPaladinEffect(PaladinNativePrefab(PaladinNativeSpell(name), charge), position, Quaternion.identity, scale, duration, parent);

        private static void PlayPaladinSound(Spell spell, Vector3 point, bool charge = false, float gain = 1f)
        {
            if (!spell) return;
            var clip = charge ? spell.ChargeSound : spell.CompleteSound;
            float volume = Mathf.Clamp01(GameData.MasterVol * GameData.SFXVol * gain);
            if (!clip || volume <= .001f || !charge && Time.unscaledTime < nextPaladinImpactSound) return;
            if (!charge) nextPaladinImpactSound = Time.unscaledTime + .13f;
            AudioSource.PlayClipAtPoint(clip, point + Vector3.up * .8f, volume);
        }

        internal static bool IsPlainStrike(Art art) => Cue(art).Plain;

        internal static void PaladinBuildup(Art art, Transform caster, float length, Transform parent)
        {
            if (Cue(art).Plain) return;
            var spell = PaladinNativeSpell(Cue(art).Charge);
            DrawPaladinEffect(PaladinNativePrefab(spell, charge: true), caster.position, caster.rotation, .83f, length, parent);
            PlayPaladinSound(spell, caster.position, charge: true, gain: .65f);
        }

        internal static bool PlayPaladinWeaponAnimation(Art art, Character caster)
        {
            var cue = Cue(art);
            if (cue.Skill == null) return false;
            var animator = caster.GetMyAnim();
            if (animator == null) return true;
            var skill = PaladinNativeSkill(cue.Skill);
            string trigger = skill?.SkillAnimName;
            if (string.IsNullOrEmpty(trigger) || !animator.parameters.Any(parameter => parameter.name == trigger
                && parameter.type == AnimatorControllerParameterType.Trigger))
                trigger = "MeleeSwing";
            animator.SetTrigger(trigger);
            return true;
        }

        internal static void PaladinBashFollowThrough(Character caster) => PaladinWeaponFollowThrough(caster, "Shield Bash");

        internal static void PaladinMarchStrike(Character caster) => PaladinWeaponFollowThrough(caster, "Stunning Strike");

        private static void PaladinWeaponFollowThrough(Character caster, string skillName)
        {
            var skill = PaladinNativeSkill(skillName);
            var animator = caster.GetMyAnim();
            string trigger = skill?.SkillAnimName;
            if (string.IsNullOrEmpty(trigger) || animator == null || !animator.parameters.Any(parameter =>
                parameter.name == trigger && parameter.type == AnimatorControllerParameterType.Trigger))
                trigger = "MeleeSwing";
            animator?.SetTrigger(trigger);
            DrawPaladinEffect(skill?.SpawnOnUse ?? PaladinNativePrefab("FX_SwordSlash_01"),
                Chest(caster.transform), caster.transform.rotation, .95f, .55f);
        }

        internal static void PaladinMarchWind(Character caster, float duration) =>
            DrawPaladinEffect(PaladinNativePrefab("Wind"), caster.transform.position, caster.transform.rotation,
                1.1f, duration, caster.transform);

        internal static GameObject PaladinRelease(Art art, Transform caster, Transform target, Vector3? ground)
        {
            var cue = Cue(art);
            var position = ground ?? target.position;
            if (cue.Delivery == Delivery.Bolt && caster != target)
                return FlyPaladinEffect(PaladinNativePrefab(PaladinNativeSpell(cue.Charge), charge: true),
                    Chest(caster), target, TravelTime(caster, target), .42f, .52f);
            if (cue.Delivery == Delivery.Strike || cue.Skill != null)
            {
                var swing = PaladinNativeSkill(cue.Skill)?.SpawnOnUse ?? PaladinNativePrefab("FX_SwordSlash_01");
                return DrawPaladinEffect(swing, Chest(caster), caster.rotation, cue.Scale, cue.Plain ? .4f : .8f);
            }
            if (cue.Delivery is Delivery.Scripted or Delivery.Field)
                return DrawPaladinSpell(cue.Charge, caster.position, .78f, .78f, charge: true);
            return PaladinImpact(art, position);
        }

        internal static GameObject PaladinImpact(Art art, Vector3 position, float scale = 1f, bool sound = true, bool secondary = true)
        {
            var cue = Cue(art);
            if (cue.Plain) return DrawPaladinEffect(PaladinNativePrefab(cue.Layer), position + Vector3.up * 1.05f, Quaternion.identity, .32f * scale, .5f);
            var spell = PaladinNativeSpell(cue.Impact);
            var primary = DrawPaladinEffect(PaladinNativePrefab(spell), position, Quaternion.identity, cue.Scale * scale, 1.65f);
            if (secondary)
            {
                var layer = PaladinNativePrefab(cue.Layer);
                if (layer != PaladinNativePrefab(spell))
                    DrawPaladinEffect(layer, position + Vector3.up * .08f, Quaternion.identity, .77f * cue.Scale * scale, 1.4f);
            }
            if (sound) PlayPaladinSound(spell, position, gain: .8f);
            return primary;
        }

        internal static void PaladinLanded(Art art, Transform caster, Transform target, bool periodic, bool critical)
        {
            var cue = Cue(art);
            if (cue.Delivery == Delivery.Bolt && !periodic)
                KeystoneSpellEffects.After(TravelTime(caster, target), target,
                    actor => PaladinImpact(art, actor.position, critical ? 1.18f : 1f));
            else
                PaladinImpact(art, target.position, critical ? 1.18f : periodic ? .54f : .91f, sound: !periodic, secondary: !periodic);
        }

        private static float TravelTime(Transform source, Transform target) =>
            Mathf.Clamp(Vector3.Distance(source.position, target.position) * .026f, .16f, .56f);

        private static GameObject FlyPaladinEffect(GameObject prefab, Vector3 start, Transform target,
            float travelTime, float arc, float scale, float delay = 0f, float spin = 0f, float sway = 0f, bool equippedShield = false)
        {
            if (!prefab || !target) return null;
            var flight = new GameObject("Paladin flight " + prefab.name) { hideFlags = HideFlags.DontSave };
            flight.transform.position = start;
            var visual = DrawPaladinEffect(prefab, start, Quaternion.identity, scale, travelTime + .25f + delay, flight.transform);
            if (!visual) { UnityEngine.Object.Destroy(flight); return null; }
            foreach (var particles in visual.GetComponentsInChildren<ParticleSystem>(true))
            {
                var main = particles.main;
                main.simulationSpace = ParticleSystemSimulationSpace.Local;
            }
            if (equippedShield) AddVanillaShieldMesh(visual.transform);
            flight.AddComponent<PaladinNativeFlight>().Launch(visual, target, delay, travelTime, arc, spin, sway);
            return flight;
        }

        private static void AddVanillaShieldMesh(Transform projectile)
        {
            var player = GameData.PlayerStats;
            if (player?.MyInv?.SecondaryShield != true || !player.Myself) return;
            var mount = player.Myself.GetComponentInChildren<ModularParts>()?.WeaponL;
            if (!mount) return;
            var colors = new MaterialPropertyBlock();
            foreach (var original in mount.GetComponentsInChildren<MeshRenderer>())
            {
                var mesh = original.GetComponent<MeshFilter>()?.sharedMesh;
                if (!original.enabled || !mesh) continue;
                var display = new GameObject("Vanilla equipped shield mesh") { hideFlags = HideFlags.DontSave };
                display.transform.SetParent(projectile, false);
                display.transform.SetLocalPositionAndRotation(mount.InverseTransformPoint(original.transform.position),
                    Quaternion.Inverse(mount.rotation) * original.transform.rotation);
                var scale = original.transform.lossyScale;
                var basis = mount.lossyScale;
                if (Mathf.Abs(basis.x * basis.y * basis.z) > .0001f)
                    display.transform.localScale = new Vector3(scale.x / basis.x, scale.y / basis.y, scale.z / basis.z);
                display.AddComponent<MeshFilter>().sharedMesh = mesh;
                var renderer = display.AddComponent<MeshRenderer>();
                renderer.sharedMaterials = original.sharedMaterials;
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                original.GetPropertyBlock(colors);
                renderer.SetPropertyBlock(colors);
#if PALADIN_FIXTURE
                NativeShieldMeshes++;
#endif
            }
        }

        internal static void PaladinTransfer(Art art, Transform source, Transform target, float seconds = .28f)
        {
            if (!source || !target || source == target) return;
            var donor = PaladinNativeSpell(Cue(art).Charge);
            FlyPaladinEffect(PaladinNativePrefab(donor, charge: true), Chest(source), target, seconds, .28f, .40f);
        }

        internal static void PaladinField(Art art, Vector3 point, float radius, float duration)
        {
            var cue = Cue(art);
            DrawPaladinEffect(PaladinNativePrefab(cue.Layer), point, Quaternion.identity, Mathf.Clamp(radius / 3.8f, .8f, 2.3f), duration);
        }

        internal static void PaladinPulse(Art art, Vector3 point, float radius, bool sound = false) =>
            PaladinImpact(art, point, Mathf.Clamp(radius / 4.5f, .68f, 1.65f), sound, secondary: false);

        internal static void PaladinHeal(Art art, Transform target, bool periodic)
        {
            var cue = Cue(art);
            var donor = PaladinNativeSpell(cue.Impact);
            if (!donor || donor.Type != Spell.SpellType.Heal) donor = PaladinNativeSpell("Planar Healing");
            DrawPaladinEffect(PaladinNativePrefab(donor), target.position, target.rotation, periodic ? .56f : .82f, 1.35f);
            if (!periodic) PlayPaladinSound(donor, target.position, gain: .65f);
        }

        internal static void ReckoningImpact(Transform target, Transform caster, bool holy, bool critical, bool echo = false)
        {
            if (holy)
            {
                if (!echo) DrawPaladinSpell("Brax's Fury", target.position, .84f, 1.35f);
                PaladinImpact(Art.Verdict, target.position, echo ? .61f : critical ? 1.2f : 1f, secondary: false);
            }
            else
            {
                var facing = target.position - caster.position;
                DrawPaladinEffect(PaladinNativePrefab("Hit Sparks"), Chest(target), facing.sqrMagnitude > .01f
                    ? Quaternion.LookRotation(facing.normalized) : target.rotation, .79f, 1f);
                PlayPaladinSound(PaladinNativeSpell("Concuss"), target.position, gain: .83f);
            }
        }

#if PALADIN_FIXTURE
        internal static int NativeShieldFlights { get; private set; }
        internal static int NativeShieldMeshes { get; private set; }
#endif

        internal static float ShieldRicochet(Transform source, Transform target, float delay = 0f)
        {
            if (!source || !target || source == target) return delay;
            float travel = TravelTime(source, target);
            if (FlyPaladinEffect(PaladinNativePrefab("MagicShield"), Chest(source), target, travel, .48f, .53f, delay,
                spin: 420f, equippedShield: true))
            {
#if PALADIN_FIXTURE
                NativeShieldFlights++;
#endif
                return delay + travel;
            }
            return delay;
        }

        internal static void ShieldContact(Transform target) =>
            PaladinImpact(Art.IronVigil, target.position, .94f, secondary: false);

        internal static float TwinLightsPath(Transform caster, Transform target, bool? moon)
        {
            float travel = TravelTime(caster, target);
            FlyPaladinEffect(PaladinNativePrefab("BlueOrbit"), Chest(caster), target, travel, moon == true ? .86f : .61f, .58f, sway: .48f);
            FlyPaladinEffect(PaladinNativePrefab("FX Gold"), Chest(caster), target, travel, moon == false ? .90f : .59f, .58f, sway: -.48f);
            return travel;
        }

        internal static void TwinLightsContact(Transform target, bool? moon)
        {
            DrawPaladinSpell(moon == false ? "Sunburst" : "Moon Bolt", target.position, .86f, 1.35f);
            PaladinImpact(Art.FaithAegis, target.position, .93f);
        }

        internal static void MercyMark(Transform target) =>
            PaladinImpact(Art.MeasuredMercy, target.position, .74f, secondary: true);

        internal static void MercyFlow(Transform target, Transform ally)
        {
            PaladinTransfer(Art.MeasuredMercy, target, ally);
            KeystoneSpellEffects.After(.25f, ally, recipient => DrawPaladinSpell("Planar Healing", recipient.position, .82f, 1.3f));
        }

        internal static void OathGuard(Transform caster, Transform target, bool intercession, bool struck)
        {
            var art = intercession ? Art.GuardiansResolve : Art.VowOfSteel;
            PaladinImpact(art, target.position, struck ? .81f : 1f, secondary: intercession);
            if (intercession && struck) PaladinTransfer(art, target, caster, .24f);
        }

        internal static void SunspirePulse(Vector3 ground, float radius, bool first)
        {
            float scale = Mathf.Clamp(radius / 4.6f, .8f, 1.55f);
            if (first) DrawPaladinEffect(PaladinNativePrefab("FX_ArtilleryStrike_01"), ground, Quaternion.identity, scale, 1.5f);
            PaladinImpact(Art.KeepTheCandle, ground, scale, sound: first, secondary: false);
        }

        internal static void SunspireGround(Vector3 center, float radius, float duration) =>
            PaladinField(Art.Consecration, center, radius, duration);

        internal static void AbsolutionBurst(Transform target, int cleansed)
        {
            PaladinImpact(Art.RestoringVow, target.position, cleansed > 0 ? 1.12f : .88f);
            if (cleansed > 0) DrawPaladinSpell("Antidote", target.position, .78f, 1.1f);
        }

        internal static void SealInscription(Transform target, bool chalice, bool released)
        {
            var art = chalice ? Art.HallowedChalice : Art.SealOfDawn;
            PaladinImpact(art, target.position, released ? 1.08f : .8f);
            if (released && !chalice) DrawPaladinSpell("Sunburst", target.position, .75f, 1.25f);
        }

#if PALADIN_FIXTURE
        internal static string VerifyPaladinNativeCue(Art art)
        {
            var cue = Cue(art);
            var charge = PaladinNativeSpell(cue.Charge);
            var impact = PaladinNativeSpell(cue.Impact);
            var chargeEffect = PaladinNativePrefab(charge, charge: true);
            var impactEffect = PaladinNativePrefab(impact);
            var layer = PaladinNativePrefab(cue.Layer);
            if (!chargeEffect || !impactEffect || !layer || !charge.ChargeSound || !impact.CompleteSound)
                throw new InvalidOperationException($"{art} is missing a native asset in {cue.Charge} / {cue.Impact} / {cue.Layer}.");
            return $"{cue.Charge}: {chargeEffect.name}, {charge.ChargeSound.name} → {cue.Impact}: {impactEffect.name}, {impact.CompleteSound.name}; {layer.name}";
        }
#endif
    }

    internal sealed class PaladinNativeFlight : MonoBehaviour
    {
        private GameObject visual;
        private Transform target;
        private Vector3 origin, destination;
        private float start, duration, arc, spin, sway;

        internal void Launch(GameObject render, Transform recipient, float delay, float travel, float height, float turn, float bank)
        {
            visual = render;
            target = recipient;
            origin = transform.position;
            destination = target.position + Vector3.up * 1.05f;
            start = Time.time + delay;
            duration = travel;
            arc = height;
            spin = turn;
            sway = bank;
            visual.SetActive(delay <= 0f);
            Destroy(gameObject, travel + delay + .23f);
        }

        private void Update()
        {
            if (!visual || Time.time < start) return;
            float t = Mathf.Clamp01((Time.time - start) / duration);
            if (target) destination = target.position + Vector3.up * 1.05f;
            var direction = destination - origin;
            float lift = Mathf.Sin(t * Mathf.PI);
            var sideways = Vector3.Cross(direction.normalized, Vector3.up);
            transform.position = Vector3.Lerp(origin, destination, 1f - (1f - t) * (1f - t))
                + lift * (Vector3.up * arc + sideways * sway);
            if (direction.sqrMagnitude > .01f)
                transform.rotation = Quaternion.LookRotation(direction.normalized) * Quaternion.Euler(0f, t * spin, 0f);
            visual.SetActive(t < 1f);
        }
    }
}
