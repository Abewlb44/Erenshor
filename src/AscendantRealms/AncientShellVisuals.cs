using UnityEngine;

namespace AscendantRealms
{
    internal static partial class KeystoneVisuals
    {
        private static readonly Color ShellGold = new Color(.97f, .73f, .36f);
        private static readonly Color ShellIvory = new Color(.94f, .92f, .77f);

        internal static void AncientShellCast(Transform target)
        {
            Wave(target.position, 1.65f, ShellGold, .085f, .8f);
            DrawCarapace(target, 1.05f, .85f);
            KeystoneParticles.Emit(target.position, ShellIvory, KeystoneParticles.Motion.Wisps, 24, .85f, .9f);
        }

        internal static void AncientShellImpact(Transform target, bool broken)
        {
            DrawCarapace(target, broken ? 1.35f : .91f, broken ? .48f : .28f);
            var center = target.position + Vector3.up * .8f;
            KeystoneParticles.Emit(center, ShellGold, broken ? KeystoneParticles.Motion.Dust : KeystoneParticles.Motion.Embers,
                broken ? 22 : 6, broken ? 1.3f : .55f, broken ? .75f : .28f);
            if (broken) Wave(target.position, 1.7f, ShellIvory, .07f, .46f);
        }

        private static void DrawCarapace(Transform target, float radius, float duration)
        {
            for (int panel = 0; panel < 6; panel++)
            {
                float angle = panel * Mathf.PI / 3f;
                var radial = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
                var tangent = Vector3.Cross(Vector3.up, radial);
                var rim = radial * radius;
                Vector3 Edge(float width, float height, float inset = 0f) =>
                    rim + tangent * (width * radius) + Vector3.up * height - radial * inset;
                var shape = new[] { Edge(0, 1.7f, .25f), Edge(.43f, 1.31f), Edge(.40f, .83f),
                    Edge(0, .49f, .18f), Edge(-.40f, .83f), Edge(-.43f, 1.31f), Edge(0, 1.7f, .25f) };
                Trace(target.position, shape, panel % 2 == 0 ? ShellGold : ShellIvory, .051f, duration);
            }
        }
    }
}
