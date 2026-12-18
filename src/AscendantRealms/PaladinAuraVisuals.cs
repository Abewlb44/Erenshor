using UnityEngine;
using UnityEngine.Rendering;

namespace AscendantRealms
{
    internal static partial class KeystoneVisuals
    {
        private static readonly Color BannerWood = new Color(.42f, .27f, .14f);
        private static readonly Color BannerGold = new Color(1f, .80f, .36f);
        private static readonly Color BannerCloth = new Color(.93f, .89f, .78f);
        private static readonly Color BannerTrim = new Color(.55f, .17f, .12f);
        private static readonly Color BannerStone = new Color(.33f, .33f, .36f);

        private static bool PrepareSolidArt()
        {
            if (!PrepareMaterial()) return false;
            if (totemMaterial == null)
            {
                var shader = Shader.Find("Standard") ?? Shader.Find("Diffuse") ?? material.shader;
                totemMaterial = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            }
            if (totemMesh == null) totemMesh = MakeTotemMesh();
            return true;
        }

        internal static Color AuraFieldTint(FusionGameplay.PaladinArt art) => AuraTint(art);

        // A ground circle that marks an aura's reach. Follows the caster when given one, otherwise stays put.
        internal static GameObject AuraRadiusField(Color tint, float radius, float duration, Transform follow, Vector3 center)
        {
            if (!PrepareMaterial()) return null;
            var root = new GameObject("Ascendant Realms Paladin aura field") { hideFlags = HideFlags.DontSave };
            root.transform.position = follow ? follow.position : center;
            root.AddComponent<PaladinAuraField>().Begin(material, tint, radius, follow);
            Object.Destroy(root, duration);
            return root;
        }

        // Banner of Conviction: a planted standard with a marked radius around it.
        internal static GameObject ConvictionBanner(Vector3 position, Vector3 facing, float radius, float duration)
        {
            if (!PrepareSolidArt()) return null;
            facing = Vector3.ProjectOnPlane(facing, Vector3.up);
            if (facing.sqrMagnitude < .01f) facing = Vector3.forward;
            var root = new GameObject("Ascendant Realms Banner of Conviction") { hideFlags = HideFlags.DontSave };
            root.transform.SetPositionAndRotation(position, Quaternion.LookRotation(facing.normalized));

            TotemPart(root, "Stone footing", new Vector3(0, .09f, 0), new Vector3(.78f, .18f, .78f), BannerStone);
            TotemPart(root, "Footing ring", new Vector3(0, .21f, 0), new Vector3(.42f, .08f, .42f), BannerGold);
            TotemPart(root, "Standard pole", new Vector3(0, 1.62f, 0), new Vector3(.09f, 3.05f, .09f), BannerWood);
            TotemPart(root, "Crossbar", new Vector3(0, 2.92f, 0), new Vector3(1.15f, .07f, .09f), BannerGold);
            TotemPart(root, "Finial", new Vector3(0, 3.27f, 0), new Vector3(.2f, .32f, .2f), BannerGold, 22f);

            var pivot = new GameObject("Banner cloth pivot") { hideFlags = HideFlags.DontSave };
            pivot.transform.SetParent(root.transform, false);
            pivot.transform.localPosition = new Vector3(0f, 2.88f, .07f);
            TotemPart(pivot, "Banner cloth", new Vector3(0, -.72f, 0), new Vector3(.98f, 1.42f, .035f), BannerCloth);
            TotemPart(pivot, "Cloth trim", new Vector3(0, -1.46f, 0), new Vector3(1.0f, .12f, .04f), BannerTrim);
            TotemPart(pivot, "Sun emblem", new Vector3(0, -.62f, .03f), new Vector3(.44f, .44f, .02f), BannerGold, 22.5f);
            TotemPart(pivot, "Moon emblem", new Vector3(.12f, -.62f, .045f), new Vector3(.22f, .22f, .02f), new Color(.72f, .84f, 1f));
            pivot.AddComponent<BannerFlutter>();

            var field = AuraRadiusField(BannerGold, radius, duration, null, position);
            if (field) field.transform.SetParent(root.transform, true);
            KeystoneImpactLight.At(position + Vector3.up, BannerGold, 3.2f);
            KeystoneParticles.Emit(position, BannerGold, KeystoneParticles.Motion.Dust, 22, 1.4f, 1.1f);
            KeystoneParticles.Emit(position + Vector3.up * 3.2f, BannerGold, KeystoneParticles.Motion.Stars, 16, .7f, 1.2f);
            Object.Destroy(root, duration);
            return root;
        }
    }

    internal sealed class PaladinAuraField : MonoBehaviour
    {
        private const int Segments = 64;
        private LineRenderer ring, inner;
        private LineRenderer[] ticks;
        private Transform follow;
        private float radius, nextSnap, born;
        private Color tint;
        private Vector3 lastCenter = new Vector3(float.NaN, 0f, 0f);

        internal void Begin(Material material, Color color, float fieldRadius, Transform followTarget)
        {
            tint = color;
            radius = fieldRadius;
            follow = followTarget;
            born = Time.time;
            ring = Line("Aura edge", material, Segments + 1, .11f);
            inner = Line("Aura inner edge", material, Segments + 1, .04f);
            ticks = new LineRenderer[8];
            for (int i = 0; i < ticks.Length; i++) ticks[i] = Line("Aura mark", material, 2, .07f);
            Snap();
        }

        private LineRenderer Line(string name, Material material, int points, float width)
        {
            var host = new GameObject(name) { hideFlags = HideFlags.DontSave };
            host.transform.SetParent(transform, false);
            var line = host.AddComponent<LineRenderer>();
            line.sharedMaterial = material;
            line.useWorldSpace = true;
            line.positionCount = points;
            line.widthMultiplier = width;
            line.numCornerVertices = 1;
            line.shadowCastingMode = ShadowCastingMode.Off;
            line.receiveShadows = false;
            return line;
        }

        private static Vector3 Ground(Vector3 point, float fallbackY)
        {
            var origin = new Vector3(point.x, fallbackY + 2.5f, point.z);
            if (Physics.Raycast(origin, Vector3.down, out var hit, 6f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
                && hit.collider.GetComponentInParent<Character>() == null)
                return hit.point + Vector3.up * .09f;
            return new Vector3(point.x, fallbackY + .1f, point.z);
        }

        private void Snap()
        {
            var center = follow ? follow.position : transform.position;
            if ((center - lastCenter).sqrMagnitude < .0025f) return;
            lastCenter = center;
            transform.position = center;
            for (int i = 0; i <= Segments; i++)
            {
                float angle = 2f * Mathf.PI * i / Segments;
                var dir = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
                ring.SetPosition(i, Ground(center + dir * radius, center.y));
                inner.SetPosition(i, Ground(center + dir * (radius - .45f), center.y));
            }
            for (int i = 0; i < ticks.Length; i++)
            {
                float angle = 2f * Mathf.PI * (i + .5f) / ticks.Length;
                var dir = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
                ticks[i].SetPosition(0, Ground(center + dir * (radius - 1.1f), center.y));
                ticks[i].SetPosition(1, Ground(center + dir * (radius - .1f), center.y));
            }
        }

        private void LateUpdate()
        {
            if (follow && Time.time >= nextSnap) { nextSnap = Time.time + .1f; Snap(); }
            float fadeIn = Mathf.Clamp01((Time.time - born) / .4f);
            float pulse = .55f + .2f * Mathf.Sin(Time.time * 2.4f);
            var edge = new Color(tint.r, tint.g, tint.b, pulse * fadeIn);
            var soft = new Color(tint.r, tint.g, tint.b, .28f * fadeIn);
            ring.startColor = ring.endColor = edge;
            inner.startColor = inner.endColor = soft;
            foreach (var tick in ticks) tick.startColor = tick.endColor = edge;
        }
    }

    internal sealed class BannerFlutter : MonoBehaviour
    {
        private float seed;
        private void Awake() => seed = Random.value * 10f;
        private void LateUpdate()
        {
            float t = Time.time + seed;
            transform.localRotation = Quaternion.Euler(4f + Mathf.Sin(t * 2.1f) * 5f, Mathf.Sin(t * 1.3f) * 7f, Mathf.Sin(t * 1.7f) * 2f);
        }
    }
}
