using UnityEngine;
using UnityEngine.Rendering;

namespace AscendantRealms
{
    internal sealed class KeystoneMeteor : MonoBehaviour
    {
        private Vector3 origin, impact;
        private float start, duration, nextEmber;
        private Color edge;
        private TrailRenderer trail;

        internal static void Launch(Vector3 center, Color tint, float flight, Material material)
        {
            if (material == null) return;
            Vector3 destination = center + Vector3.up * .32f;
            var camera = Camera.main;
            Vector3 across = camera == null ? Vector3.right : camera.transform.right;
            var body = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            body.name = "Grand Atlas falling meteor";
            body.hideFlags = HideFlags.DontSave;
            var collider = body.GetComponent<Collider>();
            if (collider != null) { collider.enabled = false; Destroy(collider); }
            var renderer = body.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            var block = new MaterialPropertyBlock();
            block.SetColor("_Color", new Color(1f, .72f, .41f));
            renderer.SetPropertyBlock(block);
            body.transform.position = destination - across * 4.5f + Vector3.up * 7.2f;
            body.transform.localScale = new Vector3(.38f, .62f, .38f);

            var meteor = body.AddComponent<KeystoneMeteor>();
            meteor.origin = body.transform.position;
            meteor.impact = destination;
            meteor.edge = tint;
            meteor.duration = flight;
            meteor.start = Time.time;
            meteor.trail = body.AddComponent<TrailRenderer>();
            meteor.trail.sharedMaterial = material;
            meteor.trail.shadowCastingMode = ShadowCastingMode.Off;
            meteor.trail.time = .25f;
            meteor.trail.minVertexDistance = .04f;
            meteor.trail.startWidth = .55f;
            meteor.trail.endWidth = .015f;
            meteor.trail.numCornerVertices = 4;
            meteor.trail.startColor = new Color(1f, .73f, .4f, .94f);
            meteor.trail.endColor = new Color(tint.r, tint.g, tint.b, .08f);
        }

        private void Update()
        {
            float t = Mathf.Clamp01((Time.time - start) / duration);
            transform.position = Vector3.Lerp(origin, impact, t * (.45f + .55f * t));
            transform.rotation = Quaternion.LookRotation(Vector3.forward) * Quaternion.Euler(0f, 0f, -32f + t * 280f);
            if (t >= 1f)
            {
                trail.emitting = false;
                var renderer = GetComponent<MeshRenderer>();
                if (renderer != null) renderer.enabled = false;
                Destroy(this);
                Destroy(gameObject, .22f);
                return;
            }
            if (Time.time < nextEmber) return;
            nextEmber = Time.time + .11f;
            KeystoneParticles.Emit(transform.position, edge, KeystoneParticles.Motion.Embers, 7, .65f, .48f);
        }
    }

    internal sealed class KeystoneImpactLight : MonoBehaviour
    {
        private static int active;
        private Light flash;
        private float start, intensity, duration;
        private bool signature;

        internal static void At(Vector3 center, Color color, float radius, float intensity = 2.8f, float duration = .32f, bool signature = false)
        {
            if (signature && active >= 10) return;
            var source = new GameObject("Grand Atlas impact light") { hideFlags = HideFlags.DontSave };
            source.transform.position = center + Vector3.up * .8f;
            var effect = source.AddComponent<KeystoneImpactLight>();
            effect.flash = source.AddComponent<Light>();
            effect.flash.type = LightType.Point;
            effect.flash.shadows = LightShadows.None;
            effect.flash.color = signature ? Color.Lerp(color, Color.white, .18f) : Color.Lerp(color, new Color(1f, .8f, .55f), .45f);
            effect.flash.range = Mathf.Min(8f, radius + 1.5f);
            effect.flash.intensity = intensity;
            effect.start = Time.time;
            effect.intensity = intensity;
            effect.duration = duration;
            effect.signature = signature;
            if (signature) active++;
        }

        private void Update()
        {
            float t = (Time.time - start) / duration;
            if (t >= 1f) { Destroy(gameObject); return; }
            flash.intensity = intensity * (1f - t) * (1f - t);
        }

        private void OnDestroy() { if (signature && flash != null) active--; }
    }
}
