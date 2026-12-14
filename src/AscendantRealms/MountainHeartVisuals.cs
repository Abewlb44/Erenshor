using UnityEngine;

namespace AscendantRealms
{
    internal static partial class KeystoneVisuals
    {
        internal static GameObject MountainRockShell(Transform target, float lifetime, float immunity)
        {
            if (!PrepareMaterial()) return null;
            var root = new GameObject("Grand Atlas Mountain Heart rock formation") { hideFlags = HideFlags.DontSave };
            root.transform.SetParent(target, false);
            root.AddComponent<MountainRockFormation>().Begin(immunity);
            var stone = new Color(.78f, .62f, .43f);
            for (int i = 0; i < 7; i++)
            {
                var panel = new GameObject("Mountain stone plate");
                panel.transform.SetParent(root.transform, false);
                var turn = Quaternion.Euler(0, i * 360f / 7f, 0);
                float height = 1.3f + .30f * Mathf.Sin(i * 2.2f);
                var profile = new[] { new Vector3(-.40f, .18f, .93f), new Vector3(-.6f, .64f, 1.06f),
                    new Vector3(-.21f, height, .86f), new Vector3(.30f, height + .14f, .79f),
                    new Vector3(.48f, .65f, 1.08f), new Vector3(.35f, .15f, .94f), new Vector3(-.40f, .18f, .93f) };
                var vertices = System.Array.ConvertAll(profile, point => turn * point);
                panel.AddComponent<KeystoneTrace>().Initialize(MakeLine(panel), null, vertices, stone, .105f, lifetime, false);
            }
            GroundPulse(target.position, stone, 1.55f, KeystoneParticles.Motion.Dust);
            return root;
        }
    }

    internal sealed class MountainRockFormation : MonoBehaviour
    {
        private float begins, immuneFor;

        internal void Begin(float immunity)
        {
            begins = Time.time;
            immuneFor = immunity;
            LateUpdate();
        }

        private void LateUpdate()
        {
            float age = Time.time - begins;
            float rise = Mathf.SmoothStep(0f, 1f, Mathf.Min(1f, age / .20f));
            float brace = 1f - .14f * Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((age - immuneFor) / .32f));
            transform.localScale = new Vector3(brace, .25f + rise * .75f, brace);
        }
    }
}
