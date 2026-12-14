using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private readonly Dictionary<Character, WardBubble> wardBubbles = new Dictionary<Character, WardBubble>();
        private readonly List<Character> inactiveWardBubbles = new List<Character>();
        private int wardBubbleScene = int.MinValue;

        private void InstallWardBubbles()
        {
            foreach (var method in AccessTools.GetDeclaredMethods(typeof(Stats)).Where(method =>
                (method.Name == "AddStatusEffect" || method.Name == "AddStatusEffectNoChecks")
                && method.GetParameters().FirstOrDefault()?.ParameterType == typeof(Spell)))
                harmony.Patch(method, postfix: PatchMethod(nameof(ShowNativeWardBubble)));
        }

        private static void ShowNativeWardBubble(Stats __instance)
        {
            if (__instance.SpellShield > 0) active?.EnsureWardBubble(__instance.Myself);
        }

        private long VisibleWardHitPoints(Character recipient)
        {
            if (recipient == null || !recipient.Alive || recipient.MyStats == null
                || !recipient.gameObject.activeInHierarchy) return 0;
            long native = Mathf.Max(0, recipient.MyStats.SpellShield);
            return barriers.TryGetValue(recipient, out var ward) && ward.Expires > Time.time
                ? native + Mathf.Max(0, ward.Amount) : native;
        }

        private void EnsureWardBubble(Character recipient)
        {
            long amount = VisibleWardHitPoints(recipient);
            if (amount <= 0) return;
            if (!wardBubbles.TryGetValue(recipient, out var bubble) || bubble == null)
            {
                bubble = WardBubble.Spawn(recipient);
                if (bubble == null) return;
                wardBubbles[recipient] = bubble;
            }
            bubble.Observe(amount);
        }

        private void RefreshWardBubbles(Stats player)
        {
            if (!FusionTestSession.IsActive(player))
            {
                ClearWardBubbles();
                wardBubbleScene = int.MinValue;
                return;
            }
            int scene = player.gameObject.scene.handle;
            if (scene != wardBubbleScene)
            {
                ClearWardBubbles();
                wardBubbleScene = scene;
                foreach (var recipient in Object.FindObjectsOfType<Character>())
                    if (recipient.MyStats != null && recipient.MyStats.SpellShield > 0) EnsureWardBubble(recipient);
                foreach (var recipient in barriers.Keys) EnsureWardBubble(recipient);
            }
            inactiveWardBubbles.Clear();
            foreach (var entry in wardBubbles)
            {
                long amount = VisibleWardHitPoints(entry.Key);
                if (entry.Value == null || amount == 0)
                    inactiveWardBubbles.Add(entry.Key);
                else entry.Value.Observe(amount);
            }
            foreach (var recipient in inactiveWardBubbles)
            {
                var bubble = wardBubbles[recipient];
                if (bubble != null) bubble.Dismiss();
                wardBubbles.Remove(recipient);
            }
        }

        private void ClearWardBubbles()
        {
            foreach (var bubble in wardBubbles.Values)
                if (bubble != null) bubble.Dismiss();
            wardBubbles.Clear();
        }
    }

    internal sealed class WardBubble : MonoBehaviour
    {
        private static Mesh shell;
        private static Material glass;
        private static readonly int Tint = Shader.PropertyToID("_Color");
        private readonly MaterialPropertyBlock properties = new MaterialPropertyBlock();
        private Character recipient;
        private Collider body;
        private MeshRenderer surface;
        private Camera view;
        private long observed;
        private float flash;

        internal static WardBubble Spawn(Character target)
        {
            if (!Prepare()) return null;
            var effect = new GameObject("Grand Atlas HP ward bubble") { hideFlags = HideFlags.DontSave };
            if (target.gameObject.scene.IsValid())
                UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(effect, target.gameObject.scene);
            var bubble = effect.AddComponent<WardBubble>();
            bubble.recipient = target;
            bubble.body = target.GetComponent<CharacterController>();
            if (bubble.body == null) bubble.body = target.GetComponent<CapsuleCollider>();
            effect.AddComponent<MeshFilter>().sharedMesh = shell;
            bubble.surface = effect.AddComponent<MeshRenderer>();
            bubble.surface.sharedMaterial = glass;
            bubble.surface.shadowCastingMode = ShadowCastingMode.Off;
            bubble.surface.receiveShadows = false;
            bubble.LateUpdate();
            return bubble;
        }

        internal void Observe(long amount)
        {
            if (amount < observed) flash = .28f;
            observed = amount;
        }

        internal void Dismiss()
        {
            if (surface != null) surface.enabled = false;
            Destroy(gameObject);
        }

        private void LateUpdate()
        {
            if (recipient == null || !recipient.Alive || !recipient.gameObject.activeInHierarchy)
            { Dismiss(); return; }
            Bounds bounds = body != null && body.enabled ? body.bounds : new Bounds(
                recipient.transform.position + Vector3.up * .86f, new Vector3(.9f, 1.68f, .9f));
            float radius = Mathf.Max(.64f, Mathf.Max(bounds.extents.x, bounds.extents.z)) + .21f;
            transform.position = body != null && body.enabled ? body switch
            {
                CharacterController controller => controller.transform.TransformPoint(controller.center),
                CapsuleCollider capsule => capsule.transform.TransformPoint(capsule.center),
                _ => bounds.center
            } : bounds.center;
            transform.localScale = new Vector3(radius, Mathf.Max(.64f, bounds.extents.y) + .22f, radius);
            if (view == null || !view.isActiveAndEnabled) view = Camera.main;
            if (view != null)
            {
                var towardCamera = view.transform.position - transform.position;
                if (towardCamera.sqrMagnitude > .01f) transform.rotation = Quaternion.LookRotation(towardCamera);
            }
            flash = Mathf.Max(0f, flash - Time.deltaTime);
            float intensity = .82f + .11f * Mathf.Sin(Time.time * 2.8f) + flash;
            properties.SetColor(Tint, new Color(1f, 1f, 1f, Mathf.Min(1f, intensity)));
            surface.SetPropertyBlock(properties);
        }

        private static bool Prepare()
        {
            if (glass != null && shell != null) return true;
            var shader = Shader.Find("Sprites/Default");
            if (shader == null) shader = Shader.Find("UI/Default");
            if (shader == null) return false;
            glass = new Material(shader) { hideFlags = HideFlags.HideAndDontSave, renderQueue = 3002 };
            glass.SetTexture("_MainTex", Texture2D.whiteTexture);

            const int rings = 10, sides = 48;
            var points = new Vector3[(rings + 1) * (sides + 1)];
            var colors = new Color32[points.Length];
            var uv = new Vector2[points.Length];
            var triangles = new int[rings * sides * 6];
            int index = 0;
            for (int ring = 0; ring <= rings; ring++)
            {
                float bend = ring * Mathf.PI / (2f * rings);
                float spread = Mathf.Sin(bend), depth = Mathf.Cos(bend);
                float rim = Mathf.Pow(spread, 8);
                for (int side = 0; side <= sides; side++)
                {
                    int at = ring * (sides + 1) + side;
                    float angle = side * Mathf.PI * 2f / sides;
                    float x = Mathf.Cos(angle) * spread, y = Mathf.Sin(angle) * spread;
                    points[at] = new Vector3(x, y, depth);
                    uv[at] = new Vector2(x, y) * .5f + Vector2.one * .5f;
                    Color color = Color.Lerp(new Color(.29f, .56f, .81f), new Color(.75f, .96f, 1f), rim);
                    color.a = .035f + .49f * rim * (.86f + .14f * Mathf.Sin(angle * 2f + .5f));
                    colors[at] = color;
                    if (ring == rings || side == sides) continue;
                    int lower = at + sides + 1;
                    triangles[index++] = at;
                    triangles[index++] = lower;
                    triangles[index++] = lower + 1;
                    triangles[index++] = at;
                    triangles[index++] = lower + 1;
                    triangles[index++] = at + 1;
                }
            }
            shell = new Mesh { name = "HP ward bubble shell", hideFlags = HideFlags.HideAndDontSave };
            shell.vertices = points;
            shell.colors32 = colors;
            shell.uv = uv;
            shell.triangles = triangles;
            shell.RecalculateBounds();
            return true;
        }

        internal static void DisposeShared()
        {
            if (shell != null) Destroy(shell);
            if (glass != null) Destroy(glass);
            shell = null;
            glass = null;
        }
    }
}
