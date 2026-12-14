using System.Collections.Generic;
using UnityEngine;

namespace AscendantRealms
{
    internal sealed class PhoenixTrajectory
    {
        private readonly Character target;
        private readonly List<(float Progress, Vector3 Position)> path = new List<(float, Vector3)>(48);
        private readonly float started = Time.time;
        internal const float Duration = .58f;
        internal Vector3 Start => path[0].Position;
        internal float Progress => path[path.Count - 1].Progress;

        internal PhoenixTrajectory(Vector3 start, Character target)
        {
            this.target = target;
            path.Add((0f, start));
        }

        internal Vector3 Advance()
        {
            float age = Mathf.Clamp01((Time.time - started) / Duration);
            float progress = Mathf.SmoothStep(0f, 1f, age);
            var prior = path[path.Count - 1];
            if (progress <= prior.Progress || target == null) return prior.Position;
            float remaining = (progress - prior.Progress) / (1f - prior.Progress);
            var position = Vector3.Lerp(prior.Position, target.transform.position, remaining);
            path.Add((progress, position));
            return position;
        }

        internal Vector3 PositionAt(float progress)
        {
            for (int i = path.Count - 1; i > 0; i--)
            {
                var before = path[i - 1];
                var after = path[i];
                if (progress >= before.Progress)
                    return Vector3.Lerp(before.Position, after.Position, Mathf.InverseLerp(before.Progress, after.Progress, progress));
            }
            return Start;
        }

        internal int FirstContact(Vector3 point, float widthSquared)
        {
            for (int i = 1; i < path.Count; i++)
            {
                var start = path[i - 1].Position;
                var segment = path[i].Position - start;
                float fraction = Mathf.Clamp01(Vector3.Dot(point - start, segment) / Mathf.Max(.001f, segment.sqrMagnitude));
                if ((point - (start + segment * fraction)).sqrMagnitude <= widthSquared) return i;
            }
            return -1;
        }
    }
}
