using System.Linq;
using UnityEngine;
using UnityEngine.AI;

namespace AscendantRealms
{
    internal static class TravelWell
    {
        internal const string Name = "Wayfarer’s Well";
        private static readonly int[] Angles = { 70, -70, 120, -120, 25, -25, 180, 0 };
        private static Material stone, trim, water;

        internal static Transform Place(TravelZones.Area area, Vector3 arrival, Vector3? savedPosition)
        {
            if (area == null) return null;
            Vector3 position;
            if (savedPosition.HasValue && NavMesh.SamplePosition(savedPosition.Value, out var saved, .8f, NavMesh.AllAreas))
                position = saved.position;
            else if (!TryPosition(area.Entrance, area.Heading, out position)
                && !TryPosition(arrival, area.Heading, out position)) return null;

            var root = new GameObject(Name) { tag = "Bind" };
            root.transform.SetPositionAndRotation(position, Quaternion.Euler(0, area.Heading, 0));
            var collider = root.AddComponent<BoxCollider>();
            collider.center = new Vector3(0, .48f, 0);
            collider.size = new Vector3(1.7f, 1f, 1.7f);
            stone ??= MaterialFor(new Color(.37f, .39f, .40f));
            trim ??= MaterialFor(new Color(.58f, .55f, .46f));
            water ??= MaterialFor(new Color(.15f, .49f, .66f));

            Piece(root.transform, PrimitiveType.Cylinder, "Stone basin", new Vector3(0, .37f, 0), new Vector3(1.72f, .35f, 1.72f), stone);
            Piece(root.transform, PrimitiveType.Cylinder, "Water", new Vector3(0, .73f, 0), new Vector3(1.47f, .025f, 1.47f), water);
            for (int i = 0; i < 8; i++)
            {
                var angle = Quaternion.Euler(0, 45f * i, 0);
                var rim = Piece(root.transform, PrimitiveType.Cube, "Rim", angle * new Vector3(0, .77f, .74f),
                    new Vector3(.56f, .20f, .22f), trim);
                rim.localRotation = angle;
            }
            foreach (float side in new[] { -.63f, .63f })
                Piece(root.transform, PrimitiveType.Cube, "Post", new Vector3(side, 1.26f, 0), new Vector3(.14f, 1.27f, .16f), stone);
            Piece(root.transform, PrimitiveType.Cube, "Lintel", new Vector3(0, 1.88f, 0), new Vector3(1.58f, .18f, .29f), trim);
            return root.transform;
        }

        private static bool TryPosition(Vector3 anchor, float heading, out Vector3 position)
        {
            // Use a short walkable offset so the well does not block the native landing or its portal.
            foreach (int angle in Angles)
            {
                var candidate = anchor + Quaternion.Euler(0, heading + angle, 0) * Vector3.forward * 3.2f;
                if (!NavMesh.SamplePosition(candidate, out var nav, 3f, NavMesh.AllAreas)
                    || (new Vector2(nav.position.x - anchor.x, nav.position.z - anchor.z)).sqrMagnitude < 4f) continue;
                position = nav.position;
                return true;
            }
            foreach (int angle in Angles)
            {
                var candidate = anchor + Quaternion.Euler(0, heading + angle, 0) * Vector3.forward * 3.2f;
                var floor = Physics.RaycastAll(candidate + Vector3.up * 5f, Vector3.down, 12f,
                        Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
                    .OrderBy(hit => hit.distance).FirstOrDefault(hit => hit.normal.y >= .7f
                        && hit.collider.GetComponentInParent<Character>() == null);
                if (floor.collider == null) continue;
                position = floor.point;
                return true;
            }
            position = default;
            return false;
        }

        private static Material MaterialFor(Color color)
        {
            var shader = Shader.Find("Standard") ?? Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Diffuse");
            return new Material(shader) { color = color, hideFlags = HideFlags.HideAndDontSave };
        }

        private static Transform Piece(Transform parent, PrimitiveType type, string name, Vector3 position, Vector3 scale, Material material)
        {
            var piece = GameObject.CreatePrimitive(type);
            piece.name = name;
            var collider = piece.GetComponent<Collider>();
            collider.enabled = false;
            Object.Destroy(collider);
            piece.transform.SetParent(parent, false);
            piece.transform.localPosition = position;
            piece.transform.localScale = scale;
            piece.GetComponent<Renderer>().sharedMaterial = material;
            return piece.transform;
        }
    }
}
