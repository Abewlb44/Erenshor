using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace AscendantRealms
{
    // Drawn shapes for the Reaver arts whose names promise a form vanilla has no effect for:
    // Void Lance's thrown spear, Mutual Torment's chain and Devour's demon maw.
    internal static partial class KeystoneVisuals
    {
        internal static Material ShapeMaterial => PrepareMaterial() ? material : null;

        internal static ReaverLance ReaverLance(Vector3 start, Transform target, float travel, Color tint)
        {
            if (!target || ShapeMaterial == null) return null;
            var lance = new GameObject("Reaver Void Lance") { hideFlags = HideFlags.DontSave }.AddComponent<ReaverLance>();
            lance.Initialize(start, target, travel, tint);
            return lance;
        }

        internal static ReaverChain ReaverChain(Transform from, Transform to, float duration, Color tint)
        {
            if (!from || !to || ShapeMaterial == null) return null;
            var chain = new GameObject("Reaver Torment Chain") { hideFlags = HideFlags.DontSave }.AddComponent<ReaverChain>();
            chain.Initialize(from, to, duration, tint);
            return chain;
        }

        internal static ReaverMaw ReaverMaw(Transform target, Color tint)
        {
            if (!target || ShapeMaterial == null) return null;
            var maw = new GameObject("Reaver Devouring Maw") { hideFlags = HideFlags.DontSave }.AddComponent<ReaverMaw>();
            maw.Initialize(target, tint);
            return maw;
        }
    }

    internal abstract class ReaverShape : MonoBehaviour
    {
        protected static readonly Color Void = new Color(.58f, .28f, 1f);
        protected static readonly Color Bone = new Color(1f, .94f, .86f);

        protected LineRenderer Line(string name, float width, Color color, bool loop = false)
        {
            var child = new GameObject(name) { hideFlags = HideFlags.DontSave };
            child.transform.SetParent(transform, false);
            var line = child.AddComponent<LineRenderer>();
            line.sharedMaterial = KeystoneVisuals.ShapeMaterial;
            line.useWorldSpace = true;
            line.loop = loop;
            line.numCornerVertices = 2;
            line.numCapVertices = 2;
            line.shadowCastingMode = ShadowCastingMode.Off;
            line.receiveShadows = false;
            line.widthMultiplier = width;
            line.startColor = line.endColor = color;
            return line;
        }

        protected static void Paint(LineRenderer line, Color color, float alpha)
        {
            color.a *= alpha;
            line.startColor = line.endColor = color;
        }

        protected static Vector3 Chest(Transform actor) => actor.position + Vector3.up * 1.05f;

        // Erenshor's game camera is not tagged MainCamera: take the perspective camera drawing to the screen nearest the player.
        private static Camera view;
        protected static Camera View
        {
            get
            {
                if (view && view.isActiveAndEnabled) return view;
                var player = GameData.PlayerControl ? GameData.PlayerControl.transform.position : Vector3.zero;
                view = Camera.main;
                if (!view)
                    foreach (var candidate in Camera.allCameras)
                        if (!candidate.orthographic && candidate.targetTexture == null && (!view
                            || (candidate.transform.position - player).sqrMagnitude < (view.transform.position - player).sqrMagnitude))
                            view = candidate;
                return view;
            }
        }
    }

    // A spear of void: shaft, leaf-shaped head and crossguard, thrown point first. It accelerates, pierces through
    // the target and dissolves where it stops.
    internal sealed class ReaverLance : ReaverShape
    {
        private const float Shaft = 2.1f, Head = .6f, Pierce = .55f, Dissolve = .35f;
        private Transform target;
        private Vector3 start, lastAim;
        private float born, travel;
        private Color tint;
        private LineRenderer glow, shaft, head, headGlow, guard;
        private TrailRenderer streak;

        internal void Initialize(Vector3 from, Transform aim, float seconds, Color color)
        {
            (start, target, travel, tint, born) = (from, aim, Mathf.Max(.12f, seconds), color, Time.time);
            lastAim = Chest(aim);
            glow = Line("glow", .2f, Color.Lerp(tint, Void, .4f));
            shaft = Line("shaft", .05f, Color.Lerp(tint, Color.white, .25f));
            headGlow = Line("head glow", 1f, Color.Lerp(tint, Void, .3f));
            headGlow.widthCurve = new AnimationCurve(new Keyframe(0f, .22f), new Keyframe(.3f, .28f), new Keyframe(1f, 0f));
            head = Line("head", 1f, Color.Lerp(tint, Color.white, .55f));
            head.widthCurve = new AnimationCurve(new Keyframe(0f, .14f), new Keyframe(.25f, .19f), new Keyframe(1f, 0f));
            guard = Line("guard", .07f, Color.Lerp(tint, Color.white, .35f));
            var tip = new GameObject("tip") { hideFlags = HideFlags.DontSave };
            tip.transform.SetParent(transform, false);
            streak = tip.AddComponent<TrailRenderer>();
            streak.sharedMaterial = KeystoneVisuals.ShapeMaterial;
            streak.time = .3f;
            streak.widthCurve = new AnimationCurve(new Keyframe(0f, .24f), new Keyframe(1f, 0f));
            streak.startColor = new Color(tint.r, tint.g, tint.b, .7f);
            streak.endColor = new Color(Void.r, Void.g, Void.b, 0f);
            streak.shadowCastingMode = ShadowCastingMode.Off;
            KeystoneParticles.Emit(start, tint, KeystoneParticles.Motion.Stars, 6, .35f, .45f);
            Place(0f, 1f);
        }

        private void Update()
        {
            float age = Time.time - born;
            if (target) lastAim = Chest(target);
            if (age <= travel)
            {
                float t = age / travel;
                Place(t * t * (.6f + .4f * t), Mathf.Clamp01(age / .08f));
                return;
            }
            float after = age - travel;
            if (after < .02f + Time.deltaTime) Arrive();
            float fade = 1f - Mathf.Clamp01(after / Dissolve);
            Place(1f + Mathf.Clamp01(after / .08f) * Pierce / Mathf.Max(.5f, Vector3.Distance(start, lastAim)), fade);
            if (fade <= 0f) Destroy(gameObject);
        }

        private bool arrived;

        private void Arrive()
        {
            if (arrived) return;
            arrived = true;
            KeystoneParticles.Emit(lastAim, tint, KeystoneParticles.Motion.Impact, 18, .7f, .5f);
            KeystoneParticles.Emit(lastAim, Void, KeystoneParticles.Motion.Stars, 10, .9f, .7f);
            KeystoneVisuals.Ring(lastAim - Vector3.up * .9f, .9f, tint);
        }

        private void Place(float progress, float alpha)
        {
            var path = lastAim - start;
            var direction = path.sqrMagnitude > .001f ? path.normalized : transform.forward;
            var tip = start + path * progress;
            var headBase = tip - direction * Head;
            // Leaving the hand, the shaft slides out of the caster rather than through them.
            float out_ = Vector3.Dot(tip - start, direction);
            var butt = tip - direction * Mathf.Max(Head + .05f, Mathf.Min(Head + Shaft, out_));
            streak.transform.position = tip;
            glow.positionCount = shaft.positionCount = 2;
            glow.SetPositions(new[] { butt, tip });
            shaft.SetPositions(new[] { butt, headBase });
            head.positionCount = headGlow.positionCount = 2;
            head.SetPositions(new[] { headBase, tip });
            headGlow.SetPositions(new[] { headBase - direction * .05f, tip + direction * .08f });
            var side = Vector3.Cross(direction, Vector3.up);
            if (side.sqrMagnitude < .01f) side = Vector3.right;
            side = side.normalized * .22f;
            guard.positionCount = 2;
            guard.SetPositions(new[] { headBase - side, headBase + side });
            Paint(glow, Color.Lerp(tint, Void, .4f), .35f * alpha);
            Paint(shaft, Color.Lerp(tint, Color.white, .25f), alpha);
            Paint(head, Color.Lerp(tint, Color.white, .55f), alpha);
            Paint(headGlow, Color.Lerp(tint, Void, .3f), .45f * alpha);
            Paint(guard, Color.Lerp(tint, Color.white, .35f), alpha);
        }
    }

    // A chain of interlocking links from the Reaver to the tormented enemy. It shoots out, sags and sways between
    // them, sheds void motes, flares on each 2s torment tick and breaks apart when the torment ends.
    internal sealed class ReaverChain : ReaverShape
    {
        private const int Links = 14, LinkPoints = 10;
        private const float Reveal = .22f, FadeOut = .45f, TickEvery = 2f;
        private Transform from, to;
        private float born, duration, nextMote;
        private Color tint;
        private readonly List<LineRenderer> links = new List<LineRenderer>();
        private LineRenderer glow;

        internal void Initialize(Transform a, Transform b, float seconds, Color color)
        {
            (from, to, duration, tint, born, nextMote) = (a, b, seconds, color, Time.time, Time.time + .2f);
            glow = Line("glow", .16f, Color.Lerp(tint, Void, .5f));
            for (int i = 0; i < Links; i++)
            {
                var link = Line("link " + i, .035f, tint, loop: true);
                link.positionCount = LinkPoints;
                links.Add(link);
            }
        }

        private Vector3 Curve(Vector3 a, Vector3 b, float t, float sag, float sway)
        {
            var side = Vector3.Cross(b - a, Vector3.up).normalized;
            float bow = Mathf.Sin(t * Mathf.PI);
            return Vector3.Lerp(a, b, t) + Vector3.down * sag * bow + side * sway * bow;
        }

        private void Update()
        {
            float age = Time.time - born;
            bool broken = !from || !to || !to.gameObject.activeInHierarchy
                || to.GetComponent<Character>() is Character foe && !foe.Alive
                || from.GetComponent<Character>() is Character self && !self.Alive;
            if (broken && age < duration) { duration = age; }
            float fade = age <= duration ? 1f : 1f - (age - duration) / FadeOut;
            if (fade <= 0f || !from && !to) { Destroy(gameObject); return; }
            Vector3 a = from ? Chest(from) : glow.GetPosition(0), b = to ? Chest(to) : glow.GetPosition(glow.positionCount - 1);
            float reach = Mathf.Clamp01(age / Reveal);
            float distance = Vector3.Distance(a, b);
            float sag = Mathf.Min(.7f, distance * .09f) * (.6f + .4f * reach);
            float sway = Mathf.Sin(Time.time * 2.3f) * Mathf.Min(.25f, distance * .03f);
            float tick = age > Reveal ? Mathf.Repeat(age, TickEvery) : 1f;
            float flare = tick < .3f ? 1f - tick / .3f : 0f;
            // Snapping apart at the end: links drift and drop.
            float scatter = age > duration ? (age - duration) / FadeOut : 0f;

            var path = new Vector3[Links + 1];
            for (int i = 0; i <= Links; i++) path[i] = Curve(a, b, reach * i / Links, sag, sway);
            glow.positionCount = path.Length;
            glow.SetPositions(path);
            Paint(glow, Color.Lerp(Color.Lerp(tint, Void, .5f), Color.white, .35f * flare), (.28f + .4f * flare) * fade);

            for (int i = 0; i < Links; i++)
            {
                var link = links[i];
                var center = (path[i] + path[i + 1]) * .5f + Vector3.down * scatter * (.4f + .08f * i);
                var along = path[i + 1] - path[i];
                float length = along.magnitude;
                if (length < .001f) { link.enabled = false; continue; }
                link.enabled = true;
                along /= length;
                var side = Vector3.Cross(along, Vector3.up);
                if (side.sqrMagnitude < .01f) side = Vector3.right;
                side.Normalize();
                // Alternate links turn a quarter turn so they interlock.
                var across = i % 2 == 0 ? Vector3.Cross(side, along).normalized : side;
                float major = length * .66f, minor = Mathf.Min(.11f, length * .3f);
                for (int p = 0; p < LinkPoints; p++)
                {
                    float angle = 2f * Mathf.PI * p / LinkPoints;
                    link.SetPosition(p, center + along * Mathf.Cos(angle) * major + across * Mathf.Sin(angle) * minor);
                }
                Paint(link, Color.Lerp(Color.Lerp(tint, Void, .25f), Color.white, .55f * flare), fade);
                link.widthMultiplier = .035f + .02f * flare;
            }

            if (Time.time >= nextMote && age <= duration && reach >= 1f)
            {
                nextMote = Time.time + .45f;
                var spot = path[Random.Range(1, Links)];
                KeystoneParticles.Emit(spot, Void, KeystoneParticles.Motion.Wisps, 3, .18f, .9f);
            }
            if (flare > .95f) KeystoneParticles.Emit(b, tint, KeystoneParticles.Motion.Stars, 5, .35f, .5f);
        }
    }

    // A demon's maw that opens wide in front of the enemy, snaps shut on it with interlocking fangs, grinds, and fades.
    // It always faces the camera so the bite reads from any angle.
    internal sealed class ReaverMaw : ReaverShape
    {
        internal const float Open = .2f, Snap = .1f, Hold = .38f, FadeOut = .3f;
        private const int Teeth = 7, Dome = 14;
        private const float HalfWidth = .85f;
        private Transform target;
        private Vector3 lastCenter;
        private float born;
        private Color tint;
        private bool bitten;
        private LineRenderer upperShade, lowerShade, upper, lower, upperTeeth, lowerTeeth, leftEye, rightEye;

        internal void Initialize(Transform victim, Color color)
        {
            (target, tint, born) = (victim, color, Time.time);
            lastCenter = Chest(victim);
            var shade = new Color(.12f, .02f, .16f);
            upperShade = Line("upper shade", .34f, shade);
            lowerShade = Line("lower shade", .3f, shade);
            upper = Line("upper jaw", .07f, tint);
            lower = Line("lower jaw", .07f, tint);
            upperTeeth = Line("upper fangs", .045f, Bone);
            lowerTeeth = Line("lower fangs", .045f, Bone);
            leftEye = Line("left eye", .12f, new Color(1f, .15f, .2f));
            rightEye = Line("right eye", .12f, new Color(1f, .15f, .2f));
            KeystoneParticles.Emit(lastCenter, Void, KeystoneParticles.Motion.Wisps, 8, .9f, .5f);
        }

        private void Update()
        {
            float age = Time.time - born;
            if (target && target.gameObject.activeInHierarchy) lastCenter = Chest(target);
            float total = Open + Snap + Hold + FadeOut;
            if (age >= total) { Destroy(gameObject); return; }

            float gap, scale, alpha = 1f, shake = 0f;
            if (age < Open)
            {
                float t = age / Open;
                gap = Mathf.Lerp(.2f, .78f, t);
                scale = Mathf.Lerp(.45f, 1.08f, t);
                alpha = t;
            }
            else if (age < Open + Snap)
            {
                float t = (age - Open) / Snap;
                gap = Mathf.Lerp(.78f, -.04f, t * t);
                scale = 1.08f;
            }
            else
            {
                if (!bitten) Bite();
                float held = age - Open - Snap;
                gap = -.04f;
                scale = 1.08f - .06f * Mathf.Clamp01(held / Hold);
                shake = held < Hold ? .05f * (1f - held / Hold) : 0f;
                if (held > Hold) alpha = 1f - (held - Hold) / FadeOut;
            }

            var camera = View;
            var toCamera = camera ? camera.transform.position - lastCenter : -transform.forward;
            toCamera.y = 0f;
            if (toCamera.sqrMagnitude < .001f) toCamera = Vector3.forward;
            var facing = Quaternion.LookRotation(toCamera.normalized, Vector3.up);
            var center = lastCenter + toCamera.normalized * .45f + Random.insideUnitSphere * shake;
            Vector3 Local(float x, float y) => center + facing * new Vector3(-x, y, 0f) * scale;

            // Jaws: a domed skull line and a fang line along the bite; the lower jaw's fangs sit between the upper's.
            Draw(upper, upperShade, upperTeeth, Local, gap * .5f, 1f, 0f, alpha);
            Draw(lower, lowerShade, lowerTeeth, Local, -gap * .5f, -1f, .5f, alpha);
            float eyeY = gap * .5f + .34f;
            leftEye.positionCount = rightEye.positionCount = 2;
            leftEye.SetPositions(new[] { Local(-.34f, eyeY), Local(-.2f, eyeY - .04f) });
            rightEye.SetPositions(new[] { Local(.34f, eyeY), Local(.2f, eyeY - .04f) });
            float glare = .75f + .25f * Mathf.Sin(Time.time * 18f);
            Paint(leftEye, new Color(1f, .15f, .2f), glare * alpha);
            Paint(rightEye, new Color(1f, .15f, .2f), glare * alpha);
        }

        private void Draw(LineRenderer jaw, LineRenderer shade, LineRenderer fangs, System.Func<float, float, Vector3> at,
            float edge, float up, float phase, float alpha)
        {
            var dome = new Vector3[Dome + 1];
            for (int i = 0; i <= Dome; i++)
            {
                float x = -HalfWidth + 2f * HalfWidth * i / Dome;
                float rise = (up > 0f ? .52f : .4f) * (1f - x * x / (HalfWidth * HalfWidth));
                dome[i] = at(x, edge + up * rise);
            }
            jaw.positionCount = shade.positionCount = dome.Length;
            jaw.SetPositions(dome);
            shade.SetPositions(dome);
            Paint(jaw, Color.Lerp(tint, Void, .35f), alpha);
            Paint(shade, new Color(.12f, .02f, .16f), .7f * alpha);

            var zigzag = new List<Vector3>();
            float span = 2f * HalfWidth * .9f, step = span / Teeth;
            for (int i = 0; i <= Teeth; i++)
            {
                float x = -span * .5f + step * (i + phase);
                if (x > span * .5f + .001f) break;
                zigzag.Add(at(x, edge));
                if (i == Teeth) break;
                float point = x + step * .5f;
                bool fang = i == 1 || i == Teeth - 2;
                zigzag.Add(at(point, edge - up * (fang ? .3f : .17f)));
            }
            fangs.positionCount = zigzag.Count;
            fangs.SetPositions(zigzag.ToArray());
            Paint(fangs, Bone, alpha);
        }

        private void Bite()
        {
            bitten = true;
            KeystoneParticles.Emit(lastCenter, new Color(.86f, .1f, .2f), KeystoneParticles.Motion.Embers, 22, .7f, .6f);
            KeystoneParticles.Emit(lastCenter, Void, KeystoneParticles.Motion.Impact, 16, .8f, .45f);
        }
    }
}
