using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace AscendantRealms
{
    internal static class KeystoneSpellEffects
    {
        internal enum Family { Holy, Steel, Moon, Solar, Ember, Frost, Storm, Earth, Water, Grove, Venom, Shadow, Spirit, Arcane }

        private static readonly string[][] References =
        {
            new[] { "Soluna's Touch", "Sunburst" }, new[] { "Bash", "Celestial Smite" },
            new[] { "Moon Bolt", "Moon Bolt II" }, new[] { "Sunburst", "Soluna's Touch" },
            new[] { "Fireball", "Inferno", "Sunburst" }, new[] { "Frost Bolt", "Ice Spear", "Frost" },
            new[] { "Major Lightning", "Minor Lightning" }, new[] { "Blast of Thorns", "Rock Throw" },
            new[] { "Geyser", "Healing Rain", "Minor Healing" }, new[] { "Biting Vines", "Blast of Thorns" },
            new[] { "Toxicity", "Weak Poison" }, new[] { "Voidblast", "Theft of Life" },
            new[] { "Minor Regeneration", "Minor Healing" }, new[] { "Magic Bolt", "Moon Bolt" }
        };

        private static readonly Color[] Colors =
        {
            new(1f, .76f, .35f), new(.68f, .79f, 1f), new(.40f, .65f, 1f), new(1f, .53f, .12f),
            new(1f, .31f, .07f), new(.50f, .89f, 1f), new(.32f, .61f, 1f), new(.76f, .60f, .42f),
            new(.30f, .85f, 1f), new(.68f, .91f, .31f), new(.66f, .83f, .24f), new(.59f, .34f, .91f),
            new(.44f, .94f, .76f), new(.67f, .52f, 1f)
        };

        private static readonly Dictionary<Family, Spell> Sources = new();
        private static readonly Dictionary<Color32, Material> SolidMaterials = new();
        private static SpellDB database;
        private static Material sparkMaterial, smokeMaterial;
        private static Texture2D sparkTexture, smokeTexture;
        private static Mesh crystal, shard;

        internal static Color Tint(Family family) => Colors[(int)family];

        // Druid keystones use native spell assets as the presentation source, just as the
        // Paladin cues do. Keeping the resolved spell available lets the cast and impact
        // use the matching vanilla audio as well as its charge/resolve prefabs.
        internal static Spell NativeSource(int branch, int node) => Reference(DruidFamily(branch, node));

        internal static Family DruidFamily(int branch, int node) => branch switch
        {
            0 => node == 18 ? Family.Grove : Family.Water,
            1 => Family.Storm, 2 => Family.Grove, 3 => node == 18 ? Family.Venom : Family.Grove,
            4 => node == 18 ? Family.Moon : Family.Water, 5 or 16 => Family.Ember,
            6 or 14 => Family.Earth, 7 => Family.Spirit, 8 => node == 18 ? Family.Arcane : Family.Moon,
            9 or 18 => Family.Grove, 10 => Family.Shadow, 11 => Family.Grove, 12 => Family.Frost,
            13 => Family.Shadow, 15 or 19 => Family.Arcane, 17 => Family.Venom, _ => Family.Arcane
        };

        private static Spell Reference(Family family)
        {
            var current = GameData.SpellDatabase;
            if (database != current) { database = current; Sources.Clear(); }
            if (current?.SpellDatabase == null) return null;
            if (!Sources.TryGetValue(family, out var spell))
            {
                foreach (string name in References[(int)family])
                {
                    spell = current.SpellDatabase.FirstOrDefault(candidate => candidate && candidate.SpellName == name);
                    if (spell != null) break;
                }
                Sources[family] = spell;
            }
            return spell;
        }

        private static GameObject NewEffect(string name, Vector3 position, float lifetime, Transform parent = null)
        {
            if (KeystoneEffectLifetime.AtCapacity) return null;
            var effect = new GameObject(name) { hideFlags = HideFlags.DontSave };
            if (parent) effect.transform.SetParent(parent, worldPositionStays: false);
            effect.transform.position = position;
            effect.AddComponent<KeystoneEffectLifetime>().StartTimer(lifetime);
            return effect;
        }

        // The native database contains the presentation prefabs used by SpellVessel. Clone the renderers only for keystones.
        internal static GameObject NativeLayer(Family family, Vector3 position, Quaternion facing, float scale, float duration,
            bool charge = false, Transform parent = null)
        {
            var source = Reference(family);
            var effects = GameData.EffectDB?.SpellEffects;
            if (source == null || effects == null) return null;
            int index = charge ? source.SpellChargeFXIndex : source.SpellResolveFXIndex;
            if (index < 0 || index >= effects.Count || !effects[index]) return null;
            return NativeLayer(effects[index], position, facing, scale, duration, parent,
                name: "Keystone " + family + (charge ? " charge FX" : " impact FX"), preparePaladinPrefab: false);
        }

        internal static GameObject NativeLayer(GameObject prefab, Vector3 position, Quaternion facing, float scale,
            float duration, Transform parent = null, string name = null, bool preparePaladinPrefab = true)
        {
            if (!prefab) return null;
            var layer = NewEffect(name ?? "Keystone FX " + prefab.name, position, duration, parent);
            if (layer == null) return null;
            layer.SetActive(false);
            layer.transform.rotation = facing;
            layer.transform.localScale = Vector3.one * scale;
            var visual = Object.Instantiate(prefab, layer.transform, false);
            visual.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            foreach (var behaviour in visual.GetComponentsInChildren<MonoBehaviour>(true)) Object.DestroyImmediate(behaviour);
            foreach (var collider in visual.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(collider);
            foreach (var body in visual.GetComponentsInChildren<Rigidbody>(true)) Object.DestroyImmediate(body);
            foreach (var audio in visual.GetComponentsInChildren<AudioSource>(true))
            {
                if (preparePaladinPrefab) Object.DestroyImmediate(audio);
                else audio.enabled = false;
            }
            foreach (var light in visual.GetComponentsInChildren<Light>(true)) light.shadows = LightShadows.None;
            if (preparePaladinPrefab) visual.SetActive(true);
            layer.SetActive(true);
            foreach (var system in visual.GetComponentsInChildren<ParticleSystem>(false))
                if (!system.isPlaying) system.Play(withChildren: false);
            return layer;
        }

        internal static void Charge(Family family, Transform caster, float seconds, Transform parent = null)
        {
            Vector3 position = caster.position;
            var source = Reference(family);
            NativeLayer(family, position, caster.rotation, .83f, seconds, charge: true, parent);
            Spray(position + Vector3.up * .32f, Vector3.up, Tint(family), 14, .48f, Mathf.Min(.85f, seconds), .68f, .13f, parent: parent);
            PlayNativeSound(source ? source.ChargeSound : null, position, .52f);
        }

        internal static bool PlayNativeSound(AudioClip clip, Vector3 point, float gain)
        {
            float volume = Mathf.Clamp01(GameData.MasterVol * GameData.SFXVol * gain);
            if (!clip || volume <= .001f) return false;
            AudioSource.PlayClipAtPoint(clip, point + Vector3.up * .8f, volume);
            return true;
        }

        internal static void Impact(Family family, Vector3 ground, Vector3 axis, float scale, bool native = true, bool light = true)
        {
            Color tint = Tint(family);
            if (native) NativeLayer(family, ground, Quaternion.identity, scale, Mathf.Clamp(1.05f * scale, .7f, 2.4f));
            Vector3 lift = (axis + Vector3.up * .75f).normalized;
            bool smoke = family is Family.Ember or Family.Solar or Family.Earth or Family.Shadow or Family.Venom;
            float gravity = family is Family.Steel or Family.Earth or Family.Frost ? .8f : .22f;
            Spray(ground + Vector3.up * .65f, lift, tint, Mathf.RoundToInt(22 * scale), 1.18f * scale, .72f, 4.5f * scale, .12f * scale, gravity: gravity);
            Spray(ground + Vector3.up * .23f, Vector3.up, smoke ? Color.Lerp(tint, new Color(.37f, .34f, .33f), .55f) : tint,
                Mathf.RoundToInt((smoke ? 16 : 9) * scale), .84f * scale, smoke ? 1.2f : .78f, 1.18f * scale, .38f * scale, soft: true);
            if (light) KeystoneImpactLight.At(ground, tint, scale * 2f, intensity: 1.7f * scale, signature: true);
            if (family is Family.Earth or Family.Frost) Debris(family, ground, scale);
        }

        internal static void Spray(Vector3 position, Vector3 axis, Color tint, int count, float radius, float duration,
            float speed, float size, bool soft = false, float gravity = 0f, Transform parent = null)
        {
            if (!TryParticleMaterial(soft, out var material)) return;
            var effect = NewEffect(soft ? "Keystone vapor" : "Keystone sparks", position, duration * 1.4f + .2f, parent);
            if (effect == null) return;
            effect.transform.rotation = Quaternion.LookRotation(axis.sqrMagnitude > .01f ? axis : Vector3.up);
            effect.SetActive(false);
            var system = effect.AddComponent<ParticleSystem>();
            var main = system.main;
            main.playOnAwake = false;
            main.loop = false;
            main.duration = duration;
            main.maxParticles = Mathf.Clamp(count, 1, 64);
            main.startLifetime = new ParticleSystem.MinMaxCurve(duration * .43f, duration);
            main.startSpeed = new ParticleSystem.MinMaxCurve(speed * .36f, speed);
            main.startSize = new ParticleSystem.MinMaxCurve(size * .55f, size * 1.35f);
            main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.gravityModifier = gravity;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            var emission = system.emission;
            emission.enabled = false;
            var shape = system.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.radius = radius * (soft ? .54f : .28f);
            shape.angle = soft ? 43f : 62f;
            var color = system.colorOverLifetime;
            color.enabled = true;
            var gradient = new Gradient();
            gradient.SetKeys(new[] { new GradientColorKey(Color.Lerp(tint, Color.white, soft ? .16f : .68f), 0f),
                    new GradientColorKey(tint, .36f), new GradientColorKey(tint * .6f, 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(soft ? .62f : 1f, .11f), new GradientAlphaKey(0f, 1f) });
            color.color = gradient;
            var dimensions = system.sizeOverLifetime;
            dimensions.enabled = true;
            dimensions.size = new ParticleSystem.MinMaxCurve(1f, soft
                ? AnimationCurve.EaseInOut(0f, .56f, 1f, 1.92f) : AnimationCurve.EaseInOut(0f, 1.1f, 1f, .18f));
            var renderer = system.GetComponent<ParticleSystemRenderer>();
            renderer.sharedMaterial = material;
            renderer.renderMode = soft ? ParticleSystemRenderMode.Billboard : ParticleSystemRenderMode.Stretch;
            renderer.lengthScale = soft ? 1f : 1.2f;
            renderer.velocityScale = soft ? 0f : .16f;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            effect.SetActive(true);
            system.Play(false);
            system.Emit(main.maxParticles);
        }

        private static bool TryParticleMaterial(bool soft, out Material material)
        {
            material = soft ? smokeMaterial : sparkMaterial;
            if (material != null) return true;
            var shader = Shader.Find("Sprites/Default");
            if (!shader) return false;
            const int size = 48;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
                { hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp };
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                var p = new Vector2((x + .5f) * 2f / size - 1f, (y + .5f) * 2f / size - 1f);
                float core = Mathf.Clamp01(1f - p.magnitude);
                float alpha = soft ? core * core * (.64f + .36f * Mathf.PerlinNoise(p.x * 2.2f + 5f, p.y * 2.2f + 5f))
                    : Mathf.Clamp01(1f - Mathf.Abs(p.x) * (1.45f + .4f * p.y) - Mathf.Abs(p.y) * .91f) * Mathf.Sqrt(core);
                pixels[y * size + x] = new Color(1f, 1f, 1f, alpha);
            }
            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave, mainTexture = texture };
            if (soft) { smokeTexture = texture; smokeMaterial = material; }
            else { sparkTexture = texture; sparkMaterial = material; }
            return true;
        }

        private static Material SolidMaterial(Color color)
        {
            Color32 key = color;
            if (SolidMaterials.TryGetValue(key, out var cached) && cached) return cached;
            var shader = Shader.Find("Standard") ?? Shader.Find("Unlit/Color");
            if (!shader) return null;
            var material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave, color = color };
            if (material.HasProperty("_Metallic")) material.SetFloat("_Metallic", .25f);
            if (material.HasProperty("_Glossiness")) material.SetFloat("_Glossiness", .67f);
            if (material.HasProperty("_EmissionColor"))
            {
                material.EnableKeyword("_EMISSION");
                material.SetColor("_EmissionColor", color * .29f);
            }
            return SolidMaterials[key] = material;
        }

        private static Mesh Extrude(Vector2[] outline, float thickness, string name)
        {
            int count = outline.Length;
            var vertices = new List<Vector3>(count * 12);
            float face = thickness * .5f;
            for (int i = 0; i < count; i++)
            {
                Vector2 a = outline[i], b = outline[(i + 1) % count];
                Vector3 A = new(a.x, a.y, face), B = new(b.x, b.y, face), C = new(a.x, a.y, -face), D = new(b.x, b.y, -face);
                vertices.AddRange(new[] { new Vector3(0, 0, face), B, A, new Vector3(0, 0, -face), C, D,
                    A, B, D, A, D, C });
            }
            var mesh = new Mesh { name = name, hideFlags = HideFlags.HideAndDontSave, vertices = vertices.ToArray(),
                triangles = Enumerable.Range(0, vertices.Count).ToArray() };
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        private static void MeshLayer(Transform parent, string name, Mesh mesh, Color tint, Vector3 offset, Vector3 scale)
        {
            var material = SolidMaterial(tint);
            if (!material) return;
            var part = new GameObject(name) { hideFlags = HideFlags.DontSave };
            part.transform.SetParent(parent, false);
            part.transform.localPosition = offset;
            part.transform.localScale = scale;
            part.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = part.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
        }

        private static Mesh Crystal => crystal ??= Extrude(new[] { new Vector2(-.36f,.42f), new Vector2(0f,1f), new Vector2(.42f,.38f),
            new Vector2(.29f,-.41f), new Vector2(-.08f,-.83f), new Vector2(-.34f,-.28f) }, .46f, "Faceted spell crystal");

        internal static void After(float delay, Transform recipient, Action<Transform> render)
        {
            if (!recipient) return;
            if (delay <= 0f) { render(recipient); return; }
            var cue = NewEffect("Keystone timed impact", recipient.position, delay + .25f, recipient);
            if (!cue) { render(recipient); return; }
            cue.AddComponent<KeystoneImpactCue>().Begin(recipient, delay, render);
        }

        private static void Debris(Family family, Vector3 ground, float scale)
        {
            shard ??= Extrude(new[] { new Vector2(-.33f,.54f), new Vector2(.37f,.73f), new Vector2(.69f,.04f),
                new Vector2(.5f,-.41f), new Vector2(-.29f,-.61f), new Vector2(-.54f,-.11f) }, .71f, "Irregular stone chip");
            var cluster = NewEffect("Keystone fractured debris", ground, .83f);
            if (cluster == null) return;
            var pieces = new Transform[7];
            for (int i = 0; i < pieces.Length; i++)
            {
                int child = cluster.transform.childCount;
                MeshLayer(cluster.transform, "Fragment", family == Family.Frost ? Crystal : shard, Tint(family), Vector3.zero,
                    Vector3.one * (.19f + i % 3 * .052f) * scale);
                if (cluster.transform.childCount > child) pieces[i] = cluster.transform.GetChild(child);
            }
            cluster.AddComponent<KeystoneDebrisMotion>().Begin(pieces, scale);
        }

        internal static void Dispose()
        {
            Sources.Clear();
            database = null;
            foreach (var material in SolidMaterials.Values) if (material) Object.Destroy(material);
            SolidMaterials.Clear();
            foreach (var resource in new Object[] { sparkMaterial, smokeMaterial, sparkTexture, smokeTexture, crystal, shard })
                if (resource) Object.Destroy(resource);
            sparkMaterial = smokeMaterial = null;
            sparkTexture = smokeTexture = null;
            crystal = shard = null;
        }
    }

    internal sealed class KeystoneEffectLifetime : MonoBehaviour
    {
        private static int active;
        private bool counted;
        // Boss moves tell the player where to stand: they are drawn even when a whole raid's spells fill the screen.
        internal static bool Important;
        internal static bool AtCapacity => active >= (Important ? 120 : 42);
        internal void StartTimer(float duration) { active++; counted = true; Destroy(gameObject, Mathf.Max(.12f, duration)); }
        private void OnDestroy() { if (counted) active--; }
    }

    internal sealed class KeystoneDebrisMotion : MonoBehaviour
    {
        private Transform[] pieces;
        private float start, size;
        internal void Begin(Transform[] fragments, float scale) { pieces = fragments; size = scale; start = Time.time; }
        private void Update()
        {
            if (pieces == null) return;
            float t = Mathf.Clamp01((Time.time - start) / .77f);
            for (int i = 0; i < pieces.Length; i++)
            {
                var part = pieces[i];
                if (!part) continue;
                float angle = i * 2.39996f;
                float distance = (.32f + i % 3 * .20f) * size * (1f - (1f - t) * (1f - t));
                part.localPosition = new Vector3(Mathf.Cos(angle) * distance, size * (.11f + (.65f + i * .085f) * Mathf.Sin(t * Mathf.PI)), Mathf.Sin(angle) * distance);
                part.localRotation = Quaternion.Euler(i * 35f + t * 285f, i * 56f, t * 184f);
            }
        }
    }

    internal sealed class KeystoneImpactCue : MonoBehaviour
    {
        private Action<Transform> render;
        private Transform recipient;
        private float at;

        internal void Begin(Transform target, float delay, Action<Transform> draw)
        {
            recipient = target;
            render = draw;
            at = Time.time + delay;
        }

        private void Update()
        {
            if (render == null || Time.time < at) return;
            var draw = render;
            render = null;
            if (recipient) draw(recipient);
            Destroy(gameObject);
        }
    }
}
