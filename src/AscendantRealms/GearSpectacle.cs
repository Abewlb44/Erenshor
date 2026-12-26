using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace AscendantRealms
{
    // Gear from themed dungeons, as players wear it: weapons and shoulder guards grow with the tier,
    // and from Tier 5 (or +5) energy runs along the blade. Looks only; nothing here touches damage or reach.
    internal sealed class GearSpectacle
    {
        private static readonly Dictionary<(Mesh, int), Mesh> WideMeshes = new Dictionary<(Mesh, int), Mesh>();
        private static readonly Dictionary<ModularParts, GearSpectacle> Bodies = new Dictionary<ModularParts, GearSpectacle>();
        private static float nextCheck;

        private readonly Dictionary<Transform, Vector3> Grown = new Dictionary<Transform, Vector3>();
        private readonly Dictionary<SkinnedMeshRenderer, Mesh> Widened = new Dictionary<SkinnedMeshRenderer, Mesh>();
        private readonly BladeEnergy[] Energy = new BladeEnergy[2];
        private readonly string[] Shown = new string[2];
        private readonly (Transform Held, string Key)[] Tinted = new (Transform, string)[2];
        private ModularParts parts;

        internal static void Tick()
        {
            if (Time.unscaledTime < nextCheck) return;
            nextCheck = Time.unscaledTime + .25f;
            var players = WornGear.All();
            foreach (var gone in Bodies.Where(pair => pair.Key == null || !players.Any(worn => worn.Body == pair.Key)).ToArray())
            {
                gone.Value.Clear();
                Bodies.Remove(gone.Key);
            }
            foreach (var worn in players)
            {
                if (!Bodies.TryGetValue(worn.Body, out var body)) Bodies[worn.Body] = body = new GearSpectacle { parts = worn.Body };
                body.Hand(0, worn.MainHand, worn.Main, worn.MainQuality, worn.Near);
                body.Hand(1, worn.OffHand, worn.Off, worn.OffQuality, worn.Near);
                body.Shoulders(worn.Chest, worn.ChestQuality);
            }
        }

        private void Clear()
        {
            foreach (var pair in Grown) if (pair.Key != null) pair.Key.localScale = pair.Value;
            Grown.Clear();
            foreach (var pair in Widened) if (pair.Key != null) pair.Key.sharedMesh = pair.Value;
            Widened.Clear();
            for (int hand = 0; hand < 2; hand++) { Light(hand, null, null, 0f, default); Tint(hand, null, null); }
        }

        private void Hand(int hand, Transform holder, Item item, int quality, bool near)
        {
            var look = DungeonLoot.SpectacleOf(item, quality);
            Transform held = null;
            if (holder != null && item != null && !string.IsNullOrEmpty(item.EquipmentToActivate))
                foreach (Transform child in holder)
                    if (child.gameObject.activeInHierarchy && (child.name == item.EquipmentToActivate || child.name == item.EquipmentToActivate + Copied)) held = child;
            // A weapon that was put away or swapped goes back to its own size.
            foreach (var other in Grown.Keys.Where(found => found == null || found.parent == holder && found != held).ToArray())
            {
                if (other != null) other.localScale = Grown[other];
                Grown.Remove(other);
            }
            if (held != null && look != null)
            {
                if (!Grown.TryGetValue(held, out var own)) Grown[held] = own = OwnSize(held, item.EquipmentToActivate);
                held.localScale = own * look.Value.Size;
            }
            else if (held != null && Grown.TryGetValue(held, out var own)) { held.localScale = own; Grown.Remove(held); }
            Tint(hand, held, item);
            Light(hand, near && look != null && look.Value.Power > 0f ? held : null, item, look?.Power ?? 0f, look?.Energy ?? default);
        }

        // The metal and wood of the weapon take on the dungeon's light. The game's own materials are never touched.
        private void Tint(int hand, Transform held, Item item)
        {
            var tint = held == null ? null : DungeonLoot.TintOf(item);
            string key = tint == null ? null : item.Id;
            if (Tinted[hand].Held == held && Tinted[hand].Key == key) return;
            Paint(Tinted[hand].Held, null);
            Tinted[hand] = (held, key);
            Paint(held, tint);
        }

        internal static readonly string[] ColorNames = { "_BaseColor", "_Color" };
        private static void Paint(Transform held, (Color Color, float Share)? tint)
        {
            if (held == null) return;
            foreach (var part in held.GetComponentsInChildren<Renderer>(true))
            {
                if (!(part is MeshRenderer || part is SkinnedMeshRenderer)) continue;
                var materials = part.sharedMaterials;
                for (int i = 0; i < materials.Length; i++)
                {
                    string name = materials[i] == null ? null : ColorNames.FirstOrDefault(materials[i].HasProperty);
                    if (name == null) continue;
                    if (tint == null) { part.SetPropertyBlock(null, i); continue; }
                    // A tint only darkens, so it is brightened to keep the weapon as light as it was.
                    var own = materials[i].GetColor(name);
                    var light = Color.Lerp(Color.white, tint.Value.Color, tint.Value.Share) * (1f + .6f * tint.Value.Share);
                    var block = new MaterialPropertyBlock();
                    part.GetPropertyBlock(block, i);
                    block.SetColor(name, new Color(own.r * light.r, own.g * light.g, own.b * light.b, own.a));
                    part.SetPropertyBlock(block, i);
                }
            }
        }

        // Everyone but this player holds a copy made from this player's own set of models, which may be enlarged at that moment.
        private const string Copied = "(Clone)";
        private static Vector3 OwnSize(Transform held, string model)
        {
            if (!held.name.EndsWith(Copied, System.StringComparison.Ordinal)) return held.localScale;
            foreach (var body in Bodies.Values)
                foreach (var pair in body.Grown)
                    if (pair.Key != null && pair.Key.name == model) return pair.Value;
            return held.localScale;
        }

        private void Light(int hand, Transform held, Item item, float power, Color color)
        {
            string key = held == null ? null : $"{item.Id}|{held.GetInstanceID()}|{power:0.00}";
            if (key == Shown[hand] && (key == null || Energy[hand] != null)) return;
            Shown[hand] = key;
            if (Energy[hand] != null) Object.Destroy(Energy[hand].gameObject);
            Energy[hand] = null;
            if (key == null) return;
            var host = new GameObject("AscendantRealms Blade Energy");
            host.transform.SetParent(held.parent, false);
            Energy[hand] = host.AddComponent<BladeEnergy>();
            Energy[hand].Begin(held, power, color, item.WeaponDmg > 0);
        }

        // Shoulder guards are skinned to the body, so scaling their object does nothing: a copy of the mesh is widened instead.
        private void Shoulders(Item chest, int quality)
        {
            var look = DungeonLoot.SpectacleOf(chest, quality);
            int percent = look == null ? 0 : Mathf.RoundToInt((look.Value.Size - 1f) * 250f);
            foreach (var side in new[] { parts.ShoulderL, parts.ShoulderR })
            {
                if (side == null) continue;
                foreach (var guard in side.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    bool worn = percent > 0 && guard.gameObject.activeInHierarchy;
                    if (!Widened.TryGetValue(guard, out var own))
                    {
                        if (!worn || guard.sharedMesh == null) continue;
                        Widened[guard] = own = guard.sharedMesh;
                    }
                    if (!worn) { guard.sharedMesh = own; Widened.Remove(guard); continue; }
                    var wide = Wide(own, percent);
                    if (guard.sharedMesh != wide) guard.sharedMesh = wide;
                }
            }
        }

        private static Mesh Wide(Mesh own, int percent)
        {
            if (WideMeshes.TryGetValue((own, percent), out var wide) && wide != null) return wide;
            wide = Object.Instantiate(own);
            wide.hideFlags = HideFlags.HideAndDontSave;
            // Grow from the inner lower edge, so the guard rises and spreads away from the neck.
            var centre = own.bounds.center;
            var pivot = new Vector3(centre.x - Mathf.Sign(centre.x) * own.bounds.extents.x * .6f, centre.y, centre.z);
            var grow = Matrix4x4.Translate(pivot) * Matrix4x4.Scale(Vector3.one * (1f + percent / 100f)) * Matrix4x4.Translate(-pivot);
            wide.bindposes = own.bindposes.Select(pose => pose * grow).ToArray();
            return WideMeshes[(own, percent)] = wide;
        }

        private sealed class BladeEnergy : MonoBehaviour
        {
            // The game's sprite shader multiplies colour by opacity: a nearly clear, over-bright colour adds light instead of covering.
            private const float Veil = .03f, Bright = 5f;
            private static Material sparkle;
            private static Material Sparkle() => sparkle != null ? sparkle : sparkle = new Material(WeaponGlow.SoftMaterial()) { hideFlags = HideFlags.HideAndDontSave, color = new Color(Bright, Bright, Bright, 1f) };

            private Transform held;
            private Color color;
            private float power, seed;
            private bool weapon;
            private UnityEngine.Light lamp;
            private ParticleSystem wisps, sparks;
            private readonly List<Material> sheaths = new List<Material>();

            internal void Begin(Transform blade, float strength, Color tint, bool isWeapon)
            {
                held = blade; power = strength; color = tint; weapon = isWeapon; seed = Random.value * 10f;
                var solid = blade.GetComponentsInChildren<MeshRenderer>(false).Where(part => part.enabled && part.GetComponent<MeshFilter>()?.sharedMesh != null)
                    .OrderByDescending(part => part.bounds.size.sqrMagnitude).ToArray();
                // A thin shell of light around the weapon itself.
                foreach (var part in solid.Take(3))
                {
                    var shell = new GameObject("Shell");
                    shell.transform.SetParent(transform, false);
                    var mesh = part.GetComponent<MeshFilter>().sharedMesh;
                    shell.AddComponent<MeshFilter>().sharedMesh = mesh;
                    var draw = shell.AddComponent<MeshRenderer>();
                    var glow = new Material(Shader.Find("Sprites/Default")) { hideFlags = HideFlags.HideAndDontSave, renderQueue = 3004 };
                    draw.sharedMaterials = Enumerable.Repeat(glow, Mathf.Max(1, mesh.subMeshCount)).ToArray();
                    draw.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    draw.receiveShadows = false;
                    sheaths.Add(glow);
                    var follow = shell.AddComponent<Follow>();
                    follow.Of = part.transform; follow.Centre = mesh.bounds.center; follow.Swell = 1.05f;
                }
                if (solid.Length > 0)
                {
                    wisps = Stream("Wisps", solid[0], 26f * power, .35f, .9f, .10f, .24f, .35f, .28f);
                    sparks = Stream("Sparks", solid[0], 34f * power, .4f, 1.1f, .015f, .04f, .5f, .95f);
                }
                lamp = gameObject.AddComponent<UnityEngine.Light>();
                lamp.type = LightType.Point;
                lamp.color = color;
                lamp.range = 1.2f + 1.3f * power;
                lamp.shadows = LightShadows.None;
            }

            private ParticleSystem Stream(string name, MeshRenderer from, float rate, float shortest, float longest, float small, float large, float rise, float alpha)
            {
                var host = new GameObject(name);
                host.transform.SetParent(transform, false);
                var system = host.AddComponent<ParticleSystem>();
                system.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                var main = system.main;
                main.startLifetime = new ParticleSystem.MinMaxCurve(shortest, longest);
                main.startSpeed = new ParticleSystem.MinMaxCurve(0f, .12f);
                main.startSize = new ParticleSystem.MinMaxCurve(small, large);
                main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
                alpha /= Bright;
                var pale = Color.Lerp(color, Color.white, .45f);
                main.startColor = new ParticleSystem.MinMaxGradient(new Color(color.r, color.g, color.b, alpha), new Color(pale.r, pale.g, pale.b, alpha));
                main.simulationSpace = ParticleSystemSimulationSpace.World;
                main.maxParticles = 90;
                var emission = system.emission;
                emission.rateOverTime = weapon ? rate : rate * .4f;
                var shape = system.shape;
                shape.shapeType = ParticleSystemShapeType.MeshRenderer;
                shape.meshShapeType = ParticleSystemMeshShapeType.Triangle;
                shape.meshRenderer = from;
                var drift = system.velocityOverLifetime;
                drift.enabled = true;
                drift.space = ParticleSystemSimulationSpace.World;
                drift.x = new ParticleSystem.MinMaxCurve(-.08f, .08f);
                drift.y = new ParticleSystem.MinMaxCurve(rise * .4f, rise);
                drift.z = new ParticleSystem.MinMaxCurve(-.08f, .08f);
                var shrink = system.sizeOverLifetime;
                shrink.enabled = true;
                shrink.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, 1f, 1f, .15f));
                var fade = system.colorOverLifetime;
                fade.enabled = true;
                var gradient = new Gradient();
                gradient.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                    new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, .2f), new GradientAlphaKey(0f, 1f) });
                fade.color = gradient;
                var render = host.GetComponent<ParticleSystemRenderer>();
                render.sharedMaterial = Sparkle();
                render.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                system.Play();
                return system;
            }

            private void LateUpdate()
            {
                if (held == null || !held.gameObject.activeInHierarchy) { Destroy(gameObject); return; }
                transform.position = held.position;
                float pulse = .5f + .5f * Mathf.Sin(Time.time * 2.2f + seed);
                lamp.intensity = power * (.8f + .5f * pulse);
                foreach (var sheath in sheaths) { float lit = (.03f + .32f * power * power) * (.75f + .25f * pulse) / Veil; sheath.color = new Color(color.r * lit, color.g * lit, color.b * lit, Veil); }
            }

            private void OnDestroy()
            {
                foreach (var sheath in sheaths) if (sheath != null) Destroy(sheath);
            }
        }

        // Keeps a shell exactly around the part it covers, a touch larger, about the middle of the mesh.
        private sealed class Follow : MonoBehaviour
        {
            internal Transform Of;
            internal Vector3 Centre;
            internal float Swell;

            private void LateUpdate()
            {
                if (Of == null) return;
                transform.rotation = Of.rotation;
                var up = transform.parent.lossyScale;
                var size = Of.lossyScale * Swell;
                transform.localScale = new Vector3(size.x / up.x, size.y / up.y, size.z / up.z);
                transform.position = Of.TransformPoint(Centre) - transform.TransformVector(Centre);
            }
        }
    }
}
