using UnityEngine;
using Form = AscendantRealms.KeystoneAreaEffect.Form;
using Motion = AscendantRealms.KeystoneParticles.Motion;

namespace AscendantRealms
{
    internal static partial class KeystoneVisuals
    {
        internal static void DruidKeystoneRelease(int branch, int node, Character caster, Character target)
        {
            Vector3 origin = caster.transform.position;
            Vector3 impact = target.transform.position;
            Vector3 forward = Vector3.ProjectOnPlane(impact - origin, Vector3.up).normalized;
            if (forward.sqrMagnitude < .01f) forward = caster.transform.forward;
            Vector3 right = Vector3.Cross(Vector3.up, forward);
            Color tint = FamilyTints[branch];
            var family = KeystoneSpellEffects.DruidFamily(branch, node);

            void Field(Form form, float radius, float seconds, bool atCaster = false) =>
                KeystoneAreaEffect.Spawn(atCaster ? origin : impact, radius, seconds, form, tint);
            void Burst(Vector3 at, Motion motion, int count, float radius, float seconds) =>
                KeystoneParticles.Emit(at, tint, motion, count, radius, seconds, signature: true);
            void Jet(Vector3 at, Vector3 axis, int count, float speed, float time) =>
                KeystoneSpellEffects.Spray(at, axis, tint, count, .68f, time, speed, .19f);
            void Native(Vector3 at, float scale) => KeystoneSpellEffects.NativeLayer(family, at, Quaternion.identity, scale, 1.15f);
            Vector3 raised = impact + Vector3.up * .8f;
            NamedRelease(branch, node, impact, forward);

            switch ((branch, node))
            {
                case (0, 18): // Roots force their way out along the ground.
                    Field(Form.Briars, 2.4f, 1.25f); Burst(impact, Motion.Dust, 20, 2.1f, 1f); break;
                case (0, 19): // Falling droplets feed a spring.
                    Field(Form.Spring, 1.5f, 1.2f); Native(impact + Vector3.up * 1.25f, .62f); break;
                case (1, 18):
                    Field(Form.Cloud, 2.5f, 1.3f); Bolt(raised + Vector3.up * 4f, raised, tint, .12f); break;
                case (1, 19):
                    for (int i = -1; i <= 1; i++)
                        Bolt(raised + Vector3.up * 2.5f + right * i * 1.25f, raised + right * i * .5f, tint, .11f);
                    break;
                case (2, 18):
                    Jet(raised - right, right + forward, 22, 4.5f, .40f); Burst(impact, Motion.Dust, 14, 1.4f, .65f); break;
                case (2, 19):
                    Jet(raised + right, -right + Vector3.up, 16, 2.1f, .60f); Field(Form.Seed, 1.25f, .95f); break;
                case (3, 18):
                    Field(Form.Blight, 1.8f, 1.6f); Jet(impact, Vector3.up, 21, .94f, .94f); break;
                case (3, 19):
                    for (int i = -1; i <= 1; i++)
                        NatureArrow(origin + Vector3.up * 2.2f + right * i * .40f, raised + right * i * .85f, tint);
                    break;
                case (4, 18):
                    Field(Form.Moon, 2.4f, 1.3f, true); Burst(origin + Vector3.up * 1.6f, Motion.Stars, 20, 1.35f, 1f); break;
                case (4, 19):
                    Jet(impact, Vector3.up, 30, 5.2f, .62f); Burst(impact, Motion.Water, 22, 1.8f, .7f); break;
                case (5, 18): // A fast ground front, distinct from Flame Crown's tall flames.
                    Wave(impact, 3.8f, tint, .22f, .63f); Jet(impact, forward, 36, 6f, .48f); break;
                case (5, 19):
                    Jet(raised, Vector3.up, 22, 4.4f, .85f); Burst(raised, Motion.Embers, 22, .82f, 1.1f); break;
                case (6, 18):
                    Field(Form.Fortress, 2.2f, 1.1f, true); Jet(origin, Vector3.up, 20, 2.4f, .64f); break;
                case (6, 19):
                    Burst(raised, Motion.Impact, 24, .69f, .72f); Native(raised, .61f); break;
                case (7, 18):
                    Burst(origin + right + Vector3.up * .6f, Motion.Wisps, 16, .95f, 1.25f);
                    Burst(origin - right + Vector3.up * .6f, Motion.Wisps, 16, .95f, 1.25f); break;
                case (7, 19):
                    if (target != caster) StarlightTrail(origin + Vector3.up, raised, tint, returnFlow: true);
                    Native(raised, .67f); break;
                case (8, 18):
                    FallingStar(impact + Vector3.up * 5.2f - right * 1.8f, tint, .48f); Burst(raised, Motion.Stars, 26, 2f, .92f); break;
                case (8, 19):
                    StarlightTrail(origin + Vector3.up, raised, tint); break;
                case (9, 18):
                    Jet(raised + right * .85f, -right, 26, 3.2f, .49f); Burst(impact, Motion.Dust, 16, .84f, .70f); break;
                case (9, 19):
                    Spikes(origin, tint, 1.65f); Burst(origin + Vector3.up * .4f, Motion.Wisps, 26, 1.65f, .76f); break;
                case (10, 18):
                    Field(Form.Eclipse, 2.5f, 1.1f, true); Burst(origin + Vector3.up * .35f, Motion.Wisps, 26, 1.8f, .94f); break;
                case (10, 19):
                    Jet(impact - forward * 2f, forward, 32, 4.1f, .64f); Field(Form.Crater, 2.1f, .79f); break;
                case (11, 18):
                    Field(Form.Seed, 1.8f, 1.3f); Burst(impact + Vector3.up * .8f, Motion.Leaves, 28, 1.4f, 1.1f); break;
                case (11, 19):
                    for (int i = -1; i <= 1; i++)
                        NatureArrow(origin + Vector3.up * 3.2f + right * i * .8f, impact + forward * .9f + right * i, tint);
                    break;
                case (12, 18): // A broad, low whiteout.
                    Wave(impact, 4.3f, new Color(.86f, .97f, 1f), .19f, .78f);
                    Jet(impact + Vector3.up * .35f, forward, 32, 6f, .92f);
                    Burst(impact + Vector3.up * 2.4f, Motion.Ice, 32, 3.5f, 1.3f); break;
                case (12, 19): // A narrow frost vent. The delayed crystal geyser supplies the impact.
                    KeystoneSpellEffects.Spray(impact + Vector3.up * .13f, Vector3.up, new Color(.23f, .66f, .94f),
                        20, .58f, .48f, 2.2f, .29f, soft: true);
                    break;
                case (13, 18):
                    Jet(raised - right * 1.4f, right, 30, 5f, .46f); Burst(raised, Motion.Impact, 16, 1.1f, .7f); break;
                case (13, 19):
                    Field(Form.Spores, 1.35f, 1.25f, true); Jet(origin + Vector3.up * .3f, Vector3.up, 20, 2.5f, .64f); break;
                case (14, 18):
                    Field(Form.Quake, 3.25f, 1.2f); Jet(impact, forward, 25, 4.25f, .62f); break;
                case (14, 19):
                    Field(Form.StoneGeyser, 1.2f, .58f); Burst(impact, Motion.Impact, 20, 1.1f, .44f); break;
                case (15, 18):
                    Field(Form.Dream, 2.3f, 1.2f); Burst(raised + Vector3.up, Motion.Wisps, 25, 1.45f, 1.2f); break;
                case (15, 19):
                    ArcaneFragment(origin + Vector3.up * 1.4f + right, raised, 0);
                    ArcaneFragment(origin + Vector3.up * 1.4f - right, raised, 2); break;
                case (16, 18):
                    Field(Form.PhoenixAsh, 2.1f, 1.3f, true); Jet(origin, Vector3.up, 36, 4.9f, .95f); break;
                case (16, 19):
                    // The moving phoenix has its own projectile later in the cast path.
                    Burst(origin - forward + Vector3.up, Motion.Embers, 30, .85f, .88f); break;
                case (17, 18):
                    Field(Form.Venom, 2.2f, 1.35f); Jet(impact, -forward, 22, 1.5f, .8f); break;
                case (17, 19):
                    Native(impact + right * .8f, .62f); Jet(raised + right, -right, 24, 2.5f, .59f); break;
                case (18, 18):
                    Field(Form.Mountain, 1.42f, 1.1f); Burst(impact + Vector3.up * .5f, Motion.Leaves, 24, 1.3f, .84f); break;
                case (18, 19):
                    Burst(raised + right * .55f, Motion.Stars, 19, .85f, .93f);
                    Burst(raised - right * .55f, Motion.Ice, 19, .85f, .93f); break;
                case (19, 18):
                    Field(Form.Cosmic, 2.7f, 1.45f); Jet(raised, -Vector3.up, 30, 3.1f, .8f); break;
                case (19, 19):
                    Field(Form.Dominion, 1.7f, 1.3f, true);
                    Burst(origin + Vector3.up * 1.2f, Motion.Stars, 24, 1.65f, 1.35f); break;
            }
        }
    }
}
