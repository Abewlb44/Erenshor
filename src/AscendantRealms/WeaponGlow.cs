using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace AscendantRealms
{
    // Empowered attuned weapons glow in their attunement's colour while held: a soft halo and light on the weapon,
    // plus drifting motes from Radiant up. The glow follows the weapon in each hand and goes when it is unequipped.
    internal static class WeaponGlow
    {
        private static readonly AccessTools.FieldRef<ItemIcon, Item.SlotType> SlotOf = AccessTools.FieldRefAccess<ItemIcon, Item.SlotType>("ThisSlotType");
        private static ModularParts parts;
        private static float nextCheck;
        private static readonly Glow[] hands = new Glow[2];
        private static readonly string[] shown = new string[2];
        private static Texture2D soft;
        private static Material material;

        internal static void Tick()
        {
            if (Time.unscaledTime < nextCheck) return;
            nextCheck = Time.unscaledTime + .5f;
            if (GameData.InCharSelect || GameData.Zoning || GameData.PlayerStats?.MyInv == null) { Clear(); return; }
            if (parts == null)
            {
                parts = Object.FindObjectsOfType<ModularParts>().FirstOrDefault(found => !found.isSimPlayer);
                if (parts == null) return;
            }
            var slots = GameData.PlayerStats.MyInv.EquipmentSlots;
            Show(0, parts.WeaponR, slots?.FirstOrDefault(slot => slot != null && SlotOf(slot) == Item.SlotType.Primary)?.MyItem);
            Show(1, parts.WeaponL, slots?.FirstOrDefault(slot => slot != null && SlotOf(slot) == Item.SlotType.Secondary)?.MyItem);
        }

        private static void Clear()
        {
            for (int hand = 0; hand < 2; hand++) Show(hand, null, null);
            parts = null;
        }

        private static void Show(int hand, Transform weapon, Item item)
        {
            var look = item == null ? null : DungeonLoot.GlowOf(item);
            string key = look == null || weapon == null ? null : item.Id + "|" + weapon.GetInstanceID();
            if (key == shown[hand] && (key == null || hands[hand] != null)) return;
            shown[hand] = key;
            if (hands[hand] != null) Object.Destroy(hands[hand].gameObject);
            hands[hand] = null;
            if (key == null) return;
            var host = new GameObject("AscendantRealms Weapon Glow");
            host.transform.SetParent(weapon, false);
            hands[hand] = host.AddComponent<Glow>();
            hands[hand].Begin(weapon, look.Value.Color, look.Value.Grade);
        }

        internal static Material SoftMaterial()
        {
            if (material != null) return material;
            const int size = 64;
            soft = new Texture2D(size, size, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp };
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float d = new Vector2(x - size / 2f + .5f, y - size / 2f + .5f).magnitude / (size / 2f);
                byte a = (byte)(255f * Mathf.Pow(Mathf.Clamp01(1f - d), 2.2f));
                pixels[y * size + x] = new Color32(255, 255, 255, a);
            }
            soft.SetPixels32(pixels);
            soft.Apply(false);
            material = new Material(Shader.Find("Sprites/Default")) { hideFlags = HideFlags.HideAndDontSave, mainTexture = soft, renderQueue = 3005 };
            return material;
        }

        private sealed class Glow : MonoBehaviour
        {
            private Transform weapon;
            private Color color;
            private int grade;
            private Light lamp;
            private Transform halo;
            private MeshRenderer haloRenderer;
            private ParticleSystem motes;
            private float seed;

            internal void Begin(Transform held, Color tint, int level)
            {
                weapon = held; color = tint; grade = level; seed = Random.value * 10f;
                lamp = gameObject.AddComponent<Light>();
                lamp.type = LightType.Point;
                lamp.color = color;
                lamp.range = 1.6f + .6f * grade;
                lamp.shadows = LightShadows.None;

                var quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
                Destroy(quad.GetComponent<Collider>());
                quad.name = "Halo";
                quad.transform.SetParent(transform, false);
                halo = quad.transform;
                haloRenderer = quad.GetComponent<MeshRenderer>();
                haloRenderer.sharedMaterial = SoftMaterial();
                haloRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                haloRenderer.receiveShadows = false;

                if (grade >= 2)
                {
                    motes = gameObject.AddComponent<ParticleSystem>();
                    motes.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                    var main = motes.main;
                    main.startLifetime = new ParticleSystem.MinMaxCurve(.6f, 1.2f);
                    main.startSpeed = new ParticleSystem.MinMaxCurve(.05f, .25f);
                    main.startSize = new ParticleSystem.MinMaxCurve(.04f, grade >= 3 ? .12f : .08f);
                    main.startColor = new ParticleSystem.MinMaxGradient(color, Color.Lerp(color, Color.white, .5f));
                    main.simulationSpace = ParticleSystemSimulationSpace.World;
                    main.gravityModifier = -.05f;
                    main.maxParticles = 60;
                    var emission = motes.emission;
                    emission.rateOverTime = grade >= 3 ? 24f : 12f;
                    var shape = motes.shape;
                    shape.shapeType = ParticleSystemShapeType.Sphere;
                    shape.radius = .25f;
                    var fade = motes.colorOverLifetime;
                    fade.enabled = true;
                    var gradient = new Gradient();
                    gradient.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                        new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, .2f), new GradientAlphaKey(0f, 1f) });
                    fade.color = gradient;
                    var render = GetComponent<ParticleSystemRenderer>();
                    render.sharedMaterial = SoftMaterial();
                    render.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    motes.Play();
                }
            }

            private void LateUpdate()
            {
                if (weapon == null) { Destroy(gameObject); return; }
                // Centre on the weapon's visible mesh, so the glow sits on the blade or head rather than the hand.
                var center = weapon.position;
                var size = .4f;
                var renderers = weapon.GetComponentsInChildren<Renderer>(false);
                bool any = false;
                Bounds bounds = default;
                foreach (var part in renderers)
                {
                    if (part == null || part.transform.IsChildOf(transform) || !part.enabled) continue;
                    if (!any) { bounds = part.bounds; any = true; } else bounds.Encapsulate(part.bounds);
                }
                if (any) { center = bounds.center; size = Mathf.Clamp(bounds.extents.magnitude, .2f, 1.2f); }
                transform.position = center;

                float pulse = .5f + .5f * Mathf.Sin(Time.time * (1.6f + grade * .4f) + seed);
                lamp.intensity = (.6f + .35f * grade) * (.75f + .25f * pulse);
                var camera = Camera.main;
                if (camera != null) halo.rotation = Quaternion.LookRotation(halo.position - camera.transform.position, camera.transform.up);
                halo.localScale = Vector3.one * size * (1.6f + .35f * grade) * (.9f + .1f * pulse) / Mathf.Max(.0001f, transform.lossyScale.x);
                var tint = color;
                tint.a = (.22f + .08f * grade) * (.8f + .2f * pulse);
                haloRenderer.material.color = tint;
                if (motes != null)
                {
                    var shape = motes.shape;
                    shape.radius = size * .6f;
                }
            }

            private void OnDestroy()
            {
                if (haloRenderer != null && haloRenderer.material != null) Destroy(haloRenderer.material);
            }
        }
    }
}
