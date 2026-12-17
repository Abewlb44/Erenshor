using System;
using UnityEngine;

namespace AscendantRealms
{
    internal static partial class KeystoneVisuals
    {
        private enum Signature
        {
            Heartwood, Spring, Stormfront, LightningCrown, Thorn, Antlers, Blight, Bramble,
            LunarCycle, Waterdrop, Sun, FlameCrown, Rampart, Carapace, Veil, Spirit,
            Convergence, StarArrow, Paw, Fangs, Eclipse, Horizon, Seed, Canopy, Snowflake,
            IceShards, Sickle, BloodKnot, Mountain, Fault, Lattice, DreamEye, Feather,
            PhoenixWings, TwinSnakes, Serpent, TitanShield, SpriteWings, Dominion, Orbit, PackCrown
        }

        private static readonly Signature[,] Signatures =
        {
            { Signature.Heartwood, Signature.Spring }, { Signature.Stormfront, Signature.LightningCrown },
            { Signature.Fangs, Signature.Antlers }, { Signature.Blight, Signature.Bramble },
            { Signature.LunarCycle, Signature.Waterdrop }, { Signature.Sun, Signature.FlameCrown },
            { Signature.Rampart, Signature.Carapace }, { Signature.Veil, Signature.Spirit },
            { Signature.Convergence, Signature.StarArrow }, { Signature.Paw, Signature.PackCrown },
            { Signature.Eclipse, Signature.Horizon }, { Signature.Seed, Signature.Canopy },
            { Signature.Snowflake, Signature.IceShards }, { Signature.Sickle, Signature.BloodKnot },
            { Signature.Mountain, Signature.Fault }, { Signature.Lattice, Signature.DreamEye },
            { Signature.Feather, Signature.PhoenixWings }, { Signature.TwinSnakes, Signature.Serpent },
            { Signature.TitanShield, Signature.SpriteWings }, { Signature.Dominion, Signature.Orbit }
        };

        private static readonly Color[] FamilyTints =
        {
            new Color(.71f, .97f, .48f), new Color(.53f, .79f, 1f), new Color(.97f, .81f, .46f),
            new Color(.76f, .87f, .32f), new Color(.59f, .87f, 1f), new Color(1f, .63f, .22f),
            new Color(.76f, .59f, .32f), new Color(.54f, .95f, .84f), new Color(.72f, .64f, 1f),
            new Color(.97f, .70f, .39f), new Color(.79f, .49f, .99f), new Color(.75f, 1f, .62f),
            new Color(.55f, .88f, 1f), new Color(1f, .43f, .51f), new Color(.88f, .65f, .39f),
            new Color(.83f, .58f, 1f), new Color(1f, .67f, .27f), new Color(.65f, .91f, .47f),
            new Color(.89f, .75f, .52f), new Color(.69f, .73f, 1f)
        };

        internal static GameObject NamedRelease(int branch, int node, Vector3 center, Vector3 facing) =>
            CreateSignatureCue(branch, node, center, facing, charge: false, duration: .92f);

        internal static GameObject NamedCharge(int branch, int node, Vector3 center, Vector3 facing, float duration) =>
            CreateSignatureCue(branch, node, center, facing, charge: true, duration);

        private static GameObject CreateSignatureCue(int branch, int node, Vector3 center, Vector3 facing, bool charge, float duration)
        {
            var signature = Signatures[branch, node - 18];
            return DrawSignatureCue(signature.ToString(), SignaturePaths(signature), FamilyTints[branch], SignatureMotion(signature), center, facing, charge, duration);
        }

        private static GameObject DrawSignatureCue(string name, Vector2[][] paths, Color tint,
            (float Lift, float Tilt, float Turn, KeystoneParticles.Motion Particles) profile, Vector3 center, Vector3 facing, bool charge, float duration)
        {
            if (!PrepareMaterial() || duration <= 0f || KeystoneSignatureCue.AtCapacity) return null;
            var forward = Vector3.ProjectOnPlane(facing, Vector3.up).normalized;
            if (forward.sqrMagnitude < .1f) forward = Vector3.forward;
            var effect = new GameObject("Grand Atlas " + (charge ? "charge " : "release ") + name)
                { hideFlags = HideFlags.DontSave };
            if (Physics.Raycast(center + Vector3.up * .9f, Vector3.down, out var floor, 2.3f,
                    Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
                && floor.collider.GetComponentInParent<Character>() == null && floor.normal.y > .45f)
                center.y = floor.point.y;
            effect.transform.SetPositionAndRotation(center + Vector3.up * .15f, Quaternion.LookRotation(forward, Vector3.up));
            var strokes = new LineRenderer[paths.Length];
            for (int i = 0; i < paths.Length; i++)
            {
                var layer = new GameObject("Signature stroke") { hideFlags = HideFlags.DontSave };
                layer.transform.SetParent(effect.transform, false);
                var renderer = MakeLine(layer);
                renderer.positionCount = paths[i].Length;
                for (int k = 0; k < paths[i].Length; k++)
                    renderer.SetPosition(k, new Vector3(paths[i][k].x, .012f * i, paths[i][k].y));
                strokes[i] = renderer;
            }
            effect.AddComponent<KeystoneSignatureCue>().Begin(strokes, tint, profile.Lift, profile.Tilt, profile.Turn, duration, charge);
            if (!charge)
                KeystoneParticles.Emit(center + Vector3.up * .36f, tint, profile.Particles, 8, .72f, .65f, signature: true);
            return effect;
        }

        private static (float Lift, float Tilt, float Turn, KeystoneParticles.Motion Particles) SignatureMotion(Signature signature) => signature switch
        {
            Signature.Heartwood or Signature.Spring or Signature.Seed or Signature.Spirit =>
                (.42f, -23f, 16f, KeystoneParticles.Motion.Water),
            Signature.Rampart or Signature.Carapace or Signature.Mountain or Signature.TitanShield =>
                (.59f, -55f, 0f, KeystoneParticles.Motion.Dust),
            Signature.Stormfront or Signature.LightningCrown or Signature.StarArrow or Signature.SpriteWings =>
                (.24f, -14f, -48f, KeystoneParticles.Motion.Stars),
            Signature.Sun or Signature.FlameCrown or Signature.Feather or Signature.PhoenixWings =>
                (.68f, -42f, 19f, KeystoneParticles.Motion.Embers),
            Signature.Blight or Signature.TwinSnakes or Signature.Serpent or Signature.BloodKnot or Signature.Sickle =>
                (.19f, -13f, -29f, KeystoneParticles.Motion.Spores),
            Signature.Snowflake or Signature.IceShards or Signature.Waterdrop =>
                (.27f, -10f, 34f, KeystoneParticles.Motion.Ice),
            Signature.LunarCycle or Signature.Convergence or Signature.Eclipse or Signature.Horizon or Signature.Dominion or Signature.Orbit =>
                (.46f, -28f, 36f, KeystoneParticles.Motion.Stars),
            Signature.Veil or Signature.Lattice or Signature.DreamEye =>
                (.54f, -51f, -12f, KeystoneParticles.Motion.Wisps),
            Signature.Fault => (.12f, 0f, 0f, KeystoneParticles.Motion.Dust),
            _ => (.31f, -30f, -23f, KeystoneParticles.Motion.Leaves)
        };

        private static Vector2[][] SignaturePaths(Signature signature)
        {
            switch (signature)
            {
                case Signature.Heartwood: return new[] { Path(0,-.87f, 0,.72f), Path(-.67f,.46f,0,.03f,.67f,.46f), Path(-.42f,-.2f,0,-.37f,.42f,-.2f) };
                case Signature.Spring: return new[] { Radial(10, .96f, .55f), Arc(.45f, 0f, 360f) };
                case Signature.Stormfront: return new[] { Arc(.88f, 18f, 196f), Path(.55f,.5f,-.2f,.04f,.22f,-.04f,-.45f,-.82f) };
                case Signature.LightningCrown: return new[] { Path(-.9f,-.36f,-.86f,.45f,-.36f,.12f,0,.83f,.36f,.12f,.86f,.45f,.9f,-.36f,-.9f,-.36f) };
                case Signature.Thorn: return new[] { Path(-.78f,-.56f,.76f,.58f,.29f,.53f,.43f,.15f,.76f,.58f), Path(-.42f,-.31f,-.63f,.07f,-.17f,-.12f) };
                case Signature.Antlers: return new[] { Path(-.14f,-.8f,-.32f,-.24f,-.72f,.06f,-.85f,.72f,-.49f,.31f,-.38f,.76f), Path(.14f,-.8f,.32f,-.24f,.72f,.06f,.85f,.72f,.49f,.31f,.38f,.76f) };
                case Signature.Blight: return new[] { Radial(14, .91f, .40f), Arc(.27f, 0f, 360f) };
                case Signature.Bramble: return new[] { Path(-.92f,-.72f,-.52f,.18f,-.28f,-.03f,0,.4f,.37f,.13f,.89f,.63f), Path(-.92f,.72f,-.51f,.18f,-.05f,.08f,.35f,-.32f,.92f,-.72f) };
                case Signature.LunarCycle: return new[] { Arc(.86f, 48f, 315f), Arc(.56f, 74f, 290f, -.29f) };
                case Signature.Waterdrop: return new[] { Path(0,1f,-.65f,.06f,-.58f,-.43f,-.23f,-.70f,.23f,-.70f,.58f,-.43f,.65f,.06f,0,1f), Arc(.27f, 191f, 350f) };
                case Signature.Sun: return new[] { Radial(24, 1f, .70f), Arc(.56f, 0f, 360f) };
                case Signature.FlameCrown: return new[] { Path(-.75f,-.65f,-.87f,-.07f,-.52f,.61f,-.28f,.22f,.03f,.94f,.31f,.37f,.59f,.61f,.84f,-.07f,.70f,-.65f) };
                case Signature.Rampart: return new[] { Path(-.94f,-.61f,-.94f,.3f,-.64f,.3f,-.64f,.65f,-.34f,.65f,-.34f,.3f,.34f,.3f,.34f,.65f,.64f,.65f,.64f,.3f,.94f,.3f,.94f,-.61f,-.94f,-.61f) };
                case Signature.Carapace: return new[] { Radial(6, .90f, .90f), Radial(6, .50f, .50f), Path(-.90f,0,.90f,0) };
                case Signature.Veil: return new[] { Arc(.95f, 0f, 180f), Arc(.76f, 5f, 175f), Path(-.36f,-.48f,0,-.78f,.36f,-.48f) };
                case Signature.Spirit: return new[] { Arc(.78f, -70f, 230f, -.12f), Arc(.43f, 120f, 440f, .11f) };
                case Signature.Convergence: return new[] { Radial(10, .94f, .36f), Arc(.62f, -30f, 125f), Arc(.62f, 150f, 306f) };
                case Signature.StarArrow: return new[] { Path(-.88f,-.60f,.76f,.50f,.20f,.52f,.50f,.06f,.76f,.50f), Radial(8, .38f, .15f) };
                case Signature.Paw: return new[] { Arc(.45f, 0f, 360f), Arc(.18f, 0f, 360f, -.64f, .40f), Arc(.20f, 0f, 360f, 0f, .65f), Arc(.18f, 0f, 360f, .64f, .40f) };
                case Signature.Fangs: return new[] { Path(-.9f,.61f,-.37f,-.68f,-.19f,.6f), Path(.9f,.61f,.37f,-.68f,.19f,.6f) };
                case Signature.PackCrown: return new[] { Path(-.8f,.3f,-.9f,.86f,-.48f,.65f,0,.98f,.48f,.65f,.9f,.86f,.8f,.3f,-.8f,.3f),
                    Arc(.29f, 0f, 360f, 0f, -.31f), Arc(.11f, 0f, 360f, -.47f, -.1f), Arc(.11f, 0f, 360f, .47f, -.1f) };
                case Signature.Eclipse: return new[] { Arc(.89f, 0f, 360f), Arc(.61f, 35f, 283f, .24f) };
                case Signature.Horizon: return new[] { Arc(.91f, 200f, 343f), Path(-1f,.12f,-.36f,.12f,-.21f,-.05f,.26f,.29f,.49f,.12f,1f,.12f) };
                case Signature.Seed: return new[] { Path(0,.92f,-.57f,.15f,-.34f,-.71f,.34f,-.71f,.57f,.15f,0,.92f,0,-.50f), Arc(.27f, 170f, 370f, 0f, -.21f) };
                case Signature.Canopy: return new[] { Arc(.97f, 16f, 166f), Arc(.71f, 16f, 166f), Path(-.62f,-.35f,0,.30f,.62f,-.35f) };
                case Signature.Snowflake: return new[] { Path(-.94f,0,.94f,0), Path(-.52f,-.81f,.52f,.81f), Path(-.52f,.81f,.52f,-.81f), Radial(6, .44f, .44f) };
                case Signature.IceShards: return new[] { Radial(8, .93f, .27f), Path(-.91f,-.74f,-.66f,.02f,-.59f,-.62f), Path(.94f,-.55f,.59f,-.12f,.61f,-.71f) };
                case Signature.Sickle: return new[] { Arc(.85f, 21f, 275f), Arc(.58f, 42f, 270f, -.25f), Path(-.09f,.36f,.69f,-.65f) };
                case Signature.BloodKnot: return new[] { Arc(.53f, 0f, 360f, -.42f), Arc(.53f, 0f, 360f, .42f), Path(0,.47f,.36f,0,0,-.47f,-.36f,0,0,.47f) };
                case Signature.Mountain: return new[] { Path(-.95f,-.56f,-.23f,.25f,.07f,-.10f,.42f,.79f,.95f,-.56f,-.95f,-.56f) };
                case Signature.Fault: return new[] { Path(-.88f,-.75f,-.27f,-.57f,-.48f,-.21f,.31f,-.32f,.09f,.17f,.82f,.62f), Path(-.48f,-.21f,-.89f,.34f), Path(.31f,-.32f,.87f,-.47f) };
                case Signature.Lattice: return new[] { Radial(4, .94f, .94f), Path(-.53f,-.38f,.53f,.38f), Path(-.53f,.38f,.53f,-.38f), Radial(4, .34f, .34f) };
                case Signature.DreamEye: return new[] { Path(-.98f,0,-.62f,.34f,0,.52f,.62f,.34f,.98f,0,.62f,-.34f,0,-.52f,-.62f,-.34f,-.98f,0), Arc(.25f, 0f, 360f) };
                case Signature.Feather: return new[] { Path(-.58f,-.72f,.69f,.75f,.43f,-.1f,-.26f,-.29f,-.58f,-.72f), Path(-.12f,-.19f,-.20f,.36f,.30f,.58f,.69f,.75f) };
                case Signature.PhoenixWings: return new[] { Path(-.95f,.74f,-.71f,.26f,-.48f,.41f,-.27f,-.1f,0,-.61f,.27f,-.1f,.48f,.41f,.71f,.26f,.95f,.74f), Path(0,-.61f,0,.40f) };
                case Signature.TwinSnakes: return new[] { Path(-.84f,-.7f,-.53f,-.57f,-.65f,-.15f,-.19f,.02f,-.27f,.47f,.18f,.76f), Path(-.18f,-.76f,.28f,-.46f,.15f,-.12f,.63f,.14f,.54f,.52f,.87f,.73f) };
                case Signature.Serpent: return new[] { Arc(.91f, -112f, 216f), Arc(.56f, 80f, 325f), Path(-.67f,.67f,-.2f,.81f,-.37f,.42f) };
                case Signature.TitanShield: return new[] { Path(-.71f,.73f,.71f,.73f,.63f,-.19f,0,-.85f,-.63f,-.19f,-.71f,.73f), Path(0,-.53f,0,.50f,-.27f,.25f,.27f,.25f) };
                case Signature.SpriteWings: return new[] {
                    Path(-.08f,.23f,-.48f,.79f,-.91f,.64f,-.81f,.15f,-.41f,-.24f,-.59f,-.55f,-.22f,-.63f,-.06f,-.27f),
                    Path(.08f,.23f,.48f,.79f,.91f,.64f,.81f,.15f,.41f,-.24f,.59f,-.55f,.22f,-.63f,.06f,-.27f),
                    Path(.22f,.54f,-.16f,.12f,.18f,.08f,-.19f,-.57f)
                };
                case Signature.Dominion: return new[] { Path(-.96f,-.4f,-.39f,.39f,.11f,.15f,.43f,.79f,.89f,.41f), Arc(.35f, 0f, 360f, -.39f, .39f) };
                default: return new[] { Arc(.89f, 8f, 178f), Arc(.78f, 190f, 362f), Radial(8, .57f, .17f) };
            }
        }

        private static Vector2[] Path(params float[] values)
        {
            var path = new Vector2[values.Length / 2];
            for (int i = 0; i < path.Length; i++) path[i] = new Vector2(values[i * 2], values[i * 2 + 1]);
            return path;
        }

        private static Vector2[] Arc(float radius, float from, float to, float x = 0f, float y = 0f)
        {
            var path = new Vector2[21];
            for (int i = 0; i < path.Length; i++)
            {
                float a = Mathf.Lerp(from, to, i / (path.Length - 1f)) * Mathf.Deg2Rad;
                path[i] = new Vector2(x + Mathf.Cos(a) * radius, y + Mathf.Sin(a) * radius);
            }
            return path;
        }

        private static Vector2[] Radial(int spokes, float outer, float inner)
        {
            var path = new Vector2[spokes + 1];
            for (int i = 0; i < path.Length; i++)
            {
                float phase = i * 2f * Mathf.PI / spokes;
                path[i] = new Vector2(Mathf.Cos(phase), Mathf.Sin(phase)) * (i % 2 == 0 ? outer : inner);
            }
            return path;
        }
    }

    internal sealed class KeystoneSignatureCue : MonoBehaviour
    {
        private static int active;
        internal static bool AtCapacity => active >= 24;
        private LineRenderer[] strokes;
        private Color tint;
        private Vector3 origin;
        private Quaternion orientation;
        private float start, duration, lift, tilt, turn;
        private bool charge;

        internal void Begin(LineRenderer[] strokes, Color tint, float lift, float tilt, float turn, float duration, bool charge)
        {
            this.strokes = strokes;
            this.tint = tint;
            this.lift = lift;
            this.tilt = tilt;
            this.turn = turn;
            this.duration = duration;
            this.charge = charge;
            origin = transform.position;
            orientation = transform.rotation;
            start = Time.time;
            active++;
            Update();
        }

        private void Update()
        {
            float age = Mathf.Clamp01((Time.time - start) / duration);
            if (age >= 1f) { Destroy(gameObject); return; }
            float sweep = Mathf.SmoothStep(0f, 1f, age);
            float reveal = Mathf.SmoothStep(0f, 1f, age / .16f);
            float fade = Mathf.SmoothStep(0f, 1f, (1f - age) / .48f);
            float size = charge ? Mathf.Lerp(1.48f, .58f, sweep) : Mathf.Lerp(.66f, 1.46f, Mathf.SmoothStep(0f, 1f, age / .55f));
            transform.localScale = Vector3.one * size;
            transform.position = origin + Vector3.up * (charge ? .08f + .18f * sweep : lift * sweep);
            transform.rotation = orientation * Quaternion.Euler(charge ? tilt * .16f : tilt * sweep, turn * sweep, 0f);
            for (int i = 0; i < strokes.Length; i++)
            {
                var line = strokes[i];
                var core = Color.Lerp(tint, Color.white, i % 2 == 0 ? .34f : .54f);
                core.a = (.30f + .70f * reveal) * fade * (charge ? .27f : .37f);
                line.startColor = core;
                line.endColor = new Color(tint.r, tint.g, tint.b, core.a * .72f);
                line.startWidth = (i == 0 ? .036f : .023f) * Mathf.Lerp(.85f, 1.12f, reveal);
                line.endWidth = line.startWidth * .72f;
            }
        }

        private void OnDestroy() => active--;
    }
}
